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
}
