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
        private TabPage BuildSettingsTab()
        {
            if (Environment.GetEnvironmentVariable("RAYGUARD_ASSOC_CLASSIC_SETTINGS") == "1")
                return BuildClassicSettingsTab();
            return BuildPreferences();
        }

        private TabPage BuildClassicSettingsTab()
        {
            TabPage page = new TabPage("设置");
            page.BackColor = Color.FromArgb(245, 246, 249);
            page.AutoScroll = true;

            GroupBox gb = new DSHGroupBox();
            gb.Text = "通用选项";
            gb.Location = new Point(16, 14);
            gb.Size = new Size(720, 210);
            page.Controls.Add(gb);

            chkAutoStart = new CheckBox();
            chkAutoStart.Text = "开机自动运行（当前用户登录时启动本程序）";
            chkAutoStart.Location = new Point(18, 28);
            chkAutoStart.AutoSize = true;
            chkAutoStart.CheckedChanged += delegate { OnOptionChanged(); };
            gb.Controls.Add(chkAutoStart);

            chkTray = new CheckBox();
            chkTray.Text = "关闭窗口时最小化到托盘（后台继续统计接口设备）";
            chkTray.Location = new Point(18, 58);
            chkTray.AutoSize = true;
            chkTray.CheckedChanged += delegate { OnOptionChanged(); };
            gb.Controls.Add(chkTray);

            chkRemember = new CheckBox();
            chkRemember.Text = "记住窗口位置与大小";
            chkRemember.Location = new Point(18, 88);
            chkRemember.AutoSize = true;
            chkRemember.CheckedChanged += delegate { OnOptionChanged(); };
            gb.Controls.Add(chkRemember);

            nRefresh = AddNumber(gb, "接口设备自动刷新间隔（秒）", 18, 122, 15, 3600, settings.RefreshSeconds);
            nRefresh.ValueChanged += delegate { OnOptionChanged(); };

            Button save = new Button();
            save.Text = "保存设置";
            save.Location = new Point(18, 158);
            save.Size = new Size(110, 32);
            save.Click += delegate { SaveSettings(true); };
            gb.Controls.Add(save);

            Button openSettings = new Button();
            openSettings.Text = "打开设置文件";
            openSettings.Location = new Point(138, 158);
            openSettings.Size = new Size(140, 32);
            openSettings.Click += delegate { OpenPath(settingsPath); };
            gb.Controls.Add(openSettings);

            lblSettingsTip = new Label();
            lblSettingsTip.AutoSize = true;
            lblSettingsTip.Location = new Point(292, 166);
            lblSettingsTip.ForeColor = Color.DimGray;
            lblSettingsTip.Text = "设置保存在用户数据目录 settings.ini";
            gb.Controls.Add(lblSettingsTip);

            GroupBox dataBox = new DSHGroupBox();
            dataBox.Text = "数据位置";
            dataBox.Location = new Point(16, 236);
            dataBox.Size = new Size(720, 178);
            page.Controls.Add(dataBox);
            Label data = new Label();
            data.AutoSize = false;
            data.Location = new Point(18, 26);
            data.Size = new Size(688, 140);
            data.Text = "程序目录：" + appDir + Environment.NewLine +
                "设置文件：" + settingsPath + Environment.NewLine +
                "运行日志：" + AppLog.LogDir + Environment.NewLine +
                "接口历史：" + Path.Combine(DataDir(), "devices.tsv") + "（保留 " + DeviceCollector.HistoryRetentionDays + " 天）" + Environment.NewLine +
                "主题配置：%LOCALAPPDATA%\\RayGuard-Assoc\\theme.txt" + Environment.NewLine +
                "磁盘与移动存储由 RayDisk 睿存管理，本程序不记录";
            dataBox.Controls.Add(data);
            return page;
        }

        private TabPage BuildAboutTab()
        {
            TabPage page = new TabPage("关于");
            AboutModel m = new AboutModel();
            m.TechName = "RayGuard Assoc";
            m.ChineseName = "睿管";
            m.Code = "RG";
            m.Version = version;
            m.Build = build;
            m.Tagline = "电脑信息、接口设备、空间整理与打开方式";
            m.Description = "查看硬件配置、运行状态和接口设备历史，整理本机文件，核对 Windows 默认应用。清理与归档前可逐项排除或恢复文件，核对排除原因、数量和大小。归档时记录素材任务号、源卷和目标卷，供本机核验。";
            m.Features = new string[] {
                "电脑型号与分层硬件配置（CPU / 内存 / 显卡 / 存储 / 主板 / 系统 / 网络）",
                "运行时间、运行现状、出厂参考日期与微软账号",
                "USB / 蓝牙 / HID / 显示 / 音频 / 网络接口设备与连接历史",
                "打开方式优先匹配微软应用，支持自选首选、WPS 关联排查与运行时变化提醒",
                "实际默认程序由 Windows 确认，返回睿管可复核是否符合首选",
                "RayPort 睿港：启动 / 展开、收起切换、打开设置（需安装 RayPort）",
                "本批归档可分别要求路径追踪（仅限支持格式）和云备份核验，按需勾选",
                "请在睿序手动选择监控和同步范围。睿管不会代为设置或启动同步",
                "本地运行日志和离线版本检查",
                "AI 服务使用自己的账户，退出后不保留密钥",
                "深色 / 浅色 / 跟随系统主题"
            };
            m.Runtime = new string[] {
                "Windows 10 / 11 x64",
                ".NET Framework 4.8",
                "WMI（System.Management）",
                "普通用户权限即可运行"
            };
            m.DataPaths = new string[] {
                "设置文件：用户数据目录 settings.ini",
                "运行日志：%LOCALAPPDATA%\\RayGuard-Assoc\\logs",
                "接口设备历史：%LOCALAPPDATA%\\RayGuard-Assoc\\devices.tsv",
                "RayPort 睿港是独立软件，配置、运行日志和升级历史由睿港单独维护",
                "整理台账保存在 %LOCALAPPDATA%\\RayGuard-Assoc\\tidy，素材核验记录保存在本机",
                "归档不会自动上传文件。使用 AI 复核时，确认后才发送脱敏摘要"
            };
            m.Family = new string[0];
            m.Copyright = "Copyright (c) 2026–2027 Maxr（源码可见，保留权利）。\r\n"+
                "OneRay Series 名称保留，品牌和 RG 图标未另行授权。\r\n"+
                "动效参考 MicroKit（Henrique Barone）。第三方许可保持有效。\r\n"+
                "见 USAGE.md、RIGHTS.md、BRAND-RIGHTS.md 和 THIRD-PARTY-NOTICES.md。";
            try
            {
                if(Icon!=null)m.Icon=Icon.ToBitmap();
            }
            catch { }
            m.OpenFolder = delegate { OpenPath(appDir); };
            m.OpenChangelog = delegate { ShowChangelog(); };
            m.ExtraText = "本地运行日志";
            m.ExtraAction = delegate { OpenLogKeeper(); };
            page.Controls.Add(AboutKit.Build(m));
            return page;
        }
        private Button ActionButton(string text, int x, int y, int w, int h, EventHandler handler)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.Click += handler;
            return b;
        }

        private NumericUpDown AddNumber(Control parent, string text, int x, int y, int min, int max, int value)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Location = new Point(x, y + 3);
            parent.Controls.Add(l);
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Value = Math.Min(max, Math.Max(min, value));
            n.Location = new Point(x + l.PreferredWidth + 12, y);
            n.Size = new Size(90, 25);
            parent.Controls.Add(n);
            return n;
        }

        private void ApplySettingsToUi()
        {
            applyingSettings = true;
            try
            {
                if (chkAutoStart != null) chkAutoStart.Checked = settings.AutoStart;
                if (chkTray != null) chkTray.Checked = settings.MinimizeToTray;
                if (chkRemember != null) chkRemember.Checked = settings.RememberBounds;
                if (nRefresh != null) nRefresh.Value = Math.Min(nRefresh.Maximum, Math.Max(nRefresh.Minimum, settings.RefreshSeconds));
                if (miAutoStart != null) miAutoStart.Checked = settings.AutoStart;
                if (miTray != null) miTray.Checked = settings.MinimizeToTray;
                if (deviceTimer != null) deviceTimer.Interval = Math.Max(15000, settings.RefreshSeconds * 1000);
            }
            finally { applyingSettings = false; }
        }

        private void OnOptionChanged()
        {
            if (applyingSettings || lblSettingsTip == null) return;
            bool changed = chkAutoStart.Checked != settings.AutoStart ||
                chkTray.Checked != settings.MinimizeToTray ||
                chkRemember.Checked != settings.RememberBounds ||
                nRefresh.Value != settings.RefreshSeconds;
            lblSettingsTip.Text = changed ? "有未保存的更改，点「保存设置」生效。" : "设置保存在用户数据目录 settings.ini";
        }

        private bool PersistOptions(AppSettings previous,bool notify)
        {
            try {settings.Save(settingsPath);return true;}
            catch(Exception ex)
            {
                settings=previous;
                if(lblSettingsTip!=null)lblSettingsTip.Text=ex.Message;
                SetStatus(ex.Message);
                AppLog.Error("设置",ex);
                if(notify)MessageBox.Show(this,ex.Message,"设置未保存",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return false;
            }
        }
        private void SaveSettings(bool notify)
        {
            var previous=settings.Copy();
            settings.AutoStart = chkAutoStart != null && chkAutoStart.Checked;
            settings.MinimizeToTray = chkTray != null && chkTray.Checked;
            settings.RememberBounds = chkRemember != null && chkRemember.Checked;
            if (nRefresh != null) settings.RefreshSeconds = (int)nRefresh.Value;
            if (settings.RememberBounds && WindowState == FormWindowState.Normal) CaptureBounds();
            if(!PersistOptions(previous,notify))return;
            if(previous.AutoStart!=settings.AutoStart && !ApplyAutoStart(settings.AutoStart)){SetStatus("设置已保存，开机自启未生效，请重试");return;}
            if (deviceTimer != null) deviceTimer.Interval = Math.Max(15000, settings.RefreshSeconds * 1000);
            if (miAutoStart != null) miAutoStart.Checked = settings.AutoStart;
            if (miTray != null) miTray.Checked = settings.MinimizeToTray;
            if (lblSettingsTip != null) lblSettingsTip.Text = notify ? "设置已保存。" : "";
            if (notify)
            {
                AppLog.Info("设置", "保存设置：自启=" + settings.AutoStart + "，托盘=" + settings.MinimizeToTray +
                    "，记住位置=" + settings.RememberBounds + "，刷新=" + settings.RefreshSeconds + "秒");
                SetStatus("设置已保存。");
            }
        }

        private void CaptureBounds()
        {
            Rectangle r = Bounds;
            settings.BoundsX = r.X;
            settings.BoundsY = r.Y;
            settings.BoundsW = r.Width;
            settings.BoundsH = r.Height;
            settings.Maximized = WindowState == FormWindowState.Maximized;
        }

        private void RestoreWindowBounds()
        {
            // 字体自动缩放与侧栏附加宽度已在 Load 前生效，按实际工作区约束最终窗口。
            bool remember = settings.RememberBounds;
            bool located = remember && settings.BoundsX != int.MinValue && settings.BoundsY != int.MinValue;
            Screen screen = located ? Screen.FromPoint(new Point(settings.BoundsX, settings.BoundsY)) : Screen.FromControl(this);
            Rectangle wa = screen.WorkingArea;
            // 150% 缩放下仍允许 1024×768 的窗口，正文由页内滚动承接。
            MinimumSize = new Size(Math.Min(Math.Min(UiMetrics.S(760), 960), wa.Width),
                Math.Min(Math.Min(UiMetrics.S(580), 680), wa.Height));
            int w = located && settings.BoundsW >= MinimumSize.Width ? settings.BoundsW : UiMetrics.S(1220);
            int h = located && settings.BoundsH >= MinimumSize.Height ? settings.BoundsH : UiMetrics.S(820);
            w = Math.Min(w, wa.Width);
            h = Math.Min(h, wa.Height);
            int x = located ? settings.BoundsX : wa.X + (wa.Width - w) / 2;
            int y = located ? settings.BoundsY : wa.Y + (wa.Height - h) / 2;
            Bounds = new Rectangle(Math.Max(wa.Left, Math.Min(x, wa.Right - w)),
                Math.Max(wa.Top, Math.Min(y, wa.Bottom - h)), w, h);
            if (remember && settings.Maximized) WindowState = FormWindowState.Maximized;
        }

        private void ToggleAutoStart()
        {
            var previous=settings.Copy();
            settings.AutoStart = !settings.AutoStart;
            if(!PersistOptions(previous,true))return;
            if(!ApplyAutoStart(settings.AutoStart)){SetStatus("设置已保存，开机自启未生效，请重试");return;}
            if (chkAutoStart != null) chkAutoStart.Checked = settings.AutoStart;
            if (miAutoStart != null) miAutoStart.Checked = settings.AutoStart;
            OnOptionChanged();
            SetStatus("开机自动运行已" + (settings.AutoStart ? "开启。" : "关闭。"));
            AppLog.Info("设置", "开机自动运行：" + (settings.AutoStart ? "开启" : "关闭"));
        }

        private void ToggleTray()
        {
            var previous=settings.Copy();
            settings.MinimizeToTray = !settings.MinimizeToTray;
            if(!PersistOptions(previous,true))return;
            if (chkTray != null) chkTray.Checked = settings.MinimizeToTray;
            if (miTray != null) miTray.Checked = settings.MinimizeToTray;
            OnOptionChanged();
            SetStatus("关闭时最小化到托盘已" + (settings.MinimizeToTray ? "开启。" : "关闭。"));
            AppLog.Info("设置", "最小化到托盘：" + (settings.MinimizeToTray ? "开启" : "关闭"));
        }

        private bool ApplyAutoStart(bool enable)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    "Software\\Microsoft\\Windows\\CurrentVersion\\Run", true))
                {
                    if (key == null) throw new UnauthorizedAccessException();
                    if (enable) key.SetValue("RayGuard-Assoc", "\"" + Application.ExecutablePath + "\"");
                    else key.DeleteValue("RayGuard-Assoc", false);
                    return true;
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("设置", ex);
                MessageBox.Show(this, "设置开机自启失败：" + ex.Message, "RayGuard 睿管", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        private void HideToTray()
        {
            tray.Visible = true;
            Hide();
            tray.ShowBalloonTip(1500, "RayGuard 睿管", "已最小化到托盘，双击图标可恢复。", ToolTipIcon.Info);
        }

        internal void ShowMainWindow()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            if (tray != null && !settings.MinimizeToTray) tray.Visible = false;
        }

        private void ExitApp()
        {
            exiting = true;
            if (tray != null) tray.Visible = false;
            Close();
        }

        private void RunMaDesK(MaDesKBridge.Command command)
        {
            try
            {
                string statusText = MaDesKBridge.Run(appDir, command);
                SetStatus(statusText);
                AppLog.Info("桌面侧栏", statusText);
            }
            catch (Exception ex)
            {
                AppLog.Error("桌面侧栏", ex);
                MessageBox.Show(this, ex.Message, "RayPort 睿港", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OpenLogKeeper()
        {
            var folder=Path.Combine(Standalone.Home,"logs");
            Directory.CreateDirectory(folder);
            OpenPath(folder);
        }
        private void LogStartupEnvironment()
        {
            try
            {
                bool admin = false;
                try
                {
                    using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    {
                        admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                    }
                }
                catch { }
                string data = Standalone.Home;
                AppLog.Info("环境检查",
                    "启动检查已执行：版本=" + version + "；OS=" + Environment.OSVersion.VersionString +
                    "；管理员=" + admin + "；数据目录=" + data + "；日志目录=" + AppLog.LogDir);
            }
            catch (Exception ex)
            {
                AppLog.Error("环境检查", ex);
            }
        }

        private void EnvironmentCheck()
        {
            StringBuilder sb = new StringBuilder();
            bool wmiOk = false;
            int deviceCount = -1;
            try
            {
                DeviceScanResult r = DeviceCollector.Scan();
                deviceCount = r.CurrentCount;
                wmiOk = true;
            }
            catch { }
            bool logOk = true;
            try
            {
                Directory.CreateDirectory(AppLog.LogDir);
                string probe = Path.Combine(AppLog.LogDir, ".probe-"+Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch { logOk = false; }
            bool dataOk = true;
            try
            {
                Directory.CreateDirectory(DataDir());
                string probe = Path.Combine(DataDir(), ".probe-"+Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch { dataOk = false; }
            bool admin = false;
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { }
            string theme = "跟随系统";
            try { theme = ThemeManager.Mode == "dark" ? "深色" : (ThemeManager.Mode == "light" ? "浅色" : "跟随系统"); } catch { }

            sb.AppendLine("WMI 硬件查询：" + (wmiOk ? "可用" : "不可用（电脑信息可能读取失败）"));
            sb.AppendLine("当前接口设备：" + (deviceCount >= 0 ? deviceCount + " 个" : "未知"));
            sb.AppendLine("运行日志目录：" + (logOk ? "可写" : "不可写") + " · " + AppLog.LogDir);
            sb.AppendLine("数据目录：" + (dataOk ? "可写" : "不可写") + " · " + DataDir());
            sb.AppendLine("管理员权限：" + (admin ? "是" : "否（本程序不需要）"));
            sb.AppendLine("当前主题：" + theme);
            sb.AppendLine("接口设备自动刷新：" + settings.RefreshSeconds + " 秒");
            sb.AppendLine("接口历史保留：" + DeviceCollector.HistoryRetentionDays + " 天");
            sb.AppendLine("磁盘 / 移动存储：由 RayDisk 睿存管理（本程序排除）");
            sb.AppendLine("程序目录：" + appDir);
            sb.AppendLine("设置文件：" + settingsPath);
            AppLog.Info("环境检查", "WMI=" + wmiOk + " 设备=" + deviceCount + " 日志=" + logOk + " 数据=" + dataOk);
            MessageBox.Show(this, sb.ToString(), "环境检查", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private string DataDir()
        {
            return Standalone.Home;
        }

        private void OpenPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return;
                if (!File.Exists(path) && !Directory.Exists(path))
                {
                    if (Path.HasExtension(path)) Directory.CreateDirectory(Path.GetDirectoryName(path));
                    else Directory.CreateDirectory(path);
                }
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { AppLog.Error("打开", ex); SetStatus("打开失败：" + ex.Message); }
        }

        private void RefreshCurrentPage()
        {
            if (tabs.SelectedIndex == 0) { StartInfoLoad(); StartDeviceScan(); }
            else if (tabs.SelectedIndex == 1 || tabs.SelectedIndex == 2) StartDeviceScan();
            else if (tabs.SelectedIndex == 6) { AssocScanUi(); return; }
            SetStatus("已刷新。");
        }

        private void CopyCurrentPage()
        {
            if (tabs.SelectedIndex == 0) CopyInfo();
            else if (tabs.SelectedIndex == 1) CopyDevices();
            else if (tabs.SelectedIndex == 2) CopyHistory();
            else if (tabs.SelectedIndex == 6) CopyAssoc();
            else SetStatus("当前页没有可复制的内容。");
        }

        private void UpdateStatusForTab()
        {
            if (lblStatus == null) return;
            if (tabs.SelectedIndex == 0)
            {
                if (infoSnapshot != null)
                {
                    string status = infoSnapshot.OsName;
                    if (deviceSnapshot != null) status += " · 接口设备 " + deviceList.Items.Count + " 个";
                    lblStatus.Text = status;
                }
                else lblStatus.Text = "正在读取设备概览...";
            }
            else if (tabs.SelectedIndex == 1)
            {
                if (deviceSnapshot != null)
                    lblStatus.Text = "接口设备 " + DeviceCountText() + " · 历史记录 " + deviceSnapshot.HistoryCount + " 条";
                else lblStatus.Text = "正在扫描接口设备...";
            }
            else if (tabs.SelectedIndex == 2)
            {
                if (deviceSnapshot != null)
                {
                    int detached = deviceSnapshot.HistoryCount - deviceSnapshot.CurrentCount;
                    lblStatus.Text = "历史记录 " + deviceSnapshot.HistoryCount + " 条 · 当前 " + deviceSnapshot.CurrentCount + " · 已断开 " + detached;
                }
                else lblStatus.Text = "正在读取接口设备历史...";
            }
            else if (tabs.SelectedIndex == 3) lblStatus.Text = "设置保存在用户数据目录 settings.ini";
            else if (tabs.SelectedIndex == 6) lblStatus.Text = AssocStatus();
            else if (tabs.SelectedIndex == 5) lblStatus.Text = string.IsNullOrEmpty(tidyNotice) ? "空间整理" : tidyNotice;
            else lblStatus.Text = "关于睿管";
        }

        private void SetStatus(string s)
        {
            if (lblStatus != null) lblStatus.Text = s;
        }

        private string ReadBuild() { return RayGuardAssoc.ReleaseLog.Read()[0].time.Substring(0,10); }
    }
}
