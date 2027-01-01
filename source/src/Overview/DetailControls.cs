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
    /// <summary>硬件明细卡片：标题可点击展开 / 收起，正文行按可用宽度换行，不裁剪。</summary>
    internal class DetailCard : Panel, IThemeAware
    {
        private readonly string titleText;
        private readonly DisclosureLabel header;
        internal event EventHandler ExpansionChanged;

        private sealed class DisclosureLabel : Label
        {
            internal DisclosureLabel()
            {
                SetStyle(ControlStyles.Selectable, true);
                AccessibleRole = AccessibleRole.PushButton;
                TabStop = true;
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    OnClick(EventArgs.Empty);
                    return;
                }
                base.OnKeyDown(e);
            }

            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (Focused && ShowFocusCues)
                    ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -3, -3), ForeColor, BackColor);
            }
        }
        private readonly FlowLayoutPanel body;
        private readonly List<Label> rows = new List<Label>();
        private bool expanded = true;
        internal string Heading { get { return titleText; } }
        internal bool IsOpen { get { return expanded; } }
        internal void RestoreFold(){
            expanded=false;
            header.Text="▸  "+titleText;
            header.AccessibleName="展开 "+titleText;
            Relayout();
        }
        private bool laying;

        private int HeadHeight { get { return UiMetrics.S(34); } }
        private int SidePad { get { return UiMetrics.S(16); } }

        public DetailCard(string title, List<string> lines)
        {
            titleText = title;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = false;
            BackColor = CardBack;
            Margin = new Padding(0, 0, 0, UiMetrics.S(8));
            Padding = new Padding(UiMetrics.S(4), 0, UiMetrics.S(4), UiMetrics.S(4));
            Height = HeadHeight;

            body = new FlowLayoutPanel();
            body.Dock = DockStyle.None;
            body.AutoSize = false;
            body.AutoScroll = false;
            body.FlowDirection = FlowDirection.TopDown;
            body.WrapContents = false;
            body.Padding = new Padding(0);
            body.BackColor = CardBack;
            if (lines != null)
            {
                foreach (string line in lines)
                {
                    if (string.IsNullOrEmpty(line)) continue;
                    Label row = new Label();
                    row.Text = line;
                    row.AutoSize = false;
                    row.UseMnemonic = false;
                    row.Font = new Font("Microsoft YaHei UI", 9F);
                    row.ForeColor = ThemeManager.Text;
                    row.BackColor = CardBack;
                    row.Margin = new Padding(0, 0, 0, UiMetrics.S(4));
                    rows.Add(row);
                    body.Controls.Add(row);
                }
            }

            header = new DisclosureLabel();
            header.Text = "▾  " + title;
            header.Dock = DockStyle.Top;
            header.Height = HeadHeight;
            header.AutoSize = false;
            header.AutoEllipsis = true;
            header.UseMnemonic = false;
            header.TextAlign = ContentAlignment.MiddleLeft;
            header.Padding = new Padding(UiMetrics.S(12), 0, UiMetrics.S(12), 0);
            header.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            header.ForeColor = ArtPalette.Signal;
            header.BackColor = HeaderBack;
            header.Cursor = Cursors.Hand;
            header.AccessibleName = "收起 " + title;
            header.Click += delegate
            {
                expanded = !expanded;
                header.Text = (expanded ? "▾  " : "▸  ") + titleText;
                header.AccessibleName = (expanded ? "收起 " : "展开 ") + titleText;
                Relayout();
                if (ExpansionChanged != null) ExpansionChanged(this, EventArgs.Empty);
            };

            Controls.Add(body);
            Controls.Add(header);
            Relayout();
        }

        private Color CardBack { get { return ThemeManager.Surface; } }
        private Color HeaderBack { get { return ThemeManager.SurfaceAlt; } }
        private Color CardBorder { get { return ThemeManager.Border; } }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!laying) Relayout();
        }

        // 行宽跟随实际可用宽度，卡高随内容
        private void Relayout()
        {
            if (laying) return;
            HeightForWidth(Width);
            Invalidate();
        }

        /// <summary>按给定宽度换行并返回卡片高度；用于唯一滚动区里的整体排版。</summary>
        internal int HeightForWidth(int width)
        {
            if (laying || body == null) return Height;
            laying = true;
            try
            {
                int avail = Math.Max(UiMetrics.S(140), width - Padding.Horizontal - SidePad * 2);
                int y = 0;
                foreach (Label row in rows)
                {
                    row.Width = avail;
                    Size sz = row.GetPreferredSize(new Size(avail, 0));
                    row.Height = Math.Max(UiMetrics.S(18), sz.Height + UiMetrics.S(4));
                    row.Location = new Point(0, y);
                    y += row.Height + row.Margin.Bottom;
                }
                body.Location = new Point(Padding.Left + SidePad, Padding.Top + HeadHeight + UiMetrics.S(6));
                body.Size = new Size(avail, Math.Max(0, y + UiMetrics.S(2)));
                Height = expanded ? (HeadHeight + UiMetrics.S(6) + body.Height + Padding.Bottom + UiMetrics.S(6)) : (HeadHeight + Padding.Vertical);
                body.Visible = expanded;
            }
            finally { laying = false; }
            return Height;
        }

        public void ApplyTheme(bool dark)
        {
            BackColor = ThemeManager.Surface;
            header.ForeColor = ArtPalette.Signal;
            header.BackColor = HeaderBack;
            body.BackColor = CardBack;
            foreach (Label row in rows)
            {
                row.ForeColor = ThemeManager.Text;
                row.BackColor = CardBack;
            }
            Relayout();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            if (Width <= 2 || Height <= 2) return;
            using (GraphicsPath path = UiPaths.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), UiMetrics.S(8)))
            using (Pen border = new Pen(CardBorder))
                g.DrawPath(border, path);
            using (Pen accent = new Pen(ThemeManager.Accent, UiMetrics.S(3)))
                g.DrawLine(accent, UiMetrics.S(1), UiMetrics.S(10), UiMetrics.S(1), Math.Max(UiMetrics.S(11), Height - UiMetrics.S(10)));
        }
    }

    /// <summary>设备概览内的分区标题：编号徽标 + 标题 + 次行弱化说明 + 细底线，说明不再与标题抢宽度。</summary>
    internal class SectionHeader : Control, IThemeAware
    {
        private string titleText = "";
        private string hintText = "";
        private string indexText = "";

        public SectionHeader()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = ThemeManager.FormBack;
            Height = UiMetrics.S(38);
            TabStop = false;
        }

        public string Title { get { return titleText; } set { titleText = value == null ? "" : value; Invalidate(); } }
        public string Hint { get { return hintText; } set { hintText = value == null ? "" : value; Invalidate(); } }
        public string Index { get { return indexText; } set { indexText = value == null ? "" : value; Invalidate(); } }

        public void ApplyTheme(bool dark)
        {
            BackColor = SystemInformation.HighContrast ? SystemColors.Control : ThemeManager.FormBack;
            ForeColor = ThemeManager.Text;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            if (Width <= 4 || Height <= 4) return;
            bool hc = SystemInformation.HighContrast;
            int x = UiMetrics.S(2);
            int lineOne = Math.Min(Height, UiMetrics.Reading(23));
            if (!string.IsNullOrEmpty(indexText))
            {
                Rectangle chip = new Rectangle(UiMetrics.S(2), Math.Max(1, (lineOne - UiMetrics.Reading(17)) / 2), UiMetrics.Reading(28), UiMetrics.Reading(17));
                using (GraphicsPath path = UiPaths.Rounded(chip, UiMetrics.S(5)))
                using (SolidBrush fill = new SolidBrush(hc ? SystemColors.Highlight : ThemeManager.Accent))
                    g.FillPath(fill, path);
                using (Font f = new Font("Microsoft YaHei UI", 7.5F, FontStyle.Bold))
                    TextRenderer.DrawText(g, indexText, f, chip, hc ? SystemColors.HighlightText : ThemeManager.IsDark ? ThemeManager.FormBack : Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                x = chip.Right + UiMetrics.S(8);
            }
            using (Font titleFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold))
                TextRenderer.DrawText(g, titleText, titleFont,
                    new Rectangle(x, 0, Math.Max(0, Width - x), lineOne), hc ? SystemColors.ControlText : ThemeManager.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (!string.IsNullOrEmpty(hintText) && Height > UiMetrics.S(28))
            {
                using (Font hintFont = new Font("Microsoft YaHei UI", 8F))
                    TextRenderer.DrawText(g, hintText, hintFont,
                        new Rectangle(x, lineOne - UiMetrics.S(1), Math.Max(0, Width - x - UiMetrics.S(6)), Math.Max(0, Height - lineOne)),
                        hc ? SystemColors.ControlText : ThemeManager.SubText,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            if (Height > UiMetrics.S(3) && Width > UiMetrics.S(6))
            {
                int y = Height - UiMetrics.S(2);
                using (Pen line = new Pen(hc ? SystemColors.ControlDark : ThemeManager.Border))
                    g.DrawLine(line, UiMetrics.S(2), y, Width - UiMetrics.S(2), y);
                if (!hc)
                {
                    using (Pen accent = new Pen(ThemeManager.Accent))
                        g.DrawLine(accent, UiMetrics.S(2), y, Math.Min(Width - UiMetrics.S(2), UiMetrics.S(52)), y);
                }
            }
        }
    }

}
