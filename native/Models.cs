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
    internal static class AppConfig
    {
        public const string AppVersion = "2.6.1";
        public const string GitHubRepo = "mehmettasdmir/hizli-indirici";
        public const string GitHubLatestReleaseUrl = "https://api.github.com/repos/mehmettasdmir/hizli-indirici/releases/latest";
        public const string Host = "127.0.0.1";
        public const int DefaultPort = 17890;
        public static int Port = DefaultPort;
        public const string ClientHeaderValue = "hizli-indirici";
        public const string AllowedExtensionId = "oegdipinjjlamaaefnaiinbdbdiiieoo";
        public const string AllowedExtensionOrigin = "chrome-extension://" + AllowedExtensionId;
        public const string RegRunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RegValueName = "HizliIndirici";

        public const int MaxConcurrentDownloads = 2;
        public const int MaxQueuedJobs = 30;
        public const int MaxCookiesPerRequest = 400;
        public const int MaxBodyBytes = 2 * 1024 * 1024;
        public const long MaxDownloadBinaryBytes = 250L * 1024 * 1024;
        public const long MaxLogBytes = 1024 * 1024;
        public const double NeedsCookiesTimeoutSeconds = 90.0;
        public const double StaleTempAgeSeconds = 1800.0;
        public const long DiscordTargetBytes = 9856614;
        public const double MaxGifDurationSeconds = 20.0;

        public const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
        public const string FfmpegZipUrl = "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip";
        public const string DenoZipUrl = "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip";

        public static string InstallDir
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) local = Path.GetTempPath();
                return Path.Combine(local, "HizliIndirici");
            }
        }

        public static string InstalledExePath { get { return Path.Combine(InstallDir, "HizliIndirici.exe"); } }
        public static string PendingUpdateExePath { get { return Path.Combine(InstallDir, "HizliIndirici_update.exe"); } }
        public static string ExtensionDir { get { return Path.Combine(InstallDir, "extension"); } }
        public static string ExtensionFirefoxDir { get { return Path.Combine(InstallDir, "extension-firefox"); } }
        public static string FirefoxXpiPath { get { return Path.Combine(InstallDir, "HizliIndirici-firefox.xpi"); } }
        public static string BinDir { get { return Path.Combine(InstallDir, "bin"); } }

        public static string TempDir
        {
            get
            {
                return Port == DefaultPort
                    ? Path.Combine(InstallDir, "tmp")
                    : Path.Combine(InstallDir, "tmp_" + Port.ToString(CultureInfo.InvariantCulture));
            }
        }

        public static string ConfigPath { get { return Path.Combine(InstallDir, "config.json"); } }

        public static string PidPath
        {
            get
            {
                return Port == DefaultPort
                    ? Path.Combine(InstallDir, "service.pid")
                    : Path.Combine(InstallDir, "service_" + Port.ToString(CultureInfo.InvariantCulture) + ".pid");
            }
        }

        public static string LogPath { get { return Path.Combine(InstallDir, "service.log"); } }

        private static readonly Guid FolderIdDownloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

        public static string DefaultDownloadsDir
        {
            get
            {
                try
                {
                    Guid g = FolderIdDownloads;
                    IntPtr ptr;
                    if (SHGetKnownFolderPath(ref g, 0, IntPtr.Zero, out ptr) == 0 && ptr != IntPtr.Zero)
                    {
                        try
                        {
                            string known = Marshal.PtrToStringUni(ptr);
                            if (!string.IsNullOrEmpty(known) && Directory.Exists(known)) return known;
                        }
                        finally
                        {
                            Marshal.FreeCoTaskMem(ptr);
                        }
                    }
                }
                catch { }
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string dl = Path.Combine(home, "Downloads");
                return Directory.Exists(dl) ? dl : home;
            }
        }
    }

    internal static class JsonUtil
    {
        public static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 8 * 1024 * 1024;
            return ser;
        }

        public static string Serialize(object obj)
        {
            return CreateSerializer().Serialize(obj);
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, object>();
            object parsed = CreateSerializer().DeserializeObject(json);
            Dictionary<string, object> dict = parsed as Dictionary<string, object>;
            if (dict == null) throw new FormatException("Gecersiz JSON govdesi.");
            return dict;
        }

        public static string GetString(Dictionary<string, object> dict, string key, string fallback)
        {
            object val;
            if (dict == null || !dict.TryGetValue(key, out val) || val == null) return fallback;
            return Convert.ToString(val, CultureInfo.InvariantCulture) ?? fallback;
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            object val;
            if (dict == null || !dict.TryGetValue(key, out val) || val == null) return fallback;
            if (val is bool) return (bool)val;
            bool parsed;
            if (bool.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), out parsed)) return parsed;
            return fallback;
        }
    }

    internal static class ConfigStore
    {
        private static readonly object Sync = new object();

        public static Dictionary<string, object> Load()
        {
            lock (Sync)
            {
                try
                {
                    if (File.Exists(AppConfig.ConfigPath))
                    {
                        string text = File.ReadAllText(AppConfig.ConfigPath, Encoding.UTF8);
                        return JsonUtil.DeserializeDict(text);
                    }
                }
                catch { }
                Dictionary<string, object> def = new Dictionary<string, object>();
                def["last_save_dir"] = AppConfig.DefaultDownloadsDir;
                def["audio_bitrate"] = "320";
                def["update_manifest_url"] = "";
                return def;
            }
        }

        public static void Save(Dictionary<string, object> cfg)
        {
            lock (Sync)
            {
                try
                {
                    Directory.CreateDirectory(AppConfig.InstallDir);
                    string json = JsonUtil.Serialize(cfg);
                    Encoding utf8NoBom = new UTF8Encoding(false);
                    string tmp = AppConfig.ConfigPath + ".tmp";
                    try
                    {
                        File.WriteAllText(tmp, json, utf8NoBom);
                        if (File.Exists(AppConfig.ConfigPath))
                            File.Replace(tmp, AppConfig.ConfigPath, null);
                        else
                            File.Move(tmp, AppConfig.ConfigPath);
                    }
                    catch
                    {
                        File.WriteAllText(AppConfig.ConfigPath, json, utf8NoBom);
                        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    }
                }
                catch { }
            }
        }
    }

    internal sealed class Job
    {
        public string Id;
        public string Url;
        public string Platform;
        public string Format;
        public string Title;
        public string SaveMode;
        public int? Fps;
        public string AudioBitrate;
        public bool DiscordLimit;
        public double? ClipStart;
        public double? ClipDuration;
        public string OutputPath;
        public string Filename;
        public string Status;
        public double Progress;
        public string Speed;
        public string Eta;
        public string Error;
        public bool CookieRetried;
        public DateTime CreatedAt;
        public DateTime UpdatedAt;
        public string ReadyFile;
        public string DownloadToken;
        public string Referer;
        public string OriginHeader;
        public string UserAgent;
        public string ImageUrl;
        public string AudioBlobId;
        public string ImageBlobId;
        public string SubtitleMode;
        public string SubtitleLang;
        public volatile bool CancelRequested;
        public System.Diagnostics.Process RunningProcess;

        public Dictionary<string, object> ToPublicDict()
        {
            bool hasReady = Status == "ready" && !string.IsNullOrEmpty(ReadyFile) && File.Exists(ReadyFile);
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = Id;
            d["url"] = Url;
            d["platform"] = Platform;
            d["format"] = Format;
            d["title"] = Title;
            d["save_mode"] = SaveMode;
            d["fps"] = Fps;
            d["audio_bitrate"] = AudioBitrate;
            d["discord_limit"] = DiscordLimit;
            d["subtitle_mode"] = SubtitleMode ?? "off";
            d["subtitle_lang"] = SubtitleLang ?? "tr";
            d["output_path"] = OutputPath;
            d["filename"] = Filename;
            d["status"] = Status;
            d["progress"] = Progress;
            d["speed"] = Speed ?? "";
            d["eta"] = Eta ?? "";
            d["error"] = Error;
            d["cookie_retried"] = CookieRetried;
            d["has_ready_file"] = hasReady;
            if (Status == "ready" && hasReady && !string.IsNullOrEmpty(DownloadToken))
            {
                d["download_token"] = DownloadToken;
            }
            return d;
        }
    }

    internal static class ToolLocator
    {
        public static string FindTool(string baseName)
        {
            string exe = baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? baseName : baseName + ".exe";

            string appBin = Path.Combine(AppConfig.BinDir, exe);
            if (File.Exists(appBin)) return appBin;

            try
            {
                string exeDir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                if (!string.IsNullOrEmpty(exeDir))
                {
                    string localBin = Path.Combine(exeDir, "bin", exe);
                    if (File.Exists(localBin)) return localBin;
                }
            }
            catch { }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathEnv.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    string cleaned = dir.Trim().Trim('"');
                    if (string.IsNullOrEmpty(cleaned)) continue;
                    string cand = Path.Combine(cleaned, exe);
                    if (File.Exists(cand)) return cand;
                }
                catch { }
            }

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localApp))
            {
                string winget = Path.Combine(localApp, "Microsoft", "WinGet", "Links", exe);
                if (File.Exists(winget)) return winget;
            }

            return null;
        }
    }

    internal static class ServiceLogger
    {
        private static readonly object LogLock = new object();

        public static void Write(string line)
        {
            lock (LogLock)
            {
                try
                {
                    Directory.CreateDirectory(AppConfig.InstallDir);
                    if (File.Exists(AppConfig.LogPath))
                    {
                        FileInfo fi = new FileInfo(AppConfig.LogPath);
                        if (fi.Length > AppConfig.MaxLogBytes)
                        {
                            File.WriteAllText(AppConfig.LogPath, "", Encoding.UTF8);
                        }
                    }
                    string entry = string.Format("[{0}] {1}{2}", DateTime.Now.ToString("HH:mm:ss"), line, Environment.NewLine);
                    File.AppendAllText(AppConfig.LogPath, entry, Encoding.UTF8);
                }
                catch { }
            }
        }
    }
}
