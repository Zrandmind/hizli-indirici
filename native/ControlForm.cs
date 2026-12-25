using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace HizliIndirici
{
    internal sealed class ControlForm : Form
    {
        private readonly Font _fontBase;
        private readonly Font _fontTitle;
        private readonly Font _fontSmall;
        private readonly Font _fontSmallBold;
        private readonly Font _fontBody;
        private readonly Font _fontBodyBold;
        private readonly Font _fontPrimaryBtn;
        private readonly Font _fontTiny;
        private Icon _appIcon;

        private Label _titleLabel;
        private Label _verLabel;
        private PillLabel _statusBadge;
        private Label _rowServiceVal;
        private Label _rowExtVal;
        private Label _rowYtDlpVal;
        private Label _rowFfmpegVal;
        private Label _rowJsVal;
        private Label _rowAutoVal;
        private Label _infoBanner;
        private Label _progressLabel;
        private ModernProgressBar _progressBar;
        private ModernButton _btnPrimary;
        private ModernButton _btnAddBrowser;
        private ModernButton _btnCopyPath;
        private ModernButton _btnUpdateYtDlp;
        private ModernButton _btnUninstall;
        private bool _busy;
        private int _refreshSeq;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        internal static void ApplyDarkTitleBar(IntPtr hwnd)
        {
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            }
            catch { }
            try
            {
                int round = 2;
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            }
            catch { }
            try
            {
                int captionBgr = (16 << 16) | (13 << 8) | 12;
                DwmSetWindowAttribute(hwnd, 35, ref captionBgr, sizeof(int));
            }
            catch { }
        }

        public ControlForm()
        {
            _fontBase = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            _fontTitle = new Font("Segoe UI", 14f, FontStyle.Bold);
            _fontSmall = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            _fontSmallBold = new Font("Segoe UI", 8.4f, FontStyle.Bold);
            _fontBody = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            _fontBodyBold = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            _fontPrimaryBtn = new Font("Segoe UI", 9.6f, FontStyle.Bold);
            _fontTiny = new Font("Segoe UI", 8f, FontStyle.Regular);

            DoubleBuffered = true;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "H\u0131zl\u0131 \u0130ndirici";
            ClientSize = new Size(476, 460);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = UiTheme.Bg;
            ForeColor = UiTheme.Text;
            Font = _fontBase;

            try
            {
                _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (_appIcon != null) Icon = _appIcon;
            }
            catch { }

            BuildUi();
            ResumeLayout(false);
            PerformLayout();

            Shown += delegate
            {
                ApplyDarkTitleBar(Handle);
                if (_titleLabel != null && _verLabel != null)
                {
                    _verLabel.Location = new Point(_titleLabel.Right + 8, _titleLabel.Top + Math.Max(0, _titleLabel.Height - _verLabel.Height - 3));
                }
                RefreshStatusAsync();
            };

            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (_busy)
                {
                    e.Cancel = true;
                    MessageBox.Show(
                        this,
                        "\u0130\u015flem devam ediyor, l\u00fctfen bitmesini bekleyin.",
                        "H\u0131zl\u0131 \u0130ndirici",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_appIcon != null) { _appIcon.Dispose(); _appIcon = null; }
                if (_fontBase != null) _fontBase.Dispose();
                if (_fontTitle != null) _fontTitle.Dispose();
                if (_fontSmall != null) _fontSmall.Dispose();
                if (_fontSmallBold != null) _fontSmallBold.Dispose();
                if (_fontBody != null) _fontBody.Dispose();
                if (_fontBodyBold != null) _fontBodyBold.Dispose();
                if (_fontPrimaryBtn != null) _fontPrimaryBtn.Dispose();
                if (_fontTiny != null) _fontTiny.Dispose();
            }
            base.Dispose(disposing);
        }

        private void BuildUi()
        {
            _titleLabel = new Label();
            _titleLabel.Text = "H\u0131zl\u0131 \u0130ndirici";
            _titleLabel.Font = _fontTitle;
            _titleLabel.ForeColor = UiTheme.Text;
            _titleLabel.BackColor = UiTheme.Bg;
            _titleLabel.Location = new Point(22, 18);
            _titleLabel.AutoSize = true;
            Controls.Add(_titleLabel);

            _verLabel = new Label();
            _verLabel.Text = "v" + AppConfig.AppVersion;
            _verLabel.Font = _fontSmallBold;
            _verLabel.ForeColor = UiTheme.Muted;
            _verLabel.BackColor = UiTheme.Bg;
            _verLabel.Location = new Point(155, 23);
            _verLabel.AutoSize = true;
            Controls.Add(_verLabel);

            _statusBadge = new PillLabel();
            _statusBadge.Font = _fontSmallBold;
            _statusBadge.Size = new Size(124, 26);
            _statusBadge.Location = new Point(330, 18);
            _statusBadge.SetPill("Kontrol...", UiTheme.Muted, UiTheme.Card, UiTheme.Border);
            Controls.Add(_statusBadge);

            _infoBanner = new Label();
            _infoBanner.Text = "YouTube, X, Instagram ve TikTok i\u00e7in tek dosyal\u0131k yerel indirme motoru.";
            _infoBanner.Font = _fontBody;
            _infoBanner.ForeColor = UiTheme.Muted;
            _infoBanner.BackColor = UiTheme.Bg;
            _infoBanner.Location = new Point(22, 52);
            _infoBanner.Size = new Size(432, 38);
            Controls.Add(_infoBanner);

            RoundedCardPanel card = new RoundedCardPanel();
            card.Location = new Point(22, 96);
            card.Size = new Size(432, 182);
            Controls.Add(card);

            _rowServiceVal = AddStatusRow(card, 0, "Arka Plan Servisi");
            _rowExtVal = AddStatusRow(card, 1, "Taray\u0131c\u0131 Eklentisi");
            _rowYtDlpVal = AddStatusRow(card, 2, "yt-dlp Motoru");
            _rowFfmpegVal = AddStatusRow(card, 3, "FFmpeg (MP3 / 4K / GIF)");
            _rowJsVal = AddStatusRow(card, 4, "JS Motoru (YouTube HD/4K)");
            _rowAutoVal = AddStatusRow(card, 5, "Windows Otomatik Ba\u015flatma");

            _progressLabel = new Label();
            _progressLabel.Text = "";
            _progressLabel.Font = _fontSmall;
            _progressLabel.ForeColor = UiTheme.Muted;
            _progressLabel.BackColor = UiTheme.Bg;
            _progressLabel.AutoEllipsis = true;
            _progressLabel.TextAlign = ContentAlignment.MiddleLeft;
            _progressLabel.Location = new Point(22, 286);
            _progressLabel.Size = new Size(432, 20);
            Controls.Add(_progressLabel);

            _progressBar = new ModernProgressBar();
            _progressBar.Location = new Point(22, 309);
            _progressBar.Size = new Size(432, 5);
            _progressBar.Visible = false;
            Controls.Add(_progressBar);

            _btnPrimary = MakeButton("Kur ve Ba\u015flat", new Point(22, 322), new Size(432, 38), true);
            _btnPrimary.Click += delegate { RunInstallOrUpdate(); };
            Controls.Add(_btnPrimary);

            _btnAddBrowser = MakeButton("Taray\u0131c\u0131ya Ekle", new Point(22, 368), new Size(116, 32), false);
            _btnAddBrowser.Click += delegate { OpenBrowserWizard(false); };
            Controls.Add(_btnAddBrowser);

            _btnCopyPath = MakeButton("Yolu Kopyala", new Point(144, 368), new Size(98, 32), false);
            _btnCopyPath.Click += delegate { CopyExtensionPath(); };
            Controls.Add(_btnCopyPath);

            _btnUpdateYtDlp = MakeButton("yt-dlp G\u00fcncelle", new Point(248, 368), new Size(118, 32), false);
            _btnUpdateYtDlp.Click += delegate { RunYtDlpUpdate(); };
            Controls.Add(_btnUpdateYtDlp);

            _btnUninstall = MakeButton("Kald\u0131r", new Point(372, 368), new Size(82, 32), false);
            _btnUninstall.ForeColor = UiTheme.Err;
            _btnUninstall.BorderHover = UiTheme.Err;
            _btnUninstall.Click += delegate { RunUninstall(); };
            Controls.Add(_btnUninstall);

            Label tip = new Label();
            tip.Text = "Kurulumdan sonra 10 sn'lik s\u00fcr\u00fckle-b\u0131rak sihirbaz\u0131 otomatik a\u00e7\u0131l\u0131r (Helium, Chrome, Edge, Brave).";
            tip.Font = _fontTiny;
            tip.ForeColor = UiTheme.Muted;
            tip.BackColor = UiTheme.Bg;
            tip.Location = new Point(22, 410);
            tip.Size = new Size(432, 36);
            Controls.Add(tip);
        }

        private Label AddStatusRow(Panel parent, int rowIdx, string keyText)
        {
            int y = 10 + rowIdx * 28;
            if (rowIdx > 0)
            {
                Panel line = new Panel();
                line.BackColor = UiTheme.Divider;
                line.Location = new Point(14, y - 4);
                line.Size = new Size(parent.Width - 28, 1);
                parent.Controls.Add(line);
            }

            Label k = new Label();
            k.Text = keyText;
            k.Font = _fontBody;
            k.ForeColor = UiTheme.Muted;
            k.BackColor = UiTheme.Card;
            k.AutoEllipsis = true;
            k.TextAlign = ContentAlignment.MiddleLeft;
            k.Location = new Point(14, y);
            k.Size = new Size(220, 22);
            parent.Controls.Add(k);

            Label v = new Label();
            v.Text = "...";
            v.Font = _fontBodyBold;
            v.ForeColor = UiTheme.Text;
            v.BackColor = UiTheme.Card;
            v.AutoEllipsis = true;
            v.TextAlign = ContentAlignment.MiddleRight;
            v.Location = new Point(238, y);
            v.Size = new Size(180, 22);
            parent.Controls.Add(v);
            return v;
        }

        private ModernButton MakeButton(string text, Point loc, Size size, bool primary)
        {
            ModernButton b = new ModernButton();
            b.Text = text;
            b.Location = loc;
            b.Size = size;
            b.CornerRadius = primary ? 9 : 7;
            b.Font = primary ? _fontPrimaryBtn : _fontSmall;
            if (primary)
            {
                b.FillNormal = UiTheme.PrimaryBg;
                b.FillHover = UiTheme.PrimaryHover;
                b.BorderNormal = UiTheme.PrimaryBg;
                b.BorderHover = UiTheme.PrimaryHover;
                b.ForeColor = UiTheme.PrimaryFg;
            }
            else
            {
                b.FillNormal = UiTheme.Card;
                b.FillHover = UiTheme.CardHover;
                b.BorderNormal = UiTheme.Border;
                b.BorderHover = UiTheme.BorderHover;
                b.ForeColor = UiTheme.Text;
            }
            return b;
        }

        private void SetBusy(bool busy, string msg)
        {
            _busy = busy;
            _btnPrimary.Enabled = !busy;
            _btnAddBrowser.Enabled = !busy && Directory.Exists(AppConfig.ExtensionDir);
            _btnCopyPath.Enabled = !busy && Directory.Exists(AppConfig.ExtensionDir);
            _btnUpdateYtDlp.Enabled = !busy;
            _btnUninstall.Enabled = !busy;
            _progressBar.Visible = busy;
            if (busy) _progressLabel.ForeColor = UiTheme.Text;
            if (!busy) { _progressBar.Marquee = false; _progressBar.Value = 0; }
            if (msg != null) _progressLabel.Text = msg;
        }

        private void SafeUi(Action act)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (!IsDisposed && !Disposing) act();
                    });
                }
                catch { }
            }
            else
            {
                act();
            }
        }

        private void RefreshStatusAsync()
        {
            int seq = Interlocked.Increment(ref _refreshSeq);
            Thread t = new Thread(delegate()
            {
                Dictionary<string, object> health = InstallerAndUpdater.QueryHealth(1000);
                bool running = health != null;
                string runningVer = running ? JsonUtil.GetString(health, "app_version", "") : "";
                bool extConnected = running && (JsonUtil.GetBool(health, "extension_connected", false) || JsonUtil.GetBool(health, "extension_ever_connected", false));
                bool extLiveNow = running && JsonUtil.GetBool(health, "extension_connected", false);
                string extVer = InstallerAndUpdater.GetInstalledExtensionVersion();
                bool installed = File.Exists(AppConfig.InstalledExePath) && Directory.Exists(AppConfig.ExtensionDir);
                bool hasYtDlp = File.Exists(Path.Combine(AppConfig.BinDir, "yt-dlp.exe")) || !string.IsNullOrEmpty(ToolLocator.FindTool("yt-dlp"));
                bool hasFfmpeg = !string.IsNullOrEmpty(ToolLocator.FindTool("ffmpeg")) && !string.IsNullOrEmpty(ToolLocator.FindTool("ffprobe"));
                string nodeExe = ToolLocator.FindTool("node");
                string js = !string.IsNullOrEmpty(ToolLocator.FindTool("deno"))
                    ? "Deno"
                    : (!string.IsNullOrEmpty(nodeExe) && InstallerAndUpdater.IsNodeVersionSupported(nodeExe) ? "Node.js" : null);
                bool autoStart = InstallerAndUpdater.IsAutostartRegistered();
                string ytVer = running ? JsonUtil.GetString(health, "yt_dlp_version", "") : "";

                SafeUi(delegate
                {
                    if (seq != VolatileReadRefreshSeq()) return;

                    if (running)
                        _statusBadge.SetPill("\u25cf \u00c7al\u0131\u015f\u0131yor", UiTheme.Ok, UiTheme.OkBg, Color.FromArgb(34, 92, 58));
                    else if (installed)
                        _statusBadge.SetPill("\u25cf Kapal\u0131", UiTheme.Warn, UiTheme.WarnBg, Color.FromArgb(120, 90, 24));
                    else
                        _statusBadge.SetPill("\u25cf Kurulu De\u011fil", UiTheme.Err, UiTheme.ErrBg, Color.FromArgb(120, 44, 52));

                    _rowServiceVal.Text = running ? ("Aktif (v" + (string.IsNullOrEmpty(runningVer) ? "?" : runningVer) + ")") : "Kapal\u0131";
                    _rowServiceVal.ForeColor = running ? UiTheme.Ok : UiTheme.Err;

                    if (extLiveNow)
                    {
                        _rowExtVal.Text = "Ba\u011fl\u0131 \u2713";
                        _rowExtVal.ForeColor = UiTheme.Ok;
                    }
                    else if (extConnected)
                    {
                        _rowExtVal.Text = "Kurulu \u2713";
                        _rowExtVal.ForeColor = UiTheme.Ok;
                    }
                    else if (installed && running)
                    {
                        _rowExtVal.Text = "Taray\u0131c\u0131ya Ekle \u2192";
                        _rowExtVal.ForeColor = UiTheme.Warn;
                    }
                    else
                    {
                        _rowExtVal.Text = installed ? ("Haz\u0131r (v" + (extVer ?? "?") + ")") : "Kurulumda haz\u0131rlan\u0131r";
                        _rowExtVal.ForeColor = UiTheme.Muted;
                    }

                    _rowYtDlpVal.Text = hasYtDlp ? (string.IsNullOrEmpty(ytVer) ? "Haz\u0131r" : ytVer) : "Eksik (otomatik kurulur)";
                    _rowYtDlpVal.ForeColor = hasYtDlp ? UiTheme.Ok : UiTheme.Warn;

                    _rowFfmpegVal.Text = hasFfmpeg ? "Haz\u0131r" : "Eksik (otomatik kurulur)";
                    _rowFfmpegVal.ForeColor = hasFfmpeg ? UiTheme.Ok : UiTheme.Warn;

                    _rowJsVal.Text = js != null ? ("Haz\u0131r (" + js + ")") : "Eksik (otomatik kurulur)";
                    _rowJsVal.ForeColor = js != null ? UiTheme.Ok : UiTheme.Warn;

                    _rowAutoVal.Text = autoStart ? "A\u00e7\u0131k" : "Kapal\u0131";
                    _rowAutoVal.ForeColor = autoStart ? UiTheme.Ok : UiTheme.Muted;

                    bool serviceOlder = !string.IsNullOrEmpty(runningVer) && InstallerAndUpdater.CompareVersions(AppConfig.AppVersion, runningVer) > 0;
                    bool extOlder = !string.IsNullOrEmpty(extVer) && InstallerAndUpdater.CompareVersions(AppConfig.AppVersion, extVer) > 0;
                    bool newerAvailable = serviceOlder || extOlder;
                    bool binaryOlder = (!string.IsNullOrEmpty(runningVer) && InstallerAndUpdater.CompareVersions(AppConfig.AppVersion, runningVer) < 0)
                        || (!string.IsNullOrEmpty(extVer) && InstallerAndUpdater.CompareVersions(AppConfig.AppVersion, extVer) < 0);

                    if (!installed)
                    {
                        _btnPrimary.Text = "Kur ve Ba\u015flat";
                        _infoBanner.Text = "Tek t\u0131kla t\u00fcm ara\u00e7lar\u0131 kurar ve arka planda sessizce ba\u015flat\u0131r (Python gerekmez).";
                        _infoBanner.ForeColor = UiTheme.Muted;
                    }
                    else if (newerAvailable)
                    {
                        string oldV = serviceOlder ? runningVer : (extOlder ? extVer : "eski");
                        _btnPrimary.Text = string.Format("G\u00fcncelle (v{0} \u2192 v{1})", oldV, AppConfig.AppVersion);
                        _infoBanner.Text = "Yeni s\u00fcr\u00fcm haz\u0131r! G\u00fcncelle'ye bas\u0131nca eski servis ve eklenti otomatik yenilenir.";
                        _infoBanner.ForeColor = UiTheme.Warn;
                    }
                    else if (binaryOlder)
                    {
                        string curV = !string.IsNullOrEmpty(runningVer) ? runningVer : extVer;
                        _btnPrimary.Text = "Yeniden Kur";
                        _infoBanner.Text = string.Format("Sistemde daha yeni bir s\u00fcr\u00fcm kurulu (v{0}). Bu dosya v{1}.", curV, AppConfig.AppVersion);
                        _infoBanner.ForeColor = UiTheme.Warn;
                    }
                    else if (!running)
                    {
                        _btnPrimary.Text = "Ba\u015flat";
                        _infoBanner.Text = "Kurulu ama servis kapal\u0131. Ba\u015flat'a bas\u0131nca arka planda sessizce a\u00e7\u0131l\u0131r.";
                        _infoBanner.ForeColor = UiTheme.Warn;
                    }
                    else if (!extConnected)
                    {
                        _btnPrimary.Text = "Yeniden Ba\u015flat / Onar";
                        _infoBanner.Text = "Servis haz\u0131r! Eklentiyi hen\u00fcz eklemediysen 'Taray\u0131c\u0131ya Ekle' butonuna bas (10 sn).";
                        _infoBanner.ForeColor = UiTheme.Accent;
                    }
                    else
                    {
                        _btnPrimary.Text = "Yeniden Ba\u015flat / Onar";
                        _infoBanner.Text = "Her \u015fey haz\u0131r ve arka planda \u00e7al\u0131\u015f\u0131yor! Bu pencereyi kapatabilirsin.";
                        _infoBanner.ForeColor = UiTheme.Ok;
                    }

                    bool extReady = Directory.Exists(AppConfig.ExtensionDir);
                    _btnAddBrowser.Enabled = !_busy && extReady;
                    _btnCopyPath.Enabled = !_busy && extReady;
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private int VolatileReadRefreshSeq()
        {
            return Interlocked.CompareExchange(ref _refreshSeq, 0, 0);
        }

        private void RunInstallOrUpdate()
        {
            if (_busy) return;
            bool wasInstalledBefore = File.Exists(AppConfig.InstalledExePath) && Directory.Exists(AppConfig.ExtensionDir);
            SetBusy(true, "Haz\u0131rlan\u0131yor...");
            Thread t = new Thread(delegate()
            {
                string summary;
                bool ok = false;
                bool extEverConnected = false;
                try
                {
                    ok = InstallerAndUpdater.InstallOrUpdate(delegate(string msg, int pct)
                    {
                        SafeUi(delegate
                        {
                            _progressLabel.Text = msg;
                            _progressBar.Value = Math.Max(0, Math.Min(100, pct));
                        });
                    }, out summary);

                    if (ok)
                    {
                        Dictionary<string, object> health = InstallerAndUpdater.QueryHealth(900);
                        extEverConnected = health != null && (JsonUtil.GetBool(health, "extension_connected", false) || JsonUtil.GetBool(health, "extension_ever_connected", false));
                    }
                }
                catch (Exception ex)
                {
                    summary = "Hata: " + ex.Message;
                }

                SafeUi(delegate
                {
                    SetBusy(false, ok ? "Servis haz\u0131r! Eklenti yolu panoya kopyaland\u0131." : "Kurulumda sorun olu\u015ftu.");
                    _progressLabel.ForeColor = ok ? UiTheme.Ok : UiTheme.Err;
                    if (ok && Directory.Exists(AppConfig.ExtensionDir))
                    {
                        try { Clipboard.SetText(AppConfig.ExtensionDir); } catch { }
                    }
                    RefreshStatusAsync();

                    bool hasToolWarning = !string.IsNullOrEmpty(summary) && summary.IndexOf("inemedi", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (ok && (!wasInstalledBefore || !extEverConnected))
                    {
                        if (hasToolWarning)
                        {
                            MessageBox.Show(this, summary, "H\u0131zl\u0131 \u0130ndirici", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        OpenBrowserWizard(!wasInstalledBefore);
                    }
                    else
                    {
                        MessageBox.Show(this, summary, "H\u0131zl\u0131 \u0130ndirici", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    }
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void OpenBrowserWizard(bool fromFreshInstall)
        {
            if (!Directory.Exists(AppConfig.ExtensionDir))
            {
                MessageBox.Show(this, "\u00d6nce 'Kur ve Ba\u015flat' butonuna bas\u0131n.", "Bilgi", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (ExtensionWizardDialog dlg = new ExtensionWizardDialog(_appIcon, fromFreshInstall))
            {
                dlg.ShowDialog(this);
            }
            RefreshStatusAsync();
        }

        private void RunYtDlpUpdate()
        {
            if (_busy) return;
            SetBusy(true, "yt-dlp g\u00fcncelleniyor...");
            _progressBar.Marquee = true;
            Thread t = new Thread(delegate()
            {
                string msg;
                bool ok = InstallerAndUpdater.IsServiceHealthy(600)
                    ? InstallerAndUpdater.RequestRemoteYtDlpUpdate(out msg)
                    : InstallerAndUpdater.UpdateYtDlp(out msg);
                SafeUi(delegate
                {
                    SetBusy(false, msg);
                    _progressLabel.ForeColor = ok ? UiTheme.Ok : UiTheme.Err;
                    RefreshStatusAsync();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void RunUninstall()
        {
            if (_busy) return;
            DialogResult dr = MessageBox.Show(
                this,
                "Arka plan servisi durdurulup Windows otomatik ba\u015flatma ve kurulum dosyalar\u0131 silinsin mi?",
                "Kald\u0131r",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (dr != DialogResult.Yes) return;

            SetBusy(true, "Kald\u0131r\u0131l\u0131yor...");
            _progressBar.Marquee = true;
            Thread t = new Thread(delegate()
            {
                string summary;
                bool ok = InstallerAndUpdater.UninstallAll(out summary);
                bool selfInside = InstallerAndUpdater.IsRunningInsideInstallDir();
                SafeUi(delegate
                {
                    SetBusy(false, ok ? "Kald\u0131r\u0131ld\u0131." : "Kald\u0131rma tamamlanamad\u0131.");
                    _progressLabel.ForeColor = ok ? UiTheme.Ok : UiTheme.Err;
                    if (!ok || !selfInside) RefreshStatusAsync();
                    MessageBox.Show(this, summary, "H\u0131zl\u0131 \u0130ndirici", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    if (ok && selfInside)
                    {
                        InstallerAndUpdater.ScheduleSelfDeleteAfterExit();
                        Application.Exit();
                    }
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void CopyExtensionPath()
        {
            if (!Directory.Exists(AppConfig.ExtensionDir)) return;
            try
            {
                Clipboard.SetText(AppConfig.ExtensionDir);
                _progressLabel.ForeColor = UiTheme.Accent;
                _progressLabel.Text = "Kopyaland\u0131: " + AppConfig.ExtensionDir;
            }
            catch { }
        }
    }
}
