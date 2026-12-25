using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace HizliIndirici
{
    internal static class SecurityUtils
    {
        public static readonly HashSet<string> ValidFormats = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mp3", "gif", "srt", "2160p", "1440p", "1080p", "720p", "480p", "360p", "best"
        };

        public static string NormalizeSubtitleMode(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "soft" || s == "hard") return s;
            return "off";
        }

        public static string NormalizeSubtitleLang(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "tr" || s == "en" || s == "tr,en" || s == "auto") return s;
            return "tr";
        }

        public static string BuildSubtitleLangSpec(string lang)
        {
            string norm = NormalizeSubtitleLang(lang);
            if (norm == "en") return "en";
            if (norm == "tr,en") return "tr,en";
            if (norm == "auto") return "tr,en";
            return "tr";
        }

        public static readonly HashSet<int> ValidFps = new HashSet<int> { 30, 45, 60 };
        public static readonly HashSet<string> ValidAudioBitrates = new HashSet<string> { "320", "256", "192", "128" };

        private static readonly string[] SupportedDomains =
        {
            "youtube.com", "youtu.be", "x.com", "twitter.com", "instagram.com", "tiktok.com", "blerp.com", "reddit.com", "redd.it", "v.redd.it", "soundcloud.com", "watchseries.bar"
        };

        private static readonly Dictionary<string, string[]> PlatformCookieDomains = new Dictionary<string, string[]>
        {
            { "YouTube", new[] { "youtube.com" } },
            { "X", new[] { "x.com", "twitter.com" } },
            { "Instagram", new[] { "instagram.com" } },
            { "TikTok", new[] { "tiktok.com" } },
            { "Blerp", new[] { "blerp.com" } },
            { "Reddit", new[] { "reddit.com" } },
            { "SoundCloud", new[] { "soundcloud.com" } },
            { "Web", new[] { "watchseries.bar" } }
        };

        private static readonly HashSet<string> WindowsReserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static readonly Regex SiteSuffixRx = new Regex(@"\s*[-|\u2022]\s*(YouTube|Instagram|TikTok|X|Blerp|Reddit|SoundCloud)\s*$", RegexOptions.IgnoreCase);
        private static readonly Regex NotifPrefixRx = new Regex(@"^\(\d+\)\s*");
        private static readonly Regex XSlashSuffixRx = new Regex(@"\s+/\s+X\s*$");
        private static readonly Regex InvalidFsCharsRx = new Regex(@"[<>:""/\\|?*\x00-\x1f\u200e\u200f\u202a-\u202e\u2066-\u2069]+");
        private static readonly Regex MultiSpaceRx = new Regex(@"\s+");
        private static readonly Regex TrailingDotsSpacesRx = new Regex(@"[\s.]+$");

        private static readonly string[] AuthErrorMarkers =
        {
            "sign in to confirm",
            "login required",
            "please log in",
            "log in to",
            "must be logged in",
            "not logged in",
            "you need to log in",
            "cookies are required",
            "use --cookies",
            "authentication",
            "age-restricted",
            "confirm your age",
            "private video",
            "requested content is not available, rate-limit reached or login required",
            "instagram sent an empty media response",
            "nsfw tweet requires authentication",
            "http error 401",
            "http error 403",
            "did not get any data blocks",
            "the downloaded file is empty"
        };

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr TokenHandle, int TokenInformationClass, out int TokenInformation, int TokenInformationLength, out int ReturnLength);

        private static bool IsRunningInAppContainer()
        {
            try
            {
                using (WindowsIdentity current = WindowsIdentity.GetCurrent())
                {
                    if (current == null) return false;
                    int isAc = 0;
                    int retLen = 0;
                    return GetTokenInformation(current.Token, 29, out isAc, sizeof(int), out retLen) && isAc != 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static void EnsurePrivateDirectory(string dirPath)
        {
            Directory.CreateDirectory(dirPath);
            if (IsRunningInAppContainer()) return;
            try
            {
                using (WindowsIdentity current = WindowsIdentity.GetCurrent())
                {
                    if (current == null || current.User == null) return;
                    DirectorySecurity sec = new DirectorySecurity();
                    sec.SetAccessRuleProtection(true, false);
                    sec.AddAccessRule(new FileSystemAccessRule(
                        current.User,
                        FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Allow));
                    sec.AddAccessRule(new FileSystemAccessRule(
                        new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                        FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Allow));
                    Directory.SetAccessControl(dirPath, sec);
                }
            }
            catch { }
        }

        public static void ApplyPrivateFileAcl(string filePath)
        {
            if (IsRunningInAppContainer()) return;
            try
            {
                using (WindowsIdentity current = WindowsIdentity.GetCurrent())
                {
                    if (current == null || current.User == null) return;
                    FileSecurity sec = new FileSecurity();
                    sec.SetAccessRuleProtection(true, false);
                    sec.AddAccessRule(new FileSystemAccessRule(
                        current.User,
                        FileSystemRights.FullControl,
                        AccessControlType.Allow));
                    sec.AddAccessRule(new FileSystemAccessRule(
                        new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                        FileSystemRights.FullControl,
                        AccessControlType.Allow));
                    File.SetAccessControl(filePath, sec);
                }
            }
            catch { }
        }

        public static bool IsHostMatch(string host, string domain)
        {
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(domain)) return false;
            return string.Equals(host, domain, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryValidateSupportedUrl(string rawUrl, out string normalizedUrl)
        {
            normalizedUrl = null;
            if (string.IsNullOrWhiteSpace(rawUrl) || rawUrl.Length > 2048) return false;
            string trimmed = rawUrl.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c < 0x20 || c == 0x7f) return false;
            }
            Uri uri;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri)) return false;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
            int schemeIdx = trimmed.IndexOf("://", StringComparison.Ordinal);
            if (schemeIdx >= 0)
            {
                int authStart = schemeIdx + 3;
                int authEnd = trimmed.IndexOfAny(new[] { '/', '?', '#' }, authStart);
                string rawAuth = authEnd >= 0 ? trimmed.Substring(authStart, authEnd - authStart) : trimmed.Substring(authStart);
                if (rawAuth.IndexOf('@') >= 0) return false;
            }
            string host = (uri.Host ?? "").ToLowerInvariant();
            if (string.IsNullOrEmpty(host)) return false;
            for (int i = 0; i < SupportedDomains.Length; i++)
            {
                if (IsHostMatch(host, SupportedDomains[i]))
                {
                    normalizedUrl = uri.AbsoluteUri;
                    return true;
                }
            }
            return false;
        }

        public static bool IsSupportedUrl(string rawUrl)
        {
            string ignored;
            return TryValidateSupportedUrl(rawUrl, out ignored);
        }

        private static bool IsPrivateOrLoopbackIp(IPAddress ip)
        {
            if (ip == null) return true;
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (IPAddress.IPv6Any.Equals(ip)) return true;
                if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6Teredo) return true;
                byte[] b6 = ip.GetAddressBytes();
                if ((b6[0] & 0xFE) == 0xFC) return true;
                bool first10Zero = true;
                for (int i = 0; i < 10; i++) if (b6[i] != 0) { first10Zero = false; break; }
                if (first10Zero && ((b6[10] == 0xFF && b6[11] == 0xFF) || (b6[10] == 0 && b6[11] == 0)))
                {
                    return IsPrivateOrLoopbackIp(new IPAddress(new[] { b6[12], b6[13], b6[14], b6[15] }));
                }
                if (b6[0] == 0x20 && b6[1] == 0x02)
                {
                    return IsPrivateOrLoopbackIp(new IPAddress(new[] { b6[2], b6[3], b6[4], b6[5] }));
                }
                if (b6[0] == 0x00 && b6[1] == 0x64 && b6[2] == 0xFF && b6[3] == 0x9B &&
                    b6[4] == 0 && b6[5] == 0 && b6[6] == 0 && b6[7] == 0 &&
                    b6[8] == 0 && b6[9] == 0 && b6[10] == 0 && b6[11] == 0)
                {
                    return IsPrivateOrLoopbackIp(new IPAddress(new[] { b6[12], b6[13], b6[14], b6[15] }));
                }
                return false;
            }
            byte[] b = ip.GetAddressBytes();
            if (b.Length != 4) return true;
            if (b[0] == 0 || b[0] == 10 || b[0] == 127) return true;
            if (b[0] == 169 && b[1] == 254) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true;
            if (b[0] >= 224) return true;
            return false;
        }

        public static bool TryValidateExternalMediaUrl(string rawUrl, out string normalizedUrl)
        {
            normalizedUrl = null;
            if (string.IsNullOrWhiteSpace(rawUrl) || rawUrl.Length > 2048) return false;
            string trimmed = rawUrl.Trim();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (c < 0x20 || c == 0x7f) return false;
            }
            Uri uri;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri)) return false;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
            int schemeIdx = trimmed.IndexOf("://", StringComparison.Ordinal);
            if (schemeIdx >= 0)
            {
                int authStart = schemeIdx + 3;
                int authEnd = trimmed.IndexOfAny(new[] { '/', '?', '#' }, authStart);
                string rawAuth = authEnd >= 0 ? trimmed.Substring(authStart, authEnd - authStart) : trimmed.Substring(authStart);
                if (rawAuth.IndexOf('@') >= 0) return false;
            }
            string host = (uri.Host ?? "").ToLowerInvariant();
            if (string.IsNullOrEmpty(host)) return false;
            if (host == "localhost" || host.EndsWith(".localhost") || host.EndsWith(".local") || host.EndsWith(".internal") || host.EndsWith(".lan"))
                return false;
            IPAddress ip;
            if (IPAddress.TryParse(host.Trim('[', ']'), out ip))
            {
                if (IsPrivateOrLoopbackIp(ip)) return false;
            }
            else if (host.IndexOf('.') < 0)
            {
                return false;
            }
            else
            {
                try
                {
                    IPAddress[] resolved = Dns.GetHostAddresses(host);
                    if (resolved == null || resolved.Length == 0) return false;
                    for (int i = 0; i < resolved.Length; i++)
                    {
                        if (IsPrivateOrLoopbackIp(resolved[i])) return false;
                    }
                }
                catch
                {
                    return false;
                }
            }
            normalizedUrl = uri.AbsoluteUri;
            return true;
        }

        public static string SanitizeHeaderValue(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            StringBuilder sb = new StringBuilder(Math.Min(raw.Length, maxLen));
            for (int i = 0; i < raw.Length && sb.Length < maxLen; i++)
            {
                char c = raw[i];
                if (c >= 0x20 && c != 0x7f) sb.Append(c);
            }
            string s = sb.ToString().Trim();
            return s.Length > 0 ? s : null;
        }

        public static string DetectPlatform(string rawUrl)
        {
            Uri uri;
            if (!Uri.TryCreate((rawUrl ?? "").Trim(), UriKind.Absolute, out uri)) return "Di\u011fer";
            string host = (uri.Host ?? "").ToLowerInvariant();
            if (IsHostMatch(host, "youtube.com") || IsHostMatch(host, "youtu.be")) return "YouTube";
            if (IsHostMatch(host, "x.com") || IsHostMatch(host, "twitter.com")) return "X";
            if (IsHostMatch(host, "instagram.com")) return "Instagram";
            if (IsHostMatch(host, "tiktok.com")) return "TikTok";
            if (IsHostMatch(host, "blerp.com")) return "Blerp";
            if (IsHostMatch(host, "reddit.com") || IsHostMatch(host, "redd.it") || IsHostMatch(host, "v.redd.it")) return "Reddit";
            if (IsHostMatch(host, "soundcloud.com")) return "SoundCloud";
            if (IsHostMatch(host, "watchseries.bar")) return "Web";
            return "Di\u011fer";
        }

        public static string SanitizeFilename(string name, string fallback)
        {
            string cleaned = (name ?? "").Trim();
            cleaned = SiteSuffixRx.Replace(cleaned, "");
            cleaned = NotifPrefixRx.Replace(cleaned, "");
            cleaned = XSlashSuffixRx.Replace(cleaned, "");
            cleaned = InvalidFsCharsRx.Replace(cleaned, " ");
            cleaned = cleaned.Replace("..", " ");
            cleaned = MultiSpaceRx.Replace(cleaned, " ").Trim().TrimStart('.', ' ');
            cleaned = TrailingDotsSpacesRx.Replace(cleaned, "");
            if (cleaned.Length > 120)
            {
                int cut = 120;
                if (char.IsHighSurrogate(cleaned[cut - 1])) cut--;
                cleaned = cleaned.Substring(0, cut).TrimEnd(' ', '.');
            }
            if (string.IsNullOrEmpty(cleaned)) cleaned = string.IsNullOrEmpty(fallback) ? "medya" : fallback;
            string stem = cleaned.Split('.')[0].Trim().ToUpperInvariant();
            if (WindowsReserved.Contains(stem)) cleaned = "_" + cleaned;
            return cleaned;
        }

        public static int? NormalizeFps(object raw, string fmt)
        {
            string f = (fmt ?? "").ToLowerInvariant();
            if (f != "2160p" && f != "1440p" && f != "1080p" && f != "720p") return null;
            if (raw == null) return null;
            int val;
            if (int.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), out val) && ValidFps.Contains(val))
            {
                return val;
            }
            return null;
        }

        public static string NormalizeAudioBitrate(object raw)
        {
            string s = Convert.ToString(raw, CultureInfo.InvariantCulture) ?? "320";
            s = s.Trim();
            return ValidAudioBitrates.Contains(s) ? s : "320";
        }

        public static void NormalizeClipRange(object rawStart, object rawDuration, string format, out double? start, out double? duration)
        {
            start = null;
            duration = null;
            double maxDur = string.Equals(format, "gif", StringComparison.OrdinalIgnoreCase)
                ? AppConfig.MaxGifDurationSeconds
                : 14400.0;
            double sv;
            if (rawStart != null && double.TryParse(Convert.ToString(rawStart, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out sv))
            {
                if (!double.IsNaN(sv) && !double.IsInfinity(sv) && sv >= 0.0 && sv <= 86400.0) start = Math.Round(sv, 2);
            }
            double dv;
            if (rawDuration != null && double.TryParse(Convert.ToString(rawDuration, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out dv))
            {
                if (!double.IsNaN(dv) && !double.IsInfinity(dv) && dv >= 1.0 && dv <= maxDur) duration = Math.Round(dv, 2);
            }
        }

        public static string GenerateToken(int numBytes)
        {
            byte[] buf = new byte[numBytes];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(buf);
            }
            return Convert.ToBase64String(buf).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        public static bool FixedTimeEquals(string a, string b)
        {
            if (a == null || b == null) return false;
            byte[] ba = Encoding.UTF8.GetBytes(a);
            byte[] bb = Encoding.UTF8.GetBytes(b);
            if (ba.Length != bb.Length) return false;
            int diff = 0;
            for (int i = 0; i < ba.Length; i++) diff |= (ba[i] ^ bb[i]);
            return diff == 0;
        }

        public static bool DomainAllowedForPlatform(string cookieDomain, string platform)
        {
            string[] allowed;
            if (string.IsNullOrEmpty(platform) || !PlatformCookieDomains.TryGetValue(platform, out allowed)) return false;
            string d = (cookieDomain ?? "").TrimStart('.').ToLowerInvariant();
            for (int i = 0; i < allowed.Length; i++)
            {
                if (IsHostMatch(d, allowed[i])) return true;
            }
            return false;
        }

        private static bool HasControlOrTab(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\r' || c == '\n' || c == '\t' || c == '\0') return true;
            }
            return false;
        }

        public static List<Dictionary<string, object>> FilterPlatformCookies(IEnumerable<object> rawCookies, string platform)
        {
            List<Dictionary<string, object>> valid = new List<Dictionary<string, object>>();
            if (rawCookies == null) return valid;
            foreach (object item in rawCookies)
            {
                if (valid.Count >= AppConfig.MaxCookiesPerRequest) break;
                Dictionary<string, object> c = item as Dictionary<string, object>;
                if (c == null) continue;
                string domain = JsonUtil.GetString(c, "domain", "").Trim();
                string name = JsonUtil.GetString(c, "name", "").Trim();
                string value = JsonUtil.GetString(c, "value", "");
                string path = JsonUtil.GetString(c, "path", "/");
                if (string.IsNullOrEmpty(domain) || string.IsNullOrEmpty(name)) continue;
                if (HasControlOrTab(domain) || HasControlOrTab(name) || HasControlOrTab(value) || HasControlOrTab(path)) continue;
                if (!string.IsNullOrEmpty(platform) && !DomainAllowedForPlatform(domain, platform)) continue;
                Dictionary<string, object> clean = new Dictionary<string, object>();
                clean["domain"] = domain;
                clean["name"] = name;
                clean["value"] = value;
                clean["path"] = path;
                clean["secure"] = JsonUtil.GetBool(c, "secure", false);
                object expObj;
                clean["expirationDate"] = c.TryGetValue("expirationDate", out expObj) ? expObj : null;
                valid.Add(clean);
            }
            return valid;
        }

        public static int WriteNetscapeCookies(List<Dictionary<string, object>> cookies, string filePath)
        {
            if (cookies == null || cookies.Count == 0) return 0;
            StringBuilder sb = new StringBuilder();
            sb.Append("# Netscape HTTP Cookie File\n# Temporary single-job cookie file\n");
            foreach (Dictionary<string, object> c in cookies)
            {
                string domain = (string)c["domain"];
                string incSub = domain.StartsWith(".") ? "TRUE" : "FALSE";
                string path = (string)c["path"];
                string sec = (bool)c["secure"] ? "TRUE" : "FALSE";
                string expires = "0";
                if (c["expirationDate"] != null)
                {
                    double dv;
                    if (double.TryParse(Convert.ToString(c["expirationDate"], CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out dv)
                        && !double.IsNaN(dv) && !double.IsInfinity(dv) && dv > 0 && dv < 4102444800.0)
                    {
                        expires = ((long)dv).ToString(CultureInfo.InvariantCulture);
                    }
                }
                sb.AppendFormat("{0}\t{1}\t{2}\t{3}\t{4}\t{5}\t{6}\n", domain, incSub, path, sec, expires, c["name"], c["value"]);
            }
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
            ApplyPrivateFileAcl(filePath);
            return cookies.Count;
        }

        public static void SecureDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                FileInfo fi = new FileInfo(path);
                long len = Math.Min(fi.Length, 2 * 1024 * 1024);
                if (len > 0)
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
                    {
                        byte[] zeros = new byte[Math.Min(len, 65536)];
                        long rem = len;
                        while (rem > 0)
                        {
                            int n = (int)Math.Min(rem, zeros.Length);
                            fs.Write(zeros, 0, n);
                            rem -= n;
                        }
                        fs.Flush();
                    }
                }
            }
            catch { }
            try { File.Delete(path); } catch { }
        }

        public static bool IsAuthRelatedError(string err)
        {
            string lower = (err ?? "").ToLowerInvariant();
            for (int i = 0; i < AuthErrorMarkers.Length; i++)
            {
                if (lower.Contains(AuthErrorMarkers[i])) return true;
            }
            return false;
        }

        public static string TranslateError(string rawErr, bool triedCookies)
        {
            string msg = (rawErr ?? "").Trim();
            string lower = msg.ToLowerInvariant();
            if (lower.Contains("__hi_cancelled__") || lower.Contains("iptal edildi"))
                return "\u0130ndirme iptal edildi.";
            if (lower.Contains("does not pass filter") && lower.Contains("is_live"))
                return "Canl\u0131 yay\u0131n devam ederken indirilemez (yay\u0131n bitti\u011finde indirebilirsiniz).";
            if (lower.Contains("http error 403"))
                return "HTTP 403 eri\u015fim engeli \u2014 Ayarlar'dan 'yt-dlp G\u00fcncelle' deneyin veya taray\u0131c\u0131da siteye giri\u015f yap\u0131n.";
            if (IsAuthRelatedError(msg))
            {
                return triedCookies
                    ? "\u0130\u00e7erik i\u00e7in taray\u0131c\u0131da bu siteye giri\u015f yapm\u0131\u015f olman\u0131z gerekiyor (veya i\u00e7erik gizli/k\u0131s\u0131tl\u0131)."
                    : "Bu i\u00e7erik oturum do\u011frulamas\u0131 gerektiriyor.";
            }
            if (lower.Contains("unsupported url"))
                return "Bu ba\u011flant\u0131 desteklenmiyor veya do\u011frudan bir video sayfas\u0131 de\u011fil.";
            if (lower.Contains("video unavailable") || lower.Contains("not available"))
                return "Video mevcut de\u011fil veya silinmi\u015f/k\u0131s\u0131tlanm\u0131\u015f.";
            if (lower.Contains("ffmpeg"))
                return "FFmpeg hatas\u0131: Kurulumdan FFmpeg bile\u015fenini kontrol edin.";
            if (lower.Contains("http error 429") || lower.Contains("rate-limit"))
                return "Platform ge\u00e7ici olarak istek s\u0131n\u0131r\u0131 koydu. Birka\u00e7 dakika sonra tekrar deneyin.";
            if (lower.Contains("no video formats found") || lower.Contains("there is no video") || lower.Contains("no video could be found"))
                return "Bu ba\u011flant\u0131da indirilebilir video bulunamad\u0131.";
            if (msg.Length > 220) msg = msg.Substring(0, 220) + "...";
            return string.IsNullOrEmpty(msg) ? "Bilinmeyen indirme hatas\u0131." : msg;
        }

        public static string UniquePath(string path)
        {
            if (!File.Exists(path)) return path;
            string dir = Path.GetDirectoryName(path) ?? "";
            string stem = Path.GetFileNameWithoutExtension(path);
            string ext = Path.GetExtension(path);
            for (int i = 1; i < 10000; i++)
            {
                string cand = Path.Combine(dir, string.Format("{0} ({1}){2}", stem, i, ext));
                if (!File.Exists(cand)) return cand;
            }
            return Path.Combine(dir, stem + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext);
        }

        public static string FormatBytesRate(double bps)
        {
            if (double.IsNaN(bps) || double.IsInfinity(bps) || bps <= 0) return "";
            if (bps >= 1024 * 1024) return (bps / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB/s";
            if (bps >= 1024) return Math.Round(bps / 1024.0).ToString(CultureInfo.InvariantCulture) + " KB/s";
            return Math.Round(bps).ToString(CultureInfo.InvariantCulture) + " B/s";
        }

        public static string FormatEta(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds)) return "";
            if (seconds < 1.0) return "<1 sn";
            if (seconds > 359999.0) seconds = 359999.0;
            int s = (int)Math.Ceiling(seconds);
            if (s >= 3600) return string.Format("{0} sa {1} dk", s / 3600, (s % 3600) / 60);
            if (s >= 60) return string.Format("{0} dk {1} sn", s / 60, s % 60);
            return string.Format("{0} sn", s);
        }

        public static string BuildFormatSelector(string fmt, int? fps)
        {
            string f = (fmt ?? "720p").ToLowerInvariant();
            if (f == "mp3") return "bestaudio/best";
            if (f == "gif")
            {
                return "bestvideo[height<=720][ext=mp4][vcodec^=avc1]/"
                    + "bestvideo[height>720][width<=720][ext=mp4][vcodec^=avc1]/"
                    + "bestvideo[height<=720][ext=mp4]/"
                    + "bestvideo[height>720][width<=720]/"
                    + "best[height<=720][ext=mp4]/best[height>720][width<=720]/best[height<=720]/best";
            }
            if (f == "2160p" || f == "1440p")
            {
                int h = f == "2160p" ? 2160 : 1440;
                int minH = f == "2160p" ? 1441 : 1081;
                string portraitFilter = f == "2160p"
                    ? "[height>2160][width<=2160][width>=1441]"
                    : "[height>1440][width<=1440][width>=1081]";
                if (fps == 30)
                {
                    return string.Format(
                        "bestvideo[height<={0}][height>={1}][fps<=31]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}][fps<=31]+bestaudio/"
                        + "bestvideo{2}[fps<=31]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}[fps<=31]+bestaudio/"
                        + "bestvideo[height<={0}][height>={1}]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}]+bestaudio/"
                        + "bestvideo{2}+bestaudio[ext=m4a]/"
                        + "bestvideo{2}+bestaudio/"
                        + "bestvideo[height<={0}]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}]+bestaudio/best[height<={0}]/best",
                        h, minH, portraitFilter);
                }
                if (fps == 45 || fps == 60)
                {
                    return string.Format(
                        "bestvideo[height<={0}][height>={1}][fps<=61][fps>=45]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}][fps<=61][fps>=45]+bestaudio/"
                        + "bestvideo{2}[fps<=61][fps>=45]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}[fps<=61][fps>=45]+bestaudio/"
                        + "bestvideo[height<={0}][height>={1}]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}]+bestaudio/"
                        + "bestvideo{2}+bestaudio[ext=m4a]/"
                        + "bestvideo{2}+bestaudio/"
                        + "bestvideo[height<={0}]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}]+bestaudio/best[height<={0}]/best",
                        h, minH, portraitFilter);
                }
                return string.Format(
                    "bestvideo[height<={0}][height>={1}]+bestaudio[ext=m4a]/"
                    + "bestvideo[height<={0}][height>={1}]+bestaudio/"
                    + "bestvideo{2}+bestaudio[ext=m4a]/"
                    + "bestvideo{2}+bestaudio/"
                    + "bestvideo[height<={0}]+bestaudio[ext=m4a]/"
                    + "bestvideo[height<={0}]+bestaudio/best[height<={0}]/best",
                    h, minH, portraitFilter);
            }
            if (f == "1080p" || f == "720p" || f == "480p" || f == "360p")
            {
                int h = int.Parse(f.Substring(0, f.Length - 1), CultureInfo.InvariantCulture);
                int minH = h == 1080 ? 721 : (h == 720 ? 540 : (h == 480 ? 361 : 1));
                string pf = string.Format("[height>{0}][width<={0}][width>={1}]", h, minH);
                if (fps == 30)
                {
                    return string.Format(
                        "bestvideo[height<={0}][height>={1}][fps<=31][ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}[fps<=31][ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}][fps<=31][ext=mp4]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}[fps<=31][ext=mp4]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}][fps<=31]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}[fps<=31]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}][fps<=31]+bestaudio/"
                        + "bestvideo{2}[fps<=31]+bestaudio/"
                        + "bestvideo[height<={0}][height>={1}][ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}[ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}]+bestaudio/best{2}/best[height<={0}]/best",
                        h, minH, pf);
                }
                if (fps == 45 || fps == 60)
                {
                    return string.Format(
                        "bestvideo[height<={0}][height>={1}][fps<=61][fps>=45][ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}[fps<=61][fps>=45][ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}][fps<=61][fps>=45]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}[fps<=61][fps>=45]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}][fps<=61][fps>=45]+bestaudio/"
                        + "bestvideo{2}[fps<=61][fps>=45]+bestaudio/"
                        + "bestvideo[height<={0}][height>={1}][ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}[ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}][height>={1}]+bestaudio[ext=m4a]/"
                        + "bestvideo{2}+bestaudio[ext=m4a]/"
                        + "bestvideo[height<={0}]+bestaudio/best{2}/best[height<={0}]/best",
                        h, minH, pf);
                }
                return string.Format(
                    "bestvideo[height<={0}][height>={1}][ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                    + "bestvideo{2}[ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                    + "bestvideo[height<={0}][height>={1}][ext=mp4]+bestaudio[ext=m4a]/"
                    + "bestvideo{2}[ext=mp4]+bestaudio[ext=m4a]/"
                    + "bestvideo[height<={0}][height>={1}]+bestaudio[ext=m4a]/"
                    + "bestvideo{2}+bestaudio[ext=m4a]/"
                    + "bestvideo[height<={0}][height>={1}]+bestaudio/"
                    + "bestvideo{2}+bestaudio/"
                    + "bestvideo[height<={0}]+bestaudio/best{2}/best[height<={0}]/best",
                    h, minH, pf);
            }
            return "bestvideo[height>1080]+bestaudio[ext=m4a]/"
                + "bestvideo[height>1080]+bestaudio/"
                + "bestvideo[ext=mp4][vcodec^=avc1]+bestaudio[ext=m4a]/"
                + "bestvideo[ext=mp4]+bestaudio[ext=m4a]/bestvideo+bestaudio/best";
        }
    }
}
