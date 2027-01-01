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
    /// <summary>
    /// 核心系统指标卡：浅中性底、细框、环形刻度 + 带单位读数 + “采样时刻”。
    /// 百分比只用于 CPU / 内存 / 系统盘；运行时长使用独立的 CockpitMetric。
    /// </summary>
    internal class CockpitGauge : Control, IThemeAware
    {
        public string CardTitle = "";
        public string CardValue = "";
        public string CardSub = "";
        public double Percent = -1;
        public int Accent = 0;
        public DateTime SampleAt = DateTime.MinValue;

        public CockpitGauge()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = ThemeManager.Surface;
            TabStop = false;
        }

        public void ApplyTheme(bool dark) { BackColor = SystemInformation.HighContrast ? SystemColors.Window : ThemeManager.Surface; Invalidate(); }

        public void SetValues(string title, string value, string sub, double percent, DateTime sampleAt)
        {
            CardTitle = title; CardValue = value; CardSub = sub; Percent = percent; SampleAt = sampleAt;
            AccessibleName = title + " " + value + " " + sub +
                (sampleAt == DateTime.MinValue ? "" : " 采样时刻 " + sampleAt.ToString("HH:mm:ss"));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            bool hc = SystemInformation.HighContrast;
            Color tint = hc ? SystemColors.Highlight : CockpitPalette.AccentAt(Accent);
            g.Clear(hc ? SystemColors.Window : ThemeManager.FormBack);
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            if (r.Width <= 4 || r.Height <= 4) return;

            CockpitPalette.DrawSurface(g, r, UiMetrics.S(12), hc ? SystemColors.Window : ThemeManager.Surface,
                hc ? SystemColors.WindowText : ThemeManager.Border, true);
            if (!hc)
            {
                using (SolidBrush mark = new SolidBrush(tint))
                    g.FillRectangle(mark, UiMetrics.Reading(14), UiMetrics.Reading(10), UiMetrics.Reading(3), UiMetrics.Reading(14));
            }

            string sample = SampleAt == DateTime.MinValue ? "" : "采样时刻 " + SampleAt.ToString("HH:mm:ss");
            int titleLeft = UiMetrics.Reading(24);
            using (Font ft = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold))
                TextRenderer.DrawText(g, CardTitle, ft,
                    new Rectangle(titleLeft, UiMetrics.Reading(8), Math.Max(0, r.Width - titleLeft - UiMetrics.Reading(14)), UiMetrics.Reading(19)),
                    hc ? SystemColors.ControlText : ThemeManager.SubText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (!string.IsNullOrEmpty(sample))
            {
                using (Font fs = new Font("Microsoft YaHei UI", 7F))
                    TextRenderer.DrawText(g, sample, fs,
                        new Rectangle(UiMetrics.Reading(14), UiMetrics.Reading(27), Math.Max(0, r.Width - UiMetrics.Reading(28)), UiMetrics.Reading(14)),
                        hc ? SystemColors.ControlText : ThemeManager.SubText,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }

            int radius = Math.Min(UiMetrics.Reading(24), Height / 2 - UiMetrics.Reading(28));
            if (radius < UiMetrics.Reading(14)) radius = UiMetrics.Reading(14);
            int cx = UiMetrics.Reading(48);
            int cy = Height / 2 + UiMetrics.Reading(8);
            int penW = UiMetrics.Reading(8);

            using (Pen track = new Pen(hc ? SystemColors.ControlDark : ThemeManager.Mix(ThemeManager.Surface, ThemeManager.Border, 55), penW))
            {
                track.StartCap = LineCap.Round;
                track.EndCap = LineCap.Round;
                g.DrawArc(track, cx - radius, cy - radius, radius * 2, radius * 2, -90, 359.9f);
            }

            if (Percent >= 0)
            {
                float clamped = (float)Math.Max(0, Math.Min(100, Percent));
                float sweep = Math.Max(0.5f, clamped * 3.6f);
                using (Pen arc = new Pen(tint, penW))
                {
                    arc.StartCap = LineCap.Round;
                    arc.EndCap = LineCap.Round;
                    g.DrawArc(arc, cx - radius, cy - radius, radius * 2, radius * 2, -90, sweep);
                }
                double rad = clamped * 3.6 * Math.PI / 180.0 - Math.PI / 2.0;
                int dotX = cx + (int)(Math.Cos(rad) * radius);
                int dotY = cy + (int)(Math.Sin(rad) * radius);
                using (SolidBrush dot = new SolidBrush(tint)) g.FillEllipse(dot, dotX - UiMetrics.Reading(3), dotY - UiMetrics.Reading(3), UiMetrics.Reading(6), UiMetrics.Reading(6));
            }

            for (int i = 0; i < 12; i++)
            {
                double a = i * Math.PI / 6.0 - Math.PI / 2.0;
                int outer = radius + (i % 3 == 0 ? UiMetrics.Reading(9) : UiMetrics.Reading(7));
                int x1 = cx + (int)(Math.Cos(a) * (radius + UiMetrics.Reading(5)));
                int y1 = cy + (int)(Math.Sin(a) * (radius + UiMetrics.Reading(5)));
                int x2 = cx + (int)(Math.Cos(a) * outer);
                int y2 = cy + (int)(Math.Sin(a) * outer);
                using (Pen tick = new Pen(hc ? SystemColors.ControlDark : Color.FromArgb(70, ThemeManager.SubText), 1))
                    g.DrawLine(tick, x1, y1, x2, y2);
            }

            int readX = cx + radius + UiMetrics.Reading(17);
            int readW = Math.Max(UiMetrics.Reading(48), r.Width - readX - UiMetrics.Reading(14));
            using (Font fv = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold))
                TextRenderer.DrawText(g, CardValue, fv, new Rectangle(readX, cy - UiMetrics.Reading(17), readW, UiMetrics.Reading(34)),
                    hc ? SystemColors.ControlText : ThemeManager.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            using (Font fs = new Font("Microsoft YaHei UI", 7.5F))
                TextRenderer.DrawText(g, CardSub, fs, new Rectangle(UiMetrics.Reading(14), Height - UiMetrics.Reading(30), Math.Max(0, r.Width - UiMetrics.Reading(28)), UiMetrics.Reading(19)),
                    hc ? SystemColors.ControlText : ThemeManager.SubText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            int barX = UiMetrics.Reading(14);
            int barW = Math.Max(UiMetrics.Reading(20), r.Width - barX - UiMetrics.Reading(14));
            int barY = Height - UiMetrics.Reading(12);
            using (GraphicsPath trackPath = UiPaths.Rounded(new Rectangle(barX, barY, barW, UiMetrics.Reading(3)), UiMetrics.Reading(2)))
            using (SolidBrush trackBrush = new SolidBrush(hc ? SystemColors.ControlDark : ThemeManager.Mix(ThemeManager.Surface, ThemeManager.Border, 60)))
                g.FillPath(trackBrush, trackPath);
            if (Percent >= 0)
            {
                int fillW = (int)(barW * Math.Max(0, Math.Min(100, Percent)) / 100.0);
                if (fillW > UiMetrics.Reading(2))
                {
                    using (GraphicsPath fillPath = UiPaths.Rounded(new Rectangle(barX, barY, fillW, UiMetrics.Reading(3)), UiMetrics.Reading(2)))
                    using (SolidBrush fillBrush = new SolidBrush(tint))
                        g.FillPath(fillBrush, fillPath);
                }
            }
        }
    }

    /// <summary>运行时长等“非百分比”指标：独立卡片，没有百分比环和进度条。</summary>
    internal class CockpitMetric : Control, IThemeAware
    {
        public string CardTitle = "";
        public string CardValue = "";
        public string CardSub = "";
        public int Accent = 3;
        public DateTime SampleAt = DateTime.MinValue;

        public CockpitMetric()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = ThemeManager.Surface;
            TabStop = false;
        }

        public void ApplyTheme(bool dark) { BackColor = SystemInformation.HighContrast ? SystemColors.Window : ThemeManager.Surface; Invalidate(); }

        public void SetValues(string title, string value, string sub, DateTime sampleAt)
        {
            CardTitle = title; CardValue = value; CardSub = sub; SampleAt = sampleAt;
            AccessibleName = title + " " + value + " " + sub +
                (sampleAt == DateTime.MinValue ? "" : " 采样时刻 " + sampleAt.ToString("HH:mm:ss"));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            bool hc = SystemInformation.HighContrast;
            Color tint = hc ? SystemColors.Highlight : CockpitPalette.AccentAt(Accent);
            g.Clear(hc ? SystemColors.Window : ThemeManager.FormBack);
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            if (r.Width <= 4 || r.Height <= 4) return;
            CockpitPalette.DrawSurface(g, r, UiMetrics.S(12), hc ? SystemColors.Window : ThemeManager.Surface,
                hc ? SystemColors.WindowText : ThemeManager.Border, true);
            if (!hc)
            {
                using (SolidBrush mark = new SolidBrush(tint))
                    g.FillRectangle(mark, UiMetrics.Reading(14), UiMetrics.Reading(10), UiMetrics.Reading(3), UiMetrics.Reading(14));
            }

            string sample = SampleAt == DateTime.MinValue ? "" : "采样时刻 " + SampleAt.ToString("HH:mm:ss");
            int titleLeft = UiMetrics.Reading(24);
            using (Font ft = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold))
                TextRenderer.DrawText(g, CardTitle, ft,
                    new Rectangle(titleLeft, UiMetrics.Reading(8), Math.Max(0, r.Width - titleLeft - UiMetrics.Reading(14)), UiMetrics.Reading(19)),
                    hc ? SystemColors.ControlText : ThemeManager.SubText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (!string.IsNullOrEmpty(sample))
            {
                using (Font fs = new Font("Microsoft YaHei UI", 7F))
                    TextRenderer.DrawText(g, sample, fs,
                        new Rectangle(UiMetrics.Reading(14), UiMetrics.Reading(27), Math.Max(0, r.Width - UiMetrics.Reading(28)), UiMetrics.Reading(14)),
                        hc ? SystemColors.ControlText : ThemeManager.SubText,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
            using (Font fv = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold))
                TextRenderer.DrawText(g, CardValue, fv,
                    new Rectangle(UiMetrics.Reading(14), UiMetrics.Reading(44), Math.Max(0, r.Width - UiMetrics.Reading(28)), UiMetrics.Reading(63)),
                    hc ? SystemColors.ControlText : ThemeManager.Text,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            using (Font fs = new Font("Microsoft YaHei UI", 7.5F))
                TextRenderer.DrawText(g, CardSub, fs,
                    new Rectangle(UiMetrics.Reading(14), Height - UiMetrics.Reading(30), Math.Max(0, r.Width - UiMetrics.Reading(28)), UiMetrics.Reading(19)),
                    hc ? SystemColors.ControlText : ThemeManager.SubText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            if (!hc)
            {
                using (Pen rule = new Pen(ThemeManager.Mix(ThemeManager.Surface, ThemeManager.Border, 65)))
                    g.DrawLine(rule, UiMetrics.Reading(14), Height - UiMetrics.Reading(36), r.Width - UiMetrics.Reading(14), Height - UiMetrics.Reading(36));
            }
        }
    }

    /// <summary>核心指标下方的四联读数：左侧色条 + 可换行读数 + 两行备注。</summary>
    internal class CockpitReadout : Control, IThemeAware
    {
        public string CardTitle = "";
        public string CardValue = "";
        public string CardSub = "";
        public int Accent = 0;

        public CockpitReadout()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = ThemeManager.Surface;
            TabStop = false;
        }

        public void ApplyTheme(bool dark) { BackColor = SystemInformation.HighContrast ? SystemColors.Window : ThemeManager.Surface; Invalidate(); }

        internal void ShowSample(string title,string value,string detail,InfoSample sample)
        {
            if(sample.Last==DateTime.MinValue)value="--";
            SetValues(title,value,sample.Caption(detail));
            AccessibleRole=AccessibleRole.StaticText;
            AccessibleName=title+" "+value;
            AccessibleDescription=sample.Description+(String.IsNullOrWhiteSpace(detail)?"":" · "+detail);
        }

        public void SetValues(string title, string value, string sub)
        {
            CardTitle = title; CardValue = value; CardSub = sub;
            AccessibleName = title + " " + value + " " + sub;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            bool hc = SystemInformation.HighContrast;
            Color tint = hc ? SystemColors.Highlight : CockpitPalette.AccentAt(Accent);
            g.Clear(hc ? SystemColors.Window : ThemeManager.FormBack);
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            if (r.Width <= 4 || r.Height <= 4) return;

            using (GraphicsPath card = UiPaths.Rounded(r, UiMetrics.Reading(8)))
            {
                using (SolidBrush fill = new SolidBrush(hc ? SystemColors.Window : ThemeManager.Surface))
                    g.FillPath(fill, card);
                using (Pen border = new Pen(hc ? SystemColors.WindowText : ThemeManager.Border))
                    g.DrawPath(border, card);
            }
            if (!hc)
            {
                using (SolidBrush bar = new SolidBrush(tint))
                    g.FillRectangle(bar, UiMetrics.Reading(1), UiMetrics.Reading(10), UiMetrics.Reading(3), Math.Max(0, Height - UiMetrics.Reading(20)));
            }

            using (Font ft = new Font("Microsoft YaHei UI", 7.5F, FontStyle.Bold))
                TextRenderer.DrawText(g, CardTitle, ft, new Rectangle(UiMetrics.Reading(13), UiMetrics.Reading(6), Math.Max(0, r.Width - UiMetrics.Reading(26)), UiMetrics.Reading(16)),
                    hc ? SystemColors.ControlText : ThemeManager.SubText,
                    TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            using (Font fv = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold))
                TextRenderer.DrawText(g, CardValue, fv, new Rectangle(UiMetrics.Reading(13), UiMetrics.Reading(24), Math.Max(0, r.Width - UiMetrics.Reading(24)), UiMetrics.Reading(38)),
                    hc ? SystemColors.ControlText : ThemeManager.Text,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using (Font fs = new Font("Microsoft YaHei UI", 7F))
                TextRenderer.DrawText(g, CardSub, fs, new Rectangle(UiMetrics.Reading(13), Height - UiMetrics.Reading(28), Math.Max(0, r.Width - UiMetrics.Reading(26)), UiMetrics.Reading(24)),
                    hc ? SystemColors.ControlText : ThemeManager.SubText,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}

