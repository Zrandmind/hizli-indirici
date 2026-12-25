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
    internal sealed class BrowserInfo
    {
        public string Name;
        public string ExePath;
        public string ExtensionsUrl;
        public override string ToString() { return Name; }
    }

    internal static class InstallerAndUpdater
    {
        private static string FindAppPathRegistry(string exeName)
        {
            string subKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exeName;
            RegistryKey[] roots = new[] { Registry.CurrentUser, Registry.LocalMachine };
            foreach (RegistryKey root in roots)
            {
                try
                {
                    using (RegistryKey key = root.OpenSubKey(subKey, false))
                    {
                        if (key == null) continue;
                        object val = key.GetValue(null);
                        if (val != null)
                        {
                            string p = Environment.ExpandEnvironmentVariables(val.ToString().Trim().Trim('"'));
                            if (File.Exists(p)) return p;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        private static void TryAddBrowser(List<BrowserInfo> list, HashSet<string> seenPaths, string name, string extUrl, string regExe, string[] candidates)
        {
            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c))
                {
                    string norm = Path.GetFullPath(c);
                    if (seenPaths.Add(norm))
                    {
                        list.Add(new BrowserInfo { Name = name, ExePath = norm, ExtensionsUrl = extUrl });
                    }
                    return;
                }
            }
            if (!string.IsNullOrEmpty(regExe))
            {
                string regPath = FindAppPathRegistry(regExe);
                if (!string.IsNullOrEmpty(regPath))
                {
                    string norm = Path.GetFullPath(regPath);
                    if (seenPaths.Add(norm))
                    {
                        list.Add(new BrowserInfo { Name = name, ExePath = norm, ExtensionsUrl = extUrl });
                    }
                }
            }
        }

        public static List<BrowserInfo> DetectChromiumBrowsers()
        {
            List<BrowserInfo> found = new List<BrowserInfo>();
            HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) ?? "";
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) ?? "";
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) ?? "";

            TryAddBrowser(found, seenPaths, "Helium", "chrome://extensions", "helium.exe", new[]
            {
                Path.Combine(local, "imput", "Helium", "Application", "helium.exe"),
                Path.Combine(local, "Helium", "Application", "helium.exe"),
                Path.Combine(pf, "Helium", "Application", "helium.exe"),
                Path.Combine(local, "Programs", "Helium", "helium.exe")
            });

            TryAddBrowser(found, seenPaths, "Google Chrome", "chrome://extensions", "chrome.exe", new[]
            {
                Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(pf86, "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(local, "Google", "Chrome", "Application", "chrome.exe")
            });

            TryAddBrowser(found, seenPaths, "Brave", "brave://extensions", "brave.exe", new[]
            {
                Path.Combine(pf, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                Path.Combine(pf86, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                Path.Combine(local, "BraveSoftware", "Brave-Browser", "Application", "brave.exe")
            });

            TryAddBrowser(found, seenPaths, "Microsoft Edge", "edge://extensions", "msedge.exe", new[]
            {
                Path.Combine(pf86, "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(pf, "Microsoft", "Edge", "Application", "msedge.exe")
            });

            TryAddBrowser(found, seenPaths, "Opera GX", "opera://extensions", null, new[]
            {
                Path.Combine(local, "Programs", "Opera GX", "opera.exe"),
                Path.Combine(local, "Programs", "Opera GX", "launcher.exe")
            });

            TryAddBrowser(found, seenPaths, "Opera", "opera://extensions", "opera.exe", new[]
            {
                Path.Combine(local, "Programs", "Opera", "opera.exe"),
                Path.Combine(pf, "Opera", "opera.exe")
            });

            TryAddBrowser(found, seenPaths, "Vivaldi", "vivaldi://extensions", "vivaldi.exe", new[]
            {
                Path.Combine(local, "Vivaldi", "Application", "vivaldi.exe"),
                Path.Combine(pf, "Vivaldi", "Application", "vivaldi.exe")
            });

            TryAddBrowser(found, seenPaths, "Chromium", "chrome://extensions", null, new[]
            {
                Path.Combine(local, "Chromium", "Application", "chrome.exe")
            });

            return found;
        }

        public static bool OpenExtensionFolderSelected()
        {
            if (!Directory.Exists(AppConfig.ExtensionDir)) return false;
            try
            {
                LocalApiServer.RevealInExplorer(Path.GetFullPath(AppConfig.ExtensionDir));
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool LaunchBrowser(BrowserInfo browser)
        {
            if (browser == null || string.IsNullOrEmpty(browser.ExePath) || !File.Exists(browser.ExePath)) return false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(browser.ExePath);
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi)) { }
                return true;
            }
            catch
            {
                return false;
            }
        }
        public static void ConfigureTls()
        {
            try
            {
                // Stick to TLS 1.2 on .NET Framework 4.8 (forcing Tls13=12288 can break Schannel on older Win10 builds)
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public static Dictionary<string, object> QueryHealth(int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(string.Format("http://{0}:{1}/api/health", AppConfig.Host, AppConfig.Port));
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.Headers["X-App-Client"] = AppConfig.ClientHeaderValue;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode != 200) return null;
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        Dictionary<string, object> d = JsonUtil.DeserializeDict(sr.ReadToEnd());
                        if (JsonUtil.GetBool(d, "ok", false) && JsonUtil.GetString(d, "service", "") == "hizli-indirici")
                        {
                            return d;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        public static bool IsServiceHealthy(int timeoutMs)
        {
            return QueryHealth(timeoutMs) != null;
        }

        public static string GetInstalledExtensionVersion()
        {
            try
            {
                string mpath = Path.Combine(AppConfig.ExtensionDir, "manifest.json");
                if (!File.Exists(mpath)) return null;
                Dictionary<string, object> d = JsonUtil.DeserializeDict(File.ReadAllText(mpath, Encoding.UTF8));
                return JsonUtil.GetString(d, "version", null);
            }
            catch
            {
                return null;
            }
        }

        public static bool IsAutostartRegistered()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppConfig.RegRunPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(AppConfig.RegValueName);
                    string s = val != null ? val.ToString() : "";
                    return !string.IsNullOrWhiteSpace(s)
                        && s.IndexOf("--service", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static void RegisterAutostart(string exePath)
        {
            string cmd = string.Format("\"{0}\" --service", exePath);
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(AppConfig.RegRunPath))
            {
                if (key != null) key.SetValue(AppConfig.RegValueName, cmd, RegistryValueKind.String);
            }
        }

        public static void UnregisterAutostart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppConfig.RegRunPath, true))
                {
                    if (key != null) key.DeleteValue(AppConfig.RegValueName, false);
                }
            }
            catch { }
        }

        private static bool RequestGracefulShutdown()
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(string.Format("http://{0}:{1}/api/shutdown", AppConfig.Host, AppConfig.Port));
                req.Method = "POST";
                req.Timeout = 2000;
                req.ReadWriteTimeout = 2000;
                req.ContentType = "application/json";
                req.Headers["X-App-Client"] = AppConfig.ClientHeaderValue;
                byte[] body = Encoding.UTF8.GetBytes("{}");
                req.ContentLength = body.Length;
                using (Stream rs = req.GetRequestStream()) rs.Write(body, 0, body.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    return (int)resp.StatusCode == 200;
                }
            }
            catch
            {
                return false;
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteFileW(string lpFileName);

        public static void RemoveZoneIdentifier(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return;
            try
            {
                // Strip browser Mark-of-the-Web (Zone.Identifier ADS) so Windows doesn't show
                // "Open File - Security Warning" on every startup for the installed EXE.
                DeleteFileW(filePath + ":Zone.Identifier");
            }
            catch { }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        private static bool IsOwnServicePid(int pid)
        {
            if (pid <= 0 || pid == Process.GetCurrentProcess().Id) return false;
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return false;
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                uint len = (uint)sb.Capacity;
                if (!QueryFullProcessImageNameW(h, 0, sb, ref len)) return false;
                string name = Path.GetFileName(sb.ToString()).ToLowerInvariant();
                return name == "hizliindirici.exe" || name == "pythonw.exe" || name == "python.exe";
            }
            finally
            {
                CloseHandle(h);
            }
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int tableClass, uint reserved);

        private static int FindLoopbackListenerPid(int port)
        {
            const int AF_INET = 2;
            const int TCP_TABLE_OWNER_PID_LISTENER = 3;
            const uint ERROR_INSUFFICIENT_BUFFER = 122;
            const int rowSize = 24; // 6 DWORDs: state, localAddr, localPort, remoteAddr, remotePort, owningPid

            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, true, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0);
            if (size <= 0) return 0;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    uint rc = GetExtendedTcpTable(buf, ref size, true, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0);
                    if (rc == ERROR_INSUFFICIENT_BUFFER)
                    {
                        continue;
                    }
                    if (rc != 0)
                    {
                        return 0;
                    }
                    if (size < 4) return 0;
                    int count = Marshal.ReadInt32(buf);
                    if (count <= 0 || 4L + (long)count * rowSize > size) return 0;

                    IntPtr rowPtr = IntPtr.Add(buf, 4);
                    for (int i = 0; i < count; i++)
                    {
                        uint localAddr = (uint)Marshal.ReadInt32(rowPtr, 4);
                        uint rawPort = (uint)Marshal.ReadInt32(rowPtr, 8);
                        int rowPort = (int)(((rawPort & 0xFF) << 8) | ((rawPort & 0xFF00) >> 8));
                        int owningPid = Marshal.ReadInt32(rowPtr, 20);
                        // 127.0.0.1 in network byte order is 0x0100007F (little-endian host)
                        if (rowPort == port && (localAddr == 0x0100007Fu || localAddr == 0u))
                        {
                            return owningPid;
                        }
                        rowPtr = IntPtr.Add(rowPtr, rowSize);
                    }
                    return 0;
                }
                catch
                {
                    return 0;
                }
                finally
                {
                    Marshal.FreeHGlobal(buf);
                }
            }
            return 0;
        }

        private static void KillVerifiedPid(int pid)
        {
            if (!IsOwnServicePid(pid)) return;
            try
            {
                string taskkill = Path.Combine(Environment.SystemDirectory, "taskkill.exe");
                ProcessStartInfo psi = new ProcessStartInfo(taskkill, string.Format("/PID {0} /T /F", pid));
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(6000);
                }
                DateTime deadline = DateTime.UtcNow.AddSeconds(3.0);
                while (DateTime.UtcNow < deadline && IsServiceHealthy(400))
                {
                    Thread.Sleep(150);
                }
            }
            catch { }
        }

        public static bool StopService()
        {
            int recordedPid = 0;
            if (File.Exists(AppConfig.PidPath))
            {
                try
                {
                    int parsed;
                    if (int.TryParse(File.ReadAllText(AppConfig.PidPath).Trim(), out parsed))
                    {
                        recordedPid = parsed;
                    }
                }
                catch { }
            }

            bool wasHealthy = IsServiceHealthy(1000);
            if (wasHealthy)
            {
                RequestGracefulShutdown();
                DateTime deadline = DateTime.UtcNow.AddSeconds(4.0);
                while (DateTime.UtcNow < deadline && IsServiceHealthy(400))
                {
                    Thread.Sleep(150);
                }
            }

            // Wait for graceful process exit (so UninstallAll / EXE swap never races a still-exiting service),
            // AND always check actual loopback port listener to catch wedged/unresponsive instances!
            if (recordedPid > 0 && IsOwnServicePid(recordedPid))
            {
                try
                {
                    using (Process p = Process.GetProcessById(recordedPid))
                    {
                        p.WaitForExit(3000);
                    }
                }
                catch { }
            }

            int listenerPid = FindLoopbackListenerPid(AppConfig.Port);
            if (listenerPid > 0)
            {
                KillVerifiedPid(listenerPid);
                try
                {
                    using (Process p = Process.GetProcessById(listenerPid))
                    {
                        p.WaitForExit(2000);
                    }
                }
                catch { }
            }

            bool down = !IsServiceHealthy(500) && FindLoopbackListenerPid(AppConfig.Port) == 0;
            if (down)
            {
                try { if (File.Exists(AppConfig.PidPath)) File.Delete(AppConfig.PidPath); } catch { }
            }
            return down;
        }

        public static bool StartInstalledService(bool wait)
        {
            if (IsServiceHealthy(1000)) return true;
            string targetExe = File.Exists(AppConfig.InstalledExePath)
                ? AppConfig.InstalledExePath
                : Assembly.GetExecutingAssembly().Location;

            string svcArgs = AppConfig.Port == AppConfig.DefaultPort
                ? "--service"
                : string.Format("--port {0} --service", AppConfig.Port);

            int maxLaunches = wait ? 3 : 1;
            for (int launch = 0; launch < maxLaunches; launch++)
            {
                ProcessStartInfo psi = new ProcessStartInfo(targetExe, svcArgs);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = Path.GetDirectoryName(targetExe) ?? AppConfig.InstallDir;
                Process spawned = Process.Start(psi);
                if (!wait)
                {
                    if (spawned != null) spawned.Dispose();
                    return true;
                }

                try
                {
                    DateTime deadline = DateTime.UtcNow.AddSeconds(5.0);
                    while (DateTime.UtcNow < deadline)
                    {
                        if (IsServiceHealthy(800)) return true;
                        if (spawned != null && spawned.HasExited) break;
                        Thread.Sleep(200);
                    }
                }
                finally
                {
                    if (spawned != null) spawned.Dispose();
                }
                Thread.Sleep(350);
            }
            return IsServiceHealthy(800);
        }

        private static void ReplaceFileAtomic(string tempSource, string targetPath)
        {
            if (File.Exists(targetPath))
            {
                try
                {
                    File.Replace(tempSource, targetPath, null);
                    return;
                }
                catch { }
                File.Delete(targetPath);
            }
            try
            {
                File.Move(tempSource, targetPath);
            }
            catch
            {
                File.Copy(tempSource, targetPath, true);
                try { File.Delete(tempSource); } catch { }
            }
        }

        public static void ExtractEmbeddedExtension(Action<string> report)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream resStream = asm.GetManifestResourceStream("HizliIndirici.extension.zip"))
            {
                if (resStream == null)
                {
                    throw new InvalidOperationException("G\u00f6m\u00fcl\u00fc eklenti paketi bulunamad\u0131.");
                }
                if (report != null) report("Eklenti dosyalar\u0131 \u00e7\u0131kar\u0131l\u0131yor...");
                Directory.CreateDirectory(AppConfig.ExtensionDir);
                string extRoot = Path.GetFullPath(AppConfig.ExtensionDir);
                HashSet<string> expectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                using (ZipArchive zip = new ZipArchive(resStream, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                        string target = Path.GetFullPath(Path.Combine(extRoot, rel));
                        if (!target.StartsWith(extRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        string parent = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        string tmp = target + ".tmp";
                        try
                        {
                            using (Stream src = entry.Open())
                            using (FileStream dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                src.CopyTo(dst);
                            }
                            ReplaceFileAtomic(tmp, target);
                            expectedFiles.Add(target);
                        }
                        finally
                        {
                            if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
                        }
                    }
                }

                // Clean stale files removed in newer extension versions
                try
                {
                    foreach (string existing in Directory.GetFiles(extRoot, "*", SearchOption.AllDirectories))
                    {
                        if (!expectedFiles.Contains(Path.GetFullPath(existing)))
                        {
                            try { File.Delete(existing); } catch { }
                        }
                    }
                    string[] dirs = Directory.GetDirectories(extRoot, "*", SearchOption.AllDirectories);
                    Array.Sort(dirs, delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
                    foreach (string dir in dirs)
                    {
                        try
                        {
                            if (Directory.GetFileSystemEntries(dir).Length == 0)
                            {
                                Directory.Delete(dir, false);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        private static string DownloadHttpsToTempFile(string url, string label, Action<string, int> progress, string stageDir)
        {
            ConfigureTls();
            Uri current = new Uri(url);
            if (!string.Equals(current.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Yaln\u0131zca HTTPS indirmeler desteklenir.");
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
                        if (!string.Equals(nextUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidOperationException("HTTPS d\u0131\u015f\u0131 g\u00fcvenli olmayan y\u00f6nlendirme engellendi.");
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
            // Always prefer our self-managed standalone BinDir\yt-dlp.exe so outdated PATH/WinGet yt-dlp never breaks downloads!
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
                return !string.IsNullOrEmpty(ToolLocator.FindTool("ffmpeg"));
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

                // Fallback: download latest standalone yt-dlp.exe into BinDir whenever -U refuses or fails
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

            // Copy EXE FIRST so a locked/failed binary update never leaves a mismatched extension version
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
            if (warnings.Count > 0 || !hasYtDlp || !hasFfmpeg || !hasJs)
            {
                summary = "Servis ba\u015flat\u0131ld\u0131 ama baz\u0131 ara\u00e7lar inemedi: " + string.Join("; ", warnings);
                return true;
            }
            summary = "Kurulum/G\u00fcncelleme tamamland\u0131! Arka planda sessizce \u00e7al\u0131\u015f\u0131yor. Taray\u0131c\u0131da chrome://extensions \u2192 Yenile (\u21bb) veya 'extension' klas\u00f6r\u00fcn\u00fc y\u00fckle.";
            return true;
        }

        public static bool RequestRemoteYtDlpUpdate(out string message)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(string.Format("http://{0}:{1}/api/update-ytdlp", AppConfig.Host, AppConfig.Port));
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
                        using (StreamReader sr = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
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

                ProcessStartInfo psi = new ProcessStartInfo(pending, "--apply-update");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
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
                Thread.Sleep(500);
                StopService();
                Directory.CreateDirectory(AppConfig.InstallDir);
                string selfPath = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                string targetExe = Path.GetFullPath(AppConfig.InstalledExePath);

                if (!string.Equals(selfPath, targetExe, StringComparison.OrdinalIgnoreCase))
                {
                    bool copied = false;
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        try
                        {
                            File.Copy(selfPath, targetExe, true);
                            copied = true;
                            break;
                        }
                        catch
                        {
                            Thread.Sleep(350);
                        }
                    }
                    if (!copied) return false;
                }
                RemoveZoneIdentifier(targetExe);

                ExtractEmbeddedExtension(null);
                RegisterAutostart(targetExe);
                return StartInstalledService(true);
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
                // Pass path via environment variable (never interpolated into cmd command text) + 15-iteration retry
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
                // Clean sub-folders we can remove right away; caller invokes ScheduleSelfDeleteAfterExit + exits
                string[] subDirs = new[] { AppConfig.ExtensionDir, AppConfig.BinDir, AppConfig.TempDir };
                foreach (string sd in subDirs)
                {
                    try { if (Directory.Exists(sd)) Directory.Delete(sd, true); } catch { }
                }
                string[] subFiles = new[] { AppConfig.ConfigPath, AppConfig.LogPath, AppConfig.PidPath };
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
