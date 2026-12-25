using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace HizliIndirici
{
    internal sealed partial class LocalApiServer
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetLastActivePopup(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool FlashWindow(IntPtr hWnd, bool bInvert);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint WM_CLOSE = 0x0010;

        private static void ForceWindowToFront(IntPtr hwnd, bool makeTopMost)
        {
            if (hwnd == IntPtr.Zero) return;
            uint fgThread = 0;
            uint curThread = GetCurrentThreadId();
            bool attached = false;
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero && fg != hwnd)
                {
                    uint dummyPid;
                    fgThread = GetWindowThreadProcessId(fg, out dummyPid);
                    if (fgThread != 0 && fgThread != curThread)
                    {
                        attached = AttachThreadInput(fgThread, curThread, true);
                    }
                }
                SetWindowPos(hwnd, makeTopMost ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
                if (GetForegroundWindow() != hwnd)
                {
                    FlashWindow(hwnd, true);
                }
            }
            catch { }
            finally
            {
                if (attached)
                {
                    try { AttachThreadInput(fgThread, curThread, false); } catch { }
                }
            }
        }

        public void BringActiveDialogToFront()
        {
            if (_uiHost == null) return;
            _uiHost.BeginInvokeAction(delegate
            {
                Form o = _activeDialogOwner;
                if (o == null || o.IsDisposed || !o.IsHandleCreated) return;
                IntPtr popup = GetLastActivePopup(o.Handle);
                IntPtr target = (popup != IntPtr.Zero && popup != o.Handle) ? popup : o.Handle;
                ForceWindowToFront(target, true);
            });
        }

        public void CloseActiveDialogIfAny()
        {
            if (_uiHost == null) return;
            _uiHost.BeginInvokeAction(delegate
            {
                Form o = _activeDialogOwner;
                if (o == null || o.IsDisposed || !o.IsHandleCreated) return;
                try
                {
                    IntPtr popup = GetLastActivePopup(o.Handle);
                    if (popup != IntPtr.Zero && popup != o.Handle)
                    {
                        PostMessage(popup, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    }
                    else
                    {
                        o.Close();
                    }
                }
                catch { }
            });
        }

        private string ShowSaveFileDialog(string initialDir, string initialFile, string defaultExt, string title)
        {
            if (_uiHost != null)
            {
                try
                {
                    return _uiHost.InvokeSync(delegate
                    {
                        return ShowSaveFileDialogOnUiThread(initialDir, initialFile, defaultExt, title);
                    });
                }
                catch (Exception ex)
                {
                    ServiceLogger.Write("SaveFileDialog invoke hatasi: " + ex.Message);
                    return null;
                }
            }
            return ShowSaveFileDialogOnUiThread(initialDir, initialFile, defaultExt, title);
        }

        private string ShowSaveFileDialogOnUiThread(string initialDir, string initialFile, string defaultExt, string title)
        {
            string result = null;
            System.Drawing.Icon appIcon = null;
            System.Windows.Forms.Timer promoteTimer = null;
            System.Windows.Forms.Timer timeoutTimer = null;
            try
            {
                try { appIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

                System.Drawing.Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
                using (Form owner = new Form())
                {
                    owner.Text = title;
                    owner.FormBorderStyle = FormBorderStyle.None;
                    owner.ShowInTaskbar = true;
                    if (appIcon != null) owner.Icon = appIcon;
                    owner.StartPosition = FormStartPosition.Manual;
                    owner.Location = new System.Drawing.Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
                    owner.Size = new System.Drawing.Size(1, 1);
                    owner.Opacity = 0.01;
                    owner.TopMost = true;
                    _activeDialogOwner = owner;

                    owner.Show();
                    ForceWindowToFront(owner.Handle, true);

                    int ticks = 0;
                    bool promoted = false;
                    promoteTimer = new System.Windows.Forms.Timer();
                    promoteTimer.Interval = 80;
                    promoteTimer.Tick += delegate
                    {
                        ticks++;
                        if (owner.IsDisposed || !owner.IsHandleCreated)
                        {
                            promoteTimer.Stop();
                            return;
                        }
                        IntPtr popup = GetLastActivePopup(owner.Handle);
                        if (popup != IntPtr.Zero && popup != owner.Handle)
                        {
                            if (!promoted)
                            {
                                promoted = true;
                                ForceWindowToFront(popup, true);
                            }
                            else if (ticks >= 7)
                            {
                                try { owner.TopMost = false; } catch { }
                                SetWindowPos(popup, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE);
                                promoteTimer.Stop();
                            }
                        }
                        else if (ticks >= 25)
                        {
                            try { owner.TopMost = false; } catch { }
                            promoteTimer.Stop();
                        }
                    };
                    promoteTimer.Start();

                    timeoutTimer = new System.Windows.Forms.Timer();
                    timeoutTimer.Interval = 300000;
                    timeoutTimer.Tick += delegate
                    {
                        timeoutTimer.Stop();
                        if (!owner.IsDisposed && owner.IsHandleCreated)
                        {
                            IntPtr popup = GetLastActivePopup(owner.Handle);
                            if (popup != IntPtr.Zero && popup != owner.Handle)
                            {
                                PostMessage(popup, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                            }
                            else
                            {
                                try { owner.Close(); } catch { }
                            }
                        }
                    };
                    timeoutTimer.Start();

                    using (SaveFileDialog dlg = new SaveFileDialog())
                    {
                        dlg.Title = title;
                        dlg.InitialDirectory = initialDir;
                        dlg.FileName = initialFile;
                        dlg.DefaultExt = defaultExt.TrimStart('.');
                        dlg.AddExtension = true;
                        dlg.OverwritePrompt = true;
                        dlg.RestoreDirectory = true;
                        dlg.CheckPathExists = true;
                        if (defaultExt == ".mp3")
                            dlg.Filter = "MP3 Ses Dosyas\u0131 (*.mp3)|*.mp3|T\u00fcm Dosyalar (*.*)|*.*";
                        else if (defaultExt == ".gif")
                            dlg.Filter = "GIF Animasyon (*.gif)|*.gif|T\u00fcm Dosyalar (*.*)|*.*";
                        else if (defaultExt == ".srt")
                            dlg.Filter = "SRT Altyaz\u0131 (*.srt)|*.srt|T\u00fcm Dosyalar (*.*)|*.*";
                        else
                            dlg.Filter = "MP4 Video Dosyas\u0131 (*.mp4)|*.mp4|T\u00fcm Dosyalar (*.*)|*.*";

                        if (dlg.ShowDialog(owner) == DialogResult.OK)
                        {
                            result = dlg.FileName;
                        }
                    }
                    owner.Close();
                }
            }
            catch (Exception ex)
            {
                ServiceLogger.Write("SaveFileDialog hatasi: " + ex.Message);
            }
            finally
            {
                _activeDialogOwner = null;
                if (promoteTimer != null) { try { promoteTimer.Stop(); promoteTimer.Dispose(); } catch { } }
                if (timeoutTimer != null) { try { timeoutTimer.Stop(); timeoutTimer.Dispose(); } catch { } }
                if (appIcon != null) { try { appIcon.Dispose(); } catch { } }
            }
            return result;
        }

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr ILCreateFromPathW(string pszPath);

        [DllImport("shell32.dll")]
        private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint dwFlags);

        [DllImport("shell32.dll")]
        private static extern void ILFree(IntPtr pidl);

        public static void RevealInExplorer(string fullPath)
        {
            Thread sta = new Thread(delegate()
            {
                int hrInit = -1;
                try
                {
                    hrInit = CoInitializeEx(IntPtr.Zero, 0x2);
                    IntPtr pidl = ILCreateFromPathW(fullPath);
                    if (pidl != IntPtr.Zero)
                    {
                        try
                        {
                            if (SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0) return;
                        }
                        finally
                        {
                            ILFree(pidl);
                        }
                    }
                }
                catch { }
                finally
                {
                    if (hrInit >= 0) { try { CoUninitialize(); } catch { } }
                }
                try
                {
                    string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    ProcessStartInfo psi = new ProcessStartInfo(explorer, "/select,\"" + fullPath + "\"");
                    psi.UseShellExecute = false;
                    using (Process p = Process.Start(psi)) { }
                }
                catch { }
            });
            sta.SetApartmentState(ApartmentState.STA);
            sta.IsBackground = true;
            sta.Start();
        }
    }
}
