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
        public bool IsGecko;
        public override string ToString() { return Name; }
    }

    internal static partial class InstallerAndUpdater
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

        private static void TryAddBrowser(List<BrowserInfo> list, HashSet<string> seenPaths, string name, string extUrl, string regExe, string[] candidates, bool isGecko)
        {
            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(c))
                {
                    string norm = Path.GetFullPath(c);
                    if (seenPaths.Add(norm))
                    {
                        list.Add(new BrowserInfo { Name = name, ExePath = norm, ExtensionsUrl = extUrl, IsGecko = isGecko });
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
                        list.Add(new BrowserInfo { Name = name, ExePath = norm, ExtensionsUrl = extUrl, IsGecko = isGecko });
                    }
                }
            }
        }

        public static List<BrowserInfo> DetectChromiumBrowsers()
        {
            return DetectInstalledBrowsers();
        }

        public static List<BrowserInfo> DetectInstalledBrowsers()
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
            }, false);

            TryAddBrowser(found, seenPaths, "Google Chrome", "chrome://extensions", "chrome.exe", new[]
            {
                Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(pf86, "Google", "Chrome", "Application", "chrome.exe"),
                Path.Combine(local, "Google", "Chrome", "Application", "chrome.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Brave", "brave://extensions", "brave.exe", new[]
            {
                Path.Combine(pf, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                Path.Combine(pf86, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
                Path.Combine(local, "BraveSoftware", "Brave-Browser", "Application", "brave.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Microsoft Edge", "edge://extensions", "msedge.exe", new[]
            {
                Path.Combine(pf86, "Microsoft", "Edge", "Application", "msedge.exe"),
                Path.Combine(pf, "Microsoft", "Edge", "Application", "msedge.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Opera GX", "opera://extensions", null, new[]
            {
                Path.Combine(local, "Programs", "Opera GX", "opera.exe"),
                Path.Combine(local, "Programs", "Opera GX", "launcher.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Opera", "opera://extensions", "opera.exe", new[]
            {
                Path.Combine(local, "Programs", "Opera", "opera.exe"),
                Path.Combine(pf, "Opera", "opera.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Vivaldi", "vivaldi://extensions", "vivaldi.exe", new[]
            {
                Path.Combine(local, "Vivaldi", "Application", "vivaldi.exe"),
                Path.Combine(pf, "Vivaldi", "Application", "vivaldi.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Arc", "arc://extensions", "arc.exe", new[]
            {
                Path.Combine(local, "Microsoft", "WindowsApps", "Arc.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Yandex Browser", "browser://extensions", "browser.exe", new[]
            {
                Path.Combine(local, "Yandex", "YandexBrowser", "Application", "browser.exe"),
                Path.Combine(pf, "Yandex", "YandexBrowser", "Application", "browser.exe"),
                Path.Combine(pf86, "Yandex", "YandexBrowser", "Application", "browser.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Thorium", "chrome://extensions", "thorium.exe", new[]
            {
                Path.Combine(local, "Thorium", "Application", "thorium.exe"),
                Path.Combine(pf, "Thorium", "Application", "thorium.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Chromium / Ungoogled", "chrome://extensions", null, new[]
            {
                Path.Combine(local, "Chromium", "Application", "chrome.exe"),
                Path.Combine(pf, "Chromium", "Application", "chrome.exe")
            }, false);

            TryAddBrowser(found, seenPaths, "Mozilla Firefox", "about:addons", "firefox.exe", new[]
            {
                Path.Combine(pf, "Mozilla Firefox", "firefox.exe"),
                Path.Combine(pf86, "Mozilla Firefox", "firefox.exe"),
                Path.Combine(local, "Mozilla Firefox", "firefox.exe")
            }, true);

            TryAddBrowser(found, seenPaths, "Zen Browser", "about:addons", "zen.exe", new[]
            {
                Path.Combine(pf, "Zen Browser", "zen.exe"),
                Path.Combine(local, "Programs", "Zen Browser", "zen.exe"),
                Path.Combine(local, "Zen Browser", "zen.exe")
            }, true);

            TryAddBrowser(found, seenPaths, "Floorp", "about:addons", "floorp.exe", new[]
            {
                Path.Combine(pf, "Ablaze Floorp", "floorp.exe"),
                Path.Combine(local, "Ablaze Floorp", "floorp.exe")
            }, true);

            TryAddBrowser(found, seenPaths, "LibreWolf", "about:addons", "librewolf.exe", new[]
            {
                Path.Combine(pf, "LibreWolf", "librewolf.exe"),
                Path.Combine(local, "LibreWolf", "librewolf.exe")
            }, true);

            TryAddBrowser(found, seenPaths, "Waterfox", "about:addons", "waterfox.exe", new[]
            {
                Path.Combine(pf, "Waterfox", "waterfox.exe"),
                Path.Combine(local, "Waterfox", "waterfox.exe")
            }, true);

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

        public static bool OpenFirefoxExtensionFolderSelected()
        {
            string target = File.Exists(AppConfig.FirefoxXpiPath)
                ? AppConfig.FirefoxXpiPath
                : Path.Combine(AppConfig.ExtensionFirefoxDir, "manifest.json");
            if (!File.Exists(target) && !Directory.Exists(target)) return false;
            try
            {
                LocalApiServer.RevealInExplorer(Path.GetFullPath(target));
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool LaunchBrowser(BrowserInfo browser)
        {
            return LaunchBrowserWithTarget(browser, null);
        }

        public static bool LaunchBrowserWithTarget(BrowserInfo browser, string targetArg)
        {
            if (browser == null || string.IsNullOrEmpty(browser.ExePath) || !File.Exists(browser.ExePath)) return false;
            try
            {
                ProcessStartInfo psi = string.IsNullOrEmpty(targetArg)
                    ? new ProcessStartInfo(browser.ExePath)
                    : new ProcessStartInfo(browser.ExePath, "\"" + targetArg + "\"");
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi)) { }
                return true;
            }
            catch
            {
                return false;
            }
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

        private static void ExtractZipStreamToDir(Stream resStream, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            string extRoot = Path.GetFullPath(targetDir);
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
                ExtractZipStreamToDir(resStream, AppConfig.ExtensionDir);
            }

            using (Stream ffStream = asm.GetManifestResourceStream("HizliIndirici.extension-firefox.zip"))
            {
                if (ffStream != null)
                {
                    byte[] xpiBytes;
                    using (MemoryStream ms = new MemoryStream())
                    {
                        ffStream.CopyTo(ms);
                        xpiBytes = ms.ToArray();
                    }
                    using (MemoryStream extractMs = new MemoryStream(xpiBytes))
                    {
                        ExtractZipStreamToDir(extractMs, AppConfig.ExtensionFirefoxDir);
                    }
                    try
                    {
                        string tmpXpi = AppConfig.FirefoxXpiPath + ".tmp";
                        File.WriteAllBytes(tmpXpi, xpiBytes);
                        ReplaceFileAtomic(tmpXpi, AppConfig.FirefoxXpiPath);
                    }
                    catch { }
                }
            }
        }
    }
}
