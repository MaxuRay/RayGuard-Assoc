using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GuardDesktop
{
    public partial class MainForm
    {
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetOverviewListTheme(IntPtr handle, string appName, string idList);

        private void DrawOverviewDeviceHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            bool hc = SystemInformation.HighContrast;
            Color back = hc ? SystemColors.Control : ThemeManager.SurfaceAlt;
            Color fore = hc ? SystemColors.ControlText : ThemeManager.SubText;
            using (SolidBrush brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush, e.Bounds);
            using (Pen pen = new Pen(hc ? SystemColors.ControlDark : ThemeManager.Mix(ThemeManager.Border, ThemeManager.Accent, 45)))
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            using (Font font = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics, e.Header.Text, font, Rectangle.Inflate(e.Bounds, -9, 0), fore,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private Color OverviewRowBack(int index, bool selected)
        {
            if (SystemInformation.HighContrast)
                return selected ? SystemColors.Highlight : SystemColors.Window;
            if (selected) return ThemeManager.Mix(ThemeManager.InputBack, ThemeManager.Accent, 20);
            return index % 2 == 0
                ? ThemeManager.InputBack
                : ThemeManager.Mix(ThemeManager.InputBack, ThemeManager.SurfaceAlt, 55);
        }

        private void DrawOverviewDeviceItem(object sender, DrawListViewItemEventArgs e)
        {
            bool selected = e.Item.Selected && e.Item.Focused;
            Color back = OverviewRowBack(e.ItemIndex, selected);
            using (SolidBrush brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush, e.Bounds);
            if (selected)
            {
                if (!SystemInformation.HighContrast)
                {
                    using (SolidBrush accent = new SolidBrush(ThemeManager.Accent))
                        e.Graphics.FillRectangle(accent, e.Bounds.Left, e.Bounds.Top + 4, 3, Math.Max(0, e.Bounds.Height - 8));
                }
                ControlPaint.DrawFocusRectangle(e.Graphics, e.Bounds, ThemeManager.Text, back);
            }
        }

        private void DrawOverviewDeviceSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            bool hc = SystemInformation.HighContrast;
            bool selected = e.Item.Selected && e.Item.Focused;
            Color back = OverviewRowBack(e.ItemIndex, selected);
            Color fore = hc
                ? (selected ? SystemColors.HighlightText : SystemColors.WindowText)
                : ThemeManager.Text;
            if (!selected && !hc && e.ColumnIndex == 2) fore = ThemeManager.Accent;
            using (SolidBrush brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush, e.Bounds);
            if (!hc && e.ColumnIndex == 0)
            {
                using (SolidBrush accent = new SolidBrush(selected ? ThemeManager.Accent : ThemeManager.Mix(ThemeManager.Border, ThemeManager.Accent, 40)))
                    e.Graphics.FillRectangle(accent, e.Bounds.Left, e.Bounds.Top + 9, 2, Math.Max(0, e.Bounds.Height - 18));
            }
            Font font = overviewDeviceList.Font;
            Font bold = null;
            if (e.ColumnIndex == 0)
            {
                bold = new Font(font, FontStyle.Bold);
                font = bold;
            }
            try
            {
                Rectangle cell = Rectangle.Inflate(e.Bounds, -9, 0);
                if (cell.Width < 1) return;
                if (e.ColumnIndex == 1)
                {
                    string name = WrapPreviewModel(e.SubItem.Text, font, cell.Width);
                    int h = TextRenderer.MeasureText(name, font, new Size(cell.Width, 0), PreviewModelFlags).Height;
                    cell.Y += Math.Max(0, (cell.Height - h) / 2);
                    cell.Height = Math.Min(h, cell.Height);
                    TextRenderer.DrawText(e.Graphics, name, font, cell, fore, PreviewModelFlags | TextFormatFlags.EndEllipsis);
                }
                else TextRenderer.DrawText(e.Graphics, e.SubItem.Text, font, cell, fore,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            }
            finally { if (bold != null) bold.Dispose(); }
        }

        private void ApplyOverviewDeviceTheme()
        {
            if (overviewDeviceList == null || overviewDeviceList.IsDisposed) return;
            overviewDeviceList.BackColor = ThemeManager.InputBack;
            overviewDeviceList.ForeColor = ThemeManager.Text;
            try
            {
                if (overviewDeviceList.IsHandleCreated)
                    SetOverviewListTheme(overviewDeviceList.Handle, SystemInformation.HighContrast ? "Explorer" : (ThemeManager.IsDark ? "DarkMode_Explorer" : "Explorer"), null);
            }
            catch { }
            ApplyOverviewCardTheme();
            overviewDeviceList.Invalidate();
        }

        /// <summary>设备清单卡片内所有自定义子控件的配色（SurfaceCard 实现 IThemeAware，主题不会自动递归进去）。</summary>
        private void ApplyOverviewCardTheme()
        {
            if (IsDisposed) return;
            bool hc = SystemInformation.HighContrast;
            if (overviewBody != null) overviewBody.BackColor = ThemeManager.Surface;
            if (overviewDeviceCount != null)
                overviewDeviceCount.ForeColor = hc ? SystemColors.ControlText : ThemeManager.Accent;
            if (overviewDeviceSummary != null)
                overviewDeviceSummary.ForeColor = ThemeManager.SubText;
            if (overviewDeviceState != null)
            {
                overviewDeviceState.ForeColor = ThemeManager.SubText;
                overviewDeviceState.BackColor = Color.Transparent;
            }
            if (overviewDeviceFooterLink != null)
            {
                var ink = hc ? SystemColors.HotTrack : ThemeManager.Accent;
                overviewDeviceFooterLink.LinkColor = ink;
                overviewDeviceFooterLink.ActiveLinkColor = ink;
                overviewDeviceFooterLink.VisitedLinkColor = ink;
            }
            if (overviewMoreLink != null)
            {
                overviewMoreLink.LinkColor = hc ? SystemColors.HotTrack : ThemeManager.Accent;
                overviewMoreLink.ActiveLinkColor = hc ? SystemColors.HotTrack : ThemeManager.Accent;
                overviewMoreLink.VisitedLinkColor = hc ? SystemColors.HotTrack : ThemeManager.Accent;
                overviewMoreLink.BackColor = Color.Transparent;
            }
            if (overviewDevicePill != null) overviewDevicePill.ApplyTheme(ThemeManager.IsDark);
            if (overviewHead != null) overviewHead.Invalidate();
        }

        private int OverviewHeadHeight(int width)
        {
            if (overviewDeviceCount == null || overviewDeviceSummary == null || overviewMoreLink == null) return UiMetrics.S(86);
            int countH = Math.Max(UiMetrics.S(38), overviewDeviceCount.Font.Height + UiMetrics.S(4));
            int textW = Math.Max(UiMetrics.S(90), width - overviewMoreLink.Width - UiMetrics.S(48));
            int textH = Math.Max(UiMetrics.S(34), overviewDeviceSummary.GetPreferredSize(new Size(textW, 0)).Height + 4);
            return countH + textH + UiMetrics.S(14);
        }

        private void LayoutOverviewHead()
        {
            if (overviewHead == null || overviewMoreLink == null) return;
            int w = overviewHead.ClientSize.Width;
            int pad = UiMetrics.S(14);
            if (w < pad * 4) return;
            overviewDevicePill.Location = new Point(w - pad - overviewDevicePill.Width, UiMetrics.S(10));
            overviewDeviceCount.SetBounds(UiMetrics.S(22), UiMetrics.S(2),
                Math.Max(1, overviewDevicePill.Left - UiMetrics.S(28)), Math.Max(UiMetrics.S(38), overviewDeviceCount.Font.Height + 4));
            int top = overviewDeviceCount.Bottom + UiMetrics.S(3);
            int h = OverviewHeadHeight(w);
            overviewMoreLink.Location = new Point(w - pad - overviewMoreLink.Width, top);
            overviewDeviceSummary.SetBounds(UiMetrics.S(22), top,
                Math.Max(1, overviewMoreLink.Left - UiMetrics.S(30)), h - top - UiMetrics.S(6));
            TableLayoutPanel grid = overviewHead.Parent as TableLayoutPanel;
            if (grid != null && grid.RowStyles[0].Height != h) grid.RowStyles[0].Height = h;
        }

        private SurfaceCard BuildOverviewDeviceCard()
        {
            SurfaceCard card = new SurfaceCard();
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(UiMetrics.S(6), 0, 0, 0);
            card.Padding = new Padding(1);

            TableLayoutPanel inner = new TableLayoutPanel();
            inner.Dock = DockStyle.Fill;
            inner.ColumnCount = 1;
            inner.RowCount = 2;
            inner.Margin = new Padding(0);
            inner.BackColor = Color.Transparent;
            inner.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(86)));
            inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            card.Controls.Add(inner);

            overviewHead = new CockpitBand();
            overviewHead.Dock = DockStyle.Fill;
            overviewHead.Margin = new Padding(0);
            inner.Controls.Add(overviewHead, 0, 0);

            overviewDeviceCount = new Label();
            overviewDeviceCount.Text = "—";
            overviewDeviceCount.Font = new Font("Microsoft YaHei UI", 20F, FontStyle.Bold);
            overviewDeviceCount.AutoSize = false;
            overviewDeviceCount.AutoEllipsis = true;
            overviewDeviceCount.BackColor = Color.Transparent;
            overviewDeviceCount.Tag = "theme-keep";
            overviewDeviceCount.UseMnemonic = false;
            overviewDeviceCount.TextAlign = ContentAlignment.MiddleLeft;
            overviewDeviceCount.AccessibleName = "当前接口设备数量";
            overviewDeviceCount.Location = new Point(UiMetrics.S(14), UiMetrics.S(2));
            overviewDeviceCount.Size = new Size(UiMetrics.S(170), UiMetrics.S(38));
            overviewHead.Controls.Add(overviewDeviceCount);

            overviewDeviceSummary = new Label();
            overviewDeviceSummary.Text = "尚未扫描接口设备";
            overviewDeviceSummary.AutoSize = false;
            overviewDeviceSummary.AutoEllipsis = false;
            overviewDeviceSummary.BackColor = Color.Transparent;
            overviewDeviceSummary.Tag = "theme-keep";
            overviewDeviceSummary.UseMnemonic = false;
            overviewDeviceSummary.Font = new Font("Microsoft YaHei UI", 8.25F);
            overviewDeviceSummary.TextAlign = ContentAlignment.TopLeft;
            overviewDeviceSummary.Location = new Point(UiMetrics.S(16), UiMetrics.S(42));
            overviewDeviceSummary.Size = new Size(UiMetrics.S(200), UiMetrics.S(34));
            overviewHead.Controls.Add(overviewDeviceSummary);

            overviewDevicePill = new CockpitPill();
            overviewDevicePill.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            overviewDevicePill.SetState("待扫描", "idle");
            overviewHead.Controls.Add(overviewDevicePill);

            overviewMoreLink = new LinkLabel();
            overviewMoreLink.Text = "查看更多 ›";
            overviewMoreLink.AutoSize = true;
            overviewMoreLink.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            overviewMoreLink.TextAlign = ContentAlignment.MiddleRight;
            overviewMoreLink.Font = new Font("Microsoft YaHei UI", 8.5F);
            overviewMoreLink.LinkBehavior = LinkBehavior.HoverUnderline;
            overviewMoreLink.TabStop = true;
            overviewMoreLink.AccessibleName = "查看全部接口设备";
            overviewMoreLink.LinkClicked += delegate { ShowDevicesTab(); };
            overviewMoreLink.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; ShowDevicesTab(); }
            };
            overviewHead.Controls.Add(overviewMoreLink);

            overviewHead.ClientSizeChanged += delegate { LayoutOverviewHead(); };
            overviewDeviceSummary.TextChanged += delegate { LayoutOverviewHead(); };

            overviewBody = new Panel();
            overviewBody.Dock = DockStyle.Fill;
            overviewBody.Margin = new Padding(0);
            overviewBody.Padding = new Padding(UiMetrics.S(1), 0, UiMetrics.S(1), UiMetrics.S(1));
            overviewBody.BackColor = ThemeManager.Surface;
            inner.Controls.Add(overviewBody, 0, 1);

            overviewDeviceList = new ListView();
            overviewDeviceList.Dock = DockStyle.Fill;
            overviewDeviceList.View = View.Details;
            // 概览只显示固定数量完整设备行，滚动统一交给 infoScroll。
            overviewDeviceList.Scrollable = false;
            overviewDeviceList.FullRowSelect = true;
            overviewDeviceList.HideSelection = false;
            overviewDeviceList.MultiSelect = false;
            overviewDeviceList.GridLines = false;
            overviewDeviceList.ShowGroups = false;
            overviewDeviceList.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            overviewDeviceList.OwnerDraw = true;
            overviewDeviceList.DrawColumnHeader += DrawOverviewDeviceHeader;
            overviewDeviceList.DrawItem += DrawOverviewDeviceItem;
            overviewDeviceList.DrawSubItem += DrawOverviewDeviceSubItem;
            overviewDeviceList.BorderStyle = BorderStyle.None;
            overviewDeviceList.Font = new Font("Microsoft YaHei UI", 9.5F);
            overviewDeviceList.ShowItemToolTips = true;
            overviewDeviceList.AccessibleName = "当前接口设备清单";
            overviewDeviceList.Visible = false;
            overviewRowSpacer = new ImageList();
            overviewRowSpacer.ImageSize = new Size(1, Math.Min(256, Math.Max(UiMetrics.S(30), overviewDeviceList.Font.Height + 4)));
            overviewDeviceList.SmallImageList = overviewRowSpacer;
            overviewDeviceList.Columns.Add("接口", UiMetrics.S(58));
            overviewDeviceList.Columns.Add("型号", UiMetrics.S(150));
            overviewDeviceList.Columns.Add("状态", UiMetrics.S(56));
            overviewDeviceList.Resize += delegate { ApplyOverviewDeviceColumns(); };
            overviewDeviceList.HandleCreated += delegate { ApplyOverviewDeviceTheme(); };
            overviewDeviceList.DoubleClick += delegate { ShowDevicesTab(); };
            overviewDeviceList.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; ShowDevicesTab(); }
            };
            overviewBody.Controls.Add(overviewDeviceList);
            ApplyOverviewDeviceTheme();

            overviewDeviceState = new Label();
            overviewDeviceState.Dock = DockStyle.Fill;
            overviewDeviceState.TextAlign = ContentAlignment.MiddleCenter;
            overviewDeviceState.Text = "接口设备将在后台扫描后显示";
            overviewDeviceState.Font = new Font("Microsoft YaHei UI", 9F);
            overviewDeviceState.Tag = "theme-keep";
            overviewDeviceState.BackColor = Color.Transparent;
            overviewBody.Controls.Add(overviewDeviceState);

            ApplyOverviewCardTheme();
            LayoutOverviewHead();
            return card;
        }


        private void SetOverviewPill(string text, string kind)
        {
            if (overviewDevicePill == null) return;
            overviewDevicePill.SetState(text, kind);
            LayoutOverviewHead();
        }

        private void RefreshOverview()
        {
            StartInfoLoad();
            StartDeviceScan();
        }

        private void ShowDevicesTab()
        {
            if (tabs == null || tabs.TabCount <= 1) return;
            tabs.SelectedIndex = 1;
            SetStatus("已切换到接口设备清单。");
        }

        private void SetOverviewDeviceState(string text)
        {
            if (overviewDeviceState == null) return;
            overviewDeviceState.Text = text;
            overviewDeviceState.Visible = true;
            if (overviewDeviceList != null) overviewDeviceList.Visible = false;
            string kind = "idle";
            if (!string.IsNullOrEmpty(text))
            {
                if (text.IndexOf("正在", StringComparison.Ordinal) >= 0) kind = "scan";
                else if (text.IndexOf("失败", StringComparison.Ordinal) >= 0) kind = "error";
                else if (text.IndexOf("未发现", StringComparison.Ordinal) >= 0) kind = "none";
            }
            SetOverviewPill(kind == "scan" ? "扫描中" : kind == "error" ? "失败" : kind == "none" ? "无设备" : "待扫描", kind);
            LayoutOverviewPage();
        }

        private const TextFormatFlags PreviewModelFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        private static string WrapPreviewModel(string model, Font font, int width)
        {
            if (String.IsNullOrEmpty(model) || width <= 0) return "";
            if (TextRenderer.MeasureText(model, font, new Size(width, 0), PreviewModelFlags).Width <= width) return model;
            // 某些蓝牙型号是没有空格的长标识。只折行显示，原值仍用于详情和复制。
            StringBuilder text = new StringBuilder();
            string current = "";
            foreach (string part in System.Text.RegularExpressions.Regex.Split(model, "(\\s+)"))
            {
                if (current.Length > 0 && TextRenderer.MeasureText(current + part, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width > width)
                {
                    text.AppendLine(current.TrimEnd());
                    current = "";
                }
                if (current.Length == 0 && String.IsNullOrWhiteSpace(part)) continue;
                var chars = System.Globalization.StringInfo.GetTextElementEnumerator(part);
                while (chars.MoveNext())
                {
                    string item = chars.GetTextElement();
                    if (current.Length > 0 && TextRenderer.MeasureText(current + item, font, Size.Empty,
                        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width > width)
                    {
                        text.AppendLine(current);
                        current = "";
                    }
                    current += item;
                }
            }
            return text.Append(current).ToString();
        }

        private int PreviewInterfaceWidth()
        {
            using (Font bold = new Font(overviewDeviceList.Font, FontStyle.Bold))
            {
                int width = UiMetrics.S(58);
                for (int i = 0; i < Math.Min(4, overviewDeviceRows.Count); i++)
                    width = Math.Max(width, TextRenderer.MeasureText(ShortInterface(overviewDeviceRows[i].Interface), bold).Width + 22);
                return width;
            }
        }

        private int PreviewStateWidth()
        {
            return Math.Max(UiMetrics.S(76), TextRenderer.MeasureText("已连接", overviewDeviceList.Font).Width + 22);
        }

        private int PreviewRowHeight(int cardWidth)
        {
            int width = Math.Max(1, cardWidth - PreviewInterfaceWidth() - PreviewStateWidth() - 22 - UiMetrics.S(7));
            int height = Math.Max(UiMetrics.S(30), overviewDeviceList.Font.Height + 4);
            for (int i = 0; i < Math.Min(overviewPreviewRowCount, overviewDeviceRows.Count); i++)
            {
                string name = WrapPreviewModel(overviewDeviceRows[i].Model, overviewDeviceList.Font, width);
                int h = TextRenderer.MeasureText(name, overviewDeviceList.Font, new Size(width, 0), PreviewModelFlags).Height;
                height = Math.Max(height, h + UiMetrics.S(8));
            }
            height = Math.Min(256, height);
            if (overviewRowSpacer != null && overviewRowSpacer.ImageSize.Height != height)
                overviewRowSpacer.ImageSize = new Size(1, height);
            return height;
        }

        private void ApplyOverviewDeviceColumns()
        {
            if (overviewDeviceList == null || overviewDeviceList.Columns.Count < 3) return;
            int w = overviewDeviceList.ClientSize.Width - UiMetrics.S(4);
            if (w < UiMetrics.S(200)) w = overviewDeviceList.Width - UiMetrics.S(4);
            int iface = PreviewInterfaceWidth();
            int state = PreviewStateWidth();
            int model = Math.Max(UiMetrics.S(96), w - iface - state);
            overviewDeviceList.Columns[0].Width = iface;
            overviewDeviceList.Columns[1].Width = model;
            overviewDeviceList.Columns[2].Width = state;
        }

        private void RebuildOverviewDevices()
        {
            if (overviewDeviceList == null) return;
            List<DeviceRecord> rows = new List<DeviceRecord>();
            int present = 0, hidden = 0;
            overviewDeviceRows.Clear();
            if (deviceSnapshot != null)
            {
                foreach (DeviceRecord rec in deviceSnapshot.Devices)
                {
                    if (!rec.Present) continue;
                    present++;
                    if (chkHideVirtual != null && chkHideVirtual.Checked && IsVirtualDevice(rec)) { hidden++; continue; }
                    rows.Add(rec);
                }
            }
            rows.Sort(delegate(DeviceRecord a, DeviceRecord b)
            {
                int c = string.Compare(a.Interface, b.Interface, StringComparison.Ordinal);
                if (c != 0) return c;
                return string.Compare(a.Model, b.Model, StringComparison.Ordinal);
            });
            overviewDeviceRows.AddRange(rows);
            LayoutOverviewPage();
            int visibleRows = Math.Min(rows.Count, Math.Max(1, overviewPreviewRowCount));
            overviewDeviceList.BeginUpdate();
            try
            {
                overviewDeviceList.Items.Clear();
                for (int i = 0; i < visibleRows; i++)
                {
                    DeviceRecord rec = rows[i];
                    ListViewItem row = new ListViewItem(ShortInterface(rec.Interface));
                    row.SubItems.Add(rec.Model);
                    row.SubItems.Add(rec.StateText);
                    row.Tag = rec;
                    row.ToolTipText = rec.Interface + Environment.NewLine + rec.Model + Environment.NewLine +
                        "厂家：" + rec.Manufacturer + Environment.NewLine +
                        "最近连接：" + rec.LastText + "　次数：" + rec.SeenCount;
                    overviewDeviceList.Items.Add(row);
                }
            }
            finally { overviewDeviceList.EndUpdate(); }
            overviewDeviceFooterLink.Text = rows.Count > visibleRows
                ? "查看全部 " + rows.Count + " 个接口设备 →"
                : "打开完整接口设备页 →";

            if (deviceSnapshot != null)
            {
                int shown = present - hidden;
                if (overviewDeviceCount != null) overviewDeviceCount.Text = shown + " 个";
                if (overviewDeviceSummary != null)
                    overviewDeviceSummary.Text = shown + " 个已连接" +
                        (hidden > 0 ? " · 隐藏 " + hidden + " 个虚拟设备" : "") +
                        " · 历史 " + deviceSnapshot.HistoryCount + " 条 · " +
                        deviceSnapshot.ScanTime.ToString("HH:mm:ss") + " 扫描";
                if (chipDevices != null) chipDevices.SetValues("接口设备", shown + " 个");
                if (chipHistory != null) chipHistory.SetValues("历史记录", deviceSnapshot.HistoryCount + " 条");
                if (chipScan != null) chipScan.SetValues("最近扫描", deviceSnapshot.ScanTime.ToString("HH:mm:ss"));
                if (shown == 0)
                {
                    SetOverviewDeviceState(hidden > 0
                        ? "未发现已连接的接口设备（已隐藏 " + hidden + " 个虚拟设备）"
                        : "未发现已连接的接口设备");
                }
                else
                {
                    overviewDeviceList.Visible = true;
                    if (overviewDeviceState != null) overviewDeviceState.Visible = false;
                    SetOverviewPill("实时", "live");
                }
            }
            else
            {
                if (overviewDeviceCount != null) overviewDeviceCount.Text = "—";
                SetOverviewDeviceState("正在扫描接口设备...");
            }
            ApplyOverviewDeviceColumns();
            LayoutOverviewPage();
        }

        // 当设备数量、筛选提示和操作按钮无法同行展示时，说明和操作拆为两行。
        private void FitDeviceHeader(TableLayoutPanel root, SurfaceCard top, Label label, FlowLayoutPanel actions)
        {
            label.Dock = actions.Dock = DockStyle.None;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Padding = actions.Padding = Padding.Empty;
            actions.BackColor = Color.Transparent;
            bool arranging = false;
            EventHandler fit = delegate
            {
                if (arranging || top.Width < 160) return;
                arranging = true;
                try
                {
                    int pad = UiMetrics.S(10), room = top.Width - pad * 2;
                    int total = 0, buttonH = Math.Max(UiMetrics.S(36), Font.Height + UiMetrics.S(14));
                    foreach (Control control in actions.Controls)
                    {
                        Button button = control as Button;
                        if (button != null)
                        {
                            button.Size = new Size(Math.Max(UiMetrics.S(70), TextRenderer.MeasureText(button.Text, button.Font).Width + UiMetrics.S(28)), buttonH);
                            button.Margin = new Padding(UiMetrics.S(6),0,0,0);
                        }
                        else control.Margin = new Padding(UiMetrics.S(6), 0, UiMetrics.S(6), 0);
                        total += (button != null ? button.Width : control.PreferredSize.Width) + control.Margin.Horizontal;
                    }
                    int rowW = Math.Min(total, room);
                    int rowH = actions.GetPreferredSize(new Size(rowW, 0)).Height;
                    bool stack = label.PreferredWidth + total + pad > room;
                    int textW = stack ? room : room - total - pad;
                    int textH = label.GetPreferredSize(new Size(Math.Max(1, textW), 0)).Height + UiMetrics.S(3);
                    int height = stack ? textH + pad + rowH : Math.Max(textH, rowH);
                    label.SetBounds(pad, pad, textW, stack ? textH : height);
                    actions.SetBounds(top.Width - pad - rowW, pad + (stack ? textH + pad : 0), rowW, rowH);
                    int row = height + pad * 2 + top.Margin.Vertical;
                    if (root.RowStyles[0].Height != row) root.RowStyles[0].Height = row;
                }
                finally { arranging = false; }
            };
            top.ClientSizeChanged += fit;
            label.TextChanged += fit;
            top.VisibleChanged += fit;
            fit(top, EventArgs.Empty);
        }

        // 原生深色 ListView 不使用 ForeColor 绘制组标题。保留系统分组、行选择和
        // 辅助功能，按系统返回的标题范围绘制文字，浅色及高对比度仍由系统负责。
        private sealed class DeviceGroupList : ListView
        {
            [StructLayout(LayoutKind.Sequential)]
            private struct NotifyHeader { public IntPtr Window, Id; public int Code; }
            [StructLayout(LayoutKind.Sequential)]
            private struct DrawInfo { public NotifyHeader Header; public int Stage; public IntPtr Hdc; }
            [StructLayout(LayoutKind.Sequential)]
            private struct NativeRect { public int Left, Top, Right, Bottom; }
            [StructLayout(LayoutKind.Sequential)]
            private struct NativeGroup
            {
                public int Size, Mask;
                public IntPtr Header; public int HeaderSize;
                public IntPtr Footer; public int FooterSize;
                public int Id, StateMask, State, Align;
                public IntPtr Subtitle; public int SubtitleSize;
                public IntPtr Task; public int TaskSize;
                public IntPtr DescriptionTop; public int TopSize;
                public IntPtr DescriptionBottom; public int BottomSize;
                public int TitleImage, ExtendedImage, FirstItem, Count;
                public IntPtr SubsetTitle; public int SubsetSize;
            }

            [DllImport("user32.dll", EntryPoint = "SendMessageW")]
            private static extern IntPtr GetGroup(IntPtr handle, int message, IntPtr index, ref NativeGroup group);
            [DllImport("user32.dll", EntryPoint = "SendMessageW")]
            private static extern IntPtr GetGroupRect(IntPtr handle, int message, IntPtr id, ref NativeRect rect);

            protected override void WndProc(ref Message m)
            {
                const int ReflectedNotify = 0x204E, CustomDraw = -12, PrePaint = 1, PostPaint = 2;
                base.WndProc(ref m);
                if (m.Msg != ReflectedNotify || m.LParam == IntPtr.Zero || !IsHandleCreated ||
                    !ThemeManager.IsDark || SystemInformation.HighContrast || Groups.Count == 0) return;
                NotifyHeader header = (NotifyHeader)m.GetLParam(typeof(NotifyHeader));
                if (header.Window != Handle || header.Code != CustomDraw) return;
                DrawInfo draw = (DrawInfo)m.GetLParam(typeof(DrawInfo));
                if (draw.Stage == PrePaint) m.Result = (IntPtr)(m.Result.ToInt32() | 0x10); // CDRF_NOTIFYPOSTPAINT
                else if (draw.Stage == PostPaint && draw.Hdc != IntPtr.Zero) DrawTitles(draw.Hdc);
            }

            private void DrawTitles(IntPtr hdc)
            {
                const int GroupByIndex = 0x1000 + 153, GroupRect = 0x1000 + 98;
                const int GroupId = 0x10, HeaderOnly = 1;
                using (Graphics g = Graphics.FromHdc(hdc))
                using (Font bold = new Font(Font, FontStyle.Bold))
                using (Brush fill = new SolidBrush(ThemeManager.Mix(BackColor, ThemeManager.Accent, 9)))
                {
                    for (int i = 0; i < Groups.Count; i++)
                    {
                        NativeGroup group = new NativeGroup { Size = Marshal.SizeOf(typeof(NativeGroup)), Mask = GroupId };
                        if (GetGroup(Handle, GroupByIndex, (IntPtr)i, ref group) == IntPtr.Zero) continue;
                        NativeRect rect = new NativeRect { Top = HeaderOnly };
                        if (GetGroupRect(Handle, GroupRect, (IntPtr)group.Id, ref rect) == IntPtr.Zero) continue;
                        Rectangle bounds = Rectangle.FromLTRB(0, rect.Top, ClientSize.Width, rect.Bottom);
                        if (bounds.Height < 1 || !bounds.IntersectsWith(ClientRectangle)) continue;
                        g.FillRectangle(fill, bounds);
                        TextRenderer.DrawText(g, Groups[i].Header, bold, Rectangle.Inflate(bounds, -UiMetrics.S(9), 0),
                            ThemeManager.Text, TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
                    }
                }
            }
        }

        private TabPage BuildDeviceTab()
        {
            TabPage page = new TabPage("接口设备");
            page.BackColor = Color.FromArgb(245, 246, 249);
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 2;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.Padding = new Padding(8);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            page.Controls.Add(root);

            SurfaceCard top = new SurfaceCard();
            top.Dock = DockStyle.Fill;
            top.Margin = new Padding(0, 0, 0, 6);
            root.Controls.Add(top, 0, 0);
            deviceSummary = new Label();
            deviceSummary.Text = "尚未扫描接口设备";
            deviceSummary.Dock = DockStyle.Fill;
            deviceSummary.Padding = new Padding(8, 8, 8, 0);
            deviceSummary.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            top.Controls.Add(deviceSummary);

            FlowLayoutPanel actions = new FlowLayoutPanel();
            actions.Dock = DockStyle.Right;
            actions.Width = 330;
            actions.FlowDirection = FlowDirection.RightToLeft;
            actions.Padding = new Padding(0, 7, 8, 0);
            top.Controls.Add(actions);
            Button copy = new CockpitButton();
            copy.Text = "复制全部";
            copy.Size = new Size(86, 30);
            copy.Click += delegate { CopyDevices(); };
            actions.Controls.Add(copy);
            Button refresh = new CockpitButton { Primary = true };
            refresh.Text = "刷新";
            refresh.Size = new Size(70, 30);
            refresh.Click += delegate { StartDeviceScan(); };
            actions.Controls.Add(refresh);

            chkHideVirtual = new CheckBox();
            chkHideVirtual.Text = "隐藏虚拟设备";
            chkHideVirtual.Checked = true;
            chkHideVirtual.AutoSize = true;
            chkHideVirtual.Padding = new Padding(0, 8, 0, 0);
            chkHideVirtual.CheckedChanged += delegate { RebuildDeviceRows(); };
            actions.Controls.Add(chkHideVirtual);

            FitDeviceHeader(root, top, deviceSummary, actions);
            deviceList = new DeviceGroupList();
            deviceList.Dock = DockStyle.Fill;
            deviceList.View = View.Details;
            deviceList.FullRowSelect = true;
            deviceList.HideSelection = false;
            deviceList.MultiSelect = false;
            deviceList.GridLines = false;
            deviceList.ShowGroups = true;
            deviceList.Font = new Font("Microsoft YaHei UI", 9F);
            deviceList.ShowItemToolTips = true;
            deviceList.Resize += delegate { ApplyListColumns(deviceList); };
            deviceList.Layout += delegate { ApplyListColumns(deviceList); };
            deviceList.Columns.Add("接口", 90);
            deviceList.Columns.Add("类型", 105);
            deviceList.Columns.Add("型号", 240);
            deviceList.Columns.Add("厂家", 190);
            deviceList.Columns.Add("状态", 70);
            deviceList.Columns.Add("首次连接", 120);
            deviceList.Columns.Add("最近连接", 120);
            deviceList.Columns.Add("次数", 45);
            deviceList.Columns.Add("总连接", 80);
            root.Controls.Add(deviceList, 0, 1);
            deviceTimer = new System.Windows.Forms.Timer();
            deviceTimer.Interval = 60000;
            deviceTimer.Tick += delegate
            {
                if (!IsDisposed && WindowState != FormWindowState.Minimized && !deviceLoading) StartDeviceScan();
            };
            return page;
        }

        private TabPage BuildHistoryTab()
        {
            TabPage page = new TabPage("历史记录");
            page.BackColor = Color.FromArgb(245, 246, 249);
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 2;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.Padding = new Padding(8);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            page.Controls.Add(root);

            SurfaceCard top = new SurfaceCard();
            top.Dock = DockStyle.Fill;
            top.Margin = new Padding(0, 0, 0, 6);
            root.Controls.Add(top, 0, 0);

            historySummary = new Label();
            historySummary.Text = "尚未读取接口设备历史";
            historySummary.Dock = DockStyle.Fill;
            historySummary.Padding = new Padding(8, 8, 8, 0);
            historySummary.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            top.Controls.Add(historySummary);

            FlowLayoutPanel actions = new FlowLayoutPanel();
            actions.Dock = DockStyle.Right;
            actions.Width = 340;
            actions.FlowDirection = FlowDirection.RightToLeft;
            actions.Padding = new Padding(0, 7, 8, 0);
            top.Controls.Add(actions);

            Button clear = new CockpitButton();
            clear.Text = "清空已断开历史";
            clear.Size = new Size(128, 30);
            clear.Click += delegate { ClearDetachedHistory(); };
            actions.Controls.Add(clear);

            Button refresh = new CockpitButton { Primary = true };
            refresh.Text = "刷新";
            refresh.Size = new Size(70, 30);
            refresh.Click += delegate { StartDeviceScan(); };
            actions.Controls.Add(refresh);

            Button copy = new CockpitButton();
            copy.Text = "复制全部";
            copy.Size = new Size(86, 30);
            copy.Click += delegate { CopyHistory(); };
            actions.Controls.Add(copy);

            FitDeviceHeader(root, top, historySummary, actions);
            historyList = new DeviceGroupList();
            historyList.Dock = DockStyle.Fill;
            historyList.View = View.Details;
            historyList.FullRowSelect = true;
            historyList.HideSelection = false;
            historyList.MultiSelect = false;
            historyList.GridLines = false;
            historyList.ShowGroups = true;
            historyList.Font = new Font("Microsoft YaHei UI", 9F);
            historyList.ShowItemToolTips = true;
            historyList.Resize += delegate { ApplyListColumns(historyList); };
            historyList.Layout += delegate { ApplyListColumns(historyList); };
            historyList.Columns.Add("接口", 90);
            historyList.Columns.Add("类型", 105);
            historyList.Columns.Add("型号", 240);
            historyList.Columns.Add("厂家", 190);
            historyList.Columns.Add("状态", 70);
            historyList.Columns.Add("首次连接", 120);
            historyList.Columns.Add("最近连接", 120);
            historyList.Columns.Add("次数", 45);
            historyList.Columns.Add("总连接", 80);
            root.Controls.Add(historyList, 0, 1);
            return page;
        }

    }
}
