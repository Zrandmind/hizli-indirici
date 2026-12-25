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

        private bool RunFfmpeg(Job job, List<string> args, int timeoutMs, out bool timedOut, string workingDirectory = null)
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
                },
                workingDirectory);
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
                    "-map", "0:v:0", "-map", "0:a:0?", "-map", "0:s?",
                    "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
                    "-c:v", "libx264", "-preset", "veryfast", "-crf", "20",
                    "-r", targetFps.ToString(CultureInfo.InvariantCulture),
                    "-pix_fmt", "yuv420p",
                    "-c:s", "mov_text"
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
                    "-map", "0:a:0", "-map", "0:v:0?",
                    "-c:a", "libmp3lame", "-b:a", targetAk.ToString(CultureInfo.InvariantCulture) + "k",
                    "-c:v", "copy", "-map_metadata", "0", "-id3v2_version", "3",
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
                string vf = string.Format(
                    CultureInfo.InvariantCulture,
                    "scale='min({0},iw)':'min({0},ih)':force_original_aspect_ratio=decrease,scale=trunc(iw/2)*2:trunc(ih/2)*2",
                    md);
                List<string> vArgs = new List<string>
                {
                    "-y", "-i", filePath,
                    "-map", "0:v:0", "-map", "0:a:0?", "-map", "0:s?",
                    "-vf", vf,
                    "-c:v", "libx264", "-preset", "veryfast",
                    "-b:v", vk.ToString(CultureInfo.InvariantCulture) + "k",
                    "-maxrate", ((int)(vk * 1.15)).ToString(CultureInfo.InvariantCulture) + "k",
                    "-bufsize", (vk * 2).ToString(CultureInfo.InvariantCulture) + "k",
                    "-pix_fmt", "yuv420p",
                    "-c:s", "mov_text"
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

        private static string PrepareClippedSrt(string srtPath, string destPath, double offsetSec)
        {
            if (offsetSec <= 0.01)
            {
                File.Copy(srtPath, destPath, true);
                return destPath;
            }
            string raw = File.ReadAllText(srtPath, Encoding.UTF8);
            Regex timeRx = new Regex(@"(\d{2}):(\d{2}):(\d{2}),(\d{3})\s*-->\s*(\d{2}):(\d{2}):(\d{2}),(\d{3})");
            StringBuilder sb = new StringBuilder();
            string[] blocks = Regex.Split(raw.Replace("\r\n", "\n"), @"\n{2,}");
            int seq = 0;
            foreach (string block in blocks)
            {
                string trimmed = block.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;
                Match m = timeRx.Match(trimmed);
                if (!m.Success) continue;
                double s = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600
                    + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60
                    + int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)
                    + int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) / 1000.0;
                double e = int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) * 3600
                    + int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture) * 60
                    + int.Parse(m.Groups[7].Value, CultureInfo.InvariantCulture)
                    + int.Parse(m.Groups[8].Value, CultureInfo.InvariantCulture) / 1000.0;
                double ns = Math.Max(0.0, s - offsetSec);
                double ne = e - offsetSec;
                if (ne <= 0.05) continue;
                seq++;
                TimeSpan tsS = TimeSpan.FromSeconds(ns);
                TimeSpan tsE = TimeSpan.FromSeconds(ne);
                string newRange = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:00}:{1:00}:{2:00},{3:000} --> {4:00}:{5:00}:{6:00},{7:000}",
                    (int)tsS.TotalHours, tsS.Minutes, tsS.Seconds, tsS.Milliseconds,
                    (int)tsE.TotalHours, tsE.Minutes, tsE.Seconds, tsE.Milliseconds);
                string[] lines = trimmed.Split('\n');
                sb.AppendLine(seq.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine(newRange);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (i == 0 && Regex.IsMatch(lines[i].Trim(), @"^\d+$")) continue;
                    if (timeRx.IsMatch(lines[i])) continue;
                    sb.AppendLine(lines[i]);
                }
                sb.AppendLine();
            }
            File.WriteAllText(destPath, sb.ToString(), new UTF8Encoding(false));
            return destPath;
        }

        private string BurnSubtitlesIfNeeded(Job job, string videoPath, string srtPath, string jobDir, double clipOffsetSec = 0.0)
        {
            if (string.IsNullOrEmpty(videoPath) || !File.Exists(videoPath) || string.IsNullOrEmpty(srtPath) || !File.Exists(srtPath))
            {
                return videoPath;
            }
            string localSrt = Path.Combine(jobDir, "sub.srt");
            PrepareClippedSrt(srtPath, localSrt, clipOffsetSec);
            if (!File.Exists(localSrt) || new FileInfo(localSrt).Length == 0)
            {
                return videoPath;
            }
            MediaProbe probe = ProbeMedia(videoPath);
            int ffTimeoutMs = ComputeFfmpegTimeoutMs(probe.Duration);
            string outVideo = Path.Combine(jobDir, "burned_sub.mp4");
            string threads = Math.Max(2, Math.Min(Environment.ProcessorCount - 1, 6)).ToString(CultureInfo.InvariantCulture);
            string[][] audioVariants = probe.HasAudio
                ? new[] { new[] { "-c:a", "copy" }, new[] { "-c:a", "aac", "-b:a", "192k" } }
                : new[] { new[] { "-an" } };
            foreach (string[] audioArgs in audioVariants)
            {
                if (job != null && job.CancelRequested) break;
                List<string> args = new List<string>
                {
                    "-y",
                    "-i", videoPath,
                    "-vf", "subtitles=sub.srt,scale=trunc(iw/2)*2:trunc(ih/2)*2",
                    "-c:v", "libx264",
                    "-preset", "veryfast",
                    "-crf", "22",
                    "-pix_fmt", "yuv420p"
                };
                args.AddRange(audioArgs);
                args.AddRange(new[] { "-movflags", "+faststart", "-threads", threads, outVideo });
                bool timedOut;
                bool ok = RunFfmpeg(job, args, ffTimeoutMs, out timedOut, jobDir);
                if (ok && File.Exists(outVideo) && new FileInfo(outVideo).Length > 0)
                {
                    try { File.Delete(videoPath); } catch { }
                    return outVideo;
                }
                try { if (File.Exists(outVideo)) File.Delete(outVideo); } catch { }
                if (timedOut) break;
            }
            return videoPath;
        }
    }
}
