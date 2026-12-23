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
    internal sealed class DownloadManager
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
            _tempRoot = Path.GetFullPath(tempRoot);
            SecurityUtils.EnsurePrivateDirectory(_tempRoot);
            // Single lightweight periodic sweeper replaces per-job 30-min sleeping threads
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
            // Sweep any leftover cookies.txt inside tempRoot
            try
            {
                if (Directory.Exists(_tempRoot))
                {
                    foreach (string dir in Directory.GetDirectories(_tempRoot, "job_*"))
                    {
                        SecurityUtils.SecureDeleteFile(Path.Combine(dir, "cookies.txt"));
                    }
                }
            }
            catch { }
        }

        private void TrackChild(Process p)
        {
            lock (_lock) { _activeChildren.Add(p); }
        }

        private void UntrackChild(Process p)
        {
            lock (_lock) { _activeChildren.Remove(p); }
        }

        private void TrackCookieFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            lock (_lock) { _activeCookieFiles.Add(path); }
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
                // Never block HTTP threads (/api/health) on a cold yt-dlp.exe spawn: probe in background,
                // throttled to once per 60s so a broken yt-dlp can't spawn a process on every popup open.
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
            // yt-dlp added --remote-components (EJS solver) in 2025.10.22+ / 2025.11+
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
            }
            foreach (string rf in staleFiles) RemoveJobTempDir(rf);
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
            // Race-free, tracked one-shot Timer: armed via Change() AFTER assignment and cleans readyFilePath even if job was cleared!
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
                    // Never evict active or "ready" (awaiting browser download) jobs!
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
                // Cross-volume safe swap: copy to sibling .hi_tmp first so existing dest is never lost on error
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

        private sealed class MediaProbe
        {
            public double? Fps;
            public double? Duration;
            public bool HasAudio;
        }

        private MediaProbe ProbeMedia(string filePath)
        {
            MediaProbe res = new MediaProbe();
            if (!File.Exists(filePath)) return res;

            string ffprobe = FfprobePath;
            if (!string.IsNullOrEmpty(ffprobe))
            {
                int rc;
                string outStr, errStr;
                List<string> args = new List<string>
                {
                    "-v", "error",
                    "-show_entries", "format=duration:stream=codec_type,avg_frame_rate,r_frame_rate",
                    "-of", "json",
                    filePath
                };
                if (RunProcessWithTimeout(ffprobe, JoinArgs(args), 15000, out rc, out outStr, out errStr, TrackChild, UntrackChild) && rc == 0)
                {
                    try
                    {
                        Dictionary<string, object> root = JsonUtil.DeserializeDict(outStr);
                        object fmtObj;
                        if (root.TryGetValue("format", out fmtObj))
                        {
                            Dictionary<string, object> fd = fmtObj as Dictionary<string, object>;
                            double d;
                            if (fd != null && double.TryParse(JsonUtil.GetString(fd, "duration", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0.01)
                            {
                                res.Duration = d;
                            }
                        }
                        object stObj;
                        object[] streams = root.TryGetValue("streams", out stObj) ? stObj as object[] : null;
                        if (streams != null)
                        {
                            foreach (object s in streams)
                            {
                                Dictionary<string, object> sd = s as Dictionary<string, object>;
                                if (sd == null) continue;
                                string ctype = JsonUtil.GetString(sd, "codec_type", "").ToLowerInvariant();
                                if (ctype == "audio") res.HasAudio = true;
                                if (ctype == "video" && !res.Fps.HasValue)
                                {
                                    res.Fps = ParseFractionFps(JsonUtil.GetString(sd, "avg_frame_rate", ""))
                                        ?? ParseFractionFps(JsonUtil.GetString(sd, "r_frame_rate", ""));
                                }
                            }
                        }
                        return res;
                    }
                    catch { }
                }
            }

            // Fallback when ffprobe is missing: parse `ffmpeg -i <file>` stderr
            string ffmpeg = FfmpegPath;
            if (!string.IsNullOrEmpty(ffmpeg))
            {
                int rc;
                string outStr, errStr;
                RunProcessWithTimeout(ffmpeg, JoinArgs(new List<string> { "-hide_banner", "-i", filePath }), 10000, out rc, out outStr, out errStr, TrackChild, UntrackChild);
                Match dm = Regex.Match(errStr ?? "", @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
                if (dm.Success)
                {
                    double h = double.Parse(dm.Groups[1].Value, CultureInfo.InvariantCulture);
                    double m = double.Parse(dm.Groups[2].Value, CultureInfo.InvariantCulture);
                    double s = double.Parse(dm.Groups[3].Value, CultureInfo.InvariantCulture);
                    res.Duration = h * 3600 + m * 60 + s;
                }
                Match fm = Regex.Match(errStr ?? "", @"(\d+(?:\.\d+)?)\s*fps");
                if (fm.Success)
                {
                    double f;
                    if (double.TryParse(fm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out f) && f >= 1 && f <= 240)
                        res.Fps = f;
                }
                res.HasAudio = (errStr ?? "").IndexOf("Audio:", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return res;
        }

        private static double? ParseFractionFps(string s)
        {
            if (string.IsNullOrEmpty(s) || s == "0/0") return null;
            if (s.Contains("/"))
            {
                string[] parts = s.Split('/');
                double num, den;
                if (parts.Length == 2
                    && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out num)
                    && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out den)
                    && den > 0)
                {
                    double val = num / den;
                    if (val >= 1.0 && val <= 240.0) return val;
                }
            }
            else
            {
                double val;
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && val >= 1.0 && val <= 240.0)
                    return val;
            }
            return null;
        }

        private bool RunFfmpeg(Job job, List<string> args, int timeoutMs)
        {
            bool ignored;
            return RunFfmpeg(job, args, timeoutMs, out ignored);
        }

        private bool RunFfmpeg(Job job, List<string> args, int timeoutMs, out bool timedOut)
        {
            timedOut = false;
            if (job != null && job.CancelRequested) return false;
            string ffmpeg = FfmpegPath;
            if (string.IsNullOrEmpty(ffmpeg)) return false;
            int rc;
            string outStr, errStr;
            bool finished = RunProcessWithTimeout(
                ffmpeg,
                JoinArgs(args),
                timeoutMs,
                out rc,
                out outStr,
                out errStr,
                delegate(Process p)
                {
                    TrackChild(p);
                    if (job != null)
                    {
                        lock (_lock) { job.RunningProcess = p; }
                        if (job.CancelRequested) KillProcessTree(p);
                    }
                },
                delegate(Process p)
                {
                    if (job != null)
                    {
                        lock (_lock) { if (job.RunningProcess == p) job.RunningProcess = null; }
                    }
                    UntrackChild(p);
                });
            if (!finished)
            {
                timedOut = true;
                ServiceLogger.Write("FFmpeg zaman asimina ugradi (" + timeoutMs + "ms).");
                return false;
            }
            if (rc != 0)
            {
                if (!string.IsNullOrEmpty(errStr))
                {
                    string tail = errStr.Length > 300 ? errStr.Substring(errStr.Length - 300) : errStr;
                    ServiceLogger.Write("FFmpeg exit=" + rc + ": " + tail.Replace("\r", " ").Replace("\n", " "));
                }
                return false;
            }
            return true;
        }

        private static int ComputeFfmpegTimeoutMs(double? durationSeconds)
        {
            double dur = durationSeconds.HasValue && durationSeconds.Value > 0 ? durationSeconds.Value : 600.0;
            // Scale smoothly for multi-hour 1080p/2K/4K encodes: 10 min floor, up to 2 hours cap
            double ms = Math.Max(600000.0, Math.Min(7200000.0, dur * 4000.0));
            return (int)ms;
        }

        private string ApplyFpsCapIfNeeded(Job job, string filePath, int targetFps, string jobDir)
        {
            if (string.IsNullOrEmpty(FfmpegPath) || !File.Exists(filePath)) return filePath;
            MediaProbe probe = ProbeMedia(filePath);
            if (!probe.Fps.HasValue || probe.Fps.Value <= targetFps + 1.2) return filePath;

            string outPath = Path.Combine(jobDir, "_fps" + targetFps.ToString(CultureInfo.InvariantCulture) + "_" + Path.GetFileNameWithoutExtension(filePath) + ".mp4");
            string threads = Math.Max(2, Math.Min(Environment.ProcessorCount - 1, 6)).ToString(CultureInfo.InvariantCulture);
            int ffTimeoutMs = ComputeFfmpegTimeoutMs(probe.Duration);
            string[][] audioVariants = probe.HasAudio
                ? new[] { new[] { "-c:a", "copy" }, new[] { "-c:a", "aac", "-b:a", "192k" } }
                : new[] { new[] { "-an" } };

            foreach (string[] audioArgs in audioVariants)
            {
                if (job != null && job.CancelRequested) break;
                List<string> args = new List<string>
                {
                    "-y", "-i", filePath,
                    "-map", "0:v:0", "-map", "0:a:0?",
                    "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
                    "-c:v", "libx264", "-preset", "veryfast", "-crf", "20",
                    "-r", targetFps.ToString(CultureInfo.InvariantCulture),
                    "-pix_fmt", "yuv420p"
                };
                args.AddRange(audioArgs);
                args.AddRange(new[] { "-movflags", "+faststart", "-threads", threads, outPath });
                bool timedOut;
                if (RunFfmpeg(job, args, ffTimeoutMs, out timedOut) && File.Exists(outPath) && new FileInfo(outPath).Length > 0)
                {
                    try { File.Delete(filePath); } catch { }
                    return outPath;
                }
                try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
                if (timedOut) break;
            }
            return filePath;
        }

        private string ConvertToGif(Job job, string filePath, string jobDir, double? clipStart, double? clipDuration, bool discordLimit)
        {
            if (string.IsNullOrEmpty(FfmpegPath) || !File.Exists(filePath))
            {
                throw new InvalidOperationException("GIF olu\u015fturmak i\u00e7in FFmpeg gereklidir.");
            }
            MediaProbe probe = ProbeMedia(filePath);
            double start = clipStart ?? 0.0;
            double dur = Math.Min(clipDuration ?? AppConfig.MaxGifDurationSeconds, AppConfig.MaxGifDurationSeconds);
            if (probe.Duration.HasValue)
            {
                if (start >= Math.Max(0.0, probe.Duration.Value - 1.0)) start = 0.0;
                dur = Math.Min(dur, Math.Max(1.0, probe.Duration.Value - start));
            }

            string outPath = Path.Combine(jobDir, "output.gif");
            // Bound longest side (handles both 16:9 landscape and 9:16 portrait Reels/TikTok/Shorts cleanly!)
            int[][] presets =
            {
                new[] { 480, 15, 128 },
                new[] { 360, 12, 96 },
                new[] { 280, 10, 64 },
                new[] { 220, 8, 48 }
            };

            for (int i = 0; i < presets.Length; i++)
            {
                if (job != null && job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                int maxSide = presets[i][0];
                int gfps = presets[i][1];
                int colors = presets[i][2];
                string vf = string.Format(
                    CultureInfo.InvariantCulture,
                    "[0:v:0]fps={0},scale='min({1},iw)':'min({1},ih)':force_original_aspect_ratio=decrease:flags=lanczos,split[s0][s1];[s0]palettegen=max_colors={2}:stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=4[out]",
                    gfps, maxSide, colors);
                string threads = Math.Max(2, Math.Min(Environment.ProcessorCount - 1, 6)).ToString(CultureInfo.InvariantCulture);
                List<string> args = new List<string>
                {
                    "-y",
                    "-ss", start.ToString("0.00", CultureInfo.InvariantCulture),
                    "-i", filePath,
                    "-t", dur.ToString("0.00", CultureInfo.InvariantCulture),
                    "-filter_complex", vf,
                    "-map", "[out]",
                    "-loop", "0",
                    "-threads", threads,
                    outPath
                };
                if (!RunFfmpeg(job, args, 300000) || !File.Exists(outPath) || new FileInfo(outPath).Length == 0)
                {
                    if (job != null && job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                    throw new InvalidOperationException("FFmpeg GIF d\u00f6n\u00fc\u015ft\u00fcrme ba\u015far\u0131s\u0131z oldu.");
                }
                if (!discordLimit || new FileInfo(outPath).Length <= AppConfig.DiscordTargetBytes || i == presets.Length - 1)
                {
                    break;
                }
            }
            try { File.Delete(filePath); } catch { }
            return outPath;
        }

        private string CompressForDiscordIfNeeded(Job job, string filePath, string jobDir, bool isAudio, int? targetFps)
        {
            if (string.IsNullOrEmpty(FfmpegPath) || !File.Exists(filePath)) return filePath;
            long origLen = new FileInfo(filePath).Length;
            if (origLen <= AppConfig.DiscordTargetBytes) return filePath;

            MediaProbe probe = ProbeMedia(filePath);
            double dur = probe.Duration ?? 60.0;
            int ffTimeoutMs = ComputeFfmpegTimeoutMs(dur);
            double targetKbits = (AppConfig.DiscordTargetBytes * 0.93 * 8.0) / 1024.0;
            int totalKbps = Math.Max(40, (int)(targetKbits / Math.Max(dur, 1.0)));
            string threads = Math.Max(2, Math.Min(Environment.ProcessorCount - 1, 6)).ToString(CultureInfo.InvariantCulture);

            if (isAudio)
            {
                int targetAk = Math.Max(32, Math.Min(192, totalKbps - 4));
                string outAudio = Path.Combine(jobDir, "_dc_" + Path.GetFileName(filePath));
                List<string> aArgs = new List<string>
                {
                    "-y", "-i", filePath,
                    "-map", "0:a:0",
                    "-c:a", "libmp3lame", "-b:a", targetAk.ToString(CultureInfo.InvariantCulture) + "k",
                    "-threads", threads, outAudio
                };
                if (RunFfmpeg(job, aArgs, ffTimeoutMs) && File.Exists(outAudio) && new FileInfo(outAudio).Length > 0)
                {
                    try { File.Delete(filePath); } catch { }
                    return outAudio;
                }
                return filePath;
            }

            int audioKbps = probe.HasAudio ? (totalKbps >= 450 ? 96 : (totalKbps >= 160 ? 48 : 32)) : 0;
            int videoKbps = Math.Max(50, totalKbps - audioKbps - 12);
            int maxDim = videoKbps >= 900 ? 1280 : (videoKbps >= 400 ? 854 : 640);
            string stem = Path.GetFileNameWithoutExtension(filePath);
            bool applyFps = targetFps.HasValue && probe.Fps.HasValue && probe.Fps.Value > targetFps.Value + 1.2;

            int[][] attempts =
            {
                new[] { maxDim, videoKbps },
                new[] { Math.Min(maxDim, 640), Math.Max(45, (int)(videoKbps * 0.72)) }
            };
            string bestValidFile = null;
            long bestValidLen = origLen;

            for (int idx = 0; idx < attempts.Length; idx++)
            {
                if (job != null && job.CancelRequested) break;
                int md = attempts[idx][0];
                int vk = attempts[idx][1];
                string outVideo = Path.Combine(jobDir, "_dc_a" + idx.ToString(CultureInfo.InvariantCulture) + "_" + stem + ".mp4");
                // Bound longest side AND guarantee even width & height for libx264 + yuv420p (portrait & odd-dim safe!)
                string vf = string.Format(
                    CultureInfo.InvariantCulture,
                    "scale='min({0},iw)':'min({0},ih)':force_original_aspect_ratio=decrease,scale=trunc(iw/2)*2:trunc(ih/2)*2",
                    md);
                List<string> vArgs = new List<string>
                {
                    "-y", "-i", filePath,
                    "-map", "0:v:0", "-map", "0:a:0?",
                    "-vf", vf,
                    "-c:v", "libx264", "-preset", "veryfast",
                    "-b:v", vk.ToString(CultureInfo.InvariantCulture) + "k",
                    "-maxrate", ((int)(vk * 1.15)).ToString(CultureInfo.InvariantCulture) + "k",
                    "-bufsize", (vk * 2).ToString(CultureInfo.InvariantCulture) + "k",
                    "-pix_fmt", "yuv420p"
                };
                if (applyFps)
                {
                    vArgs.Add("-r");
                    vArgs.Add(targetFps.Value.ToString(CultureInfo.InvariantCulture));
                }
                if (probe.HasAudio)
                {
                    vArgs.AddRange(new[] { "-c:a", "aac", "-b:a", audioKbps.ToString(CultureInfo.InvariantCulture) + "k" });
                }
                else
                {
                    vArgs.Add("-an");
                }
                vArgs.AddRange(new[] { "-movflags", "+faststart", "-threads", threads, outVideo });

                bool timedOut;
                bool ok = RunFfmpeg(job, vArgs, ffTimeoutMs, out timedOut);
                if (ok && File.Exists(outVideo))
                {
                    long len = new FileInfo(outVideo).Length;
                    if (len > 0 && len < bestValidLen)
                    {
                        if (bestValidFile != null) try { File.Delete(bestValidFile); } catch { }
                        bestValidFile = outVideo;
                        bestValidLen = len;
                    }
                    else
                    {
                        try { File.Delete(outVideo); } catch { }
                    }
                    if (bestValidFile != null && bestValidLen <= AppConfig.DiscordTargetBytes)
                    {
                        try { File.Delete(filePath); } catch { }
                        return bestValidFile;
                    }
                }
                else
                {
                    // Never keep truncated/corrupted output from a failed or timed-out FFmpeg encode!
                    try { if (File.Exists(outVideo)) File.Delete(outVideo); } catch { }
                    if (timedOut) break;
                }
            }

            if (bestValidFile != null && File.Exists(bestValidFile))
            {
                try { File.Delete(filePath); } catch { }
                return bestValidFile;
            }
            return filePath;
        }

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

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(pageUrl);
            req.Method = "GET";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.UserAgent = !string.IsNullOrEmpty(job.UserAgent)
                ? job.UserAgent
                : "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

            string html;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream rs = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(rs, Encoding.UTF8))
            {
                html = sr.ReadToEnd();
            }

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

        private long DownloadHttpToFile(Job job, string url, string destPath, double progStart, double progEnd, out string contentType)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.Referer = !string.IsNullOrEmpty(job.Referer) ? job.Referer : "https://blerp.com/";
            req.Accept = "*/*";
            req.UserAgent = !string.IsNullOrEmpty(job.UserAgent)
                ? job.UserAgent
                : "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

            long totalWritten = 0;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            {
                contentType = resp.ContentType ?? "";
                long totalLen = resp.ContentLength;
                using (Stream rs = resp.GetResponseStream())
                using (FileStream fs = File.Create(destPath))
                {
                    byte[] buf = new byte[32768];
                    int read;
                    while ((read = rs.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                        fs.Write(buf, 0, read);
                        totalWritten += read;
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
            foreach (string sp in stalePaths) { try { File.Delete(sp); } catch { } }
            return id;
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
                lock (_lock) { job.Status = "processing"; job.Progress = 99.0; job.UpdatedAt = DateTime.UtcNow; }
                List<string> ffMp3 = new List<string>
                {
                    "-y", "-i", audioTmp, "-vn",
                    "-c:a", "libmp3lame",
                    "-b:a", job.AudioBitrate + "k",
                    mp3Path
                };
                if (!RunFfmpeg(job, ffMp3, 120000) || !File.Exists(mp3Path) || new FileInfo(mp3Path).Length == 0)
                {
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

            // MP4 or GIF: use browser-uploaded visual blob first (avoids CDN 403), or download thumbnail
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
                catch { visualPath = null; }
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
                catch { visualPath = null; }
            }

            lock (_lock)
            {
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
                        // FFmpeg hangs on -stream_loop -1 with animated WebP; loop in filtergraph instead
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

            bool muxOk = RunFfmpeg(job, buildMuxArgs(true), 60000) && File.Exists(mp4Path) && new FileInfo(mp4Path).Length > 0;
            if (!muxOk && !string.IsNullOrEmpty(visualPath) && !job.CancelRequested)
            {
                try { if (File.Exists(mp4Path)) File.Delete(mp4Path); } catch { }
                muxOk = RunFfmpeg(job, buildMuxArgs(false), 60000) && File.Exists(mp4Path) && new FileInfo(mp4Path).Length > 0;
            }
            if (!muxOk)
            {
                throw new InvalidOperationException("Blerp video olu\u015fturulamad\u0131 (FFmpeg hatas\u0131).");
            }
            try { File.Delete(audioTmp); } catch { }
            if (!string.IsNullOrEmpty(visualPath)) try { File.Delete(visualPath); } catch { }
            return mp4Path;
        }

        private void RunJob(Job job, List<Dictionary<string, object>> cookies)
        {
            string jobDir = null;
            string cookieFile = null;
            bool keepJobDir = false;
            bool usedCookies = cookies != null && cookies.Count > 0;
            string reservedDest = null;

            _semaphore.Wait();
            try
            {
                if (_shuttingDown || job.CancelRequested) return;
                jobDir = Path.Combine(_tempRoot, "job_" + job.Id + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(jobDir);

                bool isAudio = job.Format == "mp3";
                bool isGif = job.Format == "gif";
                string preConvertExt = isAudio ? ".mp3" : ".mp4";
                string expectedExt = isAudio ? ".mp3" : (isGif ? ".gif" : ".mp4");
                double gifSectionOffset = 0.0;
                bool usedGifSection = false;
                string resultFile = null;

                if (job.Platform == "Blerp")
                {
                    resultFile = DownloadBlerpDirect(job, jobDir);
                }
                else
                {
                string ytdlp = YtDlpPath;
                if (string.IsNullOrEmpty(ytdlp))
                {
                    throw new InvalidOperationException("yt-dlp.exe bulunamad\u0131. L\u00fctfen HizliIndirici.exe'yi a\u00e7\u0131p 'Kur ve Ba\u015flat'a bas\u0131n.");
                }

                string selector = SecurityUtils.BuildFormatSelector(job.Format, job.Fps);

                // Use short temp filename "media.%(ext)s" to avoid .NET 4.8 260-char MAX_PATH crashes; HI_TITLE gets real title!
                List<string> args = new List<string>
                {
                    "--ignore-config",
                    "--no-simulate",
                    "--no-quiet",
                    "--progress",
                    "--no-playlist",
                    "--match-filter", "!is_live",
                    "--no-warnings",
                    "--newline",
                    "--windows-filenames",
                    "--socket-timeout", "60",
                    "--retries", "15",
                    "--fragment-retries", job.Platform == "Web" ? "25" : "15",
                    "--file-access-retries", "5",
                    "--retry-sleep", "http:exp=1:10",
                    "--retry-sleep", job.Platform == "Web" ? "fragment:exp=2:20" : "fragment:exp=1:15",
                    "--concurrent-fragments", job.Platform == "Web" ? "6" : "4",
                    "--downloader-args", "ffmpeg_i:-reconnect 1 -reconnect_streamed 1 -reconnect_delay_max 5",
                    "-f", selector,
                    "-P", "home:" + jobDir,
                    "-o", "media.%(ext)s",
                    "--progress-template", "download:HI_PROG|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|%(progress.fragment_index)s|%(progress.fragment_count)s|%(progress.filename)s",
                    "--progress-template", "postprocess:HI_PP|%(progress.status)s",
                    "--print", "after_move:HI_TITLE|%(title)s"
                };

                if (!string.IsNullOrEmpty(job.Referer))
                {
                    args.Add("--referer");
                    args.Add(job.Referer);
                }
                if (!string.IsNullOrEmpty(job.OriginHeader))
                {
                    args.Add("--add-header");
                    args.Add("Origin:" + job.OriginHeader);
                }
                if (!string.IsNullOrEmpty(job.UserAgent))
                {
                    args.Add("--user-agent");
                    args.Add(job.UserAgent);
                }
                if (job.Platform == "Web")
                {
                    // Balanced 6-thread native HLS (fast without triggering CDN HTTP 429 rate limits)
                    args.Add("--downloader");
                    args.Add("m3u8:native");
                    args.Add("--buffer-size");
                    args.Add("1M");
                    if (job.Url.IndexOf(".m3u8", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        args.Add("--http-chunk-size");
                        args.Add("10M");
                    }
                }

                // Honor Instagram carousel ?img_index=N; avoid blind --playlist-items 1 on mixed photo+video IG /p/ carousels
                bool isIgPost = job.Platform == "Instagram" && job.Url.IndexOf("/p/", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isIgPost)
                {
                    Match idxMatch = Regex.Match(job.Url, @"[?&]img_index=(\d+)", RegexOptions.IgnoreCase);
                    if (idxMatch.Success)
                    {
                        args.Add("--playlist-items");
                        args.Add(idxMatch.Groups[1].Value);
                    }
                }
                else
                {
                    args.Add("--playlist-items");
                    args.Add("1");
                }

                // For YouTube GIF clips starting mid-video, download only the needed slice instead of a 1-hour video!
                if (isGif && job.Platform == "YouTube" && job.ClipStart.HasValue && job.ClipStart.Value >= 3.0)
                {
                    double dur = Math.Min(job.ClipDuration ?? AppConfig.MaxGifDurationSeconds, AppConfig.MaxGifDurationSeconds);
                    gifSectionOffset = Math.Max(0.0, job.ClipStart.Value - 1.5);
                    double secEnd = job.ClipStart.Value + dur + 1.5;
                    args.Add("--download-sections");
                    args.Add(string.Format(CultureInfo.InvariantCulture, "*{0:0.0}-{1:0.0}", gifSectionOffset, secEnd));
                    args.Add("--force-keyframes-at-cuts");
                    usedGifSection = true;
                }

                string ffmpeg = FfmpegPath;
                if (!string.IsNullOrEmpty(ffmpeg))
                {
                    args.Add("--ffmpeg-location");
                    args.Add(Path.GetDirectoryName(ffmpeg));
                }

                // YouTube anti-throttling & JS challenge solvers for full-speed long high-quality downloads
                if (job.Platform == "YouTube")
                {
                    if (!usedGifSection)
                    {
                        // Bounded 10 MB range requests bypass YouTube's CDN throttling on long open-ended GET streams
                        args.Add("--http-chunk-size");
                        args.Add("10M");
                    }
                    if (!isAudio && !isGif)
                    {
                        // Auto-detect & recover if YouTube throttles a high-res stream below 100 KB/s mid-download
                        args.Add("--throttled-rate");
                        args.Add("100K");
                    }
                    if (SupportsRemoteComponents())
                    {
                        string deno = DenoPath;
                        string node = SupportedNodePath;
                        if (!string.IsNullOrEmpty(deno))
                        {
                            args.Add("--js-runtimes");
                            args.Add("deno:" + deno);
                        }
                        if (!string.IsNullOrEmpty(node))
                        {
                            args.Add("--js-runtimes");
                            args.Add("node:" + node);
                        }
                        if (!string.IsNullOrEmpty(deno) || !string.IsNullOrEmpty(node))
                        {
                            args.Add("--remote-components");
                            args.Add("ejs:github");
                        }
                    }
                }

                if (isAudio)
                {
                    args.Add("-x");
                    args.Add("--audio-format");
                    args.Add("mp3");
                    args.Add("--audio-quality");
                    args.Add(job.AudioBitrate + "K");
                    args.Add("--postprocessor-args");
                    args.Add("ffmpeg:-threads " + Math.Max(2, Math.Min(Environment.ProcessorCount - 1, 6)).ToString(CultureInfo.InvariantCulture));
                }
                else if (!isGif)
                {
                    // Skip MP4 remux for GIF sources (FFmpeg reads WebM/MKV/MP4 directly)
                    args.Add("--merge-output-format");
                    args.Add("mp4");
                    args.Add("--remux-video");
                    args.Add("mp4");
                }

                if (usedCookies)
                {
                    cookieFile = Path.Combine(jobDir, "cookies.txt");
                    int written = SecurityUtils.WriteNetscapeCookies(cookies, cookieFile);
                    if (written > 0)
                    {
                        TrackCookieFile(cookieFile);
                        args.Add("--cookies");
                        args.Add(cookieFile);
                    }
                    else
                    {
                        SecurityUtils.SecureDeleteFile(cookieFile);
                        cookieFile = null;
                    }
                }

                args.Add("--");
                args.Add(job.Url);

                lock (_lock)
                {
                    job.Status = "downloading";
                    job.Progress = 0.0;
                    job.UpdatedAt = DateTime.UtcNow;
                }

                List<string> errLines = new List<string>();
                List<string> errorOnlyLines = new List<string>();
                object parseLock = new object();
                long lastEmitTicks = 0;
                long lastActivityTicks = DateTime.UtcNow.Ticks;
                DateTime streamStartUtc = DateTime.MinValue;
                DateTime lastSampleUtc = DateTime.MinValue;
                DateTime lastAdvanceUtc = DateTime.UtcNow;
                double lastDlBytes = 0;
                double emaSpeed = 0;
                int streamIndex = 0;
                string currentStreamFile = null;
                double highWaterPct = 0;
                int inPostProcessFlag = 0;
                // Only YouTube DASH video+audio splits into 2 separate streams; X/IG/TikTok are usually 1 stream (0..99%)
                bool expectMultiStream = job.Platform == "YouTube" && !isAudio && !isGif;

                Action<string, bool> handleLine = delegate(string line, bool isStderr)
                {
                    if (string.IsNullOrEmpty(line)) return;
                    Interlocked.Exchange(ref lastActivityTicks, DateTime.UtcNow.Ticks);
                    if (line.StartsWith("HI_PROG|"))
                    {
                        Interlocked.Exchange(ref inPostProcessFlag, 0);
                        string[] parts = line.Split('|');
                        if (parts.Length < 6) return;
                        double dl = ParseOptDouble(parts[1]);
                        double tot = ParseOptDouble(parts[2]);
                        if (tot <= 0) tot = ParseOptDouble(parts[3]);
                        double spd = ParseOptDouble(parts[4]);
                        double eta = ParseOptDouble(parts[5]);
                        double fragIdx = parts.Length >= 8 ? ParseOptDouble(parts[6]) : -1;
                        double fragCnt = parts.Length >= 8 ? ParseOptDouble(parts[7]) : -1;
                        string progFile = parts.Length >= 9 ? (parts[8] ?? "").Trim() : "";
                        if (progFile == "NA" || progFile == "None") progFile = "";

                        double pctToEmit;
                        string speedStr;
                        string etaStr;
                        DateTime nowUtc = DateTime.UtcNow;

                        bool shouldEmit = false;
                        lock (parseLock)
                        {
                            bool switchedStream = false;
                            if (!string.IsNullOrEmpty(progFile))
                            {
                                if (currentStreamFile == null)
                                {
                                    currentStreamFile = progFile;
                                }
                                else if (!string.Equals(currentStreamFile, progFile, StringComparison.OrdinalIgnoreCase))
                                {
                                    currentStreamFile = progFile;
                                    switchedStream = true;
                                }
                            }
                            else if (dl >= 0 && dl + 65536 < lastDlBytes)
                            {
                                switchedStream = true;
                            }

                            if (switchedStream)
                            {
                                // Stream 2 (e.g. audio after video) started: keep progress monotonic (88..99%)!
                                streamIndex++;
                                streamStartUtc = dl > 0 ? nowUtc : DateTime.MinValue;
                                lastSampleUtc = nowUtc;
                                lastAdvanceUtc = nowUtc;
                                lastDlBytes = Math.Max(0, dl);
                                emaSpeed = 0;
                            }
                            else if (dl > 0 && streamStartUtc == DateTime.MinValue)
                            {
                                streamStartUtc = nowUtc;
                                lastSampleUtc = nowUtc;
                                lastAdvanceUtc = nowUtc;
                                lastDlBytes = dl;
                            }
                            else if (dl > lastDlBytes)
                            {
                                double dt = (nowUtc - lastSampleUtc).TotalSeconds;
                                if (dt >= 0.25)
                                {
                                    double inst = (dl - lastDlBytes) / dt;
                                    emaSpeed = emaSpeed > 0 ? (emaSpeed * 0.65 + inst * 0.35) : inst;
                                    lastSampleUtc = nowUtc;
                                }
                                lastDlBytes = dl;
                                lastAdvanceUtc = nowUtc;
                            }
                            else if (dl >= 0 && dl < lastDlBytes)
                            {
                                // Throttled-rate reconnect or fragment retry on the SAME stream: reset baseline without jumping streamIndex!
                                lastDlBytes = dl;
                                lastSampleUtc = nowUtc;
                                lastAdvanceUtc = nowUtc;
                            }

                            long nowTicks = nowUtc.Ticks;
                            if (!switchedStream && nowTicks - lastEmitTicks < TimeSpan.TicksPerMillisecond * 350) return;
                            lastEmitTicks = nowTicks;
                            shouldEmit = true;

                            bool stalled = (nowUtc - lastAdvanceUtc).TotalSeconds > 6.0;
                            if (stalled)
                            {
                                spd = -1;
                                eta = -1;
                            }
                            else
                            {
                                if (spd <= 0 && emaSpeed > 100) spd = emaSpeed;
                                if (eta < 0 && tot > 0 && dl >= 0 && spd > 100)
                                {
                                    eta = Math.Max(0.0, (tot - dl) / spd);
                                }
                                else if (eta < 0 && fragCnt > 0 && fragIdx > 0 && streamStartUtc != DateTime.MinValue)
                                {
                                    double el = (nowUtc - streamStartUtc).TotalSeconds;
                                    if (el >= 1.5 && fragIdx < fragCnt)
                                    {
                                        eta = el * ((fragCnt - fragIdx) / fragIdx);
                                    }
                                }
                            }

                            double rawPct = tot > 0
                                ? Math.Min(100.0, Math.Max(0.0, dl / tot * 100.0))
                                : (fragCnt > 0 && fragIdx >= 0 ? Math.Min(100.0, Math.Max(0.0, fragIdx / fragCnt * 100.0)) : 0.0);
                            if (expectMultiStream)
                            {
                                pctToEmit = streamIndex == 0
                                    ? Math.Min(88.0, rawPct * 0.88)
                                    : Math.Min(99.0, 88.0 + rawPct * 0.11);
                            }
                            else
                            {
                                pctToEmit = Math.Min(99.0, rawPct);
                            }
                            if (pctToEmit < highWaterPct) pctToEmit = highWaterPct;
                            else highWaterPct = pctToEmit;

                            speedStr = SecurityUtils.FormatBytesRate(spd);
                            etaStr = eta >= 0 ? SecurityUtils.FormatEta(eta) : "";
                        }

                        if (!shouldEmit) return;
                        lock (_lock)
                        {
                            if (job.CancelRequested) return;
                            job.Progress = Math.Round(pctToEmit, 1);
                            job.Speed = speedStr;
                            job.Eta = etaStr;
                            job.UpdatedAt = nowUtc;
                        }
                        return;
                    }
                    if (line.StartsWith("HI_PP|"))
                    {
                        string ppState = line.Substring("HI_PP|".Length).Trim().ToLowerInvariant();
                        Interlocked.Exchange(ref inPostProcessFlag, ppState == "finished" ? 0 : 1);
                        lock (_lock)
                        {
                            if (job.CancelRequested) return;
                            job.Status = "processing";
                            job.Progress = 99.0;
                            job.Speed = "";
                            job.Eta = "";
                            job.UpdatedAt = DateTime.UtcNow;
                        }
                        return;
                    }
                    if (line.StartsWith("HI_TITLE|"))
                    {
                        if (job.Platform != "Web")
                        {
                            string realTitle = line.Substring("HI_TITLE|".Length).Trim();
                            if (!string.IsNullOrEmpty(realTitle))
                            {
                                lock (_lock)
                                {
                                    job.Title = SecurityUtils.SanitizeFilename(realTitle, job.Title);
                                    job.UpdatedAt = DateTime.UtcNow;
                                }
                            }
                        }
                        return;
                    }
                    if (isStderr)
                    {
                        lock (parseLock)
                        {
                            // Preserve ERROR: lines in a dedicated list so trailing logs can never evict auth/403 errors
                            if (line.IndexOf("ERROR:", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                errorOnlyLines.Add(line);
                                if (errorOnlyLines.Count > 15) errorOnlyLines.RemoveAt(0);
                            }
                            errLines.Add(line);
                            if (errLines.Count > 30) errLines.RemoveAt(0);
                        }
                    }
                };

                ProcessStartInfo psi = new ProcessStartInfo(ytdlp, JoinArgs(args));
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.EnvironmentVariables["PYTHONUTF8"] = "1";

                int exitCode;
                bool stalledTimeout = false;
                using (Process proc = Process.Start(psi))
                {
                    TrackChild(proc);
                    lock (_lock) { job.RunningProcess = proc; }
                    if (job.CancelRequested) KillProcessTree(proc);

                    // Adaptive inactivity watchdog: 240s during network download, 1800s (30 min) during silent FFmpeg merge/remux/MP3!
                    using (System.Threading.Timer watchdog = new System.Threading.Timer(delegate
                    {
                        try
                        {
                            long idleSec = (DateTime.UtcNow.Ticks - Interlocked.Read(ref lastActivityTicks)) / TimeSpan.TicksPerSecond;
                            long limitSec = Interlocked.CompareExchange(ref inPostProcessFlag, 0, 0) == 1 ? 1800 : 240;
                            if (idleSec >= limitSec && !proc.HasExited)
                            {
                                stalledTimeout = true;
                                KillProcessTree(proc);
                            }
                        }
                        catch { }
                    }, null, 15000, 15000))
                    {
                        try
                        {
                            Thread errThread = new Thread(delegate()
                            {
                                try
                                {
                                    string l;
                                    while ((l = proc.StandardError.ReadLine()) != null) handleLine(l, true);
                                }
                                catch { }
                            });
                            errThread.IsBackground = true;
                            errThread.Start();

                            string outLine;
                            while ((outLine = proc.StandardOutput.ReadLine()) != null) handleLine(outLine, false);

                            proc.WaitForExit();
                            errThread.Join(3000);
                            exitCode = proc.ExitCode;
                        }
                        finally
                        {
                            lock (_lock) { if (job.RunningProcess == proc) job.RunningProcess = null; }
                            UntrackChild(proc);
                        }
                    }
                }

                UntrackAndWipeCookieFile(cookieFile);
                cookieFile = null;

                if (job.CancelRequested)
                {
                    throw new InvalidOperationException("__HI_CANCELLED__");
                }
                if (stalledTimeout)
                {
                    throw new InvalidOperationException("\u0130ndirme uzun s\u00fcre yan\u0131t vermedi\u011fi i\u00e7in zaman a\u015f\u0131m\u0131yla durduruldu.");
                }

                if (exitCode != 0)
                {
                    string errMsg;
                    lock (parseLock)
                    {
                        errMsg = errorOnlyLines.Count > 0 ? string.Join("\n", errorOnlyLines) : string.Join("\n", errLines);
                    }
                    throw new InvalidOperationException(errMsg.Trim());
                }

                string[] allFiles = Directory.GetFiles(jobDir);
                List<string> candidates = new List<string>();
                foreach (string f in allFiles)
                {
                    string low = f.ToLowerInvariant();
                    if (!low.EndsWith(".part") && !low.EndsWith(".ytdl") && !low.EndsWith(".txt"))
                    {
                        candidates.Add(f);
                    }
                }
                if (candidates.Count == 0)
                {
                    throw new InvalidOperationException("\u0130ndirilen dosya olu\u015fturulamad\u0131.");
                }

                List<string> preferred = candidates.Where(c => string.Equals(Path.GetExtension(c), preConvertExt, StringComparison.OrdinalIgnoreCase)).ToList();
                resultFile = (preferred.Count > 0 ? preferred : candidates).OrderByDescending(c => new FileInfo(c).Length).First();
                }

                if (isGif)
                {
                    lock (_lock) { job.Status = "processing"; job.Progress = 99.0; job.Speed = ""; job.Eta = ""; job.UpdatedAt = DateTime.UtcNow; }
                    double? effStart = usedGifSection && job.ClipStart.HasValue
                        ? (double?)Math.Max(0.0, job.ClipStart.Value - gifSectionOffset)
                        : job.ClipStart;
                    resultFile = ConvertToGif(job, resultFile, jobDir, effStart, job.ClipDuration, job.DiscordLimit);
                }
                else
                {
                    bool willDiscordCompress = !isAudio && job.DiscordLimit && new FileInfo(resultFile).Length > AppConfig.DiscordTargetBytes;
                    if (willDiscordCompress)
                    {
                        // Single-pass FFmpeg encode (combines FPS cap + Discord <10 MB so we NEVER double-encode libx264!)
                        lock (_lock) { job.Status = "processing"; job.Progress = 99.0; job.Speed = ""; job.Eta = ""; job.UpdatedAt = DateTime.UtcNow; }
                        int? fpsCap = (job.Fps == 30 || job.Fps == 45) ? job.Fps : null;
                        resultFile = CompressForDiscordIfNeeded(job, resultFile, jobDir, false, fpsCap);
                    }
                    else
                    {
                        if (!isAudio && (job.Fps == 30 || job.Fps == 45))
                        {
                            lock (_lock) { job.Status = "processing"; job.Progress = 99.0; job.Speed = ""; job.Eta = ""; job.UpdatedAt = DateTime.UtcNow; }
                            resultFile = ApplyFpsCapIfNeeded(job, resultFile, job.Fps.Value, jobDir);
                        }
                        if (job.DiscordLimit)
                        {
                            lock (_lock) { job.Status = "processing"; job.Progress = 99.0; job.Speed = ""; job.Eta = ""; job.UpdatedAt = DateTime.UtcNow; }
                            resultFile = CompressForDiscordIfNeeded(job, resultFile, jobDir, isAudio, null);
                        }
                    }
                }
                if (job.CancelRequested)
                {
                    throw new InvalidOperationException("__HI_CANCELLED__");
                }

                string actualExt = Path.GetExtension(resultFile);
                if (string.IsNullOrEmpty(actualExt)) actualExt = expectedExt;
                actualExt = actualExt.ToLowerInvariant();

                if (job.SaveMode == "ask_browser")
                {
                    string browserName = SecurityUtils.SanitizeFilename(job.Title, "medya") + actualExt;
                    lock (_lock)
                    {
                        if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                        keepJobDir = true;
                        job.Status = "ready";
                        job.Progress = 100.0;
                        job.Speed = "";
                        job.Eta = "";
                        job.Filename = browserName;
                        job.ReadyFile = resultFile;
                        job.DownloadToken = SecurityUtils.GenerateToken(18);
                        job.UpdatedAt = DateTime.UtcNow;
                    }
                    // _sweeperTimer cleans stale ready dirs automatically after 30 min (zero extra sleeping threads!)
                }
                else
                {
                    // Reserve unique path under lock, then copy/move OUTSIDE lock so API never freezes!
                    lock (_lock)
                    {
                        if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                        reservedDest = ReserveDestinationUnlocked(job, actualExt);
                    }
                    MoveFileSafeOutsideLock(resultFile, reservedDest);
                    string finalDest = Path.GetFullPath(reservedDest);

                    bool cancelledAfterMove = false;
                    lock (_lock)
                    {
                        _reservedDestinations.Remove(reservedDest);
                        reservedDest = null;
                        if (job.CancelRequested)
                        {
                            cancelledAfterMove = true;
                        }
                        else
                        {
                            job.Status = "completed";
                            job.Progress = 100.0;
                            job.Speed = "";
                            job.Eta = "";
                            job.OutputPath = finalDest;
                            job.Filename = Path.GetFileName(finalDest);
                            job.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                    if (cancelledAfterMove)
                    {
                        try { if (File.Exists(finalDest)) File.Delete(finalDest); } catch { }
                        throw new InvalidOperationException("__HI_CANCELLED__");
                    }
                }
            }
            catch (Exception ex)
            {
                string msg = ex.Message ?? "";
                lock (_lock)
                {
                    if (job.CancelRequested || string.Equals(msg, "__HI_CANCELLED__", StringComparison.Ordinal))
                    {
                        job.Status = "cancelled";
                        job.Speed = "";
                        job.Eta = "";
                        job.Error = null;
                        job.UpdatedAt = DateTime.UtcNow;
                    }
                    else if (!usedCookies && !job.CookieRetried && SecurityUtils.IsAuthRelatedError(msg))
                    {
                        job.Status = "needs_cookies";
                        job.Progress = 0.0;
                        job.Speed = "";
                        job.Eta = "";
                        job.Error = null;
                        job.UpdatedAt = DateTime.UtcNow;
                    }
                    else
                    {
                        job.Status = "error";
                        job.Speed = "";
                        job.Eta = "";
                        job.Error = SecurityUtils.TranslateError(msg, usedCookies || job.CookieRetried);
                        job.UpdatedAt = DateTime.UtcNow;
                    }
                }
            }
            finally
            {
                if (reservedDest != null)
                {
                    lock (_lock) { _reservedDestinations.Remove(reservedDest); }
                }
                UntrackAndWipeCookieFile(cookieFile);
                if (!keepJobDir && !string.IsNullOrEmpty(jobDir))
                {
                    try { if (Directory.Exists(jobDir)) Directory.Delete(jobDir, true); } catch { }
                }
                _semaphore.Release();
            }
        }

        private static double ParseOptDouble(string s)
        {
            double v;
            if (string.IsNullOrEmpty(s) || s == "NA" || s == "None") return -1;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return -1;
            if (double.IsNaN(v) || double.IsInfinity(v)) return -1;
            return v;
        }
    }
}
