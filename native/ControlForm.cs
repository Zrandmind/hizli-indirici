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
    internal static class UiTheme
    {
        public static readonly Color Bg = Color.FromArgb(12, 13, 16);
        public static readonly Color Card = Color.FromArgb(19, 21, 26);
        public static readonly Color CardHover = Color.FromArgb(29, 32, 40);
        public static readonly Color Border = Color.FromArgb(38, 41, 51);
        public static readonly Color BorderHover = Color.FromArgb(68, 74, 90);
        public static readonly Color Divider = Color.FromArgb(30, 33, 41);
        public static readonly Color Text = Color.FromArgb(244, 244, 245);
        public static readonly Color Muted = Color.FromArgb(156, 163, 175);
        public static readonly Color PrimaryBg = Color.FromArgb(244, 244, 245);
        public static readonly Color PrimaryHover = Color.FromArgb(255, 255, 255);
        public static readonly Color PrimaryFg = Color.FromArgb(12, 13, 16);
        public static readonly Color Accent = Color.FromArgb(228, 228, 231);
        public static readonly Color Amber = Color.FromArgb(245, 158, 11);
        public static readonly Color Ok = Color.FromArgb(34, 197, 94);
        public static readonly Color OkBg = Color.FromArgb(18, 36, 26);
        public static readonly Color Warn = Color.FromArgb(245, 158, 11);
        public static readonly Color WarnBg = Color.FromArgb(40, 31, 16);
        public static readonly Color Err = Color.FromArgb(239, 68, 68);
        public static readonly Color ErrBg = Color.FromArgb(44, 20, 23);

        public static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = Math.Max(2, radius * 2);
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class RoundedCardPanel : Panel
    {
        public int CornerRadius = 10;
        public Color FillColor = UiTheme.Card;
        public Color BorderColor = UiTheme.Border;

        public RoundedCardPanel()
        {
            DoubleBuffered = true;
            BackColor = UiTheme.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 2 || Height <= 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = UiTheme.RoundedRect(rect, CornerRadius))
            using (SolidBrush br = new SolidBrush(FillColor))
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(br, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    internal sealed class PillLabel : Control
    {
        public Color FillColor = UiTheme.Card;
        public Color BorderColor = UiTheme.Border;

        public PillLabel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = UiTheme.Bg;
            ForeColor = UiTheme.Muted;
        }

        public void SetPill(string text, Color fg, Color bg, Color border)
        {
            Text = text;
            ForeColor = fg;
            FillColor = bg;
            BorderColor = border;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 2 || Height <= 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = UiTheme.RoundedRect(rect, Height / 2))
            using (SolidBrush br = new SolidBrush(FillColor))
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(br, path);
                e.Graphics.DrawPath(pen, path);
            }
            Rectangle textRect = Rectangle.Inflate(ClientRectangle, -10, 0);
            if (textRect.Width > 0)
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    Text,
                    Font,
                    textRect,
                    ForeColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }

    internal sealed class ModernButton : Button
    {
        public int CornerRadius = 8;
        public Color FillNormal = UiTheme.Card;
        public Color FillHover = UiTheme.CardHover;
        public Color BorderNormal = UiTheme.Border;
        public Color BorderHover = UiTheme.BorderHover;
        private bool _hover;

        public ModernButton()
        {
            DoubleBuffered = true;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = UiTheme.Bg;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { if (!Enabled) _hover = false; Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 2 || Height <= 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = !Enabled ? Color.FromArgb(20, 22, 27) : (_hover ? FillHover : FillNormal);
            Color bd = !Enabled ? UiTheme.Divider : (_hover ? BorderHover : BorderNormal);
            Color fg = !Enabled ? Color.FromArgb(92, 98, 112) : ForeColor;

            Color parentBg = (Parent is RoundedCardPanel) ? ((RoundedCardPanel)Parent).FillColor : (Parent != null ? Parent.BackColor : UiTheme.Bg);
            using (SolidBrush clear = new SolidBrush(parentBg))
            {
                e.Graphics.FillRectangle(clear, ClientRectangle);
            }
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = UiTheme.RoundedRect(rect, CornerRadius))
            using (SolidBrush br = new SolidBrush(bg))
            using (Pen pen = new Pen(bd, 1f))
            {
                e.Graphics.FillPath(br, path);
                e.Graphics.DrawPath(pen, path);
            }
            Rectangle textRect = Rectangle.Inflate(ClientRectangle, -8, 0);
            if (textRect.Width > 0)
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    Text,
                    Font,
                    textRect,
                    fg,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
        }
    }

    internal sealed class ModernProgressBar : Control
    {
        private int _value;
        private bool _marquee;
        private int _marqueePos;
        private System.Windows.Forms.Timer _anim;

        public ModernProgressBar()
        {
            DoubleBuffered = true;
            BackColor = UiTheme.Bg;
        }

        public int Value
        {
            get { return _value; }
            set { _value = Math.Max(0, Math.Min(100, value)); Invalidate(); }
        }

        public bool Marquee
        {
            get { return _marquee; }
            set
            {
                _marquee = value;
                if (value)
                {
                    if (_anim == null)
                    {
                        _anim = new System.Windows.Forms.Timer();
                        _anim.Interval = 35;
                        _anim.Tick += delegate { _marqueePos = (_marqueePos + 6) % Math.Max(40, Width + 80); Invalidate(); };
                    }
                    _anim.Start();
                }
                else if (_anim != null)
                {
                    _anim.Stop();
                }
                Invalidate();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _anim != null) { _anim.Stop(); _anim.Dispose(); _anim = null; }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 2 || Height <= 2) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle track = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath tp = UiTheme.RoundedRect(track, Height / 2))
            using (SolidBrush tb = new SolidBrush(UiTheme.Divider))
            {
                e.Graphics.FillPath(tb, tp);
                e.Graphics.SetClip(tp);
                if (_marquee)
                {
                    int w = Math.Max(60, Width / 3);
                    Rectangle seg = new Rectangle(_marqueePos - w, 0, w, Height);
                    using (SolidBrush fb = new SolidBrush(UiTheme.PrimaryBg))
                    {
                        e.Graphics.FillRectangle(fb, seg);
                    }
                }
                else if (_value > 0)
                {
                    int fw = Math.Max(Height, (int)(Width * (_value / 100.0)));
                    Rectangle fill = new Rectangle(0, 0, fw, Height);
                    using (SolidBrush fb = new SolidBrush(UiTheme.PrimaryBg))
                    {
                        e.Graphics.FillRectangle(fb, fill);
                    }
                }
                e.Graphics.ResetClip();
            }
        }
    }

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
                // Windows 11 rounded corners (DWMWCP_ROUND = 2)
                int round = 2;
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            }
            catch { }
            try
            {
                // Match matte Obsidian Graphite title bar (#0c0d10 in BGR)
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
            // Header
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

            // Info / update banner
            _infoBanner = new Label();
            _infoBanner.Text = "YouTube, X, Instagram ve TikTok i\u00e7in tek dosyal\u0131k yerel indirme motoru.";
            _infoBanner.Font = _fontBody;
            _infoBanner.ForeColor = UiTheme.Muted;
            _infoBanner.BackColor = UiTheme.Bg;
            _infoBanner.Location = new Point(22, 52);
            _infoBanner.Size = new Size(432, 38);
            Controls.Add(_infoBanner);

            // Status Card (6 crisp aligned rows)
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

            // Progress area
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

            // Primary action button
            _btnPrimary = MakeButton("Kur ve Ba\u015flat", new Point(22, 322), new Size(432, 38), true);
            _btnPrimary.Click += delegate { RunInstallOrUpdate(); };
            Controls.Add(_btnPrimary);

            // Secondary row (4 clean rounded buttons)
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

            // Footer tip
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

                    bool serviceMismatch = !string.IsNullOrEmpty(runningVer) && runningVer != AppConfig.AppVersion;
                    bool extMismatch = !string.IsNullOrEmpty(extVer) && extVer != AppConfig.AppVersion;
                    bool newerAvailable = serviceMismatch || extMismatch;

                    if (!installed)
                    {
                        _btnPrimary.Text = "Kur ve Ba\u015flat";
                        _infoBanner.Text = "Tek t\u0131kla t\u00fcm ara\u00e7lar\u0131 kurar ve arka planda sessizce ba\u015flat\u0131r (Python gerekmez).";
                        _infoBanner.ForeColor = UiTheme.Muted;
                    }
                    else if (newerAvailable)
                    {
                        string oldV = serviceMismatch ? runningVer : (extMismatch ? extVer : "eski");
                        _btnPrimary.Text = string.Format("G\u00fcncelle (v{0} \u2192 v{1})", oldV, AppConfig.AppVersion);
                        _infoBanner.Text = "Yeni s\u00fcr\u00fcm haz\u0131r! G\u00fcncelle'ye bas\u0131nca eski servis ve eklenti otomatik yenilenir.";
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
                    _btnCopyPath.Enabled = extReady;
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

                    if (ok && (!wasInstalledBefore || !extEverConnected))
                    {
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
        private Label _step1Hint;
        private Label _step2Hint;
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

            // Step 1 Card
            RoundedCardPanel card1 = new RoundedCardPanel();
            card1.Location = new Point(20, 56);
            card1.Size = new Size(440, 140);
            Controls.Add(card1);

            Label s1Title = new Label();
            s1Title.Text = "1. Taray\u0131c\u0131da Eklentiler sayfas\u0131n\u0131 a\u00e7 ve 'Geli\u015ftirici modu'nu a\u00e7";
            s1Title.Font = _fStep;
            s1Title.ForeColor = UiTheme.Text;
            s1Title.BackColor = UiTheme.Card;
            s1Title.AutoEllipsis = true;
            s1Title.Location = new Point(14, 12);
            s1Title.Size = new Size(412, 22);
            card1.Controls.Add(s1Title);

            _browserCombo = new ComboBox();
            _browserCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _browserCombo.BackColor = UiTheme.Bg;
            _browserCombo.ForeColor = UiTheme.Text;
            _browserCombo.FlatStyle = FlatStyle.Flat;
            _browserCombo.Font = _fBody;
            _browserCombo.Location = new Point(14, 40);
            _browserCombo.Size = new Size(162, 26);

            List<BrowserInfo> browsers = InstallerAndUpdater.DetectChromiumBrowsers();
            foreach (BrowserInfo bi in browsers) _browserCombo.Items.Add(bi);
            if (_browserCombo.Items.Count == 0)
                _browserCombo.Items.Add(new BrowserInfo { Name = "Varsay\u0131lan Taray\u0131c\u0131", ExePath = null, ExtensionsUrl = "chrome://extensions" });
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

            // Step 2 Card
            RoundedCardPanel card2 = new RoundedCardPanel();
            card2.Location = new Point(20, 206);
            card2.Size = new Size(440, 140);
            Controls.Add(card2);

            Label s2Title = new Label();
            s2Title.Text = "2. 'extension' klas\u00f6r\u00fcn\u00fc eklentiler sayfas\u0131na S\u00dcR\u00dcKLE-BIRAK";
            s2Title.Font = _fStep;
            s2Title.ForeColor = UiTheme.Text;
            s2Title.BackColor = UiTheme.Card;
            s2Title.AutoEllipsis = true;
            s2Title.Location = new Point(14, 12);
            s2Title.Size = new Size(412, 22);
            card2.Controls.Add(s2Title);

            ModernButton btnShowFolder = MakeWizardButton("extension Klas\u00f6r\u00fcn\u00fc G\u00f6ster (S\u00fcr\u00fckle-B\u0131rak)", new Point(14, 38), new Size(294, 34), true);
            btnShowFolder.Click += delegate { HandleShowFolderForDragDrop(); };
            card2.Controls.Add(btnShowFolder);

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

            // Bottom live bar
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
            string url = (bi != null && !string.IsNullOrEmpty(bi.ExtensionsUrl)) ? bi.ExtensionsUrl : "chrome://extensions";
            SetClipboardTextSafe(url);

            bool launched = bi != null && !string.IsNullOrEmpty(bi.ExePath) && InstallerAndUpdater.LaunchBrowser(bi);
            _step1Hint.ForeColor = UiTheme.Accent;
            _step1Hint.Text = launched
                ? string.Format("\u2713 Kopyaland\u0131: {0}  ({1} a\u00e7\u0131ld\u0131 \u2014 Ctrl+V \u2192 Enter yap, Geli\u015ftirici modu'nu a\u00e7)", url, bi.Name)
                : string.Format("\u2713 Kopyaland\u0131: {0}  (Adres \u00e7ubu\u011funa Ctrl+V \u2192 Enter yap, Geli\u015ftirici modu'nu a\u00e7)", url);
        }

        private void HandleShowFolderForDragDrop()
        {
            SetClipboardTextSafe(AppConfig.ExtensionDir);
            bool opened = InstallerAndUpdater.OpenExtensionFolderSelected();
            _step2Hint.ForeColor = UiTheme.Accent;
            _step2Hint.Text = opened
                ? "\u2713 'extension' klas\u00f6r\u00fc a\u00e7\u0131ld\u0131 ve yolu kopyaland\u0131 \u2014 klas\u00f6r\u00fc taray\u0131c\u0131ya s\u00fcr\u00fckle-b\u0131rak."
                : "Klas\u00f6r a\u00e7\u0131lamad\u0131. Yol kopyaland\u0131: " + AppConfig.ExtensionDir;
        }

        private void HandleCopyDirOnly()
        {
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
