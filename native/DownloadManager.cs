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
        private readonly string _tempRoot;
        private readonly object _lock = new object();
        private readonly SemaphoreSlim _semaphore = new SemaphoreSlim(AppConfig.MaxConcurrentDownloads, AppConfig.MaxConcurrentDownloads);
        private readonly Dictionary<string, Job> _jobs = new Dictionary<string, Job>();
        private readonly HashSet<Process> _activeChildren = new HashSet<Process>();
        private readonly HashSet<string> _activeCookieFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _reservedDestinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Tuple<string, string, DateTime>> _uploadedBlobs = new Dictionary<string, Tuple<string, string, DateTime>>();
        private readonly HashSet<System.Threading.Timer> _cleanupTimers = new HashSet<System.Threading.Timer>();
        private readonly System.Threading.Timer _sweeperTimer;
        private string _cachedYtDlpVersion;
        private int _versionProbeRunning;
        private long _lastVersionProbeTicks;
        private volatile bool _updatingYtDlp;
        private volatile bool _shuttingDown;
        private string _cachedSupportedNodePath;
        private bool _nodeVersionChecked;

        public string TempRoot { get { return _tempRoot; } }

        public DownloadManager(string tempRoot)
        {
            _tempRoot = Path.GetFullPath(tempRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            SecurityUtils.EnsurePrivateDirectory(_tempRoot);
            _sweeperTimer = new System.Threading.Timer(delegate { ExpireStaleJobs(); }, null, 60000, 60000);
        }

        public string YtDlpPath { get { return ToolLocator.FindTool("yt-dlp"); } }
        public string FfmpegPath { get { return ToolLocator.FindTool("ffmpeg"); } }
        public string FfprobePath { get { return ToolLocator.FindTool("ffprobe"); } }
        public string DenoPath { get { return ToolLocator.FindTool("deno"); } }
        public string NodePath { get { return ToolLocator.FindTool("node"); } }

        public string SupportedNodePath
        {
            get
            {
                if (_nodeVersionChecked) return _cachedSupportedNodePath;
                string np = NodePath;
                _cachedSupportedNodePath = (!string.IsNullOrEmpty(np) && InstallerAndUpdater.IsNodeVersionSupported(np)) ? np : null;
                _nodeVersionChecked = true;
                return _cachedSupportedNodePath;
            }
        }

        public string JsRuntimeName
        {
            get
            {
                if (!string.IsNullOrEmpty(DenoPath)) return "deno";
                if (!string.IsNullOrEmpty(SupportedNodePath)) return "node";
                return null;
            }
        }

        public bool TryBeginUpdate()
        {
            lock (_lock)
            {
                if (_updatingYtDlp || ActiveCountUnlocked() > 0) return false;
                _updatingYtDlp = true;
                return true;
            }
        }

        public void EndUpdate()
        {
            lock (_lock) { _updatingYtDlp = false; }
        }

        public static void KillProcessTree(Process p)
        {
            if (p == null) return;
            try
            {
                if (p.HasExited) return;
                int pid = p.Id;
                try
                {
                    string taskkill = Path.Combine(Environment.SystemDirectory, "taskkill.exe");
                    ProcessStartInfo psi = new ProcessStartInfo(taskkill, string.Format("/PID {0} /T /F", pid));
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    using (Process tk = Process.Start(psi))
                    {
                        if (tk != null) tk.WaitForExit(2500);
                    }
                }
                catch { }
                try { if (!p.HasExited) p.Kill(); } catch { }
            }
            catch { }
        }

        public void Shutdown()
        {
            _shuttingDown = true;
            try { _sweeperTimer.Dispose(); } catch { }
            List<Process> children;
            List<string> cookies;
            List<System.Threading.Timer> timers;
            lock (_lock)
            {
                children = new List<Process>(_activeChildren);
                cookies = new List<string>(_activeCookieFiles);
                timers = new List<System.Threading.Timer>(_cleanupTimers);
                _activeChildren.Clear();
                _activeCookieFiles.Clear();
                _cleanupTimers.Clear();
            }
            foreach (System.Threading.Timer t in timers)
            {
                try { t.Dispose(); } catch { }
            }
            foreach (Process p in children)
            {
                KillProcessTree(p);
                try { p.WaitForExit(1200); } catch { }
            }
            foreach (string cf in cookies)
            {
                SecurityUtils.SecureDeleteFile(cf);
            }
            try
            {
                if (Directory.Exists(_tempRoot))
                {
                    foreach (string dir in Directory.GetDirectories(_tempRoot, "job_*"))
                    {
                        SecurityUtils.SecureDeleteFile(Path.Combine(dir, "cookies.txt"));
                    }
                    string blobDir = Path.Combine(_tempRoot, "blobs");
                    if (Directory.Exists(blobDir))
                    {
                        try { Directory.Delete(blobDir, true); } catch { }
                    }
                }
            }
            catch { }
        }

        private void TrackChild(Process p)
        {
            bool killNow = false;
            lock (_lock)
            {
                if (_shuttingDown) killNow = true;
                else _activeChildren.Add(p);
            }
            if (killNow) KillProcessTree(p);
        }

        private void UntrackChild(Process p)
        {
            lock (_lock) { _activeChildren.Remove(p); }
        }

        private void TrackCookieFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            bool wipeNow = false;
            lock (_lock)
            {
                if (_shuttingDown) wipeNow = true;
                else _activeCookieFiles.Add(path);
            }
            if (wipeNow)
            {
                SecurityUtils.SecureDeleteFile(path);
                throw new InvalidOperationException("__HI_CANCELLED__");
            }
        }

        private void UntrackAndWipeCookieFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (_lock) { _activeCookieFiles.Remove(path); }
            SecurityUtils.SecureDeleteFile(path);
        }

        public static bool RunProcessWithTimeout(
            string exePath,
            string arguments,
            int timeoutMs,
            out int exitCode,
            out string stdout,
            out string stderr,
            Action<Process> onStarted,
            Action<Process> onFinished)
        {
            exitCode = -1;
            stdout = "";
            stderr = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exePath, arguments);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.EnvironmentVariables["PYTHONUTF8"] = "1";

                using (Process p = Process.Start(psi))
                {
                    if (onStarted != null) onStarted(p);
                    try
                    {
                        StringBuilder outSb = new StringBuilder();
                        StringBuilder errSb = new StringBuilder();
                        Thread tOut = new Thread(delegate()
                        {
                            try
                            {
                                char[] buf = new char[4096];
                                int n;
                                while ((n = p.StandardOutput.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (outSb.Length < 65536) outSb.Append(buf, 0, n);
                                }
                            }
                            catch { }
                        });
                        Thread tErr = new Thread(delegate()
                        {
                            try
                            {
                                char[] buf = new char[4096];
                                int n;
                                while ((n = p.StandardError.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (errSb.Length < 65536) errSb.Append(buf, 0, n);
                                }
                            }
                            catch { }
                        });
                        tOut.IsBackground = true;
                        tErr.IsBackground = true;
                        tOut.Start();
                        tErr.Start();

                        bool exited = p.WaitForExit(timeoutMs);
                        if (!exited)
                        {
                            KillProcessTree(p);
                            tOut.Join(1500);
                            tErr.Join(1500);
                            return false;
                        }
                        tOut.Join(3000);
                        tErr.Join(3000);
                        exitCode = p.ExitCode;
                        stdout = outSb.ToString();
                        stderr = errSb.ToString();
                        return true;
                    }
                    finally
                    {
                        if (onFinished != null) onFinished(p);
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        public string GetYtDlpVersion(bool refresh)
        {
            if (!refresh)
            {
                if (!string.IsNullOrEmpty(_cachedYtDlpVersion)) return _cachedYtDlpVersion;
                long nowTicks = DateTime.UtcNow.Ticks;
                long lastTicks = System.Threading.Interlocked.Read(ref _lastVersionProbeTicks);
                if (nowTicks - lastTicks >= TimeSpan.FromSeconds(60).Ticks
                    && System.Threading.Interlocked.CompareExchange(ref _versionProbeRunning, 1, 0) == 0)
                {
                    System.Threading.Interlocked.Exchange(ref _lastVersionProbeTicks, nowTicks);
                    System.Threading.Thread probe = new System.Threading.Thread(delegate()
                    {
                        try { ProbeYtDlpVersion(); }
                        finally { System.Threading.Interlocked.Exchange(ref _versionProbeRunning, 0); }
                    });
                    probe.IsBackground = true;
                    probe.Start();
                }
                return _cachedYtDlpVersion;
            }
            System.Threading.Interlocked.Exchange(ref _lastVersionProbeTicks, DateTime.UtcNow.Ticks);
            return ProbeYtDlpVersion();
        }

        private string ProbeYtDlpVersion()
        {
            string ytdlp = YtDlpPath;
            if (string.IsNullOrEmpty(ytdlp)) return null;
            int rc;
            string outStr, errStr;
            if (RunProcessWithTimeout(ytdlp, "--version", 8000, out rc, out outStr, out errStr, null, null) && rc == 0)
            {
                string trimmed = (outStr ?? "").Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    _cachedYtDlpVersion = trimmed.Split('\n')[0].Trim();
                    return _cachedYtDlpVersion;
                }
            }
            return _cachedYtDlpVersion;
        }

        private bool SupportsRemoteComponents()
        {
            string ver = _cachedYtDlpVersion;
            if (string.IsNullOrEmpty(ver)) ver = ProbeYtDlpVersion();
            if (string.IsNullOrEmpty(ver)) return false;
            Match m = Regex.Match(ver, @"^(\d{4})\.(\d{2})\.(\d{2})");
            if (!m.Success) return false;
            int year, month;
            if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out year)) return false;
            if (!int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out month)) return false;
            return year > 2025 || (year == 2025 && month >= 11);
        }

        public int ActiveCount()
        {
            lock (_lock) { return ActiveCountUnlocked(); }
        }

        private int ActiveCountUnlocked()
        {
            int c = 0;
            foreach (Job j in _jobs.Values)
            {
                if (j.Status == "queued" || j.Status == "downloading" || j.Status == "processing" || j.Status == "needs_cookies")
                {
                    c++;
                }
            }
            return c;
        }

        public List<Dictionary<string, object>> ListJobs(int limit)
        {
            ExpireStaleJobs();
            lock (_lock)
            {
                return _jobs.Values
                    .OrderByDescending(j => j.CreatedAt)
                    .Take(limit)
                    .Select(j => j.ToPublicDict())
                    .ToList();
            }
        }

        public int ClearFinishedJobs(string singleJobId)
        {
            int removed = 0;
            List<string> readyDirsToClean = new List<string>();
            lock (_lock)
            {
                if (!string.IsNullOrEmpty(singleJobId))
                {
                    Job j;
                    if (_jobs.TryGetValue(singleJobId, out j) && (j.Status == "completed" || j.Status == "error" || j.Status == "cancelled"))
                    {
                        if (!string.IsNullOrEmpty(j.ReadyFile)) readyDirsToClean.Add(j.ReadyFile);
                        _jobs.Remove(singleJobId);
                        removed = 1;
                    }
                }
                else
                {
                    List<string> toRemove = new List<string>();
                    foreach (KeyValuePair<string, Job> kv in _jobs)
                    {
                        if (kv.Value.Status == "completed" || kv.Value.Status == "error" || kv.Value.Status == "cancelled")
                        {
                            if (!string.IsNullOrEmpty(kv.Value.ReadyFile)) readyDirsToClean.Add(kv.Value.ReadyFile);
                            toRemove.Add(kv.Key);
                        }
                    }
                    foreach (string id in toRemove)
                    {
                        _jobs.Remove(id);
                        removed++;
                    }
                }
            }
            foreach (string rf in readyDirsToClean)
            {
                RemoveJobTempDir(rf);
            }
            return removed;
        }

        public bool CancelJob(string jobId)
        {
            if (string.IsNullOrEmpty(jobId)) return false;
            Process procToKill = null;
            string readyToClean = null;
            bool found = false;
            lock (_lock)
            {
                Job j;
                if (!_jobs.TryGetValue(jobId, out j)) return false;
                if (j.Status == "completed" || j.Status == "error" || j.Status == "cancelled") return false;
                found = true;
                j.CancelRequested = true;
                procToKill = j.RunningProcess;
                if (!string.IsNullOrEmpty(j.ReadyFile))
                {
                    readyToClean = j.ReadyFile;
                    j.ReadyFile = null;
                    j.DownloadToken = null;
                }
                j.Status = "cancelled";
                j.Speed = "";
                j.Eta = "";
                j.Error = null;
                j.UpdatedAt = DateTime.UtcNow;
            }
            if (procToKill != null) KillProcessTree(procToKill);
            if (!string.IsNullOrEmpty(readyToClean)) RemoveJobTempDir(readyToClean);
            return found;
        }

        public Dictionary<string, object> GetJobSnapshot(string id)
        {
            lock (_lock)
            {
                Job j;
                return _jobs.TryGetValue(id ?? "", out j) ? j.ToPublicDict() : null;
            }
        }

        public string GetJobOutputPath(string id)
        {
            lock (_lock)
            {
                Job j;
                return _jobs.TryGetValue(id ?? "", out j) ? j.OutputPath : null;
            }
        }

        private void RemoveJobTempDir(string readyFile)
        {
            if (string.IsNullOrEmpty(readyFile)) return;
            try
            {
                string jobDir = Path.GetFullPath(Path.GetDirectoryName(readyFile) ?? "");
                if (jobDir.StartsWith(_tempRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    SecurityUtils.SecureDeleteFile(Path.Combine(jobDir, "cookies.txt"));
                    if (Directory.Exists(jobDir)) Directory.Delete(jobDir, true);
                }
            }
            catch { }
        }

        public void ExpireStaleJobs()
        {
            DateTime now = DateTime.UtcNow;
            List<string> staleFiles = new List<string>();
            List<string> staleBlobPaths = new List<string>();
            lock (_lock)
            {
                foreach (Job job in _jobs.Values)
                {
                    if (job.Status == "needs_cookies" && (now - job.UpdatedAt).TotalSeconds > AppConfig.NeedsCookiesTimeoutSeconds)
                    {
                        job.Status = "error";
                        job.Error = "Oturum do\u011frulamas\u0131 al\u0131namad\u0131. Siteye giri\u015f yap\u0131p tekrar deneyin.";
                        job.UpdatedAt = now;
                    }
                    if (!string.IsNullOrEmpty(job.ReadyFile) && (now - job.UpdatedAt).TotalSeconds > AppConfig.StaleTempAgeSeconds)
                    {
                        staleFiles.Add(job.ReadyFile);
                        job.ReadyFile = null;
                        job.DownloadToken = null;
                        if (job.Status == "ready")
                        {
                            job.Status = "error";
                            job.Error = "Ge\u00e7ici dosya zaman a\u015f\u0131m\u0131na u\u011frad\u0131. L\u00fctfen tekrar indirin.";
                        }
                        job.UpdatedAt = now;
                    }
                }
                PruneExpiredBlobsUnlocked(now, staleBlobPaths);
            }
            foreach (string rf in staleFiles) RemoveJobTempDir(rf);
            foreach (string bp in staleBlobPaths) { try { File.Delete(bp); } catch { } }
        }

        public bool ConsumeDownloadToken(string jobId, string token, out string filePath, out string filename)
        {
            filePath = null;
            filename = null;
            lock (_lock)
            {
                Job job;
                if (!_jobs.TryGetValue(jobId ?? "", out job)) return false;
                if (job.Status != "ready" || string.IsNullOrEmpty(job.DownloadToken) || string.IsNullOrEmpty(token)) return false;
                if (!SecurityUtils.FixedTimeEquals(job.DownloadToken, token)) return false;
                if (string.IsNullOrEmpty(job.ReadyFile) || !File.Exists(job.ReadyFile)) return false;

                job.DownloadToken = null;
                job.UpdatedAt = DateTime.UtcNow;
                filePath = job.ReadyFile;
                filename = string.IsNullOrEmpty(job.Filename) ? Path.GetFileName(filePath) : job.Filename;
                return true;
            }
        }

        public void MarkDelivered(string jobId)
        {
            lock (_lock)
            {
                Job job;
                if (!_jobs.TryGetValue(jobId ?? "", out job)) return;
                if (job.CancelRequested || job.Status == "cancelled") return;
                job.Status = "completed";
                job.Progress = 100.0;
                job.Speed = "";
                job.Eta = "";
                job.DownloadToken = null;
                job.UpdatedAt = DateTime.UtcNow;
            }
        }

        public void MarkTransferAborted(string jobId)
        {
            lock (_lock)
            {
                Job job;
                if (!_jobs.TryGetValue(jobId ?? "", out job)) return;
                if (job.Status == "ready")
                {
                    job.Status = "error";
                    job.Error = "Dosya aktar\u0131m\u0131 iptal edildi.";
                    job.DownloadToken = null;
                    job.UpdatedAt = DateTime.UtcNow;
                }
            }
        }

        public void ScheduleShortCleanup(string jobId, string readyFilePath, int delaySeconds)
        {
            System.Threading.Timer oneShot = null;
            oneShot = new System.Threading.Timer(delegate
            {
                try
                {
                    string rf = readyFilePath;
                    lock (_lock)
                    {
                        if (oneShot != null) _cleanupTimers.Remove(oneShot);
                        Job job;
                        if (_jobs.TryGetValue(jobId ?? "", out job) && !string.IsNullOrEmpty(job.ReadyFile))
                        {
                            rf = job.ReadyFile;
                            job.ReadyFile = null;
                            job.DownloadToken = null;
                            job.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                    RemoveJobTempDir(rf);
                }
                finally
                {
                    if (oneShot != null) try { oneShot.Dispose(); } catch { }
                }
            }, null, Timeout.Infinite, Timeout.Infinite);
            lock (_lock) { _cleanupTimers.Add(oneShot); }
            try { oneShot.Change(Math.Max(1, delaySeconds) * 1000, Timeout.Infinite); }
            catch
            {
                lock (_lock) { _cleanupTimers.Remove(oneShot); }
                try { oneShot.Dispose(); } catch { }
            }
        }

        public Dictionary<string, object> StartJob(
            string url,
            string fmt,
            string title,
            string saveMode,
            string outputPath,
            string audioBitrate,
            int? fps,
            bool discordLimit,
            double? clipStart,
            double? clipDuration,
            string platformOverride = null,
            string referer = null,
            string originHeader = null,
            string userAgent = null,
            string imageUrl = null,
            string audioBlobId = null,
            string imageBlobId = null)
        {
            string jobId = Guid.NewGuid().ToString("N").Substring(0, 12);
            string ext = fmt == "mp3" ? ".mp3" : (fmt == "gif" ? ".gif" : ".mp4");
            string platform = !string.IsNullOrEmpty(platformOverride) ? platformOverride : SecurityUtils.DetectPlatform(url);
            string safeTitle = SecurityUtils.SanitizeFilename(title, platform.ToLowerInvariant() + "_" + jobId.Substring(0, 6));
            string filename = !string.IsNullOrEmpty(outputPath) ? Path.GetFileName(outputPath) : safeTitle + ext;

            Job job = new Job();
            job.Id = jobId;
            job.Url = url;
            job.Platform = platform;
            job.Referer = referer;
            job.OriginHeader = originHeader;
            job.UserAgent = userAgent;
            job.ImageUrl = imageUrl;
            job.AudioBlobId = string.IsNullOrWhiteSpace(audioBlobId) ? null : audioBlobId.Trim();
            job.ImageBlobId = string.IsNullOrWhiteSpace(imageBlobId) ? null : imageBlobId.Trim();
            job.Format = fmt;
            job.Title = safeTitle;
            job.SaveMode = saveMode;
            job.Fps = SecurityUtils.NormalizeFps(fps, fmt);
            job.AudioBitrate = SecurityUtils.NormalizeAudioBitrate(audioBitrate);
            job.DiscordLimit = discordLimit;
            job.ClipStart = clipStart;
            job.ClipDuration = clipDuration;
            job.OutputPath = outputPath;
            job.Filename = filename;
            job.Status = "queued";
            job.Progress = 0.0;
            job.Speed = "";
            job.Eta = "";
            job.CreatedAt = DateTime.UtcNow;
            job.UpdatedAt = DateTime.UtcNow;
            job.DownloadToken = SecurityUtils.GenerateToken(18);

            List<string> evicted = new List<string>();
            Dictionary<string, object> snapshot;
            lock (_lock)
            {
                if (_updatingYtDlp)
                {
                    throw new InvalidOperationException("yt-dlp g\u00fcncelleniyor, birka\u00e7 saniye sonra tekrar deneyin.");
                }
                if (ActiveCountUnlocked() >= AppConfig.MaxQueuedJobs)
                {
                    throw new InvalidOperationException("\u00c7ok fazla aktif indirme var. Mevcut indirmelerin bitmesini bekleyin.");
                }
                _jobs[jobId] = job;
                if (_jobs.Count > 50)
                {
                    List<Job> oldest = _jobs.Values
                        .Where(j => j.Status == "completed" || j.Status == "error" || j.Status == "cancelled")
                        .OrderBy(j => j.CreatedAt)
                        .Take(_jobs.Count - 50)
                        .ToList();
                    foreach (Job old in oldest)
                    {
                        if (!string.IsNullOrEmpty(old.ReadyFile)) evicted.Add(old.ReadyFile);
                        _jobs.Remove(old.Id);
                    }
                }
                snapshot = job.ToPublicDict();
            }
            foreach (string rf in evicted) RemoveJobTempDir(rf);

            Thread worker = new Thread(delegate() { RunJob(job, null); });
            worker.IsBackground = true;
            worker.Start();
            return snapshot;
        }

        public Dictionary<string, object> RetryWithCookies(string jobId, IEnumerable<object> rawCookies)
        {
            Job job;
            List<Dictionary<string, object>> filtered;
            Dictionary<string, object> snapshot;
            lock (_lock)
            {
                if (!_jobs.TryGetValue(jobId ?? "", out job))
                {
                    throw new KeyNotFoundException("\u0130\u015f bulunamad\u0131.");
                }
                if (job.Status != "needs_cookies" || job.CookieRetried)
                {
                    throw new InvalidOperationException("Bu i\u015f i\u00e7in tekrar \u00e7erez denemesi yap\u0131lamaz.");
                }
                filtered = SecurityUtils.FilterPlatformCookies(rawCookies, job.Platform);
                job.CookieRetried = true;
                job.Progress = 0.0;
                job.UpdatedAt = DateTime.UtcNow;
                if (filtered.Count == 0)
                {
                    job.Status = "error";
                    job.Error = "Bu i\u00e7erik i\u00e7in taray\u0131c\u0131da ilgili siteye giri\u015f yapm\u0131\u015f olman\u0131z gerekiyor (veya i\u00e7erik gizli/k\u0131s\u0131tl\u0131).";
                    return job.ToPublicDict();
                }
                job.Status = "queued";
                job.Error = null;
                snapshot = job.ToPublicDict();
            }

            Thread worker = new Thread(delegate() { RunJob(job, filtered); });
            worker.IsBackground = true;
            worker.Start();
            return snapshot;
        }

        private string ReserveDestinationUnlocked(Job job, string actualExt)
        {
            string userDest = job.OutputPath;
            string dest;
            if (string.IsNullOrEmpty(userDest))
            {
                string dlDir = AppConfig.DefaultDownloadsDir;
                Directory.CreateDirectory(dlDir);
                dest = Path.Combine(dlDir, SecurityUtils.SanitizeFilename(job.Title, "medya") + actualExt);
                dest = UniqueUnreservedPathUnlocked(dest);
            }
            else
            {
                dest = userDest;
                if (!dest.EndsWith(actualExt, StringComparison.OrdinalIgnoreCase))
                {
                    dest = UniqueUnreservedPathUnlocked(dest + actualExt);
                }
                else if (_reservedDestinations.Contains(dest))
                {
                    dest = UniqueUnreservedPathUnlocked(dest);
                }
            }
            _reservedDestinations.Add(dest);
            return dest;
        }

        private string UniqueUnreservedPathUnlocked(string path)
        {
            if (!File.Exists(path) && !_reservedDestinations.Contains(path)) return path;
            string dir = Path.GetDirectoryName(path) ?? "";
            string stem = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            for (int i = 1; i < 10000; i++)
            {
                string cand = Path.Combine(dir, string.Format("{0} ({1}){2}", stem, i, ext));
                if (!File.Exists(cand) && !_reservedDestinations.Contains(cand)) return cand;
            }
            return Path.Combine(dir, stem + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext);
        }

        private static void MoveFileSafeOutsideLock(string src, string dest)
        {
            string fullDest = Path.GetFullPath(dest);
            string dir = Path.GetDirectoryName(fullDest);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string srcRoot = Path.GetPathRoot(Path.GetFullPath(src));
            string dstRoot = Path.GetPathRoot(fullDest);
            bool sameVolume = string.Equals(srcRoot, dstRoot, StringComparison.OrdinalIgnoreCase);

            if (sameVolume)
            {
                if (File.Exists(fullDest))
                {
                    try { File.SetAttributes(fullDest, FileAttributes.Normal); } catch { }
                    File.Replace(src, fullDest, null);
                }
                else
                {
                    File.Move(src, fullDest);
                }
            }
            else
            {
                string tmpDest = fullDest + ".hi_tmp";
                try
                {
                    File.Copy(src, tmpDest, true);
                    if (File.Exists(fullDest))
                    {
                        try { File.SetAttributes(fullDest, FileAttributes.Normal); } catch { }
                        File.Replace(tmpDest, fullDest, null);
                    }
                    else
                    {
                        File.Move(tmpDest, fullDest);
                    }
                    try { File.Delete(src); } catch { }
                }
                catch
                {
                    try { if (File.Exists(tmpDest)) File.Delete(tmpDest); } catch { }
                    throw;
                }
            }
        }

        public static string QuoteArg(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return "\"\"";
            if (arg.IndexOfAny(new[] { ' ', '\t', '"', '\n', '\r', '\v' }) < 0) return arg;
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(c);
                }
            }
            if (backslashes > 0) sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        private static string JoinArgs(List<string> args)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < args.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(QuoteArg(args[i]));
            }
            return sb.ToString();
        }
    }
}
