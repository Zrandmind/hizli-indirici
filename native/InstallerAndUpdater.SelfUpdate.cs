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
        public static bool InstallOrUpdate(Action<string, int> progress, out string summary)
        {
            Directory.CreateDirectory(AppConfig.InstallDir);
            Directory.CreateDirectory(AppConfig.BinDir);
            SecurityUtils.EnsurePrivateDirectory(AppConfig.TempDir);

            if (progress != null) progress("Eski arka plan servisi durduruluyor...", 5);
            if (!StopService())
            {
                summary = "Eski arka plan servisi durdurulamad\u0131. G\u00f6rev Y\u00f6neticisinden kapat\u0131p tekrar deneyin.";
                return false;
            }

            string selfPath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
            string installedPath = Path.GetFullPath(AppConfig.InstalledExePath);
            if (!string.Equals(selfPath, installedPath, StringComparison.OrdinalIgnoreCase))
            {
                if (progress != null) progress("Uygulama sabit klas\u00f6re kopyalan\u0131yor...", 12);
                string stagedExe = installedPath + ".new";
                try
                {
                    File.Copy(selfPath, stagedExe, true);
                    for (int attempt = 0; attempt < 12; attempt++)
                    {
                        try
                        {
                            ReplaceFileAtomic(stagedExe, installedPath);
                            stagedExe = null;
                            break;
                        }
                        catch
                        {
                            if (attempt == 11) throw;
                            Thread.Sleep(250);
                        }
                    }
                }
                finally
                {
                    if (stagedExe != null && File.Exists(stagedExe)) try { File.Delete(stagedExe); } catch { }
                }
            }
            RemoveZoneIdentifier(installedPath);

            if (progress != null) progress("Eklenti dosyalar\u0131 g\u00fcncelleniyor...", 18);
            ExtractEmbeddedExtension(delegate(string m) { if (progress != null) progress(m, 20); });

            bool hasYtDlp = false;
            bool hasFfmpeg = false;
            bool hasJs = false;
            List<string> warnings = new List<string>();

            try { hasYtDlp = EnsureYtDlp(progress); }
            catch (Exception ex) { warnings.Add("yt-dlp: " + ex.Message); }

            try { hasFfmpeg = EnsureFfmpeg(progress); }
            catch (Exception ex) { warnings.Add("FFmpeg: " + ex.Message); }

            try { hasJs = EnsureJsRuntime(progress); }
            catch (Exception ex) { warnings.Add("Deno: " + ex.Message); }

            if (progress != null) progress("Windows otomatik ba\u015flatma ayarlan\u0131yor...", 90);
            RegisterAutostart(installedPath);

            if (progress != null) progress("Arka plan servisi ba\u015flat\u0131l\u0131yor...", 95);
            bool started = StartInstalledService(true);
            if (!started)
            {
                summary = "Servis ba\u015flat\u0131lamad\u0131. service.log dosyas\u0131n\u0131 kontrol edin.";
                return false;
            }

            if (progress != null) progress("Tamamland\u0131!", 100);
            if (!hasYtDlp && !warnings.Exists(delegate(string w) { return w.StartsWith("yt-dlp:", StringComparison.OrdinalIgnoreCase); })) warnings.Add("yt-dlp indirilemedi");
            if (!hasFfmpeg && !warnings.Exists(delegate(string w) { return w.StartsWith("FFmpeg:", StringComparison.OrdinalIgnoreCase); })) warnings.Add("FFmpeg indirilemedi");
            if (!hasJs && !warnings.Exists(delegate(string w) { return w.StartsWith("Deno:", StringComparison.OrdinalIgnoreCase); })) warnings.Add("Deno indirilemedi");
            if (warnings.Count > 0 || !hasYtDlp || !hasFfmpeg || !hasJs)
            {
                summary = "Servis ba\u015flat\u0131ld\u0131 ama baz\u0131 ara\u00e7lar inemedi: " + string.Join("; ", warnings);
                return true;
            }
            summary = "Kurulum/G\u00fcncelleme tamamland\u0131! Arka planda sessizce \u00e7al\u0131\u015f\u0131yor. Taray\u0131c\u0131da chrome://extensions \u2192 Yenile (\u21bb) veya 'extension' klas\u00f6r\u00fcn\u00fc y\u00fckle.";
            return true;
        }

        public static int CompareVersions(string a, string b)
        {
            string sa = (a ?? "").Trim().TrimStart('v', 'V');
            string sb = (b ?? "").Trim().TrimStart('v', 'V');
            int dashA = sa.IndexOf('-'); if (dashA >= 0) sa = sa.Substring(0, dashA);
            int dashB = sb.IndexOf('-'); if (dashB >= 0) sb = sb.Substring(0, dashB);
            string[] pa = sa.Split('.');
            string[] pb = sb.Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                int va = 0, vb = 0;
                if (i < pa.Length) int.TryParse(pa[i], out va);
                if (i < pb.Length) int.TryParse(pb[i], out vb);
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }

        public static Dictionary<string, object> CheckGitHubAppUpdate(bool force)
        {
            lock (UpdateCheckLock)
            {
                if (!force && _cachedUpdateCheck != null && (DateTime.UtcNow - _cachedUpdateCheckUtc).TotalMinutes < 10.0)
                {
                    return new Dictionary<string, object>(_cachedUpdateCheck);
                }
            }

            Dictionary<string, object> result = new Dictionary<string, object>();
            result["ok"] = false;
            result["current_version"] = AppConfig.AppVersion;
            result["latest_version"] = AppConfig.AppVersion;
            result["update_available"] = false;
            result["download_url"] = "";
            result["release_url"] = "https://github.com/" + AppConfig.GitHubRepo + "/releases";

            try
            {
                ConfigureTls();
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(AppConfig.GitHubLatestReleaseUrl);
                req.Method = "GET";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.UserAgent = "HizliIndirici/" + AppConfig.AppVersion;
                req.Accept = "application/vnd.github+json";

                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    json = sr.ReadToEnd();
                }

                Dictionary<string, object> data = JsonUtil.DeserializeDict(json);
                string tag = JsonUtil.GetString(data, "tag_name", "").Trim();
                string latestVer = tag.TrimStart('v', 'V');
                string htmlUrl = JsonUtil.GetString(data, "html_url", "");
                string dlUrl = "";

                object assetsObj;
                if (data.TryGetValue("assets", out assetsObj) && assetsObj is IEnumerable<object>)
                {
                    string expectedPrefix = "https://github.com/" + AppConfig.GitHubRepo + "/releases/download/";
                    foreach (object item in (IEnumerable<object>)assetsObj)
                    {
                        Dictionary<string, object> asset = item as Dictionary<string, object>;
                        if (asset == null) continue;
                        string name = JsonUtil.GetString(asset, "name", "");
                        string url = JsonUtil.GetString(asset, "browser_download_url", "");
                        if (string.Equals(name, "HizliIndirici.exe", StringComparison.OrdinalIgnoreCase)
                            && url.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            dlUrl = url;
                            break;
                        }
                    }
                }

                bool avail = !string.IsNullOrEmpty(latestVer)
                    && !string.IsNullOrEmpty(dlUrl)
                    && CompareVersions(latestVer, AppConfig.AppVersion) > 0;

                result["ok"] = true;
                result["latest_version"] = string.IsNullOrEmpty(latestVer) ? AppConfig.AppVersion : latestVer;
                result["update_available"] = avail;
                result["download_url"] = dlUrl;
                if (!string.IsNullOrEmpty(htmlUrl)) result["release_url"] = htmlUrl;

                lock (UpdateCheckLock)
                {
                    _cachedUpdateCheck = new Dictionary<string, object>(result);
                    _cachedUpdateCheckUtc = DateTime.UtcNow;
                }
            }
            catch (Exception ex)
            {
                result["error"] = ex.Message;
            }
            return result;
        }

        public static bool DownloadAndTriggerAppUpdate(out string message, out string latestVersion)
        {
            latestVersion = AppConfig.AppVersion;
            Dictionary<string, object> info = CheckGitHubAppUpdate(true);
            bool okCheck = info.ContainsKey("ok") && (bool)info["ok"];
            if (!okCheck)
            {
                message = "GitHub g\u00fcncelleme kontrol\u00fc ba\u015far\u0131s\u0131z oldu.";
                return false;
            }
            latestVersion = JsonUtil.GetString(info, "latest_version", AppConfig.AppVersion);
            bool avail = info.ContainsKey("update_available") && (bool)info["update_available"];
            string dlUrl = JsonUtil.GetString(info, "download_url", "");
            if (!avail || string.IsNullOrEmpty(dlUrl))
            {
                message = "Uygulama zaten g\u00fcncel (v" + AppConfig.AppVersion + ").";
                return false;
            }

            string tmp = null;
            try
            {
                Directory.CreateDirectory(AppConfig.InstallDir);
                tmp = DownloadHttpsToTempFile(dlUrl, "HizliIndirici v" + latestVersion + " indiriliyor", null, AppConfig.InstallDir);
                FileInfo fi = new FileInfo(tmp);
                if (!fi.Exists || fi.Length < 50 * 1024 || fi.Length > 10 * 1024 * 1024)
                {
                    throw new InvalidOperationException("\u0130ndirilen dosya boyutu ge\u00e7ersiz.");
                }
                byte[] magic = new byte[2];
                using (FileStream fs = File.OpenRead(tmp))
                {
                    if (fs.Read(magic, 0, 2) != 2 || magic[0] != 0x4D || magic[1] != 0x5A)
                    {
                        throw new InvalidOperationException("\u0130ndirilen dosya ge\u00e7erli bir Windows uygulamas\u0131 de\u011fil.");
                    }
                }

                string pending = AppConfig.PendingUpdateExePath;
                if (File.Exists(pending)) File.Delete(pending);
                File.Move(tmp, pending);
                tmp = null;

                string updArgs = AppConfig.Port == AppConfig.DefaultPort
                    ? "--apply-update"
                    : string.Format("--port {0} --apply-update", AppConfig.Port);
                ProcessStartInfo psi = new ProcessStartInfo(pending, updArgs);
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.WorkingDirectory = AppConfig.InstallDir;
                using (Process p = Process.Start(psi)) { }

                message = "v" + latestVersion + " indirildi, g\u00fcncelleniyor...";
                return true;
            }
            catch (Exception ex)
            {
                message = "G\u00fcncelleme hatas\u0131: " + ex.Message;
                return false;
            }
            finally
            {
                if (!string.IsNullOrEmpty(tmp) && File.Exists(tmp))
                {
                    try { File.Delete(tmp); } catch { }
                }
            }
        }

        public static bool ApplyPendingSelfUpdate()
        {
            try
            {
                Thread.Sleep(700);
                if (!StopService())
                {
                    ServiceLogger.Write("ApplyPendingSelfUpdate: eski servis durdurulamadi.");
                    return false;
                }
                Directory.CreateDirectory(AppConfig.InstallDir);
                string selfPath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                string targetExe = Path.GetFullPath(AppConfig.InstalledExePath);

                if (!string.Equals(selfPath, targetExe, StringComparison.OrdinalIgnoreCase))
                {
                    bool copied = false;
                    string lastCopyErr = null;
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        try
                        {
                            File.Copy(selfPath, targetExe, true);
                            copied = true;
                            break;
                        }
                        catch (Exception copyEx)
                        {
                            lastCopyErr = copyEx.Message;
                            try
                            {
                                string oldExe = targetExe + ".old";
                                if (File.Exists(oldExe))
                                {
                                    try { File.Delete(oldExe); } catch { }
                                }
                                if (File.Exists(targetExe) && !File.Exists(oldExe))
                                {
                                    File.Move(targetExe, oldExe);
                                    try
                                    {
                                        File.Copy(selfPath, targetExe, true);
                                        copied = true;
                                        break;
                                    }
                                    catch
                                    {
                                        try { if (!File.Exists(targetExe) && File.Exists(oldExe)) File.Move(oldExe, targetExe); } catch { }
                                    }
                                }
                            }
                            catch { }
                            Thread.Sleep(350);
                        }
                    }
                    if (!copied)
                    {
                        ServiceLogger.Write("ApplyPendingSelfUpdate: kopyalama basarisiz: " + (lastCopyErr ?? "bilinmiyor"));
                        return false;
                    }
                }
                RemoveZoneIdentifier(targetExe);

                ExtractEmbeddedExtension(null);
                RegisterAutostart(targetExe);
                bool started = StartInstalledService(true);
                if (!started)
                {
                    ServiceLogger.Write("ApplyPendingSelfUpdate: yeni servis baslatilamadi.");
                }
                return started;
            }
            catch (Exception ex)
            {
                ServiceLogger.Write("ApplyPendingSelfUpdate error: " + ex.Message);
                return false;
            }
        }

        public static bool IsRunningInsideInstallDir()
        {
            string selfPath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
            string installRoot = Path.GetFullPath(AppConfig.InstallDir);
            return selfPath.StartsWith(installRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        public static void ScheduleSelfDeleteAfterExit()
        {
            try
            {
                string installRoot = Path.GetFullPath(AppConfig.InstallDir);
                string cmdExe = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                ProcessStartInfo psi = new ProcessStartInfo(
                    cmdExe,
                    "/d /v:off /c for /l %i in (1,1,15) do (ping -n 2 127.0.0.1 >nul & rmdir /s /q \"%HI_DEL_DIR%\" 2>nul & if not exist \"%HI_DEL_DIR%\" exit /b 0)");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = Path.GetTempPath();
                psi.EnvironmentVariables["HI_DEL_DIR"] = installRoot;
                using (Process p = Process.Start(psi)) { }
            }
            catch { }
        }

        public static bool UninstallAll(out string summary)
        {
            bool stopped = StopService();
            UnregisterAutostart();
            if (!stopped)
            {
                summary = "Arka plan servisi durdurulamad\u0131. G\u00f6rev Y\u00f6neticisinden HizliIndirici.exe'yi kapat\u0131p tekrar deneyin.";
                return false;
            }

            string installRoot = Path.GetFullPath(AppConfig.InstallDir);
            bool runningInsideInstallDir = IsRunningInsideInstallDir();

            if (!runningInsideInstallDir)
            {
                if (Directory.Exists(installRoot))
                {
                    bool deleted = false;
                    for (int attempt = 0; attempt < 6; attempt++)
                    {
                        try
                        {
                            Directory.Delete(installRoot, true);
                            deleted = true;
                            break;
                        }
                        catch
                        {
                            Thread.Sleep(250);
                        }
                    }
                    if (!deleted && Directory.Exists(installRoot))
                    {
                        summary = "Servis durduruldu ancak kurulum klas\u00f6r\u00fc baz\u0131 a\u00e7\u0131k dosyalar y\u00fcz\u00fcnden tam silinemedi: " + installRoot;
                        return false;
                    }
                }
            }
            else
            {
                string[] subDirs = new[] { AppConfig.ExtensionDir, AppConfig.ExtensionFirefoxDir, AppConfig.BinDir, AppConfig.TempDir };
                foreach (string sd in subDirs)
                {
                    try { if (Directory.Exists(sd)) Directory.Delete(sd, true); } catch { }
                }
                string[] subFiles = new[] { AppConfig.ConfigPath, AppConfig.LogPath, AppConfig.PidPath, AppConfig.FirefoxXpiPath, AppConfig.PendingUpdateExePath, AppConfig.InstalledExePath + ".old" };
                foreach (string sf in subFiles)
                {
                    try { if (File.Exists(sf)) File.Delete(sf); } catch { }
                }
            }

            summary = "Arka plan servisi durduruldu, otomatik ba\u015flatma ve kurulum dosyalar\u0131 temizlendi. Taray\u0131c\u0131dan eklentiyi kald\u0131rabilirsin.";
            return true;
        }
    }
}
