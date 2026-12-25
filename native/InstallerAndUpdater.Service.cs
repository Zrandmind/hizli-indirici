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
        public static void ConfigureTls()
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public static Dictionary<string, object> QueryHealth(int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(string.Format("http://{0}:{1}/api/health", AppConfig.Host, AppConfig.Port));
                req.Proxy = null;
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
                req.Proxy = null;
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
                return name == "hizliindirici.exe";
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
            const int rowSize = 24;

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
            if (pid <= 0 || pid == Process.GetCurrentProcess().Id) return;
            if (!IsOwnServicePid(pid)) return;
            try
            {
                bool killed = false;
                try
                {
                    using (Process proc = Process.GetProcessById(pid))
                    {
                        proc.Kill();
                        proc.WaitForExit(4000);
                        killed = true;
                    }
                }
                catch { }
                if (!killed)
                {
                    string taskkill = Path.Combine(Environment.SystemDirectory, "taskkill.exe");
                    ProcessStartInfo psi = new ProcessStartInfo(taskkill, string.Format("/PID {0} /F", pid));
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    using (Process p = Process.Start(psi))
                    {
                        if (p != null) p.WaitForExit(6000);
                    }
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

            if (recordedPid > 0 && recordedPid != Process.GetCurrentProcess().Id && IsOwnServicePid(recordedPid))
            {
                bool stillAlive = false;
                try
                {
                    using (Process p = Process.GetProcessById(recordedPid))
                    {
                        if (!p.WaitForExit(3000)) stillAlive = true;
                    }
                }
                catch { }
                if (stillAlive) KillVerifiedPid(recordedPid);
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
    }
}
