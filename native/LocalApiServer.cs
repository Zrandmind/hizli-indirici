using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace HizliIndirici
{
    internal sealed class LocalApiServer
    {
        private readonly DownloadManager _manager;
        private readonly ServiceUiHost _uiHost;
        private readonly object _dialogLock = new object();
        private readonly object _updateLock = new object();
        private readonly SemaphoreSlim _clientSlots = new SemaphoreSlim(32, 32);
        private TcpListener _listener;
        private volatile bool _running;
        private readonly Action _onShutdown;
        private long _lastExtensionSeenUnixMs;
        private long _lastExtensionPingUnixMs;
        private volatile bool _extensionEverConnected;
        private volatile Form _activeDialogOwner;

        public LocalApiServer(DownloadManager manager, ServiceUiHost uiHost, Action onShutdown)
        {
            _manager = manager;
            _uiHost = uiHost;
            _onShutdown = onShutdown;
            try
            {
                Dictionary<string, object> cfg = ConfigStore.Load();
                _extensionEverConnected = JsonUtil.GetBool(cfg, "extension_ever_connected", false);
            }
            catch { }
        }

        private void MarkExtensionEverConnected()
        {
            if (_extensionEverConnected) return;
            _extensionEverConnected = true;
            try
            {
                Dictionary<string, object> cfg = ConfigStore.Load();
                cfg["extension_ever_connected"] = true;
                ConfigStore.Save(cfg);
            }
            catch { }
        }

        public bool TryBind()
        {
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, AppConfig.Port);
                _listener.Server.ExclusiveAddressUse = true;
                _listener.Start(32);
                _running = true;
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
        }

        public void StartAccepting()
        {
            Thread acceptThread = new Thread(AcceptLoop);
            acceptThread.IsBackground = true;
            acceptThread.Start();
        }

        public bool TryStart()
        {
            if (!TryBind()) return false;
            StartAccepting();
            return true;
        }

        public void Stop()
        {
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    if (!_clientSlots.Wait(0))
                    {
                        try { client.Close(); } catch { }
                        continue;
                    }
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { HandleClient(client); }
                        finally { _clientSlots.Release(); }
                    });
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private sealed class BufferedReader
        {
            private readonly NetworkStream _stream;
            private readonly byte[] _buf = new byte[4096];
            private int _pos;
            private int _len;

            public BufferedReader(NetworkStream stream)
            {
                _stream = stream;
            }

            public int ReadByte()
            {
                if (_pos >= _len)
                {
                    _len = _stream.Read(_buf, 0, _buf.Length);
                    _pos = 0;
                    if (_len <= 0) return -1;
                }
                return _buf[_pos++];
            }

            public bool ReadExact(TcpClient client, byte[] dest, int count, DateTime deadlineUtc)
            {
                int offset = 0;
                while (offset < count)
                {
                    if (_pos < _len)
                    {
                        int avail = _len - _pos;
                        int take = Math.Min(avail, count - offset);
                        Buffer.BlockCopy(_buf, _pos, dest, offset, take);
                        _pos += take;
                        offset += take;
                    }
                    else
                    {
                        int remMs = (int)(deadlineUtc - DateTime.UtcNow).TotalMilliseconds;
                        if (remMs <= 0) return false;
                        try { client.ReceiveTimeout = Math.Min(5000, Math.Max(100, remMs)); } catch { }
                        int r = _stream.Read(dest, offset, count - offset);
                        if (r <= 0) return false;
                        offset += r;
                    }
                }
                return true;
            }
        }

        private void HandleClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 5000;
                    client.SendTimeout = 15000;
                    NetworkStream stream = client.GetStream();
                    BufferedReader reader = new BufferedReader(stream);

                    while (_running && client.Connected)
                    {
                        // Wait up to 25s for next keep-alive request's first byte (prevents Chrome 5s pooled-socket close race!)
                        client.ReceiveTimeout = 25000;
                        HttpRequest req = ReadRequest(client, reader);
                        if (req == null) break;
                        bool keepAlive = HandleRequest(client, stream, req);
                        if (!keepAlive)
                        {
                            try
                            {
                                client.Client.Shutdown(SocketShutdown.Send);
                                Thread.Sleep(5);
                            }
                            catch { }
                            break;
                        }
                    }
                }
                catch { }
            }
        }

        private sealed class HttpRequest
        {
            public string Method;
            public string RawTarget;
            public string HttpVersion;
            public string Path;
            public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public byte[] Body;
            public bool BadRequest;
            public string BadRequestReason;
        }

        private static readonly HashSet<string> SingletonHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Host", "Origin", "Content-Length", "X-App-Client", "Sec-Fetch-Site"
        };

        private static HttpRequest ReadRequest(TcpClient client, BufferedReader reader)
        {
            MemoryStream headerBuf = new MemoryStream();
            int state = 0;
            bool headerComplete = false;
            DateTime headerDeadline = DateTime.MaxValue;

            while (headerBuf.Length < 32768)
            {
                if (headerBuf.Length > 0 && DateTime.UtcNow > headerDeadline) return null;
                int b = reader.ReadByte();
                if (b < 0) return null;
                if (headerBuf.Length == 0)
                {
                    // Once the first byte arrives, enforce strict 5s header deadline against slowloris!
                    headerDeadline = DateTime.UtcNow.AddSeconds(5);
                    try { client.ReceiveTimeout = 5000; } catch { }
                }
                byte cur = (byte)b;
                headerBuf.WriteByte(cur);
                if (state == 0 && cur == '\r') state = 1;
                else if (state == 1 && cur == '\n') state = 2;
                else if (state == 2 && cur == '\r') state = 3;
                else if (state == 3 && cur == '\n')
                {
                    headerComplete = true;
                    break;
                }
                else state = (cur == '\r') ? 1 : 0;
            }
            if (!headerComplete) return null;

            string headerText = Encoding.ASCII.GetString(headerBuf.ToArray());
            string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0])) return null;

            HttpRequest req = new HttpRequest();
            string[] reqLine = lines[0].Split(' ');
            if (reqLine.Length != 3)
            {
                req.BadRequest = true;
                req.BadRequestReason = "Ge\u00e7ersiz HTTP istek sat\u0131r\u0131.";
                return req;
            }
            string httpVer = reqLine[2].Trim();
            if (httpVer != "HTTP/1.1" && httpVer != "HTTP/1.0")
            {
                req.BadRequest = true;
                req.BadRequestReason = "Desteklenmeyen HTTP s\u00fcr\u00fcm\u00fc.";
                return req;
            }

            req.Method = reqLine[0].Trim().ToUpperInvariant();
            req.RawTarget = reqLine[1].Trim();
            req.HttpVersion = httpVer;

            int qIdx = req.RawTarget.IndexOf('?');
            if (qIdx >= 0)
            {
                req.Path = req.RawTarget.Substring(0, qIdx);
                string qs = req.RawTarget.Substring(qIdx + 1);
                foreach (string pair in qs.Split('&'))
                {
                    if (string.IsNullOrEmpty(pair)) continue;
                    int eq = pair.IndexOf('=');
                    string k = eq >= 0 ? Uri.UnescapeDataString(pair.Substring(0, eq)) : Uri.UnescapeDataString(pair);
                    string v = eq >= 0 ? Uri.UnescapeDataString(pair.Substring(eq + 1)) : "";
                    req.Query[k] = v;
                }
            }
            else
            {
                req.Path = req.RawTarget;
            }

            for (int i = 1; i < lines.Length; i++)
            {
                string ln = lines[i];
                if (string.IsNullOrEmpty(ln)) break;
                int colon = ln.IndexOf(':');
                if (colon <= 0) continue;
                string hk = ln.Substring(0, colon).Trim();
                string hv = ln.Substring(colon + 1).Trim();
                if (SingletonHeaders.Contains(hk) && req.Headers.ContainsKey(hk))
                {
                    req.BadRequest = true;
                    req.BadRequestReason = "\u00c7ift ba\u015fl\u0131k reddedildi.";
                    return req;
                }
                req.Headers[hk] = hv;
            }

            if (req.Headers.ContainsKey("Transfer-Encoding"))
            {
                req.BadRequest = true;
                req.BadRequestReason = "Transfer-Encoding desteklenmiyor.";
                return req;
            }

            string clStr;
            if (req.Headers.TryGetValue("Content-Length", out clStr))
            {
                int cl;
                if (!int.TryParse(clStr, NumberStyles.None, CultureInfo.InvariantCulture, out cl))
                {
                    req.BadRequest = true;
                    req.BadRequestReason = "Ge\u00e7ersiz Content-Length.";
                    return req;
                }
                int maxAllowed = (req.Method == "POST" && req.Path == "/api/media-blob")
                    ? (25 * 1024 * 1024)
                    : AppConfig.MaxBodyBytes;
                if (cl > maxAllowed)
                {
                    req.BadRequest = true;
                    req.BadRequestReason = "\u0130stek boyutu \u00e7ok b\u00fcy\u00fck.";
                    return req;
                }
                if (cl > 0)
                {
                    byte[] body = new byte[cl];
                    // Enforce overall 15s wall-clock body deadline to block slow-drip local DoS
                    if (!reader.ReadExact(client, body, cl, DateTime.UtcNow.AddSeconds(15))) return null;
                    req.Body = body;
                }
            }
            return req;
        }

        private static string GetHeader(HttpRequest req, string name)
        {
            string val;
            return req.Headers.TryGetValue(name, out val) ? val : null;
        }

        private static bool IsLocalHost(HttpRequest req)
        {
            string host = (GetHeader(req, "Host") ?? "").ToLowerInvariant();
            string p = AppConfig.Port.ToString(CultureInfo.InvariantCulture);
            return host == "127.0.0.1:" + p || host == "localhost:" + p || host == "127.0.0.1" || host == "localhost";
        }

        private static bool IsAllowedOrigin(string origin)
        {
            return !string.IsNullOrEmpty(origin) && string.Equals(origin, AppConfig.AllowedExtensionOrigin, StringComparison.Ordinal);
        }

        private static bool IsClientAuthorized(HttpRequest req)
        {
            if (!IsLocalHost(req)) return false;
            string origin = GetHeader(req, "Origin");
            if (origin != null && !IsAllowedOrigin(origin)) return false;
            string secFetch = (GetHeader(req, "Sec-Fetch-Site") ?? "").ToLowerInvariant();
            if (!string.IsNullOrEmpty(secFetch) && secFetch != "none" && secFetch != "same-origin" && !IsAllowedOrigin(origin)) return false;
            return string.Equals(GetHeader(req, "X-App-Client"), AppConfig.ClientHeaderValue, StringComparison.Ordinal);
        }

        private static void SendJson(NetworkStream stream, HttpRequest req, int code, string reason, object payload, bool forceClose)
        {
            byte[] body = Encoding.UTF8.GetBytes(JsonUtil.Serialize(payload));
            StringBuilder sb = new StringBuilder();
            sb.AppendFormat("HTTP/1.1 {0} {1}\r\n", code, reason);
            sb.Append("Content-Type: application/json; charset=utf-8\r\n");
            sb.AppendFormat("Content-Length: {0}\r\n", body.Length);
            sb.Append("Cache-Control: no-store\r\n");
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append(forceClose ? "Connection: close\r\n" : "Connection: keep-alive\r\nKeep-Alive: timeout=20\r\n");
            string origin = GetHeader(req, "Origin");
            if (IsAllowedOrigin(origin))
            {
                sb.AppendFormat("Access-Control-Allow-Origin: {0}\r\n", origin);
                sb.Append("Vary: Origin\r\n");
                sb.Append("Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n");
                sb.Append("Access-Control-Allow-Headers: Content-Type, X-App-Client\r\n");
            }
            sb.Append("\r\n");
            byte[] hdrBytes = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(hdrBytes, 0, hdrBytes.Length);
            stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        private bool HandleRequest(TcpClient client, NetworkStream stream, HttpRequest req)
        {
            string connHdr = GetHeader(req, "Connection");
            bool clientWantsClose = req.HttpVersion == "HTTP/1.0"
                ? !string.Equals(connHdr, "keep-alive", StringComparison.OrdinalIgnoreCase)
                : string.Equals(connHdr, "close", StringComparison.OrdinalIgnoreCase);

            // Reject malformed framing / oversized bodies BEFORE any route including OPTIONS
            if (req.BadRequest)
            {
                SendJson(stream, req, 400, "Bad Request", ErrorObj(req.BadRequestReason), true);
                return false;
            }

            if (req.Method == "OPTIONS")
            {
                string origin = GetHeader(req, "Origin");
                if (!IsLocalHost(req) || !IsAllowedOrigin(origin))
                {
                    byte[] rej = Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    stream.Write(rej, 0, rej.Length);
                    return false;
                }
                string okHdr = string.Format(
                    "HTTP/1.1 204 No Content\r\nAccess-Control-Allow-Origin: {0}\r\nVary: Origin\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type, X-App-Client\r\nContent-Length: 0\r\nConnection: {1}\r\n{2}\r\n",
                    origin,
                    clientWantsClose ? "close" : "keep-alive",
                    clientWantsClose ? "" : "Keep-Alive: timeout=20\r\n");
                byte[] okBytes = Encoding.ASCII.GetBytes(okHdr);
                stream.Write(okBytes, 0, okBytes.Length);
                return !clientWantsClose;
            }

            if (req.Method == "GET" && req.Path.StartsWith("/api/file/", StringComparison.Ordinal))
            {
                if (!IsLocalHost(req))
                {
                    SendJson(stream, req, 403, "Forbidden", ErrorObj("Yetkisiz istek."), true);
                    return false;
                }
                string origin = GetHeader(req, "Origin");
                if (origin != null && !IsAllowedOrigin(origin))
                {
                    SendJson(stream, req, 403, "Forbidden", ErrorObj("Yetkisiz istek."), true);
                    return false;
                }
                string jobId = req.Path.Substring("/api/file/".Length).Trim();
                string token;
                req.Query.TryGetValue("t", out token);
                string filePath, filename;
                if (!_manager.ConsumeDownloadToken(jobId, token, out filePath, out filename))
                {
                    SendJson(stream, req, 403, "Forbidden", ErrorObj("Ge\u00e7ersiz veya kullan\u0131lm\u0131\u015f dosya anahtar\u0131."), true);
                    return false;
                }
                string fullPath = Path.GetFullPath(filePath);
                if (!fullPath.StartsWith(_manager.TempRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    SendJson(stream, req, 403, "Forbidden", ErrorObj("Yetkisiz dosya yolu."), true);
                    return false;
                }

                try
                {
                    long fileSize = new FileInfo(fullPath).Length;
                    string low = filename.ToLowerInvariant();
                    string ctype = low.EndsWith(".mp3") ? "audio/mpeg" : (low.EndsWith(".gif") ? "image/gif" : "video/mp4");
                    string encodedName = Uri.EscapeDataString(filename);

                    client.SendTimeout = 300000;
                    StringBuilder sb = new StringBuilder();
                    sb.Append("HTTP/1.1 200 OK\r\n");
                    sb.AppendFormat("Content-Type: {0}\r\n", ctype);
                    sb.AppendFormat("Content-Length: {0}\r\n", fileSize);
                    sb.AppendFormat("Content-Disposition: attachment; filename*=UTF-8''{0}\r\n", encodedName);
                    sb.Append("Cache-Control: no-store\r\n");
                    sb.Append("X-Content-Type-Options: nosniff\r\n");
                    sb.Append("Connection: close\r\n\r\n");
                    byte[] hBytes = Encoding.ASCII.GetBytes(sb.ToString());
                    stream.Write(hBytes, 0, hBytes.Length);

                    // 64 KB SOH buffer avoids Large Object Heap (>=85 KB) fragmentation
                    byte[] buf = new byte[64 * 1024];
                    using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        int n;
                        while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                        {
                            stream.Write(buf, 0, n);
                        }
                    }
                    stream.Flush();
                    _manager.MarkDelivered(jobId);
                    _manager.ScheduleShortCleanup(jobId, fullPath, 15);
                }
                catch
                {
                    _manager.MarkTransferAborted(jobId);
                    _manager.ScheduleShortCleanup(jobId, fullPath, 15);
                }
                return false;
            }

            if (!IsClientAuthorized(req))
            {
                SendJson(stream, req, 403, "Forbidden", ErrorObj("Yetkisiz istek."), true);
                return false;
            }

            if (IsAllowedOrigin(GetHeader(req, "Origin")))
            {
                long nowMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                Interlocked.Exchange(ref _lastExtensionSeenUnixMs, nowMs);
                MarkExtensionEverConnected();
            }

            if (req.Method == "GET")
            {
                if (req.Path == "/api/health")
                {
                    long extSeen = Interlocked.Read(ref _lastExtensionSeenUnixMs);
                    long extPing = Interlocked.Read(ref _lastExtensionPingUnixMs);
                    Dictionary<string, object> health = new Dictionary<string, object>();
                    health["ok"] = true;
                    health["service"] = "hizli-indirici";
                    health["app_version"] = AppConfig.AppVersion;
                    health["yt_dlp_version"] = _manager.GetYtDlpVersion(false) ?? "";
                    health["ffmpeg"] = !string.IsNullOrEmpty(_manager.FfmpegPath);
                    health["node"] = !string.IsNullOrEmpty(_manager.JsRuntimeName);
                    health["js_runtime"] = _manager.JsRuntimeName;
                    health["extension_connected"] = extSeen > 0;
                    health["extension_ever_connected"] = _extensionEverConnected;
                    health["extension_last_seen"] = extSeen;
                    health["extension_last_ping"] = extPing;
                    SendJson(stream, req, 200, "OK", health, clientWantsClose);
                    return !clientWantsClose;
                }

                if (req.Path == "/api/check-update")
                {
                    string fv;
                    bool force = req.Query != null && req.Query.TryGetValue("force", out fv) && fv == "1";
                    Dictionary<string, object> upd = InstallerAndUpdater.CheckGitHubAppUpdate(force);
                    SendJson(stream, req, 200, "OK", upd, clientWantsClose);
                    return !clientWantsClose;
                }

                if (req.Path == "/api/jobs")
                {
                    Dictionary<string, object> res = new Dictionary<string, object>();
                    res["ok"] = true;
                    res["jobs"] = _manager.ListJobs(20);
                    SendJson(stream, req, 200, "OK", res, clientWantsClose);
                    return !clientWantsClose;
                }

                if (req.Path.StartsWith("/api/jobs/", StringComparison.Ordinal))
                {
                    string jid = req.Path.Substring("/api/jobs/".Length).Trim();
                    Dictionary<string, object> snap = _manager.GetJobSnapshot(jid);
                    if (snap == null)
                    {
                        SendJson(stream, req, 404, "Not Found", ErrorObj("\u0130\u015f bulunamad\u0131."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    Dictionary<string, object> res = new Dictionary<string, object>();
                    res["ok"] = true;
                    res["job"] = snap;
                    SendJson(stream, req, 200, "OK", res, clientWantsClose);
                    return !clientWantsClose;
                }

                SendJson(stream, req, 404, "Not Found", ErrorObj("Bulunamad\u0131."), clientWantsClose);
                return !clientWantsClose;
            }

            if (req.Method == "POST")
            {
                if (req.Path == "/api/media-blob")
                {
                    if (!IsAllowedOrigin(GetHeader(req, "Origin")))
                    {
                        SendJson(stream, req, 403, "Forbidden", ErrorObj("Yetkisiz istek."), true);
                        return false;
                    }
                    if (req.Body == null || req.Body.Length == 0)
                    {
                        SendJson(stream, req, 400, "Bad Request", ErrorObj("Bo\u015f veri."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    string ct = GetHeader(req, "Content-Type") ?? "";
                    string blobId = _manager.SaveUploadedBlob(req.Body, ct);
                    Dictionary<string, object> blobRes = new Dictionary<string, object>();
                    blobRes["ok"] = true;
                    blobRes["id"] = blobId;
                    SendJson(stream, req, 200, "OK", blobRes, clientWantsClose);
                    return !clientWantsClose;
                }

                Dictionary<string, object> body;
                try
                {
                    string bodyText = req.Body != null ? new UTF8Encoding(false, true).GetString(req.Body) : "{}";
                    body = JsonUtil.DeserializeDict(bodyText);
                }
                catch
                {
                    SendJson(stream, req, 400, "Bad Request", ErrorObj("Ge\u00e7ersiz JSON veya UTF-8 g\u00f6vdesi."), true);
                    return false;
                }

                if (req.Path == "/api/ping")
                {
                    if (!IsAllowedOrigin(GetHeader(req, "Origin")))
                    {
                        SendJson(stream, req, 403, "Forbidden", ErrorObj("Yetkisiz istek."), true);
                        return false;
                    }
                    long pingMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                    Interlocked.Exchange(ref _lastExtensionPingUnixMs, pingMs);
                    Dictionary<string, object> pong = new Dictionary<string, object>();
                    pong["ok"] = true;
                    pong["app_version"] = AppConfig.AppVersion;
                    SendJson(stream, req, 200, "OK", pong, clientWantsClose);
                    return !clientWantsClose;
                }

                if (req.Path == "/api/shutdown")
                {
                    if (GetHeader(req, "Origin") != null)
                    {
                        SendJson(stream, req, 403, "Forbidden", ErrorObj("Yetkisiz istek."), true);
                        return false;
                    }
                    Dictionary<string, object> ok = new Dictionary<string, object>();
                    ok["ok"] = true;
                    ok["status"] = "shutting_down";
                    SendJson(stream, req, 200, "OK", ok, true);
                    Thread shutThread = new Thread(delegate()
                    {
                        Thread.Sleep(120);
                        Stop();
                        if (_onShutdown != null) _onShutdown();
                    });
                    shutThread.IsBackground = true;
                    shutThread.Start();
                    return false;
                }

                if (req.Path == "/api/update-app")
                {
                    if (!IsAllowedOrigin(GetHeader(req, "Origin")))
                    {
                        SendJson(stream, req, 403, "Forbidden", ErrorObj("Yetkisiz istek."), true);
                        return false;
                    }
                    string updMsg, latestVer;
                    bool started = InstallerAndUpdater.DownloadAndTriggerAppUpdate(out updMsg, out latestVer);
                    Dictionary<string, object> res = new Dictionary<string, object>();
                    res["ok"] = started;
                    res["message"] = updMsg;
                    res["latest_version"] = latestVer;
                    res["restarting"] = started;
                    SendJson(stream, req, 200, "OK", res, clientWantsClose);
                    return !clientWantsClose;
                }

                if (req.Path == "/api/download")
                {
                    return HandleDownloadPost(stream, req, body, clientWantsClose);
                }

                if (req.Path == "/api/jobs/clear")
                {
                    string singleId = JsonUtil.GetString(body, "job_id", "").Trim();
                    int removed = _manager.ClearFinishedJobs(singleId);
                    Dictionary<string, object> res = new Dictionary<string, object>();
                    res["ok"] = true;
                    res["removed"] = removed;
                    res["jobs"] = _manager.ListJobs(20);
                    SendJson(stream, req, 200, "OK", res, clientWantsClose);
                    return !clientWantsClose;
                }

                const string cancelPrefix = "/api/jobs/";
                const string cancelSuffix = "/cancel";
                if (req.Path.StartsWith(cancelPrefix, StringComparison.Ordinal)
                    && req.Path.EndsWith(cancelSuffix, StringComparison.Ordinal))
                {
                    if (req.Path.Length <= cancelPrefix.Length + cancelSuffix.Length)
                    {
                        SendJson(stream, req, 404, "Not Found", ErrorObj("\u0130\u015f kimli\u011fi eksik."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    string jid = req.Path.Substring(cancelPrefix.Length, req.Path.Length - cancelPrefix.Length - cancelSuffix.Length).Trim('/');
                    bool cancelled = _manager.CancelJob(jid);
                    Dictionary<string, object> res = new Dictionary<string, object>();
                    res["ok"] = true;
                    res["cancelled"] = cancelled;
                    res["jobs"] = _manager.ListJobs(20);
                    SendJson(stream, req, 200, "OK", res, clientWantsClose);
                    return !clientWantsClose;
                }

                const string retryPrefix = "/api/jobs/";
                const string retrySuffix = "/retry-with-cookies";
                if (req.Path.StartsWith(retryPrefix, StringComparison.Ordinal)
                    && req.Path.EndsWith(retrySuffix, StringComparison.Ordinal))
                {
                    if (req.Path.Length <= retryPrefix.Length + retrySuffix.Length)
                    {
                        SendJson(stream, req, 404, "Not Found", ErrorObj("\u0130\u015f kimli\u011fi eksik."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    string jid = req.Path.Substring(retryPrefix.Length, req.Path.Length - retryPrefix.Length - retrySuffix.Length).Trim('/');
                    if (string.IsNullOrEmpty(jid))
                    {
                        SendJson(stream, req, 404, "Not Found", ErrorObj("\u0130\u015f kimli\u011fi eksik."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    object rawCookiesObj;
                    object[] cookieArr = null;
                    if (body.TryGetValue("cookies", out rawCookiesObj)) cookieArr = rawCookiesObj as object[];
                    if (cookieArr == null)
                    {
                        SendJson(stream, req, 400, "Bad Request", ErrorObj("Ge\u00e7ersiz \u00e7erez verisi."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    try
                    {
                        Dictionary<string, object> snap = _manager.RetryWithCookies(jid, cookieArr);
                        Dictionary<string, object> res = new Dictionary<string, object>();
                        res["ok"] = true;
                        res["job"] = snap;
                        SendJson(stream, req, 200, "OK", res, clientWantsClose);
                    }
                    catch (KeyNotFoundException ex)
                    {
                        SendJson(stream, req, 404, "Not Found", ErrorObj(ex.Message), clientWantsClose);
                    }
                    catch (InvalidOperationException ex)
                    {
                        SendJson(stream, req, 409, "Conflict", ErrorObj(ex.Message), clientWantsClose);
                    }
                    return !clientWantsClose;
                }

                if (req.Path == "/api/reveal")
                {
                    string jid = JsonUtil.GetString(body, "job_id", "").Trim();
                    string outPath = _manager.GetJobOutputPath(jid);
                    if (string.IsNullOrEmpty(outPath) || !File.Exists(outPath))
                    {
                        SendJson(stream, req, 404, "Not Found", ErrorObj("Dosya bulunamad\u0131."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    RevealInExplorer(Path.GetFullPath(outPath));
                    Dictionary<string, object> ok = new Dictionary<string, object>();
                    ok["ok"] = true;
                    SendJson(stream, req, 200, "OK", ok, clientWantsClose);
                    return !clientWantsClose;
                }

                if (req.Path == "/api/update-ytdlp")
                {
                    if (!_manager.TryBeginUpdate())
                    {
                        SendJson(stream, req, 409, "Conflict", ErrorObj("Aktif indirme veya g\u00fcncelleme varken \u00e7al\u0131\u015ft\u0131r\u0131lamaz."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    if (!Monitor.TryEnter(_updateLock))
                    {
                        _manager.EndUpdate();
                        SendJson(stream, req, 409, "Conflict", ErrorObj("G\u00fcncelleme zaten s\u00fcr\u00fcyor."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    try
                    {
                        string msg;
                        bool updated = InstallerAndUpdater.UpdateYtDlp(out msg);
                        _manager.GetYtDlpVersion(true);
                        Dictionary<string, object> res = new Dictionary<string, object>();
                        res["ok"] = updated;
                        res["message"] = msg;
                        SendJson(stream, req, updated ? 200 : 500, updated ? "OK" : "Error", res, clientWantsClose);
                    }
                    finally
                    {
                        Monitor.Exit(_updateLock);
                        _manager.EndUpdate();
                    }
                    return !clientWantsClose;
                }

                SendJson(stream, req, 404, "Not Found", ErrorObj("Bulunamad\u0131."), clientWantsClose);
                return !clientWantsClose;
            }

            SendJson(stream, req, 405, "Method Not Allowed", ErrorObj("Desteklenmeyen y\u00f6ntem."), true);
            return false;
        }

        private bool HandleDownloadPost(NetworkStream stream, HttpRequest req, Dictionary<string, object> body, bool clientWantsClose)
        {
            string rawUrl = JsonUtil.GetString(body, "url", "").Trim();
            string rawPageUrl = JsonUtil.GetString(body, "page_url", "").Trim();
            string rawImageUrl = JsonUtil.GetString(body, "image_url", "").Trim();
            string audioBlobId = JsonUtil.GetString(body, "audio_blob_id", "").Trim();
            string imageBlobId = JsonUtil.GetString(body, "image_blob_id", "").Trim();
            string rawReferer = JsonUtil.GetString(body, "referer", "").Trim();
            string rawOriginHdr = JsonUtil.GetString(body, "origin_header", "").Trim();
            string rawUa = JsonUtil.GetString(body, "user_agent", "").Trim();
            string url;
            string platformOverride = null;
            string validImageUrl = null;
            string validReferer = null;
            string validOriginHdr = null;
            string validUa = SecurityUtils.SanitizeHeaderValue(rawUa, 400);

            if (!SecurityUtils.TryValidateSupportedUrl(rawUrl, out url))
            {
                string validPageUrl;
                if (!string.IsNullOrEmpty(rawPageUrl)
                    && SecurityUtils.TryValidateSupportedUrl(rawPageUrl, out validPageUrl)
                    && SecurityUtils.DetectPlatform(validPageUrl) == "Web"
                    && SecurityUtils.TryValidateExternalMediaUrl(rawUrl, out url))
                {
                    platformOverride = "Web";
                }
                else
                {
                    SendJson(stream, req, 400, "Bad Request", ErrorObj("Desteklenmeyen ba\u011flant\u0131 (YouTube, X, Instagram, TikTok veya Blerp olmal\u0131)."), clientWantsClose);
                    return !clientWantsClose;
                }
            }
            if (!string.IsNullOrEmpty(rawImageUrl)) SecurityUtils.TryValidateExternalMediaUrl(rawImageUrl, out validImageUrl);
            if (!string.IsNullOrEmpty(rawReferer)) SecurityUtils.TryValidateExternalMediaUrl(rawReferer, out validReferer);
            if (!string.IsNullOrEmpty(rawOriginHdr)) SecurityUtils.TryValidateExternalMediaUrl(rawOriginHdr, out validOriginHdr);

            string fmt = JsonUtil.GetString(body, "format", "720p").Trim().ToLowerInvariant();
            string title = JsonUtil.GetString(body, "title", "").Trim();
            string saveMode = JsonUtil.GetString(body, "save_mode", "ask_now").Trim();
            object rawBitrate, rawFps, rawStart, rawDur;
            body.TryGetValue("audio_bitrate", out rawBitrate);
            body.TryGetValue("fps", out rawFps);
            body.TryGetValue("clip_start", out rawStart);
            body.TryGetValue("clip_duration", out rawDur);

            string bitrate = SecurityUtils.NormalizeAudioBitrate(rawBitrate);
            int? fps = SecurityUtils.NormalizeFps(rawFps, fmt);
            bool discordLimit = JsonUtil.GetBool(body, "discord_limit", false);
            // Never shrink 2K/4K downloads to <10 MB even if Discord checkbox was left ticked
            if (fmt == "2160p" || fmt == "1440p") discordLimit = false;
            double? clipStart, clipDuration;
            SecurityUtils.NormalizeClipRange(rawStart, rawDur, out clipStart, out clipDuration);

            if (!SecurityUtils.ValidFormats.Contains(fmt))
            {
                SendJson(stream, req, 400, "Bad Request", ErrorObj("Ge\u00e7ersiz format: " + fmt), clientWantsClose);
                return !clientWantsClose;
            }
            if (saveMode != "ask_now" && saveMode != "ask_browser" && saveMode != "direct_downloads")
            {
                SendJson(stream, req, 400, "Bad Request", ErrorObj("Ge\u00e7ersiz kay\u0131t modu: " + saveMode), clientWantsClose);
                return !clientWantsClose;
            }

            string platform = platformOverride ?? SecurityUtils.DetectPlatform(url);
            string ext = fmt == "mp3" ? ".mp3" : (fmt == "gif" ? ".gif" : ".mp4");
            string safeTitle = SecurityUtils.SanitizeFilename(title, platform.ToLowerInvariant() + (platform == "Blerp" ? "_ses" : "_video"));
            string suggestedName = safeTitle + ext;

            string outputPath = null;
            if (saveMode == "ask_now")
            {
                if (!Monitor.TryEnter(_dialogLock))
                {
                    BringActiveDialogToFront();
                    SendJson(stream, req, 409, "Conflict", ErrorObj("Zaten a\u00e7\u0131k bir kay\u0131t penceresi var \u2014 \u00f6ne getirildi."), clientWantsClose);
                    return !clientWantsClose;
                }
                try
                {
                    Dictionary<string, object> cfg = ConfigStore.Load();
                    string initialDir = JsonUtil.GetString(cfg, "last_save_dir", AppConfig.DefaultDownloadsDir);
                    if (!Directory.Exists(initialDir)) initialDir = AppConfig.DefaultDownloadsDir;
                    string fmtDisp = fmt == "2160p" ? "4K" : (fmt == "1440p" ? "2K" : fmt.ToUpperInvariant());
                    string qLabel = fmt == "mp3"
                        ? ("MP3 " + bitrate + " kbps")
                        : (fmt == "gif" ? "GIF" : (fps.HasValue ? (fmtDisp + " " + fps.Value + " FPS") : fmtDisp));
                    if (discordLimit) qLabel += " \u00b7 Discord <10 MB";

                    string chosen = ShowSaveFileDialog(
                        initialDir,
                        suggestedName,
                        ext,
                        string.Format("Kay\u0131t Yerini Se\u00e7 \u2014 {0} ({1})", platform, qLabel));
                    if (string.IsNullOrEmpty(chosen))
                    {
                        Dictionary<string, object> cancelled = new Dictionary<string, object>();
                        cancelled["ok"] = true;
                        cancelled["status"] = "cancelled";
                        SendJson(stream, req, 200, "OK", cancelled, clientWantsClose);
                        return !clientWantsClose;
                    }
                    outputPath = Path.GetFullPath(chosen);
                    string chosenDir = Path.GetDirectoryName(outputPath);
                    if (!string.IsNullOrEmpty(chosenDir) && Directory.Exists(chosenDir))
                    {
                        // Reload fresh config after SaveFileDialog so concurrent extension_ever_connected writes are never clobbered
                        Dictionary<string, object> freshCfg = ConfigStore.Load();
                        freshCfg["last_save_dir"] = chosenDir;
                        ConfigStore.Save(freshCfg);
                    }
                }
                finally
                {
                    Monitor.Exit(_dialogLock);
                }
            }

            try
            {
                Dictionary<string, object> snap = _manager.StartJob(url, fmt, safeTitle, saveMode, outputPath, bitrate, fps, discordLimit, clipStart, clipDuration, platformOverride, validReferer, validOriginHdr, validUa, validImageUrl, audioBlobId, imageBlobId);
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = true;
                res["status"] = "started";
                res["job"] = snap;
                SendJson(stream, req, 200, "OK", res, clientWantsClose);
            }
            catch (InvalidOperationException ex)
            {
                SendJson(stream, req, 429, "Too Many Requests", ErrorObj(ex.Message), clientWantsClose);
            }
            return !clientWantsClose;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetLastActivePopup(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool FlashWindow(IntPtr hWnd, bool bInvert);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint WM_CLOSE = 0x0010;

        private static void ForceWindowToFront(IntPtr hwnd, bool makeTopMost)
        {
            if (hwnd == IntPtr.Zero) return;
            uint fgThread = 0;
            uint curThread = GetCurrentThreadId();
            bool attached = false;
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero && fg != hwnd)
                {
                    uint dummyPid;
                    fgThread = GetWindowThreadProcessId(fg, out dummyPid);
                    if (fgThread != 0 && fgThread != curThread)
                    {
                        attached = AttachThreadInput(fgThread, curThread, true);
                    }
                }
                SetWindowPos(hwnd, makeTopMost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
                if (GetForegroundWindow() != hwnd)
                {
                    FlashWindow(hwnd, true);
                }
            }
            catch { }
            finally
            {
                if (attached)
                {
                    try { AttachThreadInput(fgThread, curThread, false); } catch { }
                }
            }
        }

        public void BringActiveDialogToFront()
        {
            if (_uiHost == null) return;
            _uiHost.BeginInvokeAction(delegate
            {
                Form o = _activeDialogOwner;
                if (o == null || o.IsDisposed || !o.IsHandleCreated) return;
                IntPtr popup = GetLastActivePopup(o.Handle);
                IntPtr target = (popup != IntPtr.Zero && popup != o.Handle) ? popup : o.Handle;
                ForceWindowToFront(target, true);
            });
        }

        public void CloseActiveDialogIfAny()
        {
            if (_uiHost == null) return;
            _uiHost.BeginInvokeAction(delegate
            {
                Form o = _activeDialogOwner;
                if (o == null || o.IsDisposed || !o.IsHandleCreated) return;
                try
                {
                    IntPtr popup = GetLastActivePopup(o.Handle);
                    if (popup != IntPtr.Zero && popup != o.Handle)
                    {
                        PostMessage(popup, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    }
                    o.Close();
                }
                catch { }
            });
        }

        private string ShowSaveFileDialog(string initialDir, string initialFile, string defaultExt, string title)
        {
            if (_uiHost != null)
            {
                try
                {
                    return _uiHost.InvokeSync(delegate
                    {
                        return ShowSaveFileDialogOnUiThread(initialDir, initialFile, defaultExt, title);
                    });
                }
                catch (Exception ex)
                {
                    ServiceLogger.Write("SaveFileDialog invoke hatasi: " + ex.Message);
                    return null;
                }
            }
            return ShowSaveFileDialogOnUiThread(initialDir, initialFile, defaultExt, title);
        }

        private string ShowSaveFileDialogOnUiThread(string initialDir, string initialFile, string defaultExt, string title)
        {
            string result = null;
            System.Drawing.Icon appIcon = null;
            System.Windows.Forms.Timer promoteTimer = null;
            System.Windows.Forms.Timer timeoutTimer = null;
            try
            {
                try { appIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

                System.Drawing.Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
                using (Form owner = new Form())
                {
                    // FormBorderStyle.None (NOT FixedToolWindow!) ensures ShowInTaskbar=true works and never hides behind browser
                    owner.Text = title;
                    owner.FormBorderStyle = FormBorderStyle.None;
                    owner.ShowInTaskbar = true;
                    if (appIcon != null) owner.Icon = appIcon;
                    owner.StartPosition = FormStartPosition.Manual;
                    owner.Location = new System.Drawing.Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
                    owner.Size = new System.Drawing.Size(1, 1);
                    owner.Opacity = 0.01;
                    owner.TopMost = true;
                    _activeDialogOwner = owner;

                    owner.Show();
                    ForceWindowToFront(owner.Handle, true);

                    int ticks = 0;
                    bool promoted = false;
                    promoteTimer = new System.Windows.Forms.Timer();
                    promoteTimer.Interval = 80;
                    promoteTimer.Tick += delegate
                    {
                        ticks++;
                        if (owner.IsDisposed || !owner.IsHandleCreated)
                        {
                            promoteTimer.Stop();
                            return;
                        }
                        IntPtr popup = GetLastActivePopup(owner.Handle);
                        if (popup != IntPtr.Zero && popup != owner.Handle)
                        {
                            if (!promoted)
                            {
                                promoted = true;
                                ForceWindowToFront(popup, true);
                            }
                            else if (ticks >= 7)
                            {
                                // Release owner TopMost FIRST (owned dialogs cannot drop below a TopMost owner!)
                                try { owner.TopMost = false; } catch { }
                                SetWindowPos(popup, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
                                promoteTimer.Stop();
                            }
                        }
                        else if (ticks >= 25)
                        {
                            try { owner.TopMost = false; } catch { }
                            promoteTimer.Stop();
                        }
                    };
                    promoteTimer.Start();

                    timeoutTimer = new System.Windows.Forms.Timer();
                    timeoutTimer.Interval = 300000; // 5 minutes
                    timeoutTimer.Tick += delegate
                    {
                        timeoutTimer.Stop();
                        if (!owner.IsDisposed && owner.IsHandleCreated)
                        {
                            IntPtr popup = GetLastActivePopup(owner.Handle);
                            if (popup != IntPtr.Zero && popup != owner.Handle)
                            {
                                PostMessage(popup, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                            }
                            try { owner.Close(); } catch { }
                        }
                    };
                    timeoutTimer.Start();

                    using (SaveFileDialog dlg = new SaveFileDialog())
                    {
                        dlg.Title = title;
                        dlg.InitialDirectory = initialDir;
                        dlg.FileName = initialFile;
                        dlg.DefaultExt = defaultExt.TrimStart('.');
                        dlg.AddExtension = true;
                        dlg.OverwritePrompt = true;
                        dlg.RestoreDirectory = true;
                        dlg.CheckPathExists = true;
                        if (defaultExt == ".mp3")
                            dlg.Filter = "MP3 Ses Dosyas\u0131 (*.mp3)|*.mp3|T\u00fcm Dosyalar (*.*)|*.*";
                        else if (defaultExt == ".gif")
                            dlg.Filter = "GIF Animasyon (*.gif)|*.gif|T\u00fcm Dosyalar (*.*)|*.*";
                        else
                            dlg.Filter = "MP4 Video Dosyas\u0131 (*.mp4)|*.mp4|T\u00fcm Dosyalar (*.*)|*.*";

                        if (dlg.ShowDialog(owner) == DialogResult.OK)
                        {
                            result = dlg.FileName;
                        }
                    }
                    owner.Close();
                }
            }
            catch (Exception ex)
            {
                ServiceLogger.Write("SaveFileDialog hatasi: " + ex.Message);
            }
            finally
            {
                _activeDialogOwner = null;
                if (promoteTimer != null) { try { promoteTimer.Stop(); promoteTimer.Dispose(); } catch { } }
                if (timeoutTimer != null) { try { timeoutTimer.Stop(); timeoutTimer.Dispose(); } catch { } }
                if (appIcon != null) { try { appIcon.Dispose(); } catch { } }
            }
            return result;
        }

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr ILCreateFromPathW(string pszPath);

        [DllImport("shell32.dll")]
        private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint dwFlags);

        [DllImport("shell32.dll")]
        private static extern void ILFree(IntPtr pidl);

        public static void RevealInExplorer(string fullPath)
        {
            Thread sta = new Thread(delegate()
            {
                int hrInit = -1;
                try
                {
                    hrInit = CoInitializeEx(IntPtr.Zero, 0x2); // COINIT_APARTMENTTHREADED
                    IntPtr pidl = ILCreateFromPathW(fullPath);
                    if (pidl != IntPtr.Zero)
                    {
                        try
                        {
                            if (SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0) return;
                        }
                        finally
                        {
                            ILFree(pidl);
                        }
                    }
                }
                catch { }
                finally
                {
                    if (hrInit >= 0) { try { CoUninitialize(); } catch { } }
                }
                try
                {
                    string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    ProcessStartInfo psi = new ProcessStartInfo(explorer, "/select,\"" + fullPath + "\"");
                    psi.UseShellExecute = false;
                    using (Process p = Process.Start(psi)) { }
                }
                catch { }
            });
            sta.SetApartmentState(ApartmentState.STA);
            sta.IsBackground = true;
            sta.Start();
        }

        private static Dictionary<string, object> ErrorObj(string msg)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["ok"] = false;
            d["error"] = msg;
            return d;
        }
    }
}
