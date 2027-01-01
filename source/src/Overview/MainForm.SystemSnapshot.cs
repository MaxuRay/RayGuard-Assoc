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
        private InfoSources sources;
        private System.Windows.Forms.Timer sourceTimer;

        private void StartInfoLoad()
        {
            if (IsDisposed || Disposing) return;
            if(sources==null){
                sources=new InfoSources();
                sourceTimer=new System.Windows.Forms.Timer { Interval=180 };
                sourceTimer.Tick+=delegate{
                    if(IsDisposed||Disposing)return;
                    SystemSnapshot current;
                    bool complete;
                    if(sources.Poll(out current,out complete)){
                        infoLoading=!complete;
                        if(complete)sourceTimer.Stop();
                        ApplyInfo(current);
                    }
                };
                Disposed+=delegate{sourceTimer.Stop();sourceTimer.Dispose();sources.Dispose();};
            }
            infoLoading=true;
            sources.Refresh();
            infoSummary.Text="正在分项读取电脑信息…";
            sourceTimer.Start();
        }

        private void LayoutBanner(CockpitBanner banner, CockpitButton copy, CockpitButton refresh)
        {
            if (banner == null || copy == null || refresh == null || bannerBusy) return;
            bannerBusy = true;
            try
            {
                int width = banner.ClientSize.Width;
                if (width <= UiMetrics.S(80)) return;
                int pad = UiMetrics.S(16), gap = UiMetrics.S(8);
                int buttonH = Math.Max(UiMetrics.S(36), copy.Font.Height + UiMetrics.S(14));
                copy.Size = new Size(Math.Max(UiMetrics.S(92), TextRenderer.MeasureText(copy.Text, copy.Font).Width + gap * 3), buttonH);
                refresh.Size = new Size(Math.Max(UiMetrics.S(76), TextRenderer.MeasureText(refresh.Text, refresh.Font).Width + gap * 3), buttonH);
                int inside = width - 2 * pad;
                int textW = inside - refresh.Width - copy.Width - 2 * gap;
                bool stack = textW < UiMetrics.S(390);
                if (stack) textW = inside;
                int y = UiMetrics.S(12);
                deviceInfoCaption.Location = new Point(pad, y);
                y = deviceInfoCaption.Bottom + UiMetrics.S(3);
                foreach (Label label in new[] { deviceTitle, infoSummary, deviceSpecs })
                {
                    int h = Math.Max(label.Font.Height, label.GetPreferredSize(new Size(textW, 0)).Height) + UiMetrics.S(3);
                    label.SetBounds(pad, y, textW, h);
                    y = label.Bottom;
                }
                y += gap;
                int x = pad;
                int chipWidth = Math.Min(UiMetrics.S(122), (inside - 2 * gap) / 3);
                int chipH = chipDevices.ReadingHeight;
                foreach (CockpitChip chip in new[] { chipDevices, chipScan, chipHistory })
                {
                    chip.SetBounds(x, y, chipWidth, chipH);
                    x = chip.Right + gap;
                }
                y += chipH;
                int btnTop = stack ? y + gap : pad;
                if (stack) copy.Width = refresh.Width = (inside - gap) / 2;
                refresh.Location = new Point(width - pad - refresh.Width, btnTop);
                copy.Location = new Point(refresh.Left - gap - copy.Width, btnTop);
                banner.Height = Math.Max(y, refresh.Bottom) + UiMetrics.S(12);
            }
            finally { bannerBusy = false; }
        }

        private static string Stamp(DateTime t){return t==DateTime.MinValue?" · 暂无采样":" · 采样 "+t.ToString("MM-dd HH:mm:ss");}

        private void ApplyInfo(SystemSnapshot s)
        {
            infoSnapshot = s;
            lastSampleAt = s.Collected == DateTime.MinValue ? DateTime.Now : s.Collected;
            AppLog.InfoOnce("本机", "电脑信息完成", "电脑信息读取完成：" + s.Manufacturer + " " + s.Model);
            deviceTitle.Text = (s.Manufacturer + " " + s.Model).Trim();
            if (hoverTip != null) hoverTip.SetToolTip(deviceTitle, deviceTitle.Text);
            infoSummary.Text = s.OsName + " · 运行 " + DurText(s.Uptime) + " · " + s.Status;
            deviceSpecs.Text = "内存 " + SizeText(s.RamTotal) + " · 系统盘 " + SizeText(s.DiskTotal) + "（可用 " + SizeText(s.DiskFree) + "）";
            ApplyBannerContentColors(bannerCopy, bannerRefresh);
            LayoutBanner(heroBanner, bannerCopy, bannerRefresh);


            double ram = ResolveRamPercent(s);
            double disk = Math.Max(0, Math.Min(100, s.DiskPercent));
            ulong ramUsed = s.RamTotal == 0 ? 0 : (ulong)Math.Round(s.RamTotal * (ram / 100.0));
            ulong diskUsed = s.DiskTotal > s.DiskFree ? s.DiskTotal - s.DiskFree : 0;
            int logical = Environment.ProcessorCount;

            // 读数都带单位，并在卡片右上角标出真实的采样时刻。
            cpuGauge.SetValues("CPU 占用", s.CpuTime==DateTime.MinValue ? "--" : s.CpuLoad + "%", logical + " 逻辑处理器 · 全核平均", s.CpuLoad, s.CpuTime);
            ramGauge.SetValues("内存占用", s.MemoryTime==DateTime.MinValue ? "--" : ram.ToString("0.0") + "%", "已用 " + AmountText(ramUsed) + " / " + AmountText(s.RamTotal), ram, s.MemoryTime);
            diskGauge.SetValues("系统盘占用", s.DiskTime==DateTime.MinValue ? "--" : disk.ToString("0.0") + "%", "已用 " + AmountText(diskUsed) + " / " + AmountText(s.DiskTotal), disk, s.DiskTime);
            // 运行时长不是百分比：独立的指标卡，不画百分比环、不画进度条。
            runtimeMetric.SetValues("运行时长", s.TotalUptime <= TimeSpan.Zero ? "--" : DurText(s.TotalUptime),
                "事件日志累计 · 非百分比指标", s.RuntimeTime);

            tempTile.ShowSample("实时温度", string.IsNullOrEmpty(s.Thermal) ? "--" : s.Thermal, "ACPI 热区", s.Sample("电源与温度"));
            batteryTile.ShowSample("电池", string.IsNullOrEmpty(s.Battery) ? "--" : s.Battery, string.IsNullOrEmpty(s.BatteryCap) ? "当前状态" : s.BatteryCap, s.Sample("电源与温度"));
            string latency = s.NetworkLatency == null ? "" : s.NetworkLatency.Trim();
            string latencySub = "外网延迟";
            int split = latency.LastIndexOf(" · ", StringComparison.Ordinal);
            if (split > 0)
            {
                // 采集格式为「外网 223.5.5.5 · 12 ms」：读数取带单位的延迟，目标地址放到备注。
                string target = latency.Substring(0, split).Trim();
                if (target.StartsWith("外网 ", StringComparison.Ordinal)) target = target.Substring(3).Trim();
                latencySub = "外网延迟 · " + target;
                latency = latency.Substring(split + 3).Trim();
            }
            networkTile.ShowSample("网络延迟", string.IsNullOrEmpty(latency) ? "--" : latency, latencySub, s.Sample("网络"));
            displayTile.ShowSample("显示", s.RefreshRate > 0 ? s.RefreshRate + " Hz" : "--", string.IsNullOrEmpty(s.Resolution) ? "" : s.Resolution, s.Sample("显示"));
            if (hoverTip != null)
            {

                hoverTip.SetToolTip(cpuGauge, "CPU 占用 " + cpuGauge.CardValue + " · " + cpuGauge.CardSub + Stamp(s.CpuTime));
                hoverTip.SetToolTip(ramGauge, "内存占用 " + ramGauge.CardValue + " · " + ramGauge.CardSub + Stamp(s.MemoryTime));
                hoverTip.SetToolTip(diskGauge, "系统盘占用 " + diskGauge.CardValue + " · " + diskGauge.CardSub + Stamp(s.DiskTime));
                hoverTip.SetToolTip(runtimeMetric, "累计运行时长 " + runtimeMetric.CardValue + " · " + runtimeMetric.CardSub + Stamp(s.RuntimeTime));
                hoverTip.SetToolTip(tempTile, tempTile.AccessibleName+" · "+tempTile.AccessibleDescription);
                hoverTip.SetToolTip(batteryTile, batteryTile.AccessibleName+" · "+batteryTile.AccessibleDescription);
                hoverTip.SetToolTip(networkTile, networkTile.AccessibleName+" · "+networkTile.AccessibleDescription);
                hoverTip.SetToolTip(displayTile, displayTile.AccessibleName+" · "+displayTile.AccessibleDescription);
            }

            RebuildDetail(s.Sections);
            if (tabs != null && tabs.SelectedIndex == 0) UpdateStatusForTab();
        }

        /// <summary>
        /// 详采阶段的快照不再重复计算内存占用（字段为 0），从「内存」明细的“当前占用（xx%）”取回真实采样值，
        /// 避免概览卡片把 RAM 误显示成 0%。
        /// </summary>
        private double ResolveRamPercent(SystemSnapshot s)
        {
            double percent = s == null ? 0 : s.RamPercent;
            if (percent <= 0.05)
            {
                double parsed;
                if (TryRamPercentFromSections(s, out parsed)) percent = parsed;
                else if (lastRamPercent > 0) percent = lastRamPercent;
            }
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            if (percent > 0) lastRamPercent = percent;
            return percent;
        }

        private static bool TryRamPercentFromSections(SystemSnapshot s, out double percent)
        {
            percent = 0;
            if (s == null || s.Sections == null) return false;
            foreach (InfoSection section in s.Sections)
            {
                if (section == null || section.Name != "内存" || section.Lines == null) continue;
                foreach (string line in section.Lines)
                {
                    if (string.IsNullOrEmpty(line) || line.IndexOf("当前占用", StringComparison.Ordinal) < 0) continue;
                    Match match = Regex.Match(line, "([0-9]+(?:\\.[0-9]+)?)\\s*%");
                    if (match.Success && double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out percent))
                        return true;
                }
            }
            return false;
        }

        private static string AmountText(ulong bytes)
        {
            if (bytes == 0) return "0.0 GB";
            double gb = bytes / 1024.0 / 1024.0 / 1024.0;
            if (gb >= 1024) return Math.Round(gb / 1024.0, 2) + " TB";
            return Math.Round(gb, 1) + " GB";
        }

        private void RebuildDetail(List<InfoSection> sections)
        {
            if (detailTable == null) return;
            detailTable.SuspendLayout();
            try
            {
                Control[] old = new Control[detailTable.Controls.Count];
                detailTable.Controls.CopyTo(old, 0);
                var folded=new HashSet<string>();
                foreach(var control in old){
                    DetailCard previous=control as DetailCard;
                    if(previous!=null && !previous.IsOpen)folded.Add(previous.Heading);
                }
                detailTable.Controls.Clear();
                foreach (Control c in old) c.Dispose();
                detailTable.RowStyles.Clear();
                detailTable.RowCount = 0;
                int row = 0;
                foreach (InfoSection sec in sections)
                {
                    DetailCard card = new DetailCard(sec.Name, sec.Lines);
                    if(folded.Contains(sec.Name))card.RestoreFold();
                    card.Dock = DockStyle.Fill;
                    card.ExpansionChanged += delegate { LayoutOverviewPage(); };
                    card.Margin = new Padding(0, 0, 0, UiMetrics.S(8));
                    detailTable.RowCount = row + 1;
                    detailTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    detailTable.Controls.Add(card, 0, row);
                    row++;
                }
                detailTable.RowCount = Math.Max(1, row);
                if (detailHeader != null && sections != null)
                    detailHeader.Hint = sections.Count + " 类 · 点击标题展开 / 收起";
            }
            finally { detailTable.ResumeLayout(); }
            LayoutOverviewPage();
        }

        private void CopyInfo()
        {
            if (infoSnapshot == null) { StartInfoLoad(); return; }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(infoSnapshot.Summary);
            sb.AppendLine();
            foreach (InfoSection sec in infoSnapshot.Sections)
            {
                sb.AppendLine("【" + sec.Name + "】");
                foreach (string line in sec.Lines) sb.AppendLine(line);
                sb.AppendLine();
            }
            FamilyClipboard.Copy(this,sb.ToString(),delegate(string message){SetStatus("电脑信息 · "+message);});
        }

    }
}
