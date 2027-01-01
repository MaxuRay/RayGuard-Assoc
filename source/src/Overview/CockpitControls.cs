using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GuardDesktop
{
    /// <summary>概览页强调色：冷色用于 CPU / 扫描，暖色只落在系统盘等小面积标记上。</summary>
    internal static class CockpitPalette
    {
        // 同一层级的读数和交互表面共用顶光与边缘，系统高对比度下只画纯色。
        internal static void DrawSurface(Graphics g, Rectangle r, int radius, Color fill, Color border, bool raised)
        {
            if (r.Width < 2 || r.Height < 2) return;
            using (GraphicsPath path = UiPaths.Rounded(r, Math.Min(radius, Math.Min(r.Width, r.Height) / 2)))
            {
                if (SystemInformation.HighContrast || !raised)
                {
                    using (Brush face = new SolidBrush(fill)) g.FillPath(face, path);
                }
                else
                {
                    Color top = ThemeManager.Mix(fill, Color.White, ThemeManager.IsDark ? 2 : 1);
                    Color bottom = fill;
                    using (Brush face = new LinearGradientBrush(r, top, bottom, 75F)) g.FillPath(face, path);
                    if (r.Width > radius * 2)
                        using (Pen light = new Pen(Color.FromArgb(ThemeManager.IsDark ? 20 : 78, Color.White)))
                            g.DrawLine(light, r.Left + radius, r.Top + 1, r.Right - radius, r.Top + 1);
                }
                using (Pen edge = new Pen(border)) g.DrawPath(edge, path);
            }
        }

        public static Color AccentAt(int index)
        {
            bool dark = ThemeManager.IsDark;
            switch (index % 4)
            {
                case 0: return ThemeManager.Accent;
                case 1: return ThemeManager.Mix(ThemeManager.Accent, ThemeManager.SubText, 38);
                case 2: return dark ? Color.FromArgb(153, 190, 206) : Color.FromArgb(62, 102, 124);
                default: return ThemeManager.SubText;
            }
        }
    }

    /// <summary>设备身份监控舱：浅中性底 + 细框，只保留小面积冷暖强调。</summary>
    internal class CockpitBanner : Panel, IThemeAware
    {
        public Action ApplyContentColors;

        public CockpitBanner()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            BackColor = ThemeManager.SurfaceAlt;
        }

        public void ApplyTheme(bool dark)
        {
            if (ApplyContentColors != null) ApplyContentColors();
            Invalidate(true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(SystemInformation.HighContrast ? SystemColors.Window : ThemeManager.FormBack);
            Rectangle r = new Rectangle(0, 0, Width, Height);
            if (r.Width <= 2 || r.Height <= 2) return;
            bool hc = SystemInformation.HighContrast;
            using (GraphicsPath path = UiPaths.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), UiMetrics.S(10)))
            {
                using (SolidBrush fill = new SolidBrush(hc ? SystemColors.Window : ThemeManager.SurfaceAlt))
                    g.FillPath(fill, path);
                using (Pen border = new Pen(hc ? SystemColors.ControlDark : ThemeManager.Border))
                    g.DrawPath(border, path);
            }
        }
    }

    /// <summary>监控舱里的紧凑读数胶囊：上标签下数值，中性底、细框、左侧小色点。</summary>
    internal class CockpitChip : Control, IThemeAware
    {
        private string caption = "";
        private string value = "";
        public int Accent;

        private readonly Font captionFont = new Font("Microsoft YaHei UI", 8F);
        private readonly Font readingFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        internal int ReadingHeight { get { return captionFont.Height + readingFont.Height + UiMetrics.S(12); } }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { captionFont.Dispose(); readingFont.Dispose(); }
            base.Dispose(disposing);
        }

        public CockpitChip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = ReadingHeight;
            Width = UiMetrics.S(112);
            TabStop = false;
        }

        public void SetValues(string captionText, string valueText)
        {
            caption = captionText == null ? "" : captionText;
            value = valueText == null ? "" : valueText;
            AccessibleName = caption + " " + value;
            Invalidate();
        }

        public void ApplyTheme(bool dark) { Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            bool hc = SystemInformation.HighContrast;
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            g.Clear(hc ? SystemColors.Window : ThemeManager.SurfaceAlt);
            CockpitPalette.DrawSurface(g, r, UiMetrics.S(11), hc ? SystemColors.Window : ThemeManager.Surface,
                hc ? SystemColors.ControlDark : ThemeManager.Border, true);
            if (!hc)
            {
                using (SolidBrush dot = new SolidBrush(CockpitPalette.AccentAt(Accent)))
                    g.FillRectangle(dot, UiMetrics.S(8), (Height - UiMetrics.S(14)) / 2, UiMetrics.S(3), UiMetrics.S(14));
            }
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            int x = UiMetrics.S(18), w = Math.Max(1, Width - x - UiMetrics.S(6));
            int y = (Height - captionFont.Height - readingFont.Height) / 2;
            TextRenderer.DrawText(g, caption, captionFont, new Rectangle(x, y, w, captionFont.Height),
                hc ? SystemColors.ControlText : ThemeManager.SubText, flags);
            TextRenderer.DrawText(g, value, readingFont, new Rectangle(x, y + captionFont.Height, w, readingFont.Height),
                hc ? SystemColors.ControlText : ThemeManager.Text, flags);
        }
    }

    /// <summary>监控舱按钮：主按钮强调色实底，次按钮中性描边，保留键盘焦点框。</summary>
    internal class CockpitButton : Button, IThemeAware
    {
        private bool primary;
        private bool hover, pressed;

        public bool Primary { get { return primary; } set { primary = value; Invalidate(); } }

        public CockpitButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            TabStop = true;
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        }

        public void ApplyTheme(bool dark) { Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { pressed = false; Invalidate(); base.OnLostFocus(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { pressed = false; Invalidate(); base.OnMouseCaptureChanged(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { pressed = true; Invalidate(); } base.OnKeyDown(e); }
        protected override void OnKeyUp(KeyEventArgs e) { pressed = false; Invalidate(); base.OnKeyUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            bool hc = SystemInformation.HighContrast;
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            Color fill, border, fore;
            if (hc)
            {
                fill = !Enabled ? SystemColors.Control : (primary ? SystemColors.Highlight : SystemColors.Window);
                border = SystemColors.ControlDark;
                fore = !Enabled ? SystemColors.GrayText : (primary ? SystemColors.HighlightText : SystemColors.ControlText);
            }
            else if (!Enabled)
            {
                fill = ThemeManager.Surface;
                border = ThemeManager.Border;
                fore = ThemeManager.SubText;
            }
            else if (primary)
            {
                fill = ThemeManager.Mix(ThemeManager.Accent, ThemeManager.Text, pressed ? 18 : hover ? 8 : 0);
                border = ThemeManager.Mix(ThemeManager.Accent, ThemeManager.Border, 40);
                fore = ThemeManager.IsDark ? ThemeManager.FormBack : Color.White;
            }
            else
            {
                fill = pressed ? ThemeManager.Border : hover ? ThemeManager.ButtonBack : ThemeManager.Surface;
                border = ThemeManager.Border;
                fore = ThemeManager.Text;
            }
            g.Clear(hc ? SystemColors.Window : Parent is CockpitBanner ? ThemeManager.SurfaceAlt : ThemeManager.Surface);
            CockpitPalette.DrawSurface(g, r, UiMetrics.S(8), fill, border, Enabled && !pressed && !primary);
            using (Font f = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold))
                TextRenderer.DrawText(g, Text, f, r, fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues)
            {
                Rectangle fr = Rectangle.Inflate(r, -UiMetrics.S(3), -UiMetrics.S(3));
                ControlPaint.DrawFocusRectangle(g, fr, fore, fill);
            }
        }
    }

    /// <summary>接口设备状态胶囊：实时 / 扫描中 / 失败 / 无设备。</summary>
    internal class CockpitPill : Control, IThemeAware
    {
        private string text = "";
        private string kind = "idle";

        public CockpitPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = UiMetrics.Reading(20);
            Width = UiMetrics.S(60);
            TabStop = false;
        }

        public void SetState(string textValue, string kindValue)
        {
            text = textValue == null ? "" : textValue;
            kind = kindValue == null ? "idle" : kindValue;
            using (Font f = new Font("Microsoft YaHei UI", 7.5F, FontStyle.Bold))
                Width = TextRenderer.MeasureText(text, f).Width + UiMetrics.S(28);
            Height = UiMetrics.Reading(20);
            AccessibleName = "接口设备状态 " + text;
            Invalidate();
        }

        public void ApplyTheme(bool dark) { Invalidate(); }

        private Color KindColor()
        {
            switch (kind)
            {
                case "live": return ThemeManager.Accent;
                case "scan": return CockpitPalette.AccentAt(0);
                case "error": return CockpitPalette.AccentAt(2);
                case "none": return CockpitPalette.AccentAt(3);
                default: return ThemeManager.SubText;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            bool hc = SystemInformation.HighContrast;
            Color tone = KindColor();
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            g.Clear(hc ? SystemColors.Control : ThemeManager.SurfaceAlt);
            using (GraphicsPath path = UiPaths.Rounded(r, UiMetrics.S(10)))
            {
                Color fill = hc ? SystemColors.Window : ThemeManager.Mix(ThemeManager.Surface, tone, ThemeManager.IsDark ? 18 : 8);
                Color border = hc ? SystemColors.ControlDark : ThemeManager.Mix(ThemeManager.Border, tone, 45);
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                using (Pen p = new Pen(border)) g.DrawPath(p, path);
            }
            if (!hc)
            {
                using (SolidBrush dot = new SolidBrush(tone)) g.FillEllipse(dot, UiMetrics.S(9), Height / 2 - UiMetrics.S(3), UiMetrics.S(6), UiMetrics.S(6));
            }
            using (Font f = new Font("Microsoft YaHei UI", 7.5F, FontStyle.Bold))
                TextRenderer.DrawText(g, text, f, new Rectangle(UiMetrics.S(19), 0, Math.Max(0, Width - UiMetrics.S(24)), Height),
                    hc ? SystemColors.ControlText : ThemeManager.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>接口设备卡片顶部：中性底 + 细底线，不再使用强调色渐变。</summary>
    internal class CockpitBand : Panel, IThemeAware
    {
        public CockpitBand()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }

        public void ApplyTheme(bool dark) { Invalidate(); }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = new Rectangle(0, 0, Width, Height);
            if (r.Width <= 2 || r.Height <= 2) return;
            bool hc = SystemInformation.HighContrast;
            using (SolidBrush b = new SolidBrush(hc ? SystemColors.Control : ThemeManager.SurfaceAlt))
                g.FillRectangle(b, r);
            if (!hc)
            {
                using (Pen line = new Pen(ThemeManager.Border))
                    g.DrawLine(line, 0, Height - 1, Width, Height - 1);
                using (SolidBrush mark = new SolidBrush(CockpitPalette.AccentAt(1)))
                    g.FillRectangle(mark, UiMetrics.S(14), UiMetrics.S(8), UiMetrics.S(3), Math.Max(UiMetrics.S(4), Height - UiMetrics.S(16)));
            }
        }
    }

}
