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
    internal sealed class ExtensionWizardDialog : Form
    {
        private readonly Font _fBase;
        private readonly Font _fTitle;
        private readonly Font _fStep;
        private readonly Font _fBody;
        private readonly Font _fBtn;
        private readonly Font _fBtnBold;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly long _openedAtUnixMs;
        private volatile bool _alreadyConnectedAtOpen;
        private volatile bool _detected;
        private volatile bool _checking;

        private PillLabel _connBadge;
        private ComboBox _browserCombo;
        private Label _s1Title;
        private Label _s2Title;
        private Label _step1Hint;
        private Label _step2Hint;
        private ModernButton _btnShowFolder;
        private Label _liveFooter;
        private ModernButton _btnDone;

        public ExtensionWizardDialog(Icon ownerIcon, bool fromFreshInstall)
        {
            _fBase = new Font("Segoe UI", 9.2f, FontStyle.Regular);
            _fTitle = new Font("Segoe UI", 12.5f, FontStyle.Bold);
            _fStep = new Font("Segoe UI", 9.2f, FontStyle.Bold);
            _fBody = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            _fBtn = new Font("Segoe UI", 8.6f, FontStyle.Regular);
            _fBtnBold = new Font("Segoe UI", 8.8f, FontStyle.Bold);

            _openedAtUnixMs = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

            DoubleBuffered = true;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Taray\u0131c\u0131ya Ekle (10 Saniye)";
            ClientSize = new Size(480, 412);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = UiTheme.Bg;
            ForeColor = UiTheme.Text;
            Font = _fBase;
            if (ownerIcon != null) Icon = ownerIcon;

            BuildUi(fromFreshInstall);
            ResumeLayout(false);
            PerformLayout();

            _pollTimer = new System.Windows.Forms.Timer();
            _pollTimer.Interval = 1200;
            _pollTimer.Tick += delegate { PollConnectionAsync(); };

            Shown += delegate
            {
                ControlForm.ApplyDarkTitleBar(Handle);
                InitConnectionBaseline();
            };

            FormClosing += delegate
            {
                if (_pollTimer != null) _pollTimer.Stop();
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_pollTimer != null) { _pollTimer.Stop(); _pollTimer.Dispose(); }
                if (_fBase != null) _fBase.Dispose();
                if (_fTitle != null) _fTitle.Dispose();
                if (_fStep != null) _fStep.Dispose();
                if (_fBody != null) _fBody.Dispose();
                if (_fBtn != null) _fBtn.Dispose();
                if (_fBtnBold != null) _fBtnBold.Dispose();
            }
            base.Dispose(disposing);
        }

        private void BuildUi(bool fromFreshInstall)
        {
            Label title = new Label();
            title.Text = fromFreshInstall ? "Son Ad\u0131m: Taray\u0131c\u0131ya Ekle" : "Taray\u0131c\u0131ya Ekle";
            title.Font = _fTitle;
            title.ForeColor = UiTheme.Text;
            title.BackColor = UiTheme.Bg;
            title.AutoEllipsis = true;
            title.MaximumSize = new Size(268, 28);
            title.Location = new Point(20, 18);
            title.AutoSize = true;
            Controls.Add(title);

            _connBadge = new PillLabel();
            _connBadge.Font = _fBtnBold;
            _connBadge.Location = new Point(292, 17);
            _connBadge.Size = new Size(168, 26);
            _connBadge.SetPill("\u25cf Taray\u0131c\u0131 bekleniyor...", UiTheme.Warn, UiTheme.WarnBg, Color.FromArgb(120, 90, 24));
            Controls.Add(_connBadge);

            RoundedCardPanel card1 = new RoundedCardPanel();
            card1.Location = new Point(20, 56);
            card1.Size = new Size(440, 140);
            Controls.Add(card1);

            _s1Title = new Label();
            _s1Title.Text = "1. Taray\u0131c\u0131da Eklentiler sayfas\u0131n\u0131 a\u00e7 ve 'Geli\u015ftirici modu'nu a\u00e7";
            _s1Title.Font = _fStep;
            _s1Title.ForeColor = UiTheme.Text;
            _s1Title.BackColor = UiTheme.Card;
            _s1Title.AutoEllipsis = true;
            _s1Title.Location = new Point(14, 12);
            _s1Title.Size = new Size(412, 22);
            card1.Controls.Add(_s1Title);

            _browserCombo = new ComboBox();
            _browserCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _browserCombo.BackColor = UiTheme.Bg;
            _browserCombo.ForeColor = UiTheme.Text;
            _browserCombo.FlatStyle = FlatStyle.Flat;
            _browserCombo.Font = _fBody;
            _browserCombo.Location = new Point(14, 40);
            _browserCombo.Size = new Size(162, 26);

            List<BrowserInfo> browsers = InstallerAndUpdater.DetectInstalledBrowsers();
            foreach (BrowserInfo bi in browsers) _browserCombo.Items.Add(bi);
            if (_browserCombo.Items.Count == 0)
                _browserCombo.Items.Add(new BrowserInfo { Name = "Varsay\u0131lan Taray\u0131c\u0131", ExePath = null, ExtensionsUrl = "chrome://extensions", IsGecko = false });
            _browserCombo.SelectedIndexChanged += delegate { UpdateWizardModeForBrowser(); };
            _browserCombo.SelectedIndex = 0;
            card1.Controls.Add(_browserCombo);

            ModernButton btnOpenBrowser = MakeWizardButton("Taray\u0131c\u0131y\u0131 A\u00e7 & Adresi Kopyala", new Point(184, 38), new Size(242, 30), false);
            btnOpenBrowser.Click += delegate { HandleOpenBrowserAndCopyUrl(); };
            card1.Controls.Add(btnOpenBrowser);

            _step1Hint = new Label();
            _step1Hint.Text = "Butona bas\u0131nca eklenti adresi panoya kopyalan\u0131r: adres \u00e7ubu\u011funa Ctrl+V \u2192 Enter yap, sa\u011f \u00fcstten 'Geli\u015ftirici modu'nu a\u00e7.";
            _step1Hint.Font = _fBody;
            _step1Hint.ForeColor = UiTheme.Muted;
            _step1Hint.BackColor = UiTheme.Card;
            _step1Hint.Location = new Point(14, 76);
            _step1Hint.Size = new Size(412, 56);
            card1.Controls.Add(_step1Hint);

            RoundedCardPanel card2 = new RoundedCardPanel();
            card2.Location = new Point(20, 206);
            card2.Size = new Size(440, 140);
            Controls.Add(card2);

            _s2Title = new Label();
            _s2Title.Text = "2. 'extension' klas\u00f6r\u00fcn\u00fc eklentiler sayfas\u0131na S\u00dcR\u00dcKLE-BIRAK";
            _s2Title.Font = _fStep;
            _s2Title.ForeColor = UiTheme.Text;
            _s2Title.BackColor = UiTheme.Card;
            _s2Title.AutoEllipsis = true;
            _s2Title.Location = new Point(14, 12);
            _s2Title.Size = new Size(412, 22);
            card2.Controls.Add(_s2Title);

            _btnShowFolder = MakeWizardButton("extension Klas\u00f6r\u00fcn\u00fc G\u00f6ster (S\u00fcr\u00fckle-B\u0131rak)", new Point(14, 38), new Size(294, 34), true);
            _btnShowFolder.Click += delegate { HandleShowFolderForDragDrop(); };
            card2.Controls.Add(_btnShowFolder);

            ModernButton btnCopyDir = MakeWizardButton("Yolu Kopyala", new Point(316, 38), new Size(110, 34), false);
            btnCopyDir.Click += delegate { HandleCopyDirOnly(); };
            card2.Controls.Add(btnCopyDir);

            _step2Hint = new Label();
            _step2Hint.Text = "Se\u00e7ili a\u00e7\u0131lan 'extension' klas\u00f6r\u00fcn\u00fc fareyle taray\u0131c\u0131daki eklentiler sayfas\u0131na b\u0131rakman yeterli (veya 'Paketlenmemi\u015f \u00f6\u011fe y\u00fckle' \u2192 Ctrl+V).";
            _step2Hint.Font = _fBody;
            _step2Hint.ForeColor = UiTheme.Muted;
            _step2Hint.BackColor = UiTheme.Card;
            _step2Hint.Location = new Point(14, 78);
            _step2Hint.Size = new Size(412, 54);
            card2.Controls.Add(_step2Hint);

            _liveFooter = new Label();
            _liveFooter.Text = "Eklenti y\u00fcklendi\u011fi an burada otomatik ye\u015fil onay g\u00f6r\u00fcnecek...";
            _liveFooter.Font = _fBody;
            _liveFooter.ForeColor = UiTheme.Muted;
            _liveFooter.BackColor = UiTheme.Bg;
            _liveFooter.Location = new Point(20, 356);
            _liveFooter.Size = new Size(314, 44);
            Controls.Add(_liveFooter);

            _btnDone = MakeWizardButton("Kapat", new Point(346, 360), new Size(114, 34), false);
            _btnDone.Click += delegate { Close(); };
            Controls.Add(_btnDone);
            UpdateWizardModeForBrowser();
        }

        private bool IsSelectedBrowserGecko()
        {
            BrowserInfo bi = _browserCombo != null ? _browserCombo.SelectedItem as BrowserInfo : null;
            return bi != null && bi.IsGecko;
        }

        private void UpdateWizardModeForBrowser()
        {
            if (_s1Title == null || _s2Title == null || _step1Hint == null || _step2Hint == null || _btnShowFolder == null) return;
            _step1Hint.ForeColor = UiTheme.Muted;
            _step2Hint.ForeColor = UiTheme.Muted;
            if (IsSelectedBrowserGecko())
            {
                _s1Title.Text = "1. Tek t\u0131kla kal\u0131c\u0131 Firefox eklentisini a\u00e7";
                _step1Hint.Text = "Butona bas\u0131nca se\u00e7ili taray\u0131c\u0131da Mozilla imzal\u0131 eklenti kurulum penceresi a\u00e7\u0131l\u0131r \u2014 'Ekle'ye basman yeterli.";
                _s2Title.Text = "2. Veya 'HizliIndirici-firefox.xpi' dosyas\u0131n\u0131 S\u00dcR\u00dcKLE-BIRAK";
                _btnShowFolder.Text = "İmzalı .xpi Dosyasını Göster";
                _step2Hint.Text = "Otomatik a\u00e7\u0131lmazsa a\u00e7\u0131lan 'HizliIndirici-firefox.xpi' dosyas\u0131n\u0131 taray\u0131c\u0131 penceresine s\u00fcr\u00fckle-b\u0131rak.";
            }
            else
            {
                _s1Title.Text = "1. Taray\u0131c\u0131da Eklentiler sayfas\u0131n\u0131 a\u00e7 ve 'Geli\u015ftirici modu'nu a\u00e7";
                _step1Hint.Text = "Butona bas\u0131nca eklenti adresi panoya kopyalan\u0131r: adres \u00e7ubu\u011funa Ctrl+V \u2192 Enter yap, sa\u011f \u00fcstten 'Geli\u015ftirici modu'nu a\u00e7.";
                _s2Title.Text = "2. 'extension' klas\u00f6r\u00fcn\u00fc eklentiler sayfas\u0131na S\u00dcR\u00dcKLE-BIRAK";
                _btnShowFolder.Text = "extension Klas\u00f6r\u00fcn\u00fc G\u00f6ster (S\u00fcr\u00fckle-B\u0131rak)";
                _step2Hint.Text = "Se\u00e7ili a\u00e7\u0131lan 'extension' klas\u00f6r\u00fcn\u00fc fareyle taray\u0131c\u0131daki eklentiler sayfas\u0131na b\u0131rakman yeterli (veya 'Paketlenmemi\u015f \u00f6\u011fe y\u00fckle' \u2192 Ctrl+V).";
            }
            _btnShowFolder.Invalidate();
        }

        private ModernButton MakeWizardButton(string text, Point loc, Size size, bool primary)
        {
            ModernButton b = new ModernButton();
            b.Text = text;
            b.Location = loc;
            b.Size = size;
            b.CornerRadius = 8;
            b.Font = primary ? _fBtnBold : _fBtn;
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
                b.FillNormal = UiTheme.Bg;
                b.FillHover = UiTheme.CardHover;
                b.BorderNormal = UiTheme.Border;
                b.BorderHover = UiTheme.BorderHover;
                b.ForeColor = UiTheme.Text;
            }
            return b;
        }

        private static bool SetClipboardTextSafe(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            try
            {
                Clipboard.SetDataObject(text, true, 6, 50);
                return true;
            }
            catch
            {
                try { Clipboard.SetText(text); return true; } catch { return false; }
            }
        }

        private void HandleOpenBrowserAndCopyUrl()
        {
            BrowserInfo bi = _browserCombo.SelectedItem as BrowserInfo;
            bool gecko = bi != null && bi.IsGecko;
            string url = (bi != null && !string.IsNullOrEmpty(bi.ExtensionsUrl)) ? bi.ExtensionsUrl : "chrome://extensions";
            SetClipboardTextSafe(url);

            if (gecko && bi != null && !string.IsNullOrEmpty(bi.ExePath) && File.Exists(AppConfig.FirefoxXpiPath))
            {
                bool openedXpi = InstallerAndUpdater.LaunchBrowserWithTarget(bi, AppConfig.FirefoxXpiPath);
                _step1Hint.ForeColor = UiTheme.Accent;
                _step1Hint.Text = openedXpi
                    ? string.Format("\u2713 {0} i\u00e7inde imzal\u0131 eklenti a\u00e7\u0131ld\u0131 \u2014 'Ekle'ye basman yeterli!", bi.Name)
                    : "\u2713 Kopyaland\u0131: about:addons (a\u015fa\u011f\u0131dan .xpi dosyas\u0131n\u0131 taray\u0131c\u0131ya s\u00fcr\u00fckle-b\u0131rak)";
                return;
            }

            bool launched = bi != null && !string.IsNullOrEmpty(bi.ExePath) && InstallerAndUpdater.LaunchBrowser(bi);
            _step1Hint.ForeColor = UiTheme.Accent;
            string actionTail = gecko ? "Ctrl+V \u2192 Enter yap" : "Ctrl+V \u2192 Enter yap, Geli\u015ftirici modu'nu a\u00e7";
            _step1Hint.Text = launched
                ? string.Format("\u2713 Kopyaland\u0131: {0}  ({1} a\u00e7\u0131ld\u0131 \u2014 {2})", url, bi.Name, actionTail)
                : string.Format("\u2713 Kopyaland\u0131: {0}  (Adres \u00e7ubu\u011funa {1})", url, actionTail);
        }

        private void HandleShowFolderForDragDrop()
        {
            if (IsSelectedBrowserGecko())
            {
                string xpiPath = File.Exists(AppConfig.FirefoxXpiPath)
                    ? AppConfig.FirefoxXpiPath
                    : Path.Combine(AppConfig.ExtensionFirefoxDir, "manifest.json");
                SetClipboardTextSafe(xpiPath);
                bool opened = InstallerAndUpdater.OpenFirefoxExtensionFolderSelected();
                _step2Hint.ForeColor = UiTheme.Accent;
                _step2Hint.Text = opened
                    ? "\u2713 İmzalı 'HizliIndirici-firefox.xpi' açıldı — dosyayı tarayıcı penceresine sürükle-bırak."
                    : "Klas\u00f6r a\u00e7\u0131lamad\u0131. Yol kopyaland\u0131: " + xpiPath;
                return;
            }
            SetClipboardTextSafe(AppConfig.ExtensionDir);
            bool ok = InstallerAndUpdater.OpenExtensionFolderSelected();
            _step2Hint.ForeColor = UiTheme.Accent;
            _step2Hint.Text = ok
                ? "\u2713 'extension' klas\u00f6r\u00fc a\u00e7\u0131ld\u0131 ve yolu kopyaland\u0131 \u2014 klas\u00f6r\u00fc taray\u0131c\u0131ya s\u00fcr\u00fckle-b\u0131rak."
                : "Klas\u00f6r a\u00e7\u0131lamad\u0131. Yol kopyaland\u0131: " + AppConfig.ExtensionDir;
        }

        private void HandleCopyDirOnly()
        {
            if (IsSelectedBrowserGecko())
            {
                string manifestPath = Path.Combine(AppConfig.ExtensionFirefoxDir, "manifest.json");
                if (SetClipboardTextSafe(manifestPath))
                {
                    _step2Hint.ForeColor = UiTheme.Accent;
                    _step2Hint.Text = "\u2713 manifest.json yolu kopyaland\u0131 \u2014 'Ge\u00e7ici Eklenti Y\u00fckle' \u2192 Ctrl+V \u2192 Enter.";
                }
                return;
            }
            if (SetClipboardTextSafe(AppConfig.ExtensionDir))
            {
                _step2Hint.ForeColor = UiTheme.Accent;
                _step2Hint.Text = "\u2713 Klas\u00f6r yolu kopyaland\u0131 \u2014 'Paketlenmemi\u015f \u00f6\u011fe y\u00fckle' \u2192 Ctrl+V \u2192 Enter.";
            }
        }

        private void InitConnectionBaseline()
        {
            Thread t = new Thread(delegate()
            {
                Dictionary<string, object> health = InstallerAndUpdater.QueryHealth(700);
                bool online = health != null;
                bool conn = online && JsonUtil.GetBool(health, "extension_connected", false);
                _alreadyConnectedAtOpen = conn;
                SafeWizardUi(delegate
                {
                    if (!online)
                    {
                        _connBadge.SetPill("\u25cf Servis Kapal\u0131", UiTheme.Err, UiTheme.ErrBg, Color.FromArgb(120, 44, 52));
                        _liveFooter.ForeColor = UiTheme.Warn;
                        _liveFooter.Text = "Arka plan servisi kapal\u0131 g\u00f6r\u00fcn\u00fcyor. Eklentiyi ekledikten sonra ana pencereden 'Ba\u015flat'a bas\u0131n.";
                    }
                    else if (conn && !_detected)
                    {
                        _connBadge.SetPill("\u25cf Mevcut taray\u0131c\u0131 ba\u011fl\u0131", UiTheme.Accent, Color.FromArgb(16, 38, 52), Color.FromArgb(30, 90, 120));
                        _liveFooter.Text = "Bir taray\u0131c\u0131 zaten ba\u011fl\u0131. Ba\u015fka bir taray\u0131c\u0131ya ekledi\u011finde otomatik alg\u0131lanacak...";
                    }
                    if (!_detected && !IsDisposed) _pollTimer.Start();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void PollConnectionAsync()
        {
            if (_detected || _checking || IsDisposed) return;
            _checking = true;
            Thread t = new Thread(delegate()
            {
                try
                {
                    Dictionary<string, object> health = InstallerAndUpdater.QueryHealth(700);
                    if (health == null) return;
                    bool conn = JsonUtil.GetBool(health, "extension_connected", false);
                    long lastPing = 0;
                    object rawPing;
                    if (health.TryGetValue("extension_last_ping", out rawPing) && rawPing != null)
                    {
                        try { lastPing = Convert.ToInt64(rawPing); } catch { }
                    }
                    bool freshConnection = _alreadyConnectedAtOpen
                        ? (lastPing >= _openedAtUnixMs)
                        : conn;
                    if (freshConnection)
                    {
                        _detected = true;
                        SafeWizardUi(delegate
                        {
                            _pollTimer.Stop();
                            _connBadge.SetPill("\u25cf Eklenti Ba\u011fl\u0131 \u2713", UiTheme.Ok, UiTheme.OkBg, Color.FromArgb(34, 92, 58));
                            _liveFooter.ForeColor = UiTheme.Ok;
                            _liveFooter.Text = "\u2713 Harika! Eklenti taray\u0131c\u0131ya ba\u015far\u0131yla ba\u011fland\u0131. Art\u0131k bu pencereyi kapatabilirsin!";
                            _btnDone.Text = "Tamam, Kapat";
                            _btnDone.FillNormal = UiTheme.PrimaryBg;
                            _btnDone.FillHover = UiTheme.PrimaryHover;
                            _btnDone.BorderNormal = UiTheme.PrimaryBg;
                            _btnDone.BorderHover = UiTheme.PrimaryHover;
                            _btnDone.ForeColor = UiTheme.PrimaryFg;
                            _btnDone.Invalidate();
                        });
                    }
                    else
                    {
                        SafeWizardUi(delegate
                        {
                            if (!_detected && _connBadge.Text.IndexOf("Kapal", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                _connBadge.SetPill("\u25cf Taray\u0131c\u0131 bekleniyor...", UiTheme.Warn, UiTheme.WarnBg, Color.FromArgb(120, 90, 24));
                                _liveFooter.ForeColor = UiTheme.Muted;
                                _liveFooter.Text = "Eklenti y\u00fcklendi\u011fi an burada otomatik ye\u015fil onay g\u00f6r\u00fcnecek...";
                            }
                        });
                    }
                }
                finally
                {
                    _checking = false;
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void SafeWizardUi(Action act)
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
    }
}
