using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HizliIndirici
{
    internal sealed partial class DownloadManager
    {
        private static string DecodeBasicHtmlEntities(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s
                .Replace("&amp;", "&")
                .Replace("&quot;", "\"")
                .Replace("&#39;", "'")
                .Replace("&lt;", "<")
                .Replace("&gt;", ">");
        }

        private void ResolveBlerpMedia(Job job, string rawUrl, out string audioUrl, out string imageUrl)
        {
            audioUrl = null;
            imageUrl = job.ImageUrl;
            Uri uri;
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out uri))
            {
                throw new InvalidOperationException("Ge\u00e7ersiz Blerp ba\u011flant\u0131s\u0131.");
            }
            if (string.Equals(uri.Host, "cdn.blerp.com", StringComparison.OrdinalIgnoreCase))
            {
                audioUrl = uri.AbsoluteUri;
                return;
            }

            string pageUrl = uri.AbsoluteUri;
            Match itemMatch = Regex.Match(uri.Query ?? "", @"[?&]itemId=([a-z0-9_-]{8,64})", RegexOptions.IgnoreCase);
            if (itemMatch.Success && !uri.AbsolutePath.StartsWith("/soundbites/", StringComparison.OrdinalIgnoreCase))
            {
                pageUrl = "https://blerp.com/soundbites/" + Uri.EscapeDataString(itemMatch.Groups[1].Value);
            }

            string html = FetchValidatedHtml(job, pageUrl);

            Match m = Regex.Match(html, @"<meta[^>]+property=[""']og:audio[""'][^>]+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(html, @"<meta[^>]+content=[""']([^""']+)[""'][^>]+property=[""']og:audio[""']", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(html, @"<meta[^>]+name=[""']twitter:player:stream[""'][^>]+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(html, @"<meta[^>]+content=[""']([^""']+)[""'][^>]+name=[""']twitter:player:stream[""']", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(html, @"(https://cdn\.blerp\.com/(?:mp3|normalized|audio)/[^""'\s<>]+)", RegexOptions.IgnoreCase);

            if (!m.Success)
            {
                throw new InvalidOperationException("Blerp ses dosyas\u0131 ba\u011flant\u0131s\u0131 bulunamad\u0131.");
            }

            string candidate = DecodeBasicHtmlEntities(m.Groups[1].Value).Trim();
            string validated;
            if (!SecurityUtils.TryValidateSupportedUrl(candidate, out validated))
            {
                throw new InvalidOperationException("Ge\u00e7ersiz Blerp ses ba\u011flant\u0131s\u0131.");
            }
            audioUrl = validated;

            if (string.IsNullOrEmpty(imageUrl))
            {
                Match im = Regex.Match(html, @"<meta[^>]+property=[""']og:image[""'][^>]+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                if (!im.Success) im = Regex.Match(html, @"<meta[^>]+content=[""']([^""']+)[""'][^>]+property=[""']og:image[""']", RegexOptions.IgnoreCase);
                if (im.Success)
                {
                    string validImg;
                    if (SecurityUtils.TryValidateExternalMediaUrl(DecodeBasicHtmlEntities(im.Groups[1].Value).Trim(), out validImg))
                    {
                        imageUrl = validImg;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(job.Title) || job.Title.StartsWith("blerp", StringComparison.OrdinalIgnoreCase))
            {
                Match tm = Regex.Match(html, @"<meta[^>]+property=[""']og:title[""'][^>]+content=[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                if (!tm.Success) tm = Regex.Match(html, @"<meta[^>]+content=[""']([^""']+)[""'][^>]+property=[""']og:title[""']", RegexOptions.IgnoreCase);
                if (tm.Success)
                {
                    string parsedTitle = SecurityUtils.SanitizeFilename(DecodeBasicHtmlEntities(tm.Groups[1].Value), job.Title);
                    if (!string.IsNullOrWhiteSpace(parsedTitle))
                    {
                        lock (_lock) { job.Title = parsedTitle; job.UpdatedAt = DateTime.UtcNow; }
                    }
                }
            }
        }

        private static HttpWebResponse GetValidatedResponse(string url, string referer, string userAgent, bool supportedOnly, int timeoutMs)
        {
            string current = url;
            for (int hop = 0; hop < 6; hop++)
            {
                string validated;
                bool ok = supportedOnly
                    ? SecurityUtils.TryValidateSupportedUrl(current, out validated)
                    : SecurityUtils.TryValidateExternalMediaUrl(current, out validated);
                if (!ok)
                {
                    throw new InvalidOperationException("Ge\u00e7ersiz veya engellenmi\u015f y\u00f6nlendirme adresi.");
                }
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(validated);
                req.Method = "GET";
                req.AllowAutoRedirect = false;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.Accept = "*/*";
                if (!string.IsNullOrEmpty(referer)) req.Referer = referer;
                req.UserAgent = !string.IsNullOrEmpty(userAgent)
                    ? userAgent
                    : "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

                HttpWebResponse resp;
                try
                {
                    resp = (HttpWebResponse)req.GetResponse();
                }
                catch (WebException wex)
                {
                    if (wex.Response != null) { try { wex.Response.Close(); } catch { } }
                    throw;
                }
                int code = (int)resp.StatusCode;
                if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                {
                    string loc = resp.Headers["Location"];
                    resp.Close();
                    if (string.IsNullOrWhiteSpace(loc))
                    {
                        throw new InvalidOperationException("Bo\u015f y\u00f6nlendirme yan\u0131t\u0131.");
                    }
                    Uri resolvedUri;
                    if (!Uri.TryCreate(new Uri(validated), loc, out resolvedUri))
                    {
                        throw new InvalidOperationException("Ge\u00e7ersiz y\u00f6nlendirme ba\u011flant\u0131s\u0131.");
                    }
                    current = resolvedUri.AbsoluteUri;
                    continue;
                }
                return resp;
            }
            throw new InvalidOperationException("\u00c7ok fazla y\u00f6nlendirme.");
        }

        private static string FetchValidatedHtml(Job job, string url)
        {
            using (HttpWebResponse resp = GetValidatedResponse(url, "https://blerp.com/", job.UserAgent, true, 15000))
            using (Stream rs = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(rs, Encoding.UTF8))
            {
                char[] buf = new char[16384];
                StringBuilder sb = new StringBuilder();
                int read;
                while ((read = sr.Read(buf, 0, buf.Length)) > 0)
                {
                    sb.Append(buf, 0, read);
                    if (sb.Length > 2 * 1024 * 1024) break;
                }
                return sb.ToString();
            }
        }

        private long DownloadHttpToFile(Job job, string url, string destPath, double progStart, double progEnd, out string contentType)
        {
            const long maxBlerpBytes = 50L * 1024 * 1024;
            string referer = !string.IsNullOrEmpty(job.Referer) ? job.Referer : "https://blerp.com/";
            long totalWritten = 0;
            using (HttpWebResponse resp = GetValidatedResponse(url, referer, job.UserAgent, false, 30000))
            {
                contentType = resp.ContentType ?? "";
                long totalLen = resp.ContentLength;
                if (totalLen > maxBlerpBytes)
                {
                    throw new InvalidOperationException("Medya dosyas\u0131 izin verilen boyutu a\u015f\u0131yor.");
                }
                using (Stream rs = resp.GetResponseStream())
                using (FileStream fs = File.Create(destPath))
                {
                    byte[] buf = new byte[32768];
                    int read;
                    while ((read = rs.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                        totalWritten += read;
                        if (totalWritten > maxBlerpBytes)
                        {
                            throw new InvalidOperationException("Medya dosyas\u0131 izin verilen boyutu a\u015f\u0131yor.");
                        }
                        fs.Write(buf, 0, read);
                        if (totalLen > 0)
                        {
                            double pct = Math.Min(progEnd, progStart + ((progEnd - progStart) * totalWritten / totalLen));
                            lock (_lock) { job.Progress = pct; job.UpdatedAt = DateTime.UtcNow; }
                        }
                    }
                }
            }
            return totalWritten;
        }

        private static bool LooksLikeMp3(string filePath, string contentType)
        {
            if (!string.IsNullOrEmpty(contentType) &&
                (contentType.IndexOf("audio/mpeg", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 contentType.IndexOf("audio/mp3", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
            try
            {
                byte[] header = new byte[4];
                using (FileStream fs = File.OpenRead(filePath))
                {
                    int n = fs.Read(header, 0, header.Length);
                    if (n >= 3 && header[0] == (byte)'I' && header[1] == (byte)'D' && header[2] == (byte)'3') return true;
                    if (n >= 2 && header[0] == 0xFF && (header[1] & 0xE0) == 0xE0) return true;
                }
            }
            catch { }
            return false;
        }

        private static bool DetectVisualType(string filePath, string contentType, out string ext, out bool isAnimated)
        {
            ext = ".img";
            isAnimated = false;
            try
            {
                byte[] buf = new byte[Math.Min(4096, (int)new FileInfo(filePath).Length)];
                using (FileStream fs = File.OpenRead(filePath))
                {
                    fs.Read(buf, 0, buf.Length);
                }
                if (buf.Length >= 6 && buf[0] == (byte)'G' && buf[1] == (byte)'I' && buf[2] == (byte)'F' && buf[3] == (byte)'8')
                {
                    ext = ".gif";
                    isAnimated = true;
                    return true;
                }
                if (buf.Length >= 12 && buf[0] == (byte)'R' && buf[1] == (byte)'I' && buf[2] == (byte)'F' && buf[3] == (byte)'F' &&
                    buf[8] == (byte)'W' && buf[9] == (byte)'E' && buf[10] == (byte)'B' && buf[11] == (byte)'P')
                {
                    ext = ".webp";
                    string ascii = Encoding.ASCII.GetString(buf);
                    isAnimated = ascii.IndexOf("ANIM", StringComparison.Ordinal) >= 0;
                    return true;
                }
                if (buf.Length >= 8 && buf[0] == 0x89 && buf[1] == (byte)'P' && buf[2] == (byte)'N' && buf[3] == (byte)'G')
                {
                    ext = ".png";
                    return true;
                }
                if (buf.Length >= 3 && buf[0] == 0xFF && buf[1] == 0xD8 && buf[2] == 0xFF)
                {
                    ext = ".jpg";
                    return true;
                }
                if (buf.Length >= 12 && buf[4] == (byte)'f' && buf[5] == (byte)'t' && buf[6] == (byte)'y' && buf[7] == (byte)'p')
                {
                    ext = ".mp4";
                    isAnimated = true;
                    return true;
                }
            }
            catch { }

            string ct = (contentType ?? "").ToLowerInvariant();
            if (ct.Contains("gif")) { ext = ".gif"; isAnimated = true; return true; }
            if (ct.Contains("webp")) { ext = ".webp"; return true; }
            if (ct.Contains("png")) { ext = ".png"; return true; }
            if (ct.Contains("jpeg") || ct.Contains("jpg")) { ext = ".jpg"; return true; }
            if (ct.Contains("video/")) { ext = ".mp4"; isAnimated = true; return true; }
            return false;
        }

        private static int TargetHeightForFormat(string fmt)
        {
            switch ((fmt ?? "").ToLowerInvariant())
            {
                case "2160p": return 2160;
                case "1440p": return 1440;
                case "1080p": return 1080;
                case "480p": return 480;
                case "360p": return 360;
                default: return 720;
            }
        }

        public string SaveUploadedBlob(byte[] data, string contentType)
        {
            string blobDir = Path.Combine(_tempRoot, "blobs");
            Directory.CreateDirectory(blobDir);
            string id = SecurityUtils.GenerateToken(12);
            string path = Path.Combine(blobDir, id + ".bin");
            File.WriteAllBytes(path, data);
            DateTime now = DateTime.UtcNow;
            List<string> stalePaths = new List<string>();
            lock (_lock)
            {
                _uploadedBlobs[id] = Tuple.Create(path, contentType ?? "", now);
                PruneExpiredBlobsUnlocked(now, stalePaths);
                while (_uploadedBlobs.Count > 16)
                {
                    string oldestKey = null;
                    DateTime oldestTs = DateTime.MaxValue;
                    foreach (KeyValuePair<string, Tuple<string, string, DateTime>> kv in _uploadedBlobs)
                    {
                        if (kv.Key != id && kv.Value.Item3 < oldestTs)
                        {
                            oldestTs = kv.Value.Item3;
                            oldestKey = kv.Key;
                        }
                    }
                    if (oldestKey == null) break;
                    stalePaths.Add(_uploadedBlobs[oldestKey].Item1);
                    _uploadedBlobs.Remove(oldestKey);
                }
            }
            foreach (string sp in stalePaths) { try { File.Delete(sp); } catch { } }
            return id;
        }

        private void PruneExpiredBlobsUnlocked(DateTime now, List<string> stalePaths)
        {
            List<string> staleKeys = new List<string>();
            foreach (KeyValuePair<string, Tuple<string, string, DateTime>> kv in _uploadedBlobs)
            {
                if ((now - kv.Value.Item3).TotalMinutes > 15)
                {
                    staleKeys.Add(kv.Key);
                    stalePaths.Add(kv.Value.Item1);
                }
            }
            foreach (string k in staleKeys) _uploadedBlobs.Remove(k);
        }

        private bool TryTakeUploadedBlob(string id, out string filePath, out string contentType)
        {
            filePath = null;
            contentType = "";
            if (string.IsNullOrWhiteSpace(id)) return false;
            Tuple<string, string, DateTime> entry = null;
            lock (_lock)
            {
                if (_uploadedBlobs.TryGetValue(id, out entry))
                {
                    _uploadedBlobs.Remove(id);
                }
            }
            if (entry != null && !string.IsNullOrEmpty(entry.Item1) && File.Exists(entry.Item1))
            {
                filePath = entry.Item1;
                contentType = entry.Item2 ?? "";
                return true;
            }
            return false;
        }

        private string DownloadBlerpDirect(Job job, string jobDir)
        {
            lock (_lock)
            {
                if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                job.Status = "downloading";
                job.Progress = 5.0;
                job.UpdatedAt = DateTime.UtcNow;
            }

            string audioTmp = Path.Combine(jobDir, "audio.tmp");
            string audioCt = "";
            string imageUrl = job.ImageUrl;
            string uploadedAudioPath;
            if (TryTakeUploadedBlob(job.AudioBlobId, out uploadedAudioPath, out audioCt))
            {
                File.Move(uploadedAudioPath, audioTmp);
                lock (_lock) { job.Progress = job.Format == "mp3" ? 96.0 : 50.0; job.UpdatedAt = DateTime.UtcNow; }
            }
            else
            {
                string audioUrl;
                ResolveBlerpMedia(job, job.Url, out audioUrl, out imageUrl);
                if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                long audioLen = DownloadHttpToFile(job, audioUrl, audioTmp, 10.0, job.Format == "mp3" ? 96.0 : 50.0, out audioCt);
                if (audioLen <= 0 || !File.Exists(audioTmp))
                {
                    throw new InvalidOperationException("Blerp ses dosyas\u0131 bo\u015f d\u00f6nd\u00fc.");
                }
            }

            if (!File.Exists(audioTmp) || new FileInfo(audioTmp).Length == 0)
            {
                throw new InvalidOperationException("Blerp ses dosyas\u0131 bo\u015f d\u00f6nd\u00fc.");
            }

            if (job.Format == "mp3")
            {
                string mp3Path = Path.Combine(jobDir, "media.mp3");
                if (LooksLikeMp3(audioTmp, audioCt) && job.AudioBitrate == "320")
                {
                    File.Move(audioTmp, mp3Path);
                    return mp3Path;
                }
                lock (_lock)
                {
                    if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                    job.Status = "processing"; job.Progress = 99.0; job.UpdatedAt = DateTime.UtcNow;
                }
                List<string> ffMp3 = new List<string>
                {
                    "-y", "-i", audioTmp, "-vn",
                    "-c:a", "libmp3lame",
                    "-b:a", job.AudioBitrate + "k",
                    mp3Path
                };
                if (!RunFfmpeg(job, ffMp3, 120000) || !File.Exists(mp3Path) || new FileInfo(mp3Path).Length == 0)
                {
                    if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                    if (LooksLikeMp3(audioTmp, audioCt))
                    {
                        File.Move(audioTmp, mp3Path);
                        return mp3Path;
                    }
                    throw new InvalidOperationException("Blerp sesi MP3 format\u0131na d\u00f6n\u00fc\u015ft\u00fcr\u00fclemedi.");
                }
                try { File.Delete(audioTmp); } catch { }
                return mp3Path;
            }

            string visualPath = null;
            string visualExt = "";
            bool visualAnimated = false;
            string uploadedVisPath, uploadedVisCt;
            if (TryTakeUploadedBlob(job.ImageBlobId, out uploadedVisPath, out uploadedVisCt))
            {
                try
                {
                    string vExt;
                    if (DetectVisualType(uploadedVisPath, uploadedVisCt, out vExt, out visualAnimated))
                    {
                        visualExt = vExt;
                        visualPath = Path.Combine(jobDir, "visual" + vExt);
                        File.Move(uploadedVisPath, visualPath);
                    }
                    else
                    {
                        try { File.Delete(uploadedVisPath); } catch { }
                    }
                }
                catch
                {
                    visualPath = null;
                    try { if (File.Exists(uploadedVisPath)) File.Delete(uploadedVisPath); } catch { }
                }
            }
            else if (!string.IsNullOrEmpty(imageUrl))
            {
                try
                {
                    string rawVis = Path.Combine(jobDir, "visual.tmp");
                    string visCt;
                    long visLen = DownloadHttpToFile(job, imageUrl, rawVis, 50.0, 80.0, out visCt);
                    if (visLen > 0 && File.Exists(rawVis))
                    {
                        string vExt;
                        if (DetectVisualType(rawVis, visCt, out vExt, out visualAnimated))
                        {
                            visualExt = vExt;
                            visualPath = Path.Combine(jobDir, "visual" + vExt);
                            File.Move(rawVis, visualPath);
                        }
                        else
                        {
                            try { File.Delete(rawVis); } catch { }
                        }
                    }
                }
                catch
                {
                    if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                    visualPath = null;
                }
            }

            lock (_lock)
            {
                if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                job.Status = "processing";
                job.Progress = 90.0;
                job.UpdatedAt = DateTime.UtcNow;
            }

            MediaProbe audioProbe = ProbeMedia(audioTmp);
            double? audioDur = audioProbe != null && audioProbe.Duration.HasValue && audioProbe.Duration.Value > 0.05
                ? (double?)(audioProbe.Duration.Value + 0.1)
                : null;

            int targetH = job.Format == "gif" ? 480 : TargetHeightForFormat(job.Format);
            int targetFps = job.Fps ?? 30;
            string threads = Math.Max(2, Math.Min(Environment.ProcessorCount - 1, 6)).ToString(CultureInfo.InvariantCulture);
            string mp4Path = Path.Combine(jobDir, "media.mp4");

            Func<bool, List<string>> buildMuxArgs = delegate(bool useVisual)
            {
                List<string> a = new List<string> { "-y" };
                string vfPrefix = "";
                if (useVisual && !string.IsNullOrEmpty(visualPath))
                {
                    if (visualAnimated && string.Equals(visualExt, ".webp", StringComparison.OrdinalIgnoreCase))
                    {
                        a.Add("-i");
                        a.Add(visualPath);
                        vfPrefix = "loop=loop=-1:size=1024:start=0,";
                    }
                    else if (visualAnimated)
                    {
                        a.Add("-stream_loop");
                        a.Add("-1");
                        a.Add("-i");
                        a.Add(visualPath);
                    }
                    else
                    {
                        a.Add("-loop");
                        a.Add("1");
                        a.Add("-framerate");
                        a.Add(targetFps.ToString(CultureInfo.InvariantCulture));
                        a.Add("-i");
                        a.Add(visualPath);
                    }
                }
                else
                {
                    int w = (int)Math.Round(targetH * 16.0 / 9.0);
                    if (w % 2 != 0) w++;
                    a.Add("-f");
                    a.Add("lavfi");
                    a.Add("-i");
                    a.Add(string.Format(CultureInfo.InvariantCulture, "color=c=0x1a1b1e:s={0}x{1}:r={2}", w, targetH, targetFps));
                }

                a.Add("-i");
                a.Add(audioTmp);
                a.Add("-map");
                a.Add("0:v:0");
                a.Add("-map");
                a.Add("1:a:0");
                a.Add("-vf");
                a.Add(string.Format(CultureInfo.InvariantCulture, "{0}scale=-2:{1}:flags=lanczos,pad=ceil(iw/2)*2:ceil(ih/2)*2,format=yuv420p", vfPrefix, targetH));
                a.Add("-c:v");
                a.Add("libx264");
                a.Add("-preset");
                a.Add("fast");
                a.Add("-crf");
                a.Add("20");
                a.Add("-r");
                a.Add(targetFps.ToString(CultureInfo.InvariantCulture));
                a.Add("-c:a");
                a.Add("aac");
                a.Add("-b:a");
                a.Add("192k");
                if (audioDur.HasValue)
                {
                    a.Add("-t");
                    a.Add(audioDur.Value.ToString("0.00", CultureInfo.InvariantCulture));
                }
                a.Add("-shortest");
                a.Add("-movflags");
                a.Add("+faststart");
                a.Add("-threads");
                a.Add(threads);
                a.Add(mp4Path);
                return a;
            };

            int muxTimeoutMs = ComputeFfmpegTimeoutMs(audioDur);
            bool muxOk = RunFfmpeg(job, buildMuxArgs(true), muxTimeoutMs) && File.Exists(mp4Path) && new FileInfo(mp4Path).Length > 0;
            if (!muxOk && !string.IsNullOrEmpty(visualPath) && !job.CancelRequested)
            {
                try { if (File.Exists(mp4Path)) File.Delete(mp4Path); } catch { }
                muxOk = RunFfmpeg(job, buildMuxArgs(false), muxTimeoutMs) && File.Exists(mp4Path) && new FileInfo(mp4Path).Length > 0;
            }
            if (!muxOk)
            {
                throw new InvalidOperationException("Blerp video olu\u015fturulamad\u0131 (FFmpeg hatas\u0131).");
            }
            try { File.Delete(audioTmp); } catch { }
            if (!string.IsNullOrEmpty(visualPath)) try { File.Delete(visualPath); } catch { }
            return mp4Path;
        }
    }
}
