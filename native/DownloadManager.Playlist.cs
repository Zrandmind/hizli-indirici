using System;
using System.Collections.Generic;
using System.Globalization;

namespace HizliIndirici
{
    internal sealed partial class DownloadManager
    {
        public List<Dictionary<string, string>> ResolvePlaylistEntries(string playlistUrl, int maxItems, out string playlistTitle, out string error)
        {
            playlistTitle = "";
            error = null;
            List<Dictionary<string, string>> entries = new List<Dictionary<string, string>>();
            string ytDlp = YtDlpPath;
            if (string.IsNullOrEmpty(ytDlp))
            {
                error = "yt-dlp bulunamad\u0131.";
                return entries;
            }
            int cap = Math.Max(1, Math.Min(maxItems, 25));
            List<string> args = new List<string>
            {
                "--flat-playlist",
                "--yes-playlist",
                "--no-warnings",
                "--ignore-errors",
                "--encoding", "utf-8",
                "--playlist-end", cap.ToString(CultureInfo.InvariantCulture),
                "--print", "%(playlist_title)s\t%(id)s\t%(url)s\t%(title)s",
                "--",
                playlistUrl
            };
            int code;
            string stdout, stderr;
            bool ok = RunProcessWithTimeout(ytDlp, JoinArgs(args), 30000, out code, out stdout, out stderr, TrackChild, UntrackChild);
            if (!ok)
            {
                error = "Oynatma listesi zaman a\u015f\u0131m\u0131na u\u011frad\u0131.";
                return entries;
            }
            if (string.IsNullOrWhiteSpace(stdout))
            {
                error = "Oynatma listesi bo\u015f veya eri\u015filemiyor.";
                return entries;
            }
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawLine in stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = rawLine.Split('\t');
                if (parts.Length < 4) continue;
                string plTitle = (parts[0] ?? "").Trim();
                string vidId = (parts[1] ?? "").Trim();
                string rawItemUrl = (parts[2] ?? "").Trim();
                string vidTitle = (parts[3] ?? "").Trim();
                if (string.IsNullOrEmpty(playlistTitle) && !string.IsNullOrEmpty(plTitle) && plTitle != "NA" && plTitle != "None")
                {
                    playlistTitle = plTitle;
                }
                string candidate = rawItemUrl;
                if (string.IsNullOrEmpty(candidate) || (!candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                {
                    if (!string.IsNullOrEmpty(vidId) && vidId != "NA" && vidId != "None")
                    {
                        candidate = "https://www.youtube.com/watch?v=" + Uri.EscapeDataString(vidId);
                    }
                }
                string validUrl;
                if (!SecurityUtils.TryValidateSupportedUrl(candidate, out validUrl)) continue;
                if (!seen.Add(validUrl)) continue;
                if (vidTitle == "NA" || vidTitle == "None") vidTitle = "";
                Dictionary<string, string> item = new Dictionary<string, string>();
                item["url"] = validUrl;
                item["title"] = vidTitle;
                entries.Add(item);
                if (entries.Count >= cap) break;
            }
            if (entries.Count == 0)
            {
                error = "Oynatma listesinde indirilebilir video bulunamad\u0131.";
            }
            return entries;
        }
    }
}
