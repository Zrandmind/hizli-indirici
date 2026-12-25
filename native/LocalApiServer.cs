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
    internal sealed partial class LocalApiServer
    {
        private readonly DownloadManager _manager;
        private readonly ServiceUiHost _uiHost;
        private readonly object _dialogLock = new object();
        private readonly object _updateLock = new object();
        private readonly SemaphoreSlim _clientSlots = new SemaphoreSlim(32, 32);
        private int _appUpdateRunning;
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

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        private const uint HANDLE_FLAG_INHERIT = 0x00000001;

        public bool TryBind()
        {
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, AppConfig.Port);
                try { SetHandleInformation(_listener.Server.Handle, HANDLE_FLAG_INHERIT, 0); } catch { }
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
                    try { SetHandleInformation(client.Client.Handle, HANDLE_FLAG_INHERIT, 0); } catch { }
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
            public bool UnreadBody;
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
                    string rawK = eq >= 0 ? pair.Substring(0, eq) : pair;
                    string rawV = eq >= 0 ? pair.Substring(eq + 1) : "";
                    string k, v;
                    if (!TryUnescapeQueryPart(rawK, out k) || !TryUnescapeQueryPart(rawV, out v))
                    {
                        req.BadRequest = true;
                        req.BadRequestReason = "Ge\u00e7ersiz sorgu dizesi.";
                        return req;
                    }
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
                    if (!IsClientAuthorized(req) || (req.Path == "/api/media-blob" && !IsAllowedOrigin(GetHeader(req, "Origin"))))
                    {
                        req.UnreadBody = true;
                        return req;
                    }
                    byte[] body = new byte[cl];
                    if (!reader.ReadExact(client, body, cl, DateTime.UtcNow.AddSeconds(15))) return null;
                    req.Body = body;
                }
            }
            return req;
        }

        private static bool IsHexDigit(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        private static bool TryUnescapeQueryPart(string raw, out string decoded)
        {
            decoded = "";
            if (string.IsNullOrEmpty(raw)) return true;
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '%')
                {
                    if (i + 2 >= raw.Length || !IsHexDigit(raw[i + 1]) || !IsHexDigit(raw[i + 2]))
                    {
                        return false;
                    }
                    i += 2;
                }
            }
            try
            {
                decoded = Uri.UnescapeDataString(raw);
                return true;
            }
            catch (UriFormatException)
            {
                return false;
            }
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
            if (string.IsNullOrEmpty(origin)) return false;
            if (string.Equals(origin, AppConfig.AllowedExtensionOrigin, StringComparison.Ordinal)) return true;
            const string mozPrefix = "moz-extension://";
            if (origin.StartsWith(mozPrefix, StringComparison.Ordinal))
            {
                string uuid = origin.Substring(mozPrefix.Length);
                Guid parsed;
                return uuid.Length == 36 && Guid.TryParseExact(uuid, "D", out parsed);
            }
            return false;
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
    }
}
