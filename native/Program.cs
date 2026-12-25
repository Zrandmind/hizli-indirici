using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HizliIndirici
{
    internal sealed class ServiceUiHost : ApplicationContext
    {
        private readonly Control _invoker;

        public ServiceUiHost()
        {
            _invoker = new Control();
            IntPtr ignored = _invoker.Handle;
        }

        public T InvokeSync<T>(Func<T> func)
        {
            if (_invoker.IsDisposed || !_invoker.IsHandleCreated) return default(T);
            if (_invoker.InvokeRequired)
            {
                return (T)_invoker.Invoke(func);
            }
            return func();
        }

        public void BeginInvokeAction(Action act)
        {
            if (_invoker.IsDisposed || !_invoker.IsHandleCreated) return;
            try { _invoker.BeginInvoke(act); } catch { }
        }

        public void RequestExit()
        {
            BeginInvokeAction(delegate
            {
                try { ExitThread(); } catch { }
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _invoker != null && !_invoker.IsDisposed)
            {
                _invoker.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int awareness);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("kernel32.dll")]
        private static extern int UnregisterApplicationRestart();

        private static void OptOutWindowsRestart()
        {
            try { UnregisterApplicationRestart(); } catch { }
        }

        private static void EnableHighDpi()
        {
            try { SetProcessDpiAwareness(2); }
            catch
            {
                try { SetProcessDpiAwareness(1); }
                catch
                {
                    try { SetProcessDPIAware(); } catch { }
                }
            }
        }

        private static void WritePidFile()
        {
            try
            {
                Directory.CreateDirectory(AppConfig.InstallDir);
                string pidText = System.Diagnostics.Process.GetCurrentProcess().Id.ToString();
                string tmp = AppConfig.PidPath + ".tmp";
                try
                {
                    File.WriteAllText(tmp, pidText);
                    if (File.Exists(AppConfig.PidPath)) File.Replace(tmp, AppConfig.PidPath, null);
                    else File.Move(tmp, AppConfig.PidPath);
                }
                catch
                {
                    File.WriteAllText(AppConfig.PidPath, pidText);
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                }
            }
            catch { }
        }

        private static void RemovePidFile()
        {
            try
            {
                if (File.Exists(AppConfig.PidPath))
                {
                    string content = File.ReadAllText(AppConfig.PidPath).Trim();
                    if (content == System.Diagnostics.Process.GetCurrentProcess().Id.ToString())
                    {
                        File.Delete(AppConfig.PidPath);
                    }
                }
            }
            catch { }
        }

        private static int RunServiceMode()
        {
            try
            {
                string pending = AppConfig.PendingUpdateExePath;
                string selfPath = Path.GetFullPath(System.Reflection.Assembly.GetExecutingAssembly().Location);
                InstallerAndUpdater.RemoveZoneIdentifier(selfPath);
                if (File.Exists(pending) && !string.Equals(selfPath, Path.GetFullPath(pending), StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(pending);
                }
                string oldExe = AppConfig.InstalledExePath + ".old";
                if (File.Exists(oldExe))
                {
                    try { File.Delete(oldExe); } catch { }
                }
            }
            catch { }

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
            }
            catch { }
            InstallerAndUpdater.ConfigureTls();
            Directory.CreateDirectory(AppConfig.InstallDir);
            SecurityUtils.EnsurePrivateDirectory(AppConfig.TempDir);

            using (ServiceUiHost uiHost = new ServiceUiHost())
            {
                DownloadManager manager = new DownloadManager(AppConfig.TempDir);
                LocalApiServer server = null;
                server = new LocalApiServer(manager, uiHost, delegate
                {
                    if (server != null) server.CloseActiveDialogIfAny();
                    uiHost.RequestExit();
                });

                bool bound = false;
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    if (server.TryBind())
                    {
                        bound = true;
                        break;
                    }
                    Thread.Sleep(250);
                }
                if (!bound)
                {
                    manager.Shutdown();
                    return 0;
                }

                try
                {
                    foreach (string dir in Directory.GetDirectories(AppConfig.TempDir, "job_*"))
                    {
                        SecurityUtils.SecureDeleteFile(Path.Combine(dir, "cookies.txt"));
                        try { Directory.Delete(dir, true); } catch { }
                    }
                    string blobDir = Path.Combine(AppConfig.TempDir, "blobs");
                    if (Directory.Exists(blobDir))
                    {
                        try { Directory.Delete(blobDir, true); } catch { }
                    }
                }
                catch { }

                WritePidFile();
                server.StartAccepting();
                ServiceLogger.Write(string.Format("Hizli Indirici v{0} servisi baslatildi (http://{1}:{2})", AppConfig.AppVersion, AppConfig.Host, AppConfig.Port));

                Thread warm = new Thread(delegate()
                {
                    manager.GetYtDlpVersion(true);
                    string pUpd = AppConfig.PendingUpdateExePath;
                    string oldBin = AppConfig.InstalledExePath + ".old";
                    string curSelf = Path.GetFullPath(System.Reflection.Assembly.GetExecutingAssembly().Location);
                    for (int attempt = 0; attempt < 10; attempt++)
                    {
                        bool anyLeft = false;
                        if (File.Exists(pUpd) && !string.Equals(curSelf, Path.GetFullPath(pUpd), StringComparison.OrdinalIgnoreCase))
                        {
                            try { File.Delete(pUpd); } catch { anyLeft = true; }
                        }
                        if (File.Exists(oldBin))
                        {
                            try { File.Delete(oldBin); } catch { anyLeft = true; }
                        }
                        if (!anyLeft) break;
                        Thread.Sleep(500);
                    }
                });
                warm.IsBackground = true;
                warm.Start();

                SessionEndingEventHandler onSessionEnding = delegate(object s, SessionEndingEventArgs e)
                {
                    try
                    {
                        if (server != null) server.CloseActiveDialogIfAny();
                        uiHost.RequestExit();
                    }
                    catch { }
                };
                SystemEvents.SessionEnding += onSessionEnding;

                try
                {
                    Application.Run(uiHost);
                }
                finally
                {
                    SystemEvents.SessionEnding -= onSessionEnding;
                    server.Stop();
                    manager.Shutdown();
                    RemovePidFile();
                    ServiceLogger.Write("Servis durduruldu.");
                }
            }
            return 0;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            EnableHighDpi();
            OptOutWindowsRestart();
            InstallerAndUpdater.ConfigureTls();

            string cmd = "";
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = (args[i] ?? "").Trim();
                    if (string.Equals(a, "--port", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        int p;
                        if (int.TryParse(args[i + 1], out p) && p >= 1024 && p <= 65535)
                        {
                            AppConfig.Port = p;
                        }
                        i++;
                        continue;
                    }
                    string low = a.ToLowerInvariant();
                    if (low == "--service" || low == "--install" || low == "--stop" || low == "--uninstall" || low == "--status" || low == "--apply-update")
                    {
                        cmd = low;
                    }
                }
            }

            if (cmd == "--apply-update")
            {
                return InstallerAndUpdater.ApplyPendingSelfUpdate() ? 0 : 1;
            }

            if (cmd == "--service")
            {
                return RunServiceMode();
            }

            if (cmd == "--install")
            {
                string summary;
                bool ok = InstallerAndUpdater.InstallOrUpdate(null, out summary);
                return ok ? 0 : 1;
            }

            if (cmd == "--stop")
            {
                return InstallerAndUpdater.StopService() ? 0 : 1;
            }

            if (cmd == "--uninstall")
            {
                string summary;
                bool ok = InstallerAndUpdater.UninstallAll(out summary);
                if (ok && InstallerAndUpdater.IsRunningInsideInstallDir())
                {
                    InstallerAndUpdater.ScheduleSelfDeleteAfterExit();
                }
                return ok ? 0 : 1;
            }

            if (cmd == "--status")
            {
                return InstallerAndUpdater.IsServiceHealthy(1000) ? 0 : 1;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ControlForm());
            return 0;
        }
    }
}
