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
        private void StartDeviceScan()
        {
            if (deviceLoading) return;
            deviceLoading = true;
            AppLog.Info("接口", "开始扫描接口设备");
            if (deviceSummary != null) deviceSummary.Text = "正在扫描接口设备（已排除磁盘 / 移动存储）...";
            if (overviewDeviceSummary != null)
                overviewDeviceSummary.Text = deviceSnapshot == null ? "正在扫描接口设备..." : "正在刷新接口设备...";
            if (deviceSnapshot == null)
            {
                if (overviewDeviceCount != null) overviewDeviceCount.Text = "…";
                SetOverviewDeviceState("正在扫描接口设备...");
            }
            else SetOverviewPill("扫描中", "scan");
            if (chipScan != null) chipScan.SetValues("最近扫描", "扫描中");
            try
            {
                Task.Factory.StartNew(delegate { return DeviceCollector.Scan(); })
                    .ContinueWith(delegate(Task<DeviceScanResult> t)
                    {
                        if (IsDisposed) return;
                        try
                        {
                            BeginInvoke((Action)delegate
                            {
                                deviceLoading = false;
                                deviceLoaded = true;
                                if (t.IsFaulted || t.Result == null)
                                {
                                    deviceSummary.Text = "扫描接口设备失败";
                                    if (overviewDeviceSummary != null) overviewDeviceSummary.Text = "扫描接口设备失败";
                                    if (overviewDeviceCount != null) overviewDeviceCount.Text = "—";
                                    if (chipScan != null) chipScan.SetValues("最近扫描", "失败");
                                    if (deviceSnapshot == null) SetOverviewDeviceState("扫描接口设备失败，可点击刷新重试");
                                    else SetOverviewPill("失败", "error");
                                    return;
                                }
                                ApplyDevices(t.Result);
                            });
                        }
                        catch { }
                    });
            }
            catch (Exception ex)
            {
                deviceLoading = false;
                deviceSummary.Text = "扫描失败：" + ex.Message;
                if (overviewDeviceSummary != null) overviewDeviceSummary.Text = "扫描接口设备失败";
                if (overviewDeviceCount != null) overviewDeviceCount.Text = "—";
                if (chipScan != null) chipScan.SetValues("最近扫描", "失败");
                if (deviceSnapshot == null) SetOverviewDeviceState("扫描接口设备失败，可点击刷新重试");
                else SetOverviewPill("失败", "error");
                AppLog.Error("接口", ex);
            }
        }

        private static bool IsVirtualDevice(DeviceRecord rec)
        {
            string s = ((rec.Model ?? "") + " " + (rec.Manufacturer ?? "") + " " + (rec.Type ?? "")).ToLowerInvariant();
            return s.Contains("virtual") || s.Contains("wan miniport") || s.Contains("miniport") ||
                s.Contains("wi-fi direct") || s.Contains("gameviewer") || s.Contains("hyper-v") ||
                s.Contains("vmware") || s.Contains("virtualbox");
        }

        private static string ShortInterface(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            int i = s.IndexOf('/');
            return i > 0 ? s.Substring(0, i).Trim() : s;
        }

        private static string ShortDate(string s)
        {
            if (string.IsNullOrEmpty(s) || s == "--") return s;
            return s.Length >= 10 ? s.Substring(5, 5) : s;
        }

        // 在构造托管行时测量全表，避免于 WM_CREATE / 列表重排过程中反查原生行。
        private readonly int[] deviceNaturalWidths = new int[9];
        private readonly int[] historyNaturalWidths = new int[9];
        private bool fittingColumns;

        private static void MeasureDeviceRow(ListViewItem row, Font font, int[] widths)
        {
            for (int i = 0; i < Math.Min(row.SubItems.Count, widths.Length); i++)
            {
                // 厂家中常含 &，不要按快捷键前缀吞掉字宽；由列表处理横向滚动。
                int need = TextRenderer.MeasureText(row.SubItems[i].Text, font, Size.Empty,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
                if (i == 2) need = Math.Min(need, UiMetrics.S(520));
                widths[i] = Math.Max(widths[i], need);
            }
        }

        private void ApplyListColumns(ListView lv)
        {
            if (fittingColumns || lv == null || lv.IsDisposed || lv.Columns.Count < 9) return;
            int room = lv.ClientSize.Width - UiMetrics.S(6);
            if (room <= 0) return;
            int[] natural = lv == deviceList ? deviceNaturalWidths : historyNaturalWidths;
            int[] widths = new int[natural.Length];
            int used = 0;
            for (int i = 0; i < widths.Length; i++)
            {
                int label = TextRenderer.MeasureText(lv.Columns[i].Text, lv.Font).Width;
                widths[i] = Math.Max(label, natural[i]) + UiMetrics.S(i == 0 ? 16 : 12);
                if (i == 2) widths[i] = Math.Max(widths[i], UiMetrics.S(136));
                used += widths[i];
            }
            int free = Math.Max(0, room - used);
            widths[2] += free * 2 / 3;
            widths[3] += free - free * 2 / 3;
            fittingColumns = true;
            try
            {
                // 先收窄，再扩展，避免短暂的水平滚动条影响可用宽度。
                for (int phase = 0; phase < 2; phase++)
                    for (int i = 0; i < widths.Length; i++)
                    {
                        int current = lv.Columns[i].Width;
                        if (phase == 0 ? current > widths[i] : current < widths[i]) lv.Columns[i].Width = widths[i];
                    }
            }
            finally { fittingColumns = false; }
        }

        private void ApplyDevices(DeviceScanResult result)
        {
            deviceSnapshot = result;
            AppLog.Info("接口", "扫描完成：当前 " + result.CurrentCount + " 个，历史记录 " + result.HistoryCount + " 条");
            int detached = result.HistoryCount - result.CurrentCount;
            if (historySummary != null)
                historySummary.Text = "历史 " + result.HistoryCount + " 条 · 当前 " + result.CurrentCount +
                    " · 已断开 " + detached;
            RebuildDeviceRows();
            RebuildHistoryRows();
        }

        private string DeviceCountText()
        {
            int visible = deviceList.Items.Count;
            int hidden = deviceSnapshot.CurrentCount - visible;
            return "当前 " + visible + " 个设备" +
                (hidden > 0 ? "（已隐藏 " + hidden + " 个虚拟设备）" : "");
        }

        private void RebuildDeviceRows()
        {
            if (deviceList == null || deviceSnapshot == null) return;
            Array.Clear(deviceNaturalWidths, 0, deviceNaturalWidths.Length);
            deviceList.BeginUpdate();
            try
            {
                deviceList.Items.Clear();
                deviceList.Groups.Clear();
                System.Collections.Generic.Dictionary<string, ListViewGroup> groups =
                    new System.Collections.Generic.Dictionary<string, ListViewGroup>();
                foreach (DeviceRecord rec in deviceSnapshot.Devices)
                {
                    if (!rec.Present) continue;
                    if (chkHideVirtual != null && chkHideVirtual.Checked && IsVirtualDevice(rec)) continue;
                    ListViewGroup g;
                    if (!groups.TryGetValue(rec.Interface, out g))
                    {
                        g = new ListViewGroup(rec.Interface);
                        groups[rec.Interface] = g;
                        deviceList.Groups.Add(g);
                    }
                    ListViewItem row = new ListViewItem(ShortInterface(rec.Interface));
                    row.SubItems.Add(rec.Type);
                    row.SubItems.Add(rec.Model);
                    row.SubItems.Add(rec.Manufacturer);
                    row.SubItems.Add(rec.StateText);
                    row.SubItems.Add(ShortDate(rec.FirstText));
                    row.SubItems.Add(ShortDate(rec.LastText));
                    row.SubItems.Add(rec.SeenCount.ToString());
                    row.SubItems.Add(rec.TotalText);
                    row.Tag = rec;
                    row.Group = g;
                    row.ToolTipText = rec.Interface + " · " + rec.Type + Environment.NewLine + rec.Model + Environment.NewLine +
                        "厂家：" + rec.Manufacturer + Environment.NewLine +
                        "首次：" + rec.FirstText + "　最近：" + rec.LastText + Environment.NewLine +
                        "次数：" + rec.SeenCount + "　总连接：" + rec.TotalText;
                    MeasureDeviceRow(row, deviceList.Font, deviceNaturalWidths);
                    deviceList.Items.Add(row);
                }
            }
            finally { deviceList.EndUpdate(); }
            deviceSummary.Text = DeviceCountText() + " · 历史 " + deviceSnapshot.HistoryCount + " 条 · " +
                deviceSnapshot.ScanTime.ToString("HH:mm:ss") + " 扫描";
            ApplyListColumns(deviceList);
            RebuildOverviewDevices();
            if (tabs.SelectedIndex >= 0 && tabs.SelectedIndex <= 2) UpdateStatusForTab();
        }

        private void RebuildHistoryRows()
        {
            if (historyList == null || deviceSnapshot == null) return;
            Array.Clear(historyNaturalWidths, 0, historyNaturalWidths.Length);
            historyList.BeginUpdate();
            try
            {
                historyList.Items.Clear();
                historyList.Groups.Clear();
                System.Collections.Generic.Dictionary<string, ListViewGroup> groups =
                    new System.Collections.Generic.Dictionary<string, ListViewGroup>();
                foreach (DeviceRecord rec in deviceSnapshot.Devices)
                {
                    ListViewGroup g;
                    if (!groups.TryGetValue(rec.Interface, out g))
                    {
                        g = new ListViewGroup(rec.Interface);
                        groups[rec.Interface] = g;
                        historyList.Groups.Add(g);
                    }
                    ListViewItem row = new ListViewItem(ShortInterface(rec.Interface));
                    row.SubItems.Add(rec.Type);
                    row.SubItems.Add(rec.Model);
                    row.SubItems.Add(rec.Manufacturer);
                    row.SubItems.Add(rec.StateText);
                    row.SubItems.Add(ShortDate(rec.FirstText));
                    row.SubItems.Add(ShortDate(rec.LastText));
                    row.SubItems.Add(rec.SeenCount.ToString());
                    row.SubItems.Add(rec.TotalText);
                    row.Tag = rec;
                    row.Group = g;
                    row.ToolTipText = rec.Interface + " · " + rec.Type + Environment.NewLine + rec.Model + Environment.NewLine +
                        "厂家：" + rec.Manufacturer + Environment.NewLine +
                        "首次：" + rec.FirstText + "　最近：" + rec.LastText + Environment.NewLine +
                        "次数：" + rec.SeenCount + "　总连接：" + rec.TotalText;
                    MeasureDeviceRow(row, historyList.Font, historyNaturalWidths);
                    historyList.Items.Add(row);
                }
            }
            finally { historyList.EndUpdate(); }
            ApplyListColumns(historyList);
        }

        private void CopyDevices()
        {
            if (deviceSnapshot == null) { StartDeviceScan(); return; }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("接口设备（当前连接）· " + deviceSnapshot.ScanTime.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("当前 " + deviceSnapshot.CurrentCount + " 个，历史记录 " + deviceSnapshot.HistoryCount + " 条");
            sb.AppendLine("历史保留 " + DeviceCollector.HistoryRetentionDays + " 天；磁盘 / 移动存储由 RayDisk 管理。");
            sb.AppendLine();
            foreach (DeviceRecord rec in deviceSnapshot.Devices)
            {
                if (!rec.Present) continue;
                sb.AppendLine("[" + rec.Interface + "] " + rec.Type + " | " + rec.Model + " | " + rec.Manufacturer +
                    " | " + rec.StateText + " | 首次 " + rec.FirstText + " | 最近 " + rec.LastText +
                    " | " + rec.SeenCount + " 次 | 总连接 " + rec.TotalText);
            }
            FamilyClipboard.Copy(this,sb.ToString(),delegate(string message){SetStatus("当前接口设备 · "+message);});
        }

        private void CopyHistory()
        {
            if (deviceSnapshot == null) { StartDeviceScan(); return; }
            int detached = deviceSnapshot.HistoryCount - deviceSnapshot.CurrentCount;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("接口设备历史记录 · " + deviceSnapshot.ScanTime.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("共 " + deviceSnapshot.HistoryCount + " 条（当前连接 " + deviceSnapshot.CurrentCount + " · 已断开 " + detached + "）");
            sb.AppendLine("历史保留 " + DeviceCollector.HistoryRetentionDays + " 天；磁盘 / 移动存储由 RayDisk 管理。");
            sb.AppendLine();
            foreach (DeviceRecord rec in deviceSnapshot.Devices)
            {
                sb.AppendLine("[" + rec.Interface + "] " + rec.Type + " | " + rec.Model + " | " + rec.Manufacturer +
                    " | " + rec.StateText + " | 首次 " + rec.FirstText + " | 最近 " + rec.LastText +
                    " | " + rec.SeenCount + " 次 | 总连接 " + rec.TotalText);
            }
            FamilyClipboard.Copy(this,sb.ToString(),delegate(string message){SetStatus("接口设备历史 · "+message);});
        }

        private void ClearDetachedHistory()
        {
            if (MessageBox.Show(this, "确定清空所有「已断开」设备的历史记录？\r\n\r\n当前连接的设备会保留。",
                "清空历史", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                if (deviceSnapshot == null) { StartDeviceScan(); return; }
                System.Collections.Generic.List<string> keys = new System.Collections.Generic.List<string>();
                foreach (DeviceRecord rec in deviceSnapshot.Devices)
                    if (!rec.Present) keys.Add(rec.Key);
                int n = DeviceCollector.RemoveHistory(keys);
                AppLog.Info("接口", "清空已断开历史：" + n + " 条");
                SetStatus("已清除 " + n + " 条已断开设备历史。");
                StartDeviceScan();
            }
            catch (Exception ex)
            {
                AppLog.Error("接口", ex);
                MessageBox.Show(this, "清空历史失败：" + ex.Message, "RayGuard 睿管", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CheckForUpdates(bool interactive)
        {
            if (interactive) Standalone.CompareLedger(this);
        }
        private void ShowChangelog()
        {
            var notes=RayGuardAssoc.ReleaseLog.Create();
            new System.Windows.Interop.WindowInteropHelper(notes).Owner=Handle;
            notes.ShowDialog();
        }

        private void ShowAbout()
        {
            tabs.SelectedIndex = 4;
            SetStatus("RayGuard 睿管 · 独立版 v" + version + (string.IsNullOrEmpty(build) ? "" : " (build " + build + ")"));
        }

        private string ReadVersion() { return RayGuardAssoc.ReleaseLog.Version; }

        private static string DurText(TimeSpan t)
        {
            if (t.TotalDays >= 1) return (int)t.TotalDays + " 天 " + t.Hours + " 小时";
            if (t.TotalHours >= 1) return t.Hours + " 小时 " + t.Minutes + " 分";
            return Math.Max(1, t.Minutes) + " 分钟";
        }

        private static string SizeText(ulong bytes)
        {
            if (bytes == 0) return "未知";
            double gb = bytes / 1024.0 / 1024.0 / 1024.0;
            if (gb >= 1024) return Math.Round(gb / 1024.0, 2) + " TB";
            return Math.Round(gb, 1) + " GB";
        }
    }
}

