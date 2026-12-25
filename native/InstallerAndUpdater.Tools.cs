using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace HizliIndirici
{
    internal static partial class InstallerAndUpdater
    {
        private static bool IsAllowedDownloadHost(string host)
        {
            string h = (host ?? "").ToLowerInvariant();
            string[] allowed =
            {
                "github.com",
                "objects.githubusercontent.com",
                "release-assets.githubusercontent.com",
                "codeload.github.com",
                "gyan.dev",
                "www.gyan.dev"
            };
            for (int i = 0; i < allowed.Length; i++)
            {
                if (SecurityUtils.IsHostMatch(h, allowed[i])) return true;
            }
            return false;
        }

        private static string DownloadHttpsToTempFile(string url, string label, Action<string, int> progress, string stageDir)
        {
            ConfigureTls();
            ServicePointManager.DefaultConnectionLimit = 16;
            Uri current = new Uri(url);
            if (!string.Equals(current.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) || !IsAllowedDownloadHost(current.Host))
            {
                throw new InvalidOperationException("Yaln\u0131zca g\u00fcvenli HTTPS kaynaklar\u0131 desteklenir.");
            }

            HttpWebResponse finalResp = null;
            try
            {
                for (int hop = 0; hop < 8; hop++)
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(current);
                    req.UserAgent = "HizliIndirici/" + AppConfig.AppVersion;
                    req.AllowAutoRedirect = false;
                    req.Timeout = 180000;
                    req.ReadWriteTimeout = 180000;

                    HttpWebResponse resp = null;
                    try
                    {
                        resp = (HttpWebResponse)req.GetResponse();
                    }
                    catch (WebException wex)
                    {
                        HttpWebResponse errResp = wex.Response as HttpWebResponse;
                        int errCode = errResp != null ? (int)errResp.StatusCode : 0;
                        if (errCode == 301 || errCode == 302 || errCode == 303 || errCode == 307 || errCode == 308)
                        {
                            resp = errResp;
                        }
                        else
                        {
                            if (errResp != null) errResp.Close();
                            throw;
                        }
                    }
                    int code = (int)resp.StatusCode;
                    if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                    {
                        string loc = resp.Headers["Location"];
                        resp.Close();
                        if (string.IsNullOrEmpty(loc)) throw new InvalidOperationException("Ge\u00e7ersiz y\u00f6nlendirme.");
                        Uri nextUri = new Uri(current, loc);
                        if (!string.Equals(nextUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) || !IsAllowedDownloadHost(nextUri.Host))
                        {
                            throw new InvalidOperationException("G\u00fcvenli olmayan y\u00f6nlendirme engellendi.");
                        }
                        current = nextUri;
                        continue;
                    }
                    finalResp = resp;
                    break;
                }
                if (finalResp == null) throw new InvalidOperationException("\u00c7ok fazla y\u00f6nlendirme.");
                if ((int)finalResp.StatusCode < 200 || (int)finalResp.StatusCode >= 300)
                {
                    throw new InvalidOperationException("Sunucu hata d\u00f6nd\u00fcrd\u00fc: HTTP " + ((int)finalResp.StatusCode).ToString());
                }

                long total = finalResp.ContentLength;
                if (total > AppConfig.MaxDownloadBinaryBytes)
                {
                    throw new InvalidOperationException("\u0130ndirme dosyas\u0131 beklenenden b\u00fcy\u00fck.");
                }

                string baseDir = !string.IsNullOrEmpty(stageDir) ? stageDir : Path.GetTempPath();
                Directory.CreateDirectory(baseDir);
                string tmpPath = Path.Combine(baseDir, "hi_dl_" + Guid.NewGuid().ToString("N") + ".tmp");
                long done = 0;
                int lastPct = -5;
                byte[] buf = new byte[64 * 1024];

                try
                {
                    using (Stream src = finalResp.GetResponseStream())
                    using (FileStream dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            done += n;
                            if (done > AppConfig.MaxDownloadBinaryBytes)
                            {
                                throw new InvalidOperationException("\u0130ndirme boyut s\u0131n\u0131r\u0131n\u0131 a\u015ft\u0131.");
                            }
                            dst.Write(buf, 0, n);
                            if (total > 0)
                            {
                                int pct = (int)(done * 100L / total);
                                if (pct >= lastPct + 5)
                                {
                                    lastPct = pct;
                                    if (progress != null)
                                    {
                                        progress(string.Format("{0} (%{1})", label, pct), pct);
                                    }
                                }
                            }
                        }
                    }

                    if (done <= 0 || (total > 0 && done != total))
                    {
                        throw new IOException("\u0130ndirme yar\u0131da kesildi (eksik bayt).");
                    }
                    return tmpPath;
                }
                catch
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                    throw;
                }
            }
            finally
            {
                if (finalResp != null) finalResp.Close();
            }
        }

        private static void ExtractAllowlistedBinaries(string zipPath, HashSet<string> wantedLower, string destDir)
        {
            Directory.CreateDirectory(destDir);
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string baseName = Path.GetFileName(entry.FullName.Replace('/', '\\'));
                    if (!wantedLower.Contains(baseName.ToLowerInvariant())) continue;
                    string target = Path.Combine(destDir, baseName);
                    string tmp = target + ".tmp";
                    const long maxExtractedBytes = 500L * 1024 * 1024;
                    try
                    {
                        using (Stream src = entry.Open())
                        using (FileStream dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            byte[] copyBuf = new byte[64 * 1024];
                            long written = 0;
                            int n;
                            while ((n = src.Read(copyBuf, 0, copyBuf.Length)) > 0)
                            {
                                written += n;
                                if (written > maxExtractedBytes)
                                {
                                    throw new InvalidOperationException("Ar\u015fiv dosyas\u0131 g\u00fcvenli boyut s\u0131n\u0131r\u0131n\u0131 a\u015ft\u0131.");
                                }
                                dst.Write(copyBuf, 0, n);
                            }
                        }
                        ReplaceFileAtomic(tmp, target);
                    }
                    finally
                    {
                        if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
                    }
                }
            }
        }

        private static bool DownloadFreshYtDlp(Action<string, int> progress)
        {
            string tmp = null;
            try
            {
                if (progress != null) progress("yt-dlp.exe indiriliyor...", 15);
                Directory.CreateDirectory(AppConfig.BinDir);
                tmp = DownloadHttpsToTempFile(AppConfig.YtDlpUrl, "yt-dlp.exe indiriliyor", progress, AppConfig.BinDir);
                string target = Path.Combine(AppConfig.BinDir, "yt-dlp.exe");
                ReplaceFileAtomic(tmp, target);
                tmp = null;
                return File.Exists(target);
            }
            finally
            {
                if (tmp != null && File.Exists(tmp)) try { File.Delete(tmp); } catch { }
            }
        }

        private static Action<string, int> SubProgress(Action<string, int> progress, int startPct, int endPct)
        {
            if (progress == null) return null;
            return delegate(string msg, int subPct)
            {
                int clamped = Math.Max(0, Math.Min(100, subPct));
                int mapped = startPct + (int)Math.Round((endPct - startPct) * (clamped / 100.0));
                progress(msg, mapped);
            };
        }

        internal static bool IsNodeVersionSupported(string nodeExe)
        {
            if (string.IsNullOrEmpty(nodeExe) || !File.Exists(nodeExe)) return false;
            try
            {
                int rc;
                string outStr, errStr;
                if (DownloadManager.RunProcessWithTimeout(nodeExe, "-v", 4000, out rc, out outStr, out errStr, null, null) && rc == 0)
                {
                    string v = (outStr ?? "").Trim().TrimStart('v', 'V');
                    int dot = v.IndexOf('.');
                    int major;
                    if (dot > 0 && int.TryParse(v.Substring(0, dot), out major))
                    {
                        return major >= 20;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool EnsureYtDlp(Action<string, int> progress)
        {
            string managed = Path.Combine(AppConfig.BinDir, "yt-dlp.exe");
            if (File.Exists(managed)) return true;
            return DownloadFreshYtDlp(SubProgress(progress, 20, 42));
        }

        public static bool EnsureFfmpeg(Action<string, int> progress)
        {
            if (!string.IsNullOrEmpty(ToolLocator.FindTool("ffmpeg")) && !string.IsNullOrEmpty(ToolLocator.FindTool("ffprobe")))
            {
                return true;
            }
            string tmp = null;
            try
            {
                if (progress != null) progress("FFmpeg indiriliyor...", 42);
                tmp = DownloadHttpsToTempFile(AppConfig.FfmpegZipUrl, "FFmpeg indiriliyor", SubProgress(progress, 42, 72), null);
                if (progress != null) progress("FFmpeg \u00e7\u0131kar\u0131l\u0131yor...", 74);
                ExtractAllowlistedBinaries(tmp, new HashSet<string> { "ffmpeg.exe", "ffprobe.exe" }, AppConfig.BinDir);
                return !string.IsNullOrEmpty(ToolLocator.FindTool("ffmpeg")) && !string.IsNullOrEmpty(ToolLocator.FindTool("ffprobe"));
            }
            finally
            {
                if (tmp != null && File.Exists(tmp)) try { File.Delete(tmp); } catch { }
            }
        }

        public static bool EnsureJsRuntime(Action<string, int> progress)
        {
            if (!string.IsNullOrEmpty(ToolLocator.FindTool("deno"))) return true;
            string nodePath = ToolLocator.FindTool("node");
            if (!string.IsNullOrEmpty(nodePath) && IsNodeVersionSupported(nodePath))
            {
                return true;
            }
            string tmp = null;
            try
            {
                if (progress != null) progress("Deno JS motoru indiriliyor...", 76);
                tmp = DownloadHttpsToTempFile(AppConfig.DenoZipUrl, "Deno JS motoru indiriliyor", SubProgress(progress, 76, 88), null);
                ExtractAllowlistedBinaries(tmp, new HashSet<string> { "deno.exe" }, AppConfig.BinDir);
                return !string.IsNullOrEmpty(ToolLocator.FindTool("deno"));
            }
            finally
            {
                if (tmp != null && File.Exists(tmp)) try { File.Delete(tmp); } catch { }
            }
        }

        public static bool UpdateYtDlp(out string message)
        {
            string managedPath = Path.Combine(AppConfig.BinDir, "yt-dlp.exe");
            string ytdlp = File.Exists(managedPath) ? managedPath : ToolLocator.FindTool("yt-dlp");
            if (string.IsNullOrEmpty(ytdlp))
            {
                try
                {
                    if (DownloadFreshYtDlp(null))
                    {
                        message = "yt-dlp.exe indirildi ve haz\u0131r!";
                        return true;
                    }
                    message = "yt-dlp.exe indirilemedi.";
                    return false;
                }
                catch (Exception ex)
                {
                    message = "yt-dlp indirilemedi: " + ex.Message;
                    return false;
                }
            }

            try
            {
                int exitCode;
                string outStr;
                string errStr;
                bool completed = DownloadManager.RunProcessWithTimeout(
                    ytdlp, "-U", 180000, out exitCode, out outStr, out errStr, null, null);
                if (!completed)
                {
                    message = "yt-dlp g\u00fcncelleme zaman a\u015f\u0131m\u0131na u\u011frad\u0131.";
                    return false;
                }

                string combined = (outStr + "\n" + errStr).Trim();
                bool refusedExternal = combined.IndexOf("installed yt-dlp with", StringComparison.OrdinalIgnoreCase) >= 0
                    || combined.IndexOf("use that to update", StringComparison.OrdinalIgnoreCase) >= 0;

                if (exitCode == 0 && !refusedExternal)
                {
                    if (combined.IndexOf("up to date", StringComparison.OrdinalIgnoreCase) >= 0)
                        message = "yt-dlp zaten en g\u00fcncel s\u00fcr\u00fcmde.";
                    else
                        message = "yt-dlp g\u00fcncellendi! (Yeniden ba\u015flatma gerekmez.)";
                    return true;
                }

                try
                {
                    if (DownloadFreshYtDlp(null))
                    {
                        message = "En g\u00fcncel yt-dlp.exe yerel klas\u00f6re indirildi!";
                        return true;
                    }
                }
                catch { }

                string detail = errStr.Trim().Length > 0 ? errStr.Trim() : outStr.Trim();
                message = "yt-dlp g\u00fcncellenemedi: " + (detail.Length > 200 ? detail.Substring(0, 200) : detail);
                return false;
            }
            catch (Exception ex)
            {
                message = "G\u00fcncelleme hatas\u0131: " + ex.Message;
                return false;
            }
        }

        public static bool RequestRemoteYtDlpUpdate(out string message)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(string.Format("http://{0}:{1}/api/update-ytdlp", AppConfig.Host, AppConfig.Port));
                req.Proxy = null;
                req.Method = "POST";
                req.Timeout = 190000;
                req.ReadWriteTimeout = 190000;
                req.ContentType = "application/json";
                req.Headers["X-App-Client"] = AppConfig.ClientHeaderValue;
                byte[] body = Encoding.UTF8.GetBytes("{}");
                req.ContentLength = body.Length;
                using (Stream rs = req.GetRequestStream()) rs.Write(body, 0, body.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    Dictionary<string, object> d = JsonUtil.DeserializeDict(sr.ReadToEnd());
                    bool ok = JsonUtil.GetBool(d, "ok", false);
                    message = JsonUtil.GetString(d, "message", JsonUtil.GetString(d, "error", "Tamamland\u0131."));
                    return ok;
                }
            }
            catch (WebException wex)
            {
                try
                {
                    if (wex.Response != null)
                    {
                        using (WebResponse errResp = wex.Response)
                        using (StreamReader sr = new StreamReader(errResp.GetResponseStream(), Encoding.UTF8))
                        {
                            Dictionary<string, object> d = JsonUtil.DeserializeDict(sr.ReadToEnd());
                            string err = JsonUtil.GetString(d, "error", JsonUtil.GetString(d, "message", ""));
                            if (!string.IsNullOrEmpty(err))
                            {
                                message = err;
                                return false;
                            }
                        }
                    }
                }
                catch { }
                message = "G\u00fcncelleme hatas\u0131: " + wex.Message;
                return false;
            }
            catch (Exception ex)
            {
                message = "G\u00fcncelleme hatas\u0131: " + ex.Message;
                return false;
            }
        }

        private static readonly object UpdateCheckLock = new object();
        private static Dictionary<string, object> _cachedUpdateCheck;
        private static DateTime _cachedUpdateCheckUtc = DateTime.MinValue;
    }
}
