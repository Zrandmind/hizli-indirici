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
        private bool HandleRequest(TcpClient client, NetworkStream stream, HttpRequest req)
        {
            string connHdr = GetHeader(req, "Connection");
            bool clientWantsClose = req.UnreadBody || (req.HttpVersion == "HTTP/1.0"
                ? !string.Equals(connHdr, "keep-alive", StringComparison.OrdinalIgnoreCase)
                : string.Equals(connHdr, "close", StringComparison.OrdinalIgnoreCase));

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
                    string ctype = low.EndsWith(".mp3") ? "audio/mpeg" : (low.EndsWith(".gif") ? "image/gif" : (low.EndsWith(".srt") ? "text/plain; charset=utf-8" : "video/mp4"));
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
                    if (Interlocked.CompareExchange(ref _appUpdateRunning, 1, 0) != 0)
                    {
                        SendJson(stream, req, 409, "Conflict", ErrorObj("G\u00fcncelleme zaten devam ediyor."), clientWantsClose);
                        return !clientWantsClose;
                    }
                    bool started = false;
                    try
                    {
                        string updMsg, latestVer;
                        started = InstallerAndUpdater.DownloadAndTriggerAppUpdate(out updMsg, out latestVer);
                        Dictionary<string, object> res = new Dictionary<string, object>();
                        res["ok"] = started;
                        res["message"] = updMsg;
                        res["latest_version"] = latestVer;
                        res["restarting"] = started;
                        SendJson(stream, req, 200, "OK", res, clientWantsClose);
                        return !clientWantsClose;
                    }
                    finally
                    {
                        if (!started)
                        {
                            Interlocked.Exchange(ref _appUpdateRunning, 0);
                        }
                        else
                        {
                            Thread resetThread = new Thread(delegate()
                            {
                                Thread.Sleep(60000);
                                Interlocked.Exchange(ref _appUpdateRunning, 0);
                            });
                            resetThread.IsBackground = true;
                            resetThread.Start();
                        }
                    }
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
                    SendJson(stream, req, 400, "Bad Request", ErrorObj("Desteklenmeyen ba\u011flant\u0131 (YouTube, X, Instagram, TikTok, Reddit, SoundCloud veya Blerp olmal\u0131)."), clientWantsClose);
                    return !clientWantsClose;
                }
            }
            if (!string.IsNullOrEmpty(rawImageUrl)) SecurityUtils.TryValidateExternalMediaUrl(rawImageUrl, out validImageUrl);
            if (!string.IsNullOrEmpty(rawReferer)) SecurityUtils.TryValidateExternalMediaUrl(rawReferer, out validReferer);
            if (!string.IsNullOrEmpty(rawOriginHdr)) SecurityUtils.TryValidateExternalMediaUrl(rawOriginHdr, out validOriginHdr);

            string fmt = JsonUtil.GetString(body, "format", "720p").Trim().ToLowerInvariant();
            string title = JsonUtil.GetString(body, "title", "").Trim();
            string saveMode = JsonUtil.GetString(body, "save_mode", "ask_now").Trim();
            object rawBitrate, rawFps, rawStart, rawDur, rawEnd;
            body.TryGetValue("audio_bitrate", out rawBitrate);
            body.TryGetValue("fps", out rawFps);
            body.TryGetValue("clip_start", out rawStart);
            body.TryGetValue("clip_duration", out rawDur);
            body.TryGetValue("clip_end", out rawEnd);

            string bitrate = SecurityUtils.NormalizeAudioBitrate(rawBitrate);
            int? fps = SecurityUtils.NormalizeFps(rawFps, fmt);
            string subtitleMode = SecurityUtils.NormalizeSubtitleMode(JsonUtil.GetString(body, "subtitle_mode", "off"));
            string subtitleLang = SecurityUtils.NormalizeSubtitleLang(JsonUtil.GetString(body, "subtitle_lang", "tr"));
            bool discordLimit = JsonUtil.GetBool(body, "discord_limit", false);
            if (fmt == "2160p" || fmt == "1440p" || fmt == "srt") discordLimit = false;
            bool playlistMode = JsonUtil.GetBool(body, "playlist_mode", false);
            double? clipStart, clipDuration;
            SecurityUtils.NormalizeClipRange(rawStart, rawDur, fmt, out clipStart, out clipDuration);
            if (!clipDuration.HasValue && rawEnd != null)
            {
                double ev;
                if (double.TryParse(Convert.ToString(rawEnd, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out ev) && !double.IsNaN(ev) && !double.IsInfinity(ev))
                {
                    double st = clipStart ?? 0.0;
                    if (ev > st)
                    {
                        double? ignoredStart;
                        SecurityUtils.NormalizeClipRange(st, ev - st, fmt, out ignoredStart, out clipDuration);
                        if (clipDuration.HasValue && !clipStart.HasValue) clipStart = st;
                    }
                }
            }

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
            string ext = fmt == "mp3" ? ".mp3" : (fmt == "gif" ? ".gif" : (fmt == "srt" ? ".srt" : ".mp4"));
            string safeTitle = SecurityUtils.SanitizeFilename(title, platform.ToLowerInvariant() + (platform == "Blerp" || platform == "SoundCloud" ? "_ses" : "_video"));
            string suggestedName = safeTitle + ext;

            if (playlistMode && platform == "YouTube")
            {
                string plTitle, plErr;
                List<Dictionary<string, string>> entries = _manager.ResolvePlaylistEntries(url, 25, out plTitle, out plErr);
                if (entries.Count == 0)
                {
                    SendJson(stream, req, 400, "Bad Request", ErrorObj(plErr ?? "Oynatma listesi okunamad\u0131."), clientWantsClose);
                    return !clientWantsClose;
                }
                string plSaveMode = saveMode == "ask_browser" ? "ask_browser" : "direct_downloads";
                string plFolder = null;
                if (plSaveMode != "ask_browser")
                {
                    Dictionary<string, object> cfg = ConfigStore.Load();
                    string baseDir = JsonUtil.GetString(cfg, "last_save_dir", AppConfig.DefaultDownloadsDir);
                    if (!Directory.Exists(baseDir)) baseDir = AppConfig.DefaultDownloadsDir;
                    string safePlDir = SecurityUtils.SanitizeFilename(plTitle, "playlist");
                    plFolder = Path.Combine(baseDir, safePlDir);
                    try { Directory.CreateDirectory(plFolder); } catch { plFolder = baseDir; }
                }
                List<Dictionary<string, object>> startedJobs = new List<Dictionary<string, object>>();
                foreach (Dictionary<string, string> entry in entries)
                {
                    string itemUrl = entry["url"];
                    string itemTitle = SecurityUtils.SanitizeFilename(entry["title"], "video");
                    string itemOut = plFolder != null ? Path.Combine(plFolder, itemTitle + ext) : null;
                    try
                    {
                        Dictionary<string, object> snap = _manager.StartJob(itemUrl, fmt, itemTitle, plSaveMode, itemOut, bitrate, fps, discordLimit, null, null, null, validReferer, validOriginHdr, validUa, null, null, null, subtitleMode, subtitleLang);
                        startedJobs.Add(snap);
                    }
                    catch (InvalidOperationException)
                    {
                        break;
                    }
                }
                if (startedJobs.Count == 0)
                {
                    SendJson(stream, req, 429, "Too Many Requests", ErrorObj("\u0130ndirme kuyru\u011fu dolu."), clientWantsClose);
                    return !clientWantsClose;
                }
                Dictionary<string, object> plRes = new Dictionary<string, object>();
                plRes["ok"] = true;
                plRes["status"] = "started";
                plRes["playlist"] = true;
                plRes["playlist_title"] = plTitle;
                plRes["count"] = startedJobs.Count;
                plRes["job"] = startedJobs[0];
                plRes["jobs"] = startedJobs;
                SendJson(stream, req, 200, "OK", plRes, clientWantsClose);
                return !clientWantsClose;
            }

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
                        : (fmt == "gif" ? "GIF" : (fmt == "srt" ? "SRT Altyaz\u0131" : (fps.HasValue ? (fmtDisp + " " + fps.Value + " FPS") : fmtDisp)));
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
                Dictionary<string, object> snap = _manager.StartJob(url, fmt, safeTitle, saveMode, outputPath, bitrate, fps, discordLimit, clipStart, clipDuration, platformOverride, validReferer, validOriginHdr, validUa, validImageUrl, audioBlobId, imageBlobId, subtitleMode, subtitleLang);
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

        private static Dictionary<string, object> ErrorObj(string msg)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["ok"] = false;
            d["error"] = msg;
            return d;
        }
    }
}
