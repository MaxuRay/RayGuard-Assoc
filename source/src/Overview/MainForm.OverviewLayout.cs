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
    public partial class MainForm
    {
        private TabPage BuildInfoTab()
        {
            TabPage page = new TabPage("设备概览");
            page.BackColor = ThemeManager.FormBack;

            page.Padding = new Padding(UiMetrics.S(12), UiMetrics.S(10), UiMetrics.S(12), UiMetrics.S(8));

            // 监控舱：浅中性底 + 细框 + 小面积冷暖强调；长设备名换行，不再单行省略。
            heroBanner = new CockpitBanner();
            heroBanner.Dock = DockStyle.None;
            heroBanner.Margin = new Padding(0, 0, 0, UiMetrics.S(10));


            deviceInfoCaption = new Label();
            deviceInfoCaption.Text = "设备概览";
            deviceInfoCaption.BackColor = Color.Transparent;
            deviceInfoCaption.Tag = "theme-keep";
            deviceInfoCaption.UseMnemonic = false;
            deviceInfoCaption.Font = new Font("Microsoft YaHei UI", 7.5F, FontStyle.Bold);
            deviceInfoCaption.AutoSize = true;
            heroBanner.Controls.Add(deviceInfoCaption);

            deviceTitle = new Label();
            deviceTitle.Text = "正在识别电脑...";
            deviceTitle.BackColor = Color.Transparent;
            deviceTitle.Tag = "theme-keep";
            deviceTitle.UseMnemonic = false;
            deviceTitle.Font = new Font("Microsoft YaHei UI", 16.5F, FontStyle.Bold);
            deviceTitle.AutoSize = false;
            deviceTitle.AutoEllipsis = true;
            deviceTitle.TextAlign = ContentAlignment.MiddleLeft;
            deviceTitle.Size = new Size(UiMetrics.S(560), UiMetrics.S(34));
            heroBanner.Controls.Add(deviceTitle);

            infoSummary = new Label();
            infoSummary.Text = "正在读取硬件信息...";
            infoSummary.BackColor = Color.Transparent;
            infoSummary.Tag = "theme-keep";
            infoSummary.UseMnemonic = false;
            infoSummary.AutoSize = false;
            infoSummary.AutoEllipsis = true;
            infoSummary.TextAlign = ContentAlignment.MiddleLeft;
            infoSummary.Font = new Font("Microsoft YaHei UI", 9.5F);
            infoSummary.Size = new Size(UiMetrics.S(560), UiMetrics.S(20));
            heroBanner.Controls.Add(infoSummary);

            deviceSpecs = new Label();
            deviceSpecs.BackColor = Color.Transparent;
            deviceSpecs.Tag = "theme-keep";
            deviceSpecs.UseMnemonic = false;
            deviceSpecs.AutoSize = false;
            deviceSpecs.AutoEllipsis = true;
            deviceSpecs.TextAlign = ContentAlignment.MiddleLeft;
            deviceSpecs.Font = new Font("Microsoft YaHei UI", 8.5F);
            deviceSpecs.Size = new Size(UiMetrics.S(560), UiMetrics.S(18));
            heroBanner.Controls.Add(deviceSpecs);

            chipDevices = new CockpitChip();
            chipDevices.Accent = 0;
            chipDevices.SetValues("接口设备", "扫描中");
            heroBanner.Controls.Add(chipDevices);
            chipScan = new CockpitChip();
            chipScan.Accent = 2;
            chipScan.SetValues("最近扫描", "—");
            heroBanner.Controls.Add(chipScan);
            chipHistory = new CockpitChip();
            chipHistory.Accent = 3;
            chipHistory.SetValues("历史记录", "—");
            heroBanner.Controls.Add(chipHistory);

            CockpitButton copy = new CockpitButton();
            copy.Text = "复制全部";
            copy.AccessibleName = "复制全部设备信息";
            copy.Size = new Size(UiMetrics.S(92), UiMetrics.S(30));
            copy.Click += delegate { CopyInfo(); };
            heroBanner.Controls.Add(copy);
            bannerCopy = copy;

            CockpitButton refresh = new CockpitButton();
            refresh.Text = "刷新";
            refresh.AccessibleName = "刷新设备概览";
            refresh.Primary = true;
            refresh.Size = new Size(UiMetrics.S(76), UiMetrics.S(30));
            refresh.Click += delegate { RefreshOverview(); };
            heroBanner.Controls.Add(refresh);
            bannerRefresh = refresh;

            heroBanner.ApplyContentColors = delegate
            {
                ApplyBannerContentColors(copy, refresh);
            };
            heroBanner.ApplyTheme(ThemeManager.IsDark);


            // 设备信息与正文共享一个纵向滚动区，长设备名不会挤掉下方内容。
            infoScroll = new Panel();
            infoScroll.Dock = DockStyle.Fill;
            infoScroll.AutoScroll = true;
            infoScroll.Margin = new Padding(0);
            infoScroll.BackColor = ThemeManager.FormBack;
            page.Controls.Add(infoScroll);

            infoBody = new Panel();
            infoBody.BackColor = ThemeManager.FormBack;
            infoBody.Location = Point.Empty;
            infoScroll.Controls.Add(infoBody);
            infoBody.Controls.Add(heroBanner);

            infoContent = new TableLayoutPanel();
            infoContent.ColumnCount = 2;
            infoContent.RowCount = 1;
            infoContent.Margin = new Padding(0);
            infoContent.Padding = new Padding(0);
            infoContent.BackColor = ThemeManager.FormBack;
            infoContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62F));
            infoContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
            infoContent.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(400)));
            infoBody.Controls.Add(infoContent);

            infoLeft = new TableLayoutPanel();
            infoLeft.ColumnCount = 1;
            infoLeft.RowCount = 3;
            infoLeft.Margin = new Padding(0, 0, UiMetrics.S(8), 0);
            infoLeft.Padding = new Padding(0);
            infoLeft.BackColor = ThemeManager.FormBack;
            infoLeft.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            infoLeft.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(38)));
            infoLeft.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(288)));
            infoLeft.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(104)));
            infoContent.Controls.Add(infoLeft, 0, 0);

            SectionHeader metricHeader = MakeSectionHeader("01", "核心系统指标", "实时采样 · CPU / 内存 / 系统盘 / 运行");
            metricHeader.Dock = DockStyle.Fill;
            infoLeft.Controls.Add(metricHeader, 0, 0);

            metricGrid = new TableLayoutPanel();
            metricGrid.Dock = DockStyle.Fill;
            metricGrid.ColumnCount = 2;
            metricGrid.RowCount = 2;
            metricGrid.Margin = new Padding(0);
            metricGrid.Padding = new Padding(0);
            metricGrid.BackColor = Color.Transparent;
            metricGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            metricGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            metricGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(144)));
            metricGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(144)));
            infoLeft.Controls.Add(metricGrid, 0, 1);

            cpuGauge = AddGauge(metricGrid, "CPU 占用", 0, 0);
            ramGauge = AddGauge(metricGrid, "内存占用", 1, 0);
            diskGauge = AddGauge(metricGrid, "系统盘占用", 0, 1);
            runtimeMetric = AddMetric(metricGrid, "运行时长", 1, 1);

            tileGrid = new TableLayoutPanel();
            tileGrid.Dock = DockStyle.Fill;
            tileGrid.ColumnCount = 4;
            tileGrid.RowCount = 1;
            tileGrid.Margin = new Padding(0, UiMetrics.S(8), 0, 0);
            tileGrid.Padding = new Padding(0);
            tileGrid.BackColor = Color.Transparent;
            for (int i = 0; i < 4; i++) tileGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            tileGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            infoLeft.Controls.Add(tileGrid, 0, 2);
            tempTile = AddTile(tileGrid, "实时温度", 0);
            batteryTile = AddTile(tileGrid, "电池", 1);
            networkTile = AddTile(tileGrid, "网络延迟", 2);
            displayTile = AddTile(tileGrid, "显示", 3);

            infoRight = new TableLayoutPanel();
            infoRight.ColumnCount = 1;
            infoRight.RowCount = 3;
            infoRight.Margin = new Padding(0);
            infoRight.Padding = new Padding(0);
            infoRight.BackColor = ThemeManager.FormBack;
            infoRight.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            infoRight.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(38)));
            infoRight.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            infoRight.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(34)));
            infoContent.Controls.Add(infoRight, 1, 0);

            SectionHeader deviceHeader = MakeSectionHeader("02", "接口设备", "当前连接 · 后台自动扫描");
            deviceHeader.Dock = DockStyle.Fill;
            infoRight.Controls.Add(deviceHeader, 0, 0);
            overviewCard = BuildOverviewDeviceCard();
            infoRight.Controls.Add(overviewCard, 0, 1);
            overviewDeviceFooterLink = new LinkLabel();
            overviewDeviceFooterLink.Dock = DockStyle.Fill;
            overviewDeviceFooterLink.Text = "查看全部接口设备 →";
            overviewDeviceFooterLink.TextAlign = ContentAlignment.MiddleRight;
            overviewDeviceFooterLink.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            overviewDeviceFooterLink.LinkBehavior = LinkBehavior.HoverUnderline;
            overviewDeviceFooterLink.AccessibleName = "查看全部接口设备";
            overviewDeviceFooterLink.TabStop = true;
            overviewDeviceFooterLink.LinkClicked += delegate { ShowDevicesTab(); };
            overviewDeviceFooterLink.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; ShowDevicesTab(); }
            };
            overviewDeviceFooterLink.BackColor = Color.Transparent;
            infoRight.Controls.Add(overviewDeviceFooterLink, 0, 2);

            // 明细标题与卡片直接铺在唯一的滚动区里，避免二级滚动条。
            detailHeader = MakeSectionHeader("03", "硬件与系统明细", "点击标题展开 / 收起");
            detailHeader.Dock = DockStyle.None; // 由 LayoutDetailStack 手动定位，避免 Fill 覆盖明细卡片
            detailHeader.Visible = false;
            infoBody.Controls.Add(detailHeader);

            detailTable = new TableLayoutPanel();
            detailTable.ColumnCount = 1;
            detailTable.RowCount = 0;
            detailTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            detailTable.AutoScroll = false;
            detailTable.Padding = new Padding(0);
            detailTable.Margin = new Padding(0);
            detailTable.BackColor = ThemeManager.FormBack;
            infoBody.Controls.Add(detailTable);

            infoScroll.ClientSizeChanged += delegate { LayoutOverviewPage(); };
            page.VisibleChanged += delegate { if (page.Visible) LayoutOverviewPage(); };
            LayoutOverviewPage();
            return page;
        }

        /// <summary>概览页响应式排版：宽屏左右两栏，窄屏纵向堆叠；正文只有一个纵向滚动区。</summary>
        private void LayoutOverviewPage()
        {
            if (responsiveBusy || infoScroll == null || infoBody == null || infoContent == null || infoScroll.IsDisposed) return;
            responsiveBusy = true;
            try
            {
                // 从外宽扣一次滚动条。窗口缩放时 ClientSize 可能仍带有上一帧的滚动条。
                int avail = infoScroll.Width - SystemInformation.VerticalScrollBarWidth - UiMetrics.S(4);
                if (avail < UiMetrics.S(220)) return;
                int scrollY = Math.Max(0, -infoScroll.AutoScrollPosition.Y);
                heroBanner.Width = avail;
                LayoutBanner(heroBanner, bannerCopy, bannerRefresh);
                int startY = heroBanner.Bottom + UiMetrics.S(10);
                bool wide = avail >= UiMetrics.S(920);
                int gap = UiMetrics.S(10);
                int leftW = wide ? (int)((avail - gap) * 0.62) : avail;
                int sectionH = UiMetrics.Reading(46);
                int footerH = UiMetrics.S(34);
                int metricH = ArrangeReadings(metricGrid, new Control[] { cpuGauge, ramGauge, diskGauge, runtimeMetric },
                    leftW, UiMetrics.Reading(198), UiMetrics.Reading(152));
                int tileH = ArrangeReadings(tileGrid, new Control[] { tempTile, batteryTile, networkTile, displayTile },
                    leftW, UiMetrics.Reading(146), UiMetrics.Reading(98));
                infoLeft.RowStyles[0].Height = infoRight.RowStyles[0].Height = sectionH;
                infoLeft.RowStyles[1].Height = metricH;
                infoLeft.RowStyles[2].Height = tileH + tileGrid.Margin.Vertical;
                int leftH = sectionH + metricH + tileH + tileGrid.Margin.Vertical;
                int rightH = sectionH + OverviewCardPreferredHeight((wide ? avail - leftW - gap : avail) - UiMetrics.S(8)) + footerH;
                int contentH = wide ? Math.Max(leftH, rightH) : leftH + gap + rightH;
                infoContent.SuspendLayout();
                try
                {
                    infoLeft.Dock = infoRight.Dock = DockStyle.Fill;
                    infoLeft.Margin = Padding.Empty;
                    infoRight.Margin = new Padding(wide ? gap : 0, wide ? 0 : gap, 0, 0);
                    infoContent.ColumnCount = wide ? 2 : 1;
                    infoContent.RowCount = wide ? 1 : 2;
                    infoContent.ColumnStyles.Clear();
                    infoContent.RowStyles.Clear();
                    infoContent.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, leftW));
                    if (wide) infoContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                    infoContent.RowStyles.Add(new RowStyle(SizeType.Absolute, wide ? contentH : leftH));
                    if (!wide) infoContent.RowStyles.Add(new RowStyle(SizeType.Absolute, rightH + gap));
                    infoContent.SetCellPosition(infoRight, new TableLayoutPanelCellPosition(wide ? 1 : 0, wide ? 0 : 1));
                    infoContent.SetBounds(0, startY, avail, contentH);
                }
                finally { infoContent.ResumeLayout(true); }
                LayoutDetailStack(avail, contentH + startY);
                infoScroll.PerformLayout();
                int targetY = Math.Min(scrollY, Math.Max(0, infoBody.Height - infoScroll.ClientSize.Height));
                if (infoScroll.AutoScrollPosition.Y != -targetY || infoScroll.AutoScrollPosition.X != 0)
                    infoScroll.AutoScrollPosition = new Point(0, targetY);
            }
            finally { responsiveBusy = false; }
        }

        private static int ArrangeReadings(TableLayoutPanel grid, Control[] items, int width, int minWidth, int rowH)
        {
            int cols = width >= minWidth * 4 ? 4 : width >= minWidth * 2 ? 2 : 1;
            int rows = items.Length / cols;
            if (grid.ColumnCount != cols || grid.RowCount != rows)
            {
                grid.SuspendLayout();
                try
                {
                    grid.ColumnCount = cols;
                    grid.RowCount = rows;
                    grid.ColumnStyles.Clear();
                    grid.RowStyles.Clear();
                    for (int i = 0; i < cols; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / cols));
                    for (int i = 0; i < rows; i++) grid.RowStyles.Add(new RowStyle(SizeType.Absolute, rowH));
                    for (int i = 0; i < items.Length; i++)
                        grid.SetCellPosition(items[i], new TableLayoutPanelCellPosition(i % cols, i / cols));
                }
                finally { grid.ResumeLayout(true); }
            }
            foreach (RowStyle style in grid.RowStyles)
            {
                style.SizeType = SizeType.Absolute;
                style.Height = rowH;
            }
            return rows * rowH;
        }

        private int OverviewCardPreferredHeight(int width)
        {
            // 预览行数与清单构建使用同一上限，窗口拉伸不会留下半行或过期的空白行。
            overviewPreviewRowCount = Math.Max(1, Math.Min(4, overviewDeviceRows.Count));
            return OverviewHeadHeight(width) + UiMetrics.Reading(38) + overviewPreviewRowCount * (PreviewRowHeight(width) + UiMetrics.S(2));
        }

        private void LayoutDetailStack(int width, int contentHeight)
        {
            if (detailHeader == null || detailTable == null || infoBody == null) return;
            int y = contentHeight + UiMetrics.S(10);
            bool hasDetail = detailTable.Controls.Count > 0;
            detailHeader.Visible = hasDetail;
            if (hasDetail)
            {
                detailHeader.SetBounds(0, y, width, UiMetrics.Reading(46));
                y = detailHeader.Bottom + UiMetrics.S(2);
            }
            detailTable.Width = width;
            int tableH = MeasureDetailTable(width);
            detailTable.SetBounds(0, y, width, tableH);
            int bottom = detailTable.Bottom + UiMetrics.S(6);
            infoBody.Size = new Size(width, Math.Max(bottom, infoScroll.ClientSize.Height));
            infoScroll.AutoScrollMinSize = new Size(0, Math.Max(bottom, 1));
        }

        private int MeasureDetailTable(int width)
        {
            if (detailTable == null) return 0;
            detailTable.SuspendLayout();
            int total = detailTable.Padding.Vertical;
            foreach (Control control in detailTable.Controls)
            {
                DetailCard card = control as DetailCard;
                if (card == null) continue;
                card.Margin = new Padding(0, 0, 0, UiMetrics.S(8));
                int cardWidth = Math.Max(UiMetrics.S(220), width - detailTable.Padding.Horizontal - card.Margin.Horizontal);
                total += card.HeightForWidth(cardWidth) + card.Margin.Vertical;
            }
            detailTable.ResumeLayout(false);
            detailTable.PerformLayout();
            return Math.Max(UiMetrics.S(20), total);
        }

        private void ApplyBannerContentColors(CockpitButton copy, CockpitButton refresh)
        {
            bool hc = SystemInformation.HighContrast;
            if (deviceInfoCaption != null)
                deviceInfoCaption.ForeColor = hc ? SystemColors.ControlText : ThemeManager.SubText;
            if (deviceTitle != null)
                deviceTitle.ForeColor = hc ? SystemColors.ControlText : ThemeManager.Text;
            if (infoSummary != null)
                infoSummary.ForeColor = hc ? SystemColors.ControlText : ThemeManager.SubText;
            if (deviceSpecs != null)
                deviceSpecs.ForeColor = hc ? SystemColors.ControlText : ThemeManager.SubText;
            if (copy != null) copy.ApplyTheme(ThemeManager.IsDark);
            if (refresh != null) refresh.ApplyTheme(ThemeManager.IsDark);
            if (chipDevices != null) chipDevices.ApplyTheme(ThemeManager.IsDark);
            if (chipScan != null) chipScan.ApplyTheme(ThemeManager.IsDark);
            if (chipHistory != null) chipHistory.ApplyTheme(ThemeManager.IsDark);
        }


        private SectionHeader MakeSectionHeader(string index, string title, string hint)
        {
            SectionHeader header = new SectionHeader();
            header.Index = index;
            header.Title = title;
            header.Hint = hint;
            header.Dock = DockStyle.Fill;
            header.Margin = new Padding(UiMetrics.S(4), 0, UiMetrics.S(4), UiMetrics.S(2));
            return header;
        }

        private CockpitGauge AddGauge(TableLayoutPanel parent, string title, int column, int row)
        {
            CockpitGauge c = new CockpitGauge();
            c.Dock = DockStyle.Fill;
            c.Margin = new Padding(UiMetrics.S(4));
            c.Accent = column + row * 2;
            c.SetValues(title, "--", "读取中", 0, DateTime.MinValue);
            parent.Controls.Add(c, column, row);
            return c;
        }

        private CockpitMetric AddMetric(TableLayoutPanel parent, string title, int column, int row)
        {
            CockpitMetric c = new CockpitMetric();
            c.Dock = DockStyle.Fill;
            c.Margin = new Padding(UiMetrics.S(4));
            c.Accent = 3;
            c.SetValues(title, "--", "读取中", DateTime.MinValue);
            parent.Controls.Add(c, column, row);
            return c;
        }

        private CockpitReadout AddTile(TableLayoutPanel parent, string title, int column)
        {
            CockpitReadout c = new CockpitReadout();
            c.Dock = DockStyle.Fill;
            c.Margin = new Padding(UiMetrics.S(4));
            c.Accent = column;
            c.SetValues(title, "--", "");
            parent.Controls.Add(c, column, 0);
            return c;
        }

    }
}
