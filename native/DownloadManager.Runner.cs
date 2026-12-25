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
                bool isSrt = job.Format == "srt";
                string subMode = SecurityUtils.NormalizeSubtitleMode(job.SubtitleMode);
                string subLangSpec = SecurityUtils.BuildSubtitleLangSpec(job.SubtitleLang);
                bool wantsSubs = isSrt || (!isAudio && !isGif && (subMode == "soft" || subMode == "hard"));
                string preConvertExt = isAudio ? ".mp3" : (isSrt ? ".srt" : ".mp4");
                string expectedExt = isAudio ? ".mp3" : (isGif ? ".gif" : (isSrt ? ".srt" : ".mp4"));
                double gifSectionOffset = 0.0;
                bool usedGifSection = false;
                bool usedMediaSection = false;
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
                    "-P", "home:" + jobDir,
                    "-o", "media.%(ext)s",
                    "--progress-template", "download:HI_PROG|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|%(progress.fragment_index)s|%(progress.fragment_count)s|%(progress.filename)s",
                    "--progress-template", "postprocess:HI_PP|%(progress.status)s",
                    "--print", "after_move:HI_TITLE|%(title)s"
                };

                if (isSrt)
                {
                    args.Add("--skip-download");
                }
                else
                {
                    args.Add("-f");
                    args.Add(selector);
                }

                if (wantsSubs)
                {
                    args.Add("--write-subs");
                    args.Add("--write-auto-subs");
                    args.Add("--sleep-subtitles");
                    args.Add("2");
                    args.Add("--sub-format");
                    args.Add("srt/vtt/best");
                    args.Add("--convert-subs");
                    args.Add("srt");
                    args.Add("--sub-langs");
                    args.Add(subLangSpec);
                    if (!isSrt && subMode == "soft")
                    {
                        args.Add("--embed-subs");
                    }
                }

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
                else if (!isGif && !isSrt && (job.ClipStart.HasValue || job.ClipDuration.HasValue))
                {
                    double secStart = Math.Max(0.0, job.ClipStart ?? 0.0);
                    string sectionSpec = job.ClipDuration.HasValue
                        ? string.Format(CultureInfo.InvariantCulture, "*{0:0.00}-{1:0.00}", secStart, secStart + job.ClipDuration.Value)
                        : string.Format(CultureInfo.InvariantCulture, "*{0:0.00}-inf", secStart);
                    args.Add("--download-sections");
                    args.Add(sectionSpec);
                    args.Add("--force-keyframes-at-cuts");
                    usedMediaSection = true;
                }

                string ffmpeg = FfmpegPath;
                if (!string.IsNullOrEmpty(ffmpeg))
                {
                    args.Add("--ffmpeg-location");
                    args.Add(Path.GetDirectoryName(ffmpeg));
                }

                if (job.Platform == "YouTube")
                {
                    if (!usedGifSection && !usedMediaSection)
                    {
                        args.Add("--http-chunk-size");
                        args.Add("10M");
                    }
                    if (!isAudio && !isGif)
                    {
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
                    args.Add("--embed-thumbnail");
                    args.Add("--convert-thumbnails");
                    args.Add("jpg");
                    args.Add("--embed-metadata");
                    args.Add("--postprocessor-args");
                    args.Add("ffmpeg:-threads " + Math.Max(2, Math.Min(Environment.ProcessorCount - 1, 6)).ToString(CultureInfo.InvariantCulture));
                }
                else if (!isGif && !isSrt)
                {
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
                    if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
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
                double lastSampleBytes = 0;
                double emaSpeed = 0;
                int streamIndex = 0;
                string currentStreamFile = null;
                double highWaterPct = 0;
                int inPostProcessFlag = 0;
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
                                streamIndex++;
                                streamStartUtc = dl > 0 ? nowUtc : DateTime.MinValue;
                                lastSampleUtc = nowUtc;
                                lastAdvanceUtc = nowUtc;
                                lastDlBytes = Math.Max(0, dl);
                                lastSampleBytes = lastDlBytes;
                                emaSpeed = 0;
                            }
                            else if (dl > 0 && streamStartUtc == DateTime.MinValue)
                            {
                                streamStartUtc = nowUtc;
                                lastSampleUtc = nowUtc;
                                lastAdvanceUtc = nowUtc;
                                lastDlBytes = dl;
                                lastSampleBytes = dl;
                            }
                            else if (dl > lastDlBytes)
                            {
                                double dt = (nowUtc - lastSampleUtc).TotalSeconds;
                                if (dt >= 0.25)
                                {
                                    double inst = (dl - lastSampleBytes) / dt;
                                    emaSpeed = emaSpeed > 0 ? (emaSpeed * 0.65 + inst * 0.35) : inst;
                                    lastSampleUtc = nowUtc;
                                    lastSampleBytes = dl;
                                }
                                lastDlBytes = dl;
                                lastAdvanceUtc = nowUtc;
                            }
                            else if (dl >= 0 && dl < lastDlBytes)
                            {
                                lastDlBytes = dl;
                                lastSampleBytes = dl;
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
                            if (!string.IsNullOrEmpty(realTitle) && realTitle != "NA" && realTitle != "None")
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
                    bool subRateLimited = !isSrt && wantsSubs && (
                        errMsg.IndexOf("429", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        errMsg.IndexOf("timedtext", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        errMsg.IndexOf("subtitle", StringComparison.OrdinalIgnoreCase) >= 0);
                    bool recovered = false;
                    if (subRateLimited && !job.CancelRequested)
                    {
                        List<string> retryArgs = new List<string>();
                        HashSet<string> skipFlagOnly = new HashSet<string>(StringComparer.Ordinal) { "--write-subs", "--write-auto-subs", "--embed-subs" };
                        HashSet<string> skipFlagWithVal = new HashSet<string>(StringComparer.Ordinal) { "--sleep-subtitles", "--sub-format", "--convert-subs", "--sub-langs" };
                        for (int ai = 0; ai < args.Count; ai++)
                        {
                            if (skipFlagOnly.Contains(args[ai])) continue;
                            if (skipFlagWithVal.Contains(args[ai])) { ai++; continue; }
                            retryArgs.Add(args[ai]);
                        }
                        int retryExit;
                        string rOut, rErr;
                        if (RunProcessWithTimeout(ytdlp, JoinArgs(retryArgs), 600000, out retryExit, out rOut, out rErr,
                            delegate(Process p) { TrackChild(p); lock (_lock) { job.RunningProcess = p; } },
                            delegate(Process p) { lock (_lock) { if (job.RunningProcess == p) job.RunningProcess = null; } UntrackChild(p); }) && retryExit == 0)
                        {
                            recovered = true;
                            subMode = "off";
                        }
                    }
                    if (!recovered)
                    {
                        throw new InvalidOperationException(errMsg.Trim());
                    }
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
                    if (isSrt)
                    {
                        throw new InvalidOperationException("Bu videoda indirilebilir altyaz\u0131 bulunamad\u0131.");
                    }
                    throw new InvalidOperationException("\u0130ndirilen dosya olu\u015fturulamad\u0131.");
                }

                List<string> preferred = candidates.Where(c => string.Equals(Path.GetExtension(c), preConvertExt, StringComparison.OrdinalIgnoreCase)).ToList();
                if (isSrt && preferred.Count == 0)
                {
                    throw new InvalidOperationException("Bu videoda indirilebilir altyaz\u0131 bulunamad\u0131.");
                }
                resultFile = (preferred.Count > 0 ? preferred : candidates).OrderByDescending(c => new FileInfo(c).Length).First();
                }

                if (!isSrt && !isAudio && !isGif && subMode == "hard")
                {
                    string prefTag = "." + (job.SubtitleLang == "en" ? "en" : "tr") + ".";
                    string srtCandidate = Directory.GetFiles(jobDir, "*.srt")
                        .Where(f => new FileInfo(f).Length > 0)
                        .OrderByDescending(f => Path.GetFileName(f).IndexOf(prefTag, StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 0)
                        .ThenByDescending(f => new FileInfo(f).Length)
                        .FirstOrDefault();
                    if (!string.IsNullOrEmpty(srtCandidate))
                    {
                        lock (_lock)
                        {
                            if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                            job.Status = "processing"; job.Progress = 99.0; job.Speed = ""; job.Eta = ""; job.UpdatedAt = DateTime.UtcNow;
                        }
                        double clipOffset = usedMediaSection && job.ClipStart.HasValue ? Math.Max(0.0, job.ClipStart.Value) : 0.0;
                        resultFile = BurnSubtitlesIfNeeded(job, resultFile, srtCandidate, jobDir, clipOffset);
                    }
                }

                if (isSrt)
                {
                }
                else if (isGif)
                {
                    lock (_lock)
                    {
                        if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                        job.Status = "processing"; job.Progress = 99.0; job.Speed = ""; job.Eta = ""; job.UpdatedAt = DateTime.UtcNow;
                    }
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
                        lock (_lock)
                        {
                            if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                            job.Status = "processing"; job.Progress = 99.0; job.Speed = ""; job.Eta = ""; job.UpdatedAt = DateTime.UtcNow;
                        }
                        int? fpsCap = (job.Fps == 30 || job.Fps == 45) ? job.Fps : null;
                        resultFile = CompressForDiscordIfNeeded(job, resultFile, jobDir, false, fpsCap);
                    }
                    else
                    {
                        if (!isAudio && (job.Fps == 30 || job.Fps == 45))
                        {
                            lock (_lock)
                            {
                                if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                                job.Status = "processing"; job.Progress = 99.0; job.Speed = ""; job.Eta = ""; job.UpdatedAt = DateTime.UtcNow;
                            }
                            resultFile = ApplyFpsCapIfNeeded(job, resultFile, job.Fps.Value, jobDir);
                        }
                        if (job.DiscordLimit)
                        {
                            lock (_lock)
                            {
                                if (job.CancelRequested) throw new InvalidOperationException("__HI_CANCELLED__");
                                job.Status = "processing"; job.Progress = 99.0; job.Speed = ""; job.Eta = ""; job.UpdatedAt = DateTime.UtcNow;
                            }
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
                }
                else
                {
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
