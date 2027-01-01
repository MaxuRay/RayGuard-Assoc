using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GuardDesktop
{
    internal class InfoSection
    {
        public string Name;
        public List<string> Lines = new List<string>();
    }

    internal sealed class InfoSample
    {
        internal readonly DateTime Last;
        internal readonly string State;
        internal InfoSample(DateTime last,string state){Last=last;State=state;}
        internal string Caption(string detail){
            if(Last==DateTime.MinValue)return "未采样";
            if(State.StartsWith("可读取"))return detail;
            return "上次 "+Last.ToString(Last.Date==DateTime.Today?"HH:mm":"MM-dd HH:mm");
        }
        internal string Description{
            get{return State+(Last==DateTime.MinValue?" · 未采样":(State.StartsWith("可读取")?" · 采样 ":" · 上次 ")+Last.ToString("MM-dd HH:mm:ss"));}
        }
    }

    internal class SystemSnapshot
    {
        internal readonly Dictionary<string,InfoSample> Samples=new Dictionary<string,InfoSample>();
        internal InfoSample Sample(string source){
            InfoSample value;
            return Samples.TryGetValue(source,out value)?value:new InfoSample(DateTime.MinValue,"暂无结果");
        }
        public DateTime Collected;
        public DateTime CpuTime, MemoryTime, DiskTime, RuntimeTime;
        public string Status;
        public string Summary;
        public string Manufacturer, Model, OsName;
        public ulong RamTotal, DiskTotal, DiskFree;
        public int CpuLoad, RefreshRate;
        public double RamPercent, DiskPercent;
        public string Resolution, Thermal, Battery, BatteryCap, NetworkLatency;
        public TimeSpan Uptime, TotalUptime;
        public List<InfoSection> Sections = new List<InfoSection>();
    }

    internal static class UiPaths
    {
        public static GraphicsPath Rounded(Rectangle rect, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
    internal static class ArtPalette
    {
        // 用同一品牌色表示读数，颜色不承担负载等级或告警含义。
        public static Color Signal { get { return ThemeManager.Mix(ThemeManager.Accent, ThemeManager.Text, 24); } }
        public static Color Track { get { return ThemeManager.Mix(ThemeManager.Surface, Signal, 23); } }
        public static Color Banner { get { return ThemeManager.Mix(ThemeManager.Surface, ThemeManager.Accent, ThemeManager.IsDark ? 12 : 7); } }
    }

    public class ArtBanner : Panel, IThemeAware
    {
        public Action ApplyContentColors;

        public ArtBanner()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        public void ApplyTheme(bool dark)
        {
            BackColor = ArtPalette.Banner;
            if (ApplyContentColors != null) ApplyContentColors();
            Invalidate(true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (SolidBrush mark = new SolidBrush(ArtPalette.Signal))
                e.Graphics.FillRectangle(mark, 0, 12, 3, Math.Max(0, Height - 24));
        }
    }

    /// <summary>主题感知的圆角表面卡片：深色与浅色下都使用主题边框，不出现浅色硬边。</summary>
    public class SurfaceCard : Panel, IThemeAware
    {
        public int CornerRadius = 8;

        public SurfaceCard()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = ThemeManager.Surface;
            Padding = new Padding(1);
        }

        public void ApplyTheme(bool dark)
        {
            BackColor = ThemeManager.Surface;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(SystemInformation.HighContrast ? SystemColors.Window : ThemeManager.FormBack);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (r.Width <= 2 || r.Height <= 2) return;
            using (GraphicsPath fill = UiPaths.Rounded(r, CornerRadius))
            using (SolidBrush b = new SolidBrush(ThemeManager.Surface))
                g.FillPath(b, fill);
            using (GraphicsPath line = UiPaths.Rounded(r, CornerRadius))
            using (Pen pen = new Pen(ThemeManager.Border))
                g.DrawPath(pen, line);
        }
    }
    public class GaugeCard : Control, IThemeAware
    {
        public string CardTitle = "";
        public string CardValue = "";
        public string CardSub = "";
        public double Percent = -1;

        public GaugeCard()
        {
            DoubleBuffered = true;
            BackColor = Color.White;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        public void ApplyTheme(bool dark)
        {
            BackColor = ThemeManager.Surface;
            Invalidate();
        }

        public void SetValues(string title, string value, string sub, double percent)
        {
            CardTitle = title; CardValue = value; CardSub = sub; Percent = percent;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float sc = 1f;
            try { sc = DeviceDpi / 96f; } catch { }
            g.Clear(BackColor);
            using (GraphicsPath cardPath = UiPaths.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), 8))
            using (Pen border = new Pen(ThemeManager.Border))
                g.DrawPath(border, cardPath);
            using (Font fTitle = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold))
            using (Brush bTitle = new SolidBrush(ThemeManager.SubText))
                g.DrawString(CardTitle, fTitle, bTitle, 10 * sc, 7 * sc);

            int cx = Width / 2;
            int cy = (int)(40 * sc);
            int r = (int)(24 * sc);
            int penW = Math.Max(4, (int)(5 * sc));
            if (Percent >= 0)
            {
                using (Pen bgPen = new Pen(ArtPalette.Track, penW))
                    g.DrawArc(bgPen, cx - r, cy - r, r * 2, r * 2, 135, 270);
                using (Pen fgPen = new Pen(ArtPalette.Signal, penW))
                    g.DrawArc(fgPen, cx - r, cy - r, r * 2, r * 2, 135, (float)Math.Max(0.1, 270.0 * Math.Min(100, Percent) / 100.0));
                using (Font fv = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold))
                using (Brush bv = new SolidBrush(ThemeManager.Text))
                {
                    StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(CardValue, fv, bv, new Rectangle((int)(4 * sc), (int)(58 * sc), Width - (int)(8 * sc), (int)(24 * sc)), sf);
                }
            }
            else
            {
                using (Font fv = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold))
                using (Brush bv = new SolidBrush(ThemeManager.Text))
                {
                    StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    int midY = Height / 2;
                    g.DrawString(CardValue, fv, bv, new Rectangle((int)(4 * sc), midY - (int)(17 * sc), Width - (int)(8 * sc), (int)(34 * sc)), sf);
                }
            }

            using (Font fs = new Font("Microsoft YaHei UI", 7F))
            using (Brush bs = new SolidBrush(ThemeManager.SubText))
            {
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center };
                g.DrawString(CardSub, fs, bs, new Rectangle((int)(4 * sc), Height - (int)(19 * sc), Width - (int)(8 * sc), (int)(16 * sc)), sf);
            }
        }
    }

    public class InfoTile : Control, IThemeAware
    {
        public string CardTitle = "";
        public string CardValue = "";
        public string CardSub = "";

        public InfoTile()
        {
            DoubleBuffered = true;
            BackColor = Color.White;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        public void ApplyTheme(bool dark)
        {
            BackColor = ThemeManager.Surface;
            Invalidate();
        }

        public void SetValues(string title, string value, string sub)
        {
            CardTitle = title; CardValue = value; CardSub = sub;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            float sc = 1f;
            try { sc = DeviceDpi / 96f; } catch { }
            g.Clear(BackColor);
            using (GraphicsPath cardPath = UiPaths.Rounded(new Rectangle(0, 0, Width - 1, Height - 1), 8))
            using (Pen border = new Pen(ThemeManager.Border))
                g.DrawPath(border, cardPath);
            using (Font fTitle = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold))
            using (Brush bTitle = new SolidBrush(ThemeManager.SubText))
                g.DrawString(CardTitle, fTitle, bTitle, 9 * sc, 7 * sc);
            using (Font fv = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold))
            using (Brush bv = new SolidBrush(ThemeManager.Text))
                g.DrawString(CardValue, fv, bv, 9 * sc, 26 * sc);
            using (Font fs = new Font("Microsoft YaHei UI", 7F))
            using (Brush bs = new SolidBrush(ThemeManager.SubText))
                g.DrawString(CardSub, fs, bs, 9 * sc, Height - (int)(20 * sc));
        }
    }

    internal static partial class SystemInfoCollector
    {
        private static string S(ManagementObject o, string prop)
        {
            try { object v = o[prop]; return v == null ? "" : v.ToString(); } catch { return ""; }
        }

        private static ulong U(ManagementObject o, string prop)
        {
            try
            {
                object v = o[prop];
                if (v == null) return 0;
                return Convert.ToUInt64(v);
            }
            catch { return 0; }
        }

        private static DateTime? Dt(ManagementObject o, string prop)
        {
            string s = S(o, prop);
            if (string.IsNullOrEmpty(s)) return null;
            try { return ManagementDateTimeConverter.ToDateTime(s); }
            catch
            {
                try
                {
                    if (s.Length >= 8) return DateTime.ParseExact(s.Substring(0, 8), "yyyyMMdd", null);
                }
                catch { }
                return null;
            }
        }

        private static string DateText(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("yyyy-MM-dd") : "未知";
        }

        private static string DateTimeText(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("yyyy-MM-dd HH:mm:ss") : "未知";
        }

        private static string Size(ulong bytes)
        {
            if (bytes == 0) return "未知";
            double gb = bytes / 1024.0 / 1024.0 / 1024.0;
            if (gb >= 1024) return Math.Round(gb / 1024.0, 2) + " TB";
            return Math.Round(gb, 1) + " GB";
        }

        private static string Dur(TimeSpan t)
        {
            if (t.TotalDays >= 1) return (int)t.TotalDays + " 天 " + t.Hours + " 小时 " + t.Minutes + " 分";
            if (t.TotalHours >= 1) return t.Hours + " 小时 " + t.Minutes + " 分";
            return Math.Max(1, t.Minutes) + " 分钟";
        }

        private static string Arr(ManagementObject o, string prop)
        {
            try
            {
                string[] a = o[prop] as string[];
                return a == null ? "" : string.Join("，", a);
            }
            catch { return ""; }
        }

        private static ManagementObject First(string cls)
        {
            CheckCancelled();
            try
            {
                using (ManagementObjectSearcher se = new ManagementObjectSearcher("root\\CIMV2", "SELECT * FROM " + cls))
                {
                    se.Options.Timeout = TimeSpan.FromSeconds(4);
                    foreach (ManagementObject o in se.Get()) return o;
                }
            }
            catch (Exception ex) { NoteFailure(ex); }
            return null;
        }

        private static List<ManagementObject> All(string cls)
        {
            List<ManagementObject> list = new List<ManagementObject>();
            CheckCancelled();
            try
            {
                using (ManagementObjectSearcher se = new ManagementObjectSearcher("root\\CIMV2", "SELECT * FROM " + cls))
                {
                    se.Options.Timeout = TimeSpan.FromSeconds(4);
                    foreach (ManagementObject o in se.Get()) list.Add(o);
                }
            }
            catch (Exception ex) { NoteFailure(ex); }
            return list;
        }

        private static string MediaText(int t)
        {
            if (t == 3) return "HDD 机械盘";
            if (t == 4) return "SSD 固态盘";
            if (t == 5) return "SCM";
            return "未知";
        }

        private static string BatteryText(int status)
        {
            switch (status)
            {
                case 1: return "放电中";
                case 2: return "已接通电源";
                case 3: return "已充满";
                case 4: return "低电量";
                case 5: return "严重低电量";
                case 6: return "充电中";
                case 7: return "充电中（低）";
                case 8: return "充电中（高）";
                case 9: return "未充电";
                default: return "状态未知";
            }
        }

        private static ManagementObject FirstInNamespace(string ns, string cls)
        {
            CheckCancelled();
            try
            {
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(ns, "SELECT * FROM " + cls))
                {
                    se.Options.Timeout = TimeSpan.FromSeconds(4);
                    foreach (ManagementObject o in se.Get()) return o;
                }
            }
            catch (Exception ex) { NoteFailure(ex); }
            return null;
        }

        private static DateTime runtimeCachedAt = DateTime.MinValue;
        private static TimeSpan runtimeCached;

        private static TimeSpan TotalRuntimeFromEvents()
        {
            try
            {
                EventLogQuery query = new EventLogQuery("System", PathType.LogName,
                    "*[System[(EventID=6005 or EventID=6006)]]");
                List<KeyValuePair<DateTime, int>> events = new List<KeyValuePair<DateTime, int>>();
                using (EventLogReader reader = new EventLogReader(query))
                {
                    for (EventRecord rec = reader.ReadEvent(); rec != null; rec = reader.ReadEvent())
                    {
                        DateTime? t = rec.TimeCreated;
                        int id = rec.Id;
                        rec.Dispose();
                        if (t.HasValue) events.Add(new KeyValuePair<DateTime, int>(t.Value, id));
                    }
                }
                events.Sort(delegate(KeyValuePair<DateTime, int> a, KeyValuePair<DateTime, int> b)
                {
                    return a.Key.CompareTo(b.Key);
                });

                TimeSpan total = TimeSpan.Zero;
                DateTime? boot = null;
                foreach (KeyValuePair<DateTime, int> e in events)
                {
                    bool isBoot = e.Value == 6005;
                    bool isShutdown = e.Value == 6006;
                    if (isBoot)
                    {
                        if (!boot.HasValue) boot = e.Key;
                        else if ((e.Key - boot.Value).TotalMinutes > 5) boot = e.Key;
                    }
                    else if (isShutdown && boot.HasValue && e.Key > boot.Value && (e.Key - boot.Value).TotalMinutes >= 1)
                    {
                        total += e.Key - boot.Value;
                        boot = null;
                    }
                }
                if (boot.HasValue && DateTime.Now > boot.Value) total += DateTime.Now - boot.Value;
                return total;
            }
            catch (Exception ex) { NoteFailure(ex); return TimeSpan.Zero; }
        }

        public static SystemSnapshot CollectFast()
        {
            SystemSnapshot snap = new SystemSnapshot();
            ManagementObject os = First("Win32_OperatingSystem");
            ManagementObject cs = First("Win32_ComputerSystem");

            string manufacturer = cs == null ? "" : S(cs, "Manufacturer");
            string model = cs == null ? "" : S(cs, "Model");
            string host = Environment.MachineName;
            string osName = os == null ? "" : S(os, "Caption");
            string osVersion = os == null ? "" : S(os, "Version");
            string osBuild = os == null ? "" : S(os, "BuildNumber");
            string osArch = os == null ? "" : S(os, "OSArchitecture");
            DateTime? boot = os == null ? null : Dt(os, "LastBootUpTime");
            TimeSpan uptime = boot.HasValue ? DateTime.Now - boot.Value : TimeSpan.Zero;

            ulong ramTotal = cs == null ? 0 : U(cs, "TotalPhysicalMemory");
            if (ramTotal == 0 && os != null) ramTotal = U(os, "TotalVisibleMemorySize") * 1024UL;

            string sysDrive = Path.GetPathRoot(Environment.SystemDirectory);
            ulong diskTotal = 0, diskFree = 0;
            try
            {
                DriveInfo di = new DriveInfo(sysDrive);
                if (di.IsReady) { diskTotal = (ulong)di.TotalSize; diskFree = (ulong)di.AvailableFreeSpace; }
            }
            catch { }

            snap.Manufacturer = manufacturer;
            snap.Model = model;
            snap.OsName = osName;
            snap.RamTotal = ramTotal;
            snap.DiskTotal = diskTotal;
            snap.DiskFree = diskFree;
            snap.Uptime = uptime;
            snap.TotalUptime = uptime;
            snap.DiskPercent = diskTotal == 0 ? 0 : Math.Round((diskTotal - diskFree) * 100.0 / diskTotal, 1);
            snap.Summary = manufacturer + " " + model + "  |  " + osName + "  |  已运行 " + Dur(uptime);
            if (snap.Summary.StartsWith(" ")) snap.Summary = snap.Summary.TrimStart();

            InfoSection sec = new InfoSection();
            sec.Name = "概览";
            sec.Lines.Add("电脑型号：" + manufacturer + " " + model);
            sec.Lines.Add("主机名：" + host);
            sec.Lines.Add("当前用户：" + Environment.UserDomainName + "\\" + Environment.UserName);
            sec.Lines.Add("操作系统：" + osName + " " + osArch + "（" + osVersion + " / Build " + osBuild + "）");
            sec.Lines.Add("本次运行：" + Dur(uptime) + "（开机于 " + DateTimeText(boot) + "）");
            sec.Lines.Add("系统盘：" + sysDrive + "  " + Math.Round(diskFree / 1024.0 / 1024.0 / 1024.0, 1) + " GB 可用 / " +
                Math.Round(diskTotal / 1024.0 / 1024.0 / 1024.0, 1) + " GB");
            sec.Lines.Add("详细配置：正在后台补充...");
            snap.Sections.Add(sec);

            sec = new InfoSection();
            sec.Name = "处理器";
            List<ManagementObject> cpus = All("Win32_Processor");
            int loadSum = 0, loadCount = 0;
            foreach (ManagementObject cpu in cpus)
            {
                sec.Lines.Add("型号：" + S(cpu, "Name"));
                sec.Lines.Add("核心 / 线程：" + S(cpu, "NumberOfCores") + " / " + S(cpu, "NumberOfLogicalProcessors"));
                sec.Lines.Add("主频 / 最大：" + S(cpu, "CurrentClockSpeed") + " / " + S(cpu, "MaxClockSpeed") + " MHz");
                int v;
                if (int.TryParse(S(cpu, "LoadPercentage"), out v)) { loadSum += v; loadCount++; }
            }
            if (cpus.Count == 0) sec.Lines.Add("未读取到处理器信息");
            snap.CpuLoad = loadCount > 0 ? loadSum / loadCount : 0;
            snap.Sections.Add(sec);

            sec = new InfoSection();
            sec.Name = "内存";
            sec.Lines.Add("总容量：" + Size(ramTotal));
            if (os != null)
            {
                ulong freeKb = U(os, "FreePhysicalMemory");
                ulong totalKb = U(os, "TotalVisibleMemorySize");
                snap.RamPercent = totalKb > 0 ? Math.Round((totalKb - freeKb) * 100.0 / totalKb, 1) : 0;
                sec.Lines.Add("当前占用：" + Size((totalKb - freeKb) * 1024UL) + " / " + Size(totalKb * 1024UL) +
                    "（" + snap.RamPercent + "%）");
            }
            snap.Sections.Add(sec);

            sec = new InfoSection();
            sec.Name = "操作系统";
            sec.Lines.Add("系统：" + osName);
            sec.Lines.Add("版本：" + osVersion + "  Build " + osBuild + "  " + osArch);
            sec.Lines.Add("安装日期：" + (os == null ? "未知" : DateText(Dt(os, "InstallDate"))));
            snap.Sections.Add(sec);

            snap.Thermal = "读取中";
            snap.Battery = "读取中";
            snap.BatteryCap = "正在读取";
            snap.NetworkLatency = "测速中";
            return snap;
        }
    }
}
