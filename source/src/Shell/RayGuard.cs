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
    /// <summary>运行期 DPI 换算：概览页的自绘控件按 96dpi 设计，实际按屏宽放大，避免 150% 下字体撑破固定高度。</summary>
    internal static class UiMetrics
    {
        private static int dpi;

        public static int Dpi
        {
            get
            {
                if (dpi > 0) return dpi;
                try
                {
                    using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = Math.Max(96, (int)Math.Round(g.DpiX));
                }
                catch { dpi = 96; }
                return dpi;
            }
        }

        // 自绘文字区域同时尊重实际字高和显示缩放，避免高字号使用 96 DPI 的固定像素框。
        private static int readingHeight;
        public static int Reading(int value)
        {
            if (readingHeight == 0)
                using (Font sample = new Font("Microsoft YaHei UI", 9F)) readingHeight = sample.Height;
            return Math.Max(S(value), (int)Math.Ceiling(value * readingHeight / 17.0));
        }

        public static int S(int value) { return (int)Math.Round(value * Dpi / 96.0); }
        public static float F(float value) { return (float)(value * Dpi / 96.0); }
    }

    internal static class Program
    {
        internal const int WM_SHOWME = 0x8000 + 1;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [STAThread]
        private static void Main(string[] args)
        {
            if(args.Length==1 && args[0]=="--quick") { RayGuardAssoc.App.RunQuick(); return; }
            if(CleanupAccess.Dispatch(args))return;
            if(Array.Exists(args,x=>x.StartsWith("--weekly-clean",StringComparison.OrdinalIgnoreCase) || x.StartsWith("--system-",StringComparison.OrdinalIgnoreCase))){Environment.ExitCode=2;return;}
            CrashGuard.Install("RayGuard-Assoc");
            ThemeManager.SetPalette(System.Drawing.Color.FromArgb(80, 69, 173), System.Drawing.Color.FromArgb(158, 165, 255), ThemeManager.Finish.Jade);
            if (args != null && args.Length > 0)
            {
                string cmd = null;
                foreach (string a in args)
                {
                    if (string.Equals(a, "--tidy-scan", StringComparison.OrdinalIgnoreCase)) cmd = "scan";
                    else if (string.Equals(a, "--tidy-clean", StringComparison.OrdinalIgnoreCase)) cmd = "clean";
                    else if (string.Equals(a, "--tidy-organize", StringComparison.OrdinalIgnoreCase)) cmd = "organize";
                    else if (string.Equals(a, "--tidy-schedule-on", StringComparison.OrdinalIgnoreCase)) cmd = "schedule-on";
                    else if (string.Equals(a, "--tidy-schedule-off", StringComparison.OrdinalIgnoreCase)) cmd = "schedule-off";
                    else if (string.Equals(a, "--tidy-schedule-run", StringComparison.OrdinalIgnoreCase)) cmd = "schedule-run";
                    else if (string.Equals(a, "--tidy-schedule-status", StringComparison.OrdinalIgnoreCase)) cmd = "schedule-status";
                }
                if (cmd != null) {
                    if(args.Length!=1){Environment.ExitCode=2;return;}
                    if(cmd.StartsWith("schedule-",StringComparison.Ordinal) && WeeklyManager.BlocksCommand(cmd,CleanupAccess.Elevated())){
                        Environment.ExitCode=2;
                        MessageBox.Show(WeeklyManager.OrdinaryHint,"普通周计划未执行",MessageBoxButtons.OK,MessageBoxIcon.Information);
                        return;
                    }
                    if(cmd!="scan" && cmd!="schedule-status" &&
                        MessageBox.Show("请确认执行整理命令 "+cmd+"。清理会直接删除用户缓存，归档会移动文件。计划命令只操作当前用户的普通任务，开启时每周五 20:00 自动清理用户缓存。建议先打开主窗口预览。","确认整理操作",
                            MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)
                        { Environment.ExitCode=2; return; }
                    MainForm.RunTidyCommand(cmd); return;
                }
                string assocCmd = null;
                foreach (string a in args)
                {
                    if (string.Equals(a, "--fix-assoc", StringComparison.OrdinalIgnoreCase)) assocCmd = "fix";
                    else if (string.Equals(a, "--assoc-scan", StringComparison.OrdinalIgnoreCase)) assocCmd = "scan";
                }
                if (assocCmd != null) { if(args.Length!=1){Environment.ExitCode=2;return;} MainForm.RunAssocCommand(assocCmd); return; }
            }
            string tab;
            if(!PublicNavigation.Parse(args,out tab)){Environment.ExitCode=2;return;}
            bool createdNew;
            using (var mutex = new Mutex(true, FamilyWake.InstanceName, out createdNew))
            {
                if (!createdNew)
                {
                    if(!FamilyWake.Retry(tab))Environment.ExitCode=3;
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
            Application.Idle += delegate
            {
                try
                {
                    foreach (Form open in Application.OpenForms)
                    {
                        if (open == null) continue;
                        Icon cur = open.Icon;
                        if (cur == null || cur.Handle == SystemIcons.Application.Handle)
                            open.Icon = AppIcon.Get();
                    }
                }
                catch { }
            };

                string ver = ReadVersionFile();
                AppLog.BeginSession(args == null || args.Length == 0 ? "默认" : "命令行", ver);
                Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
                {
                    AppLog.Error("异常", e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    AppLog.Error("异常", e.ExceptionObject as Exception);
                };
                try
                {
                    var window = new MainForm(tab);
                    FamilyWake.Run(window, window.ShowMainWindow, window.Navigate);
                    AppLog.EndSession("正常退出（消息循环结束）");
                }
                catch (Exception ex)
                {
                    AppLog.Error("异常", ex);
                    AppLog.EndSession("异常退出：" + ex.Message);
                    throw;
                }
            }
        }

        private static string ReadVersionFile() { return RayGuardAssoc.ReleaseLog.Version; }
    }

    public partial class MainForm : Form
    {
        private readonly string appDir;
        private readonly string version;
        private string build = "";
        private TabControl tabs;
        private MenuStrip mainMenu;
        private TableLayoutPanel detailTable;
        private Label infoSummary, deviceTitle, deviceSpecs, deviceInfoCaption;
        private ToolTip hoverTip;
        private CockpitBanner heroBanner;
        private CockpitChip chipDevices, chipScan, chipHistory;
        private CockpitButton bannerCopy, bannerRefresh;
        private SectionHeader detailHeader;
        private CockpitGauge cpuGauge, ramGauge, diskGauge;
        private CockpitMetric runtimeMetric;
        private CockpitReadout tempTile, batteryTile, networkTile, displayTile;
        private SystemSnapshot infoSnapshot;
        private bool infoLoading;
        private ListView deviceList;
        private Label deviceSummary;
        private ListView overviewDeviceList;
        private Label overviewDeviceSummary, overviewDeviceCount;
        private Label overviewDeviceState;
        private LinkLabel overviewMoreLink, overviewDeviceFooterLink;
        private List<DeviceRecord> overviewDeviceRows = new List<DeviceRecord>();
        private int overviewPreviewRowCount = 4;
        private CockpitPill overviewDevicePill;
        private CockpitBand overviewHead;
        private Panel overviewBody;
        private SurfaceCard overviewCard;
        private ImageList overviewRowSpacer;
        private TableLayoutPanel infoContent, infoLeft, infoRight, metricGrid, tileGrid;
        private Panel infoScroll, infoBody;
        private bool responsiveBusy, bannerBusy;
        private DateTime lastSampleAt;
        private double lastRamPercent;
        private ListView historyList;
        private Label historySummary;

        private bool deviceLoading, deviceLoaded;
        private DeviceScanResult deviceSnapshot;
        private System.Windows.Forms.Timer deviceTimer;
        private System.Windows.Forms.Timer themeTimer;
        private bool lastDark;
        private StatusStrip statusBar;
        private ToolStripStatusLabel lblStatus, lblVersion;
        private NotifyIcon tray;
        private bool exiting;
        private bool applyingSettings;
        private AppSettings settings;
        private string settingsPath;
        private CheckBox chkAutoStart, chkTray, chkRemember;
        private CheckBox chkHideVirtual;
        private NumericUpDown nRefresh;
        private Label lblSettingsTip;
        private ToolStripMenuItem miAutoStart, miTray;


        internal void Navigate(string page){PublicNavigation.Select(tabs,page,ShowChangelog);}

        public MainForm(string tab)
        {
ThemeManager.Prepare(this);
            appDir = AppDomain.CurrentDomain.BaseDirectory;
            version = ReadVersion();
            build = ReadBuild();
            AutoScaleDimensions = new SizeF(6F, 13F);
            AutoScaleMode = AutoScaleMode.Font;
            Text = "RayGuard 睿管 · 独立版 v" + version;
            AppLog.Info("界面", "主窗口创建完成，版本 v" + version);
            LogStartupEnvironment();
            
            Icon=AppIcon.Get() ?? SystemIcons.Application;
            ClientSize = new Size(920, 720);
            MinimumSize = new Size(820, 620);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(245, 246, 249);

            settingsPath = Path.Combine(Standalone.Home, "settings.ini");
            settings = AppSettings.Load(settingsPath);
            hoverTip = new ToolTip();
            hoverTip.InitialDelay = 500;
            hoverTip.AutoPopDelay = 9000;

            BuildMenu();
            tabs = new FamilyTabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Padding = new Point(14, 6);
            tabs.TabPages.Add(BuildInfoTab());
            tabs.TabPages.Add(BuildDeviceTab());
            tabs.TabPages.Add(BuildHistoryTab());
            tabs.TabPages.Add(BuildSettingsTab());
            tabs.TabPages.Add(BuildAboutTab());
            tabs.TabPages.Add(BuildTidyTab());
            tabs.TabPages.Add(BuildAssocTab());
            ToolStrip tool = BuildToolbar();
            BuildStatus();
            BuildTray();

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));
            mainMenu.Dock = DockStyle.Fill;
            tool.Dock = DockStyle.Fill;
            tabs.Dock = DockStyle.Fill;
            statusBar.Dock = DockStyle.Fill;
            root.Controls.Add(mainMenu, 0, 0);
            root.Controls.Add(tool, 0, 1);
            root.Controls.Add(tabs, 0, 2);
            root.Controls.Add(statusBar, 0, 3);
            Controls.Add(root);
            FamilySidebar.Attach(this, "RayGuard", "睿管 · 独立版", version, ShowChangelog);
            MainMenuStrip = mainMenu;
            KeyPreview = true;
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F5) { e.Handled = true; RefreshCurrentPage(); }
                else if (e.KeyCode == Keys.F1) { e.Handled = true; ShowAbout(); }
                else if (e.KeyCode == Keys.F12) { e.Handled = true; ShowChangelog(); }
            };

            ThemeManager.Apply(this);
            ApplySettingsToUi();
            Load += delegate { RestoreWindowBounds(); };
            lastDark = ThemeManager.IsDark;
            themeTimer = new System.Windows.Forms.Timer();
            themeTimer.Interval = 1500;
            themeTimer.Tick += delegate
            {
                if (ThemeManager.IsDark == lastDark) return;
                lastDark = ThemeManager.IsDark;
                ApplyOverviewDeviceTheme();
                if (infoSnapshot != null) ApplyInfo(infoSnapshot);
                Invalidate(true);
            };
            themeTimer.Start();

            Shown += delegate
            {
                ThemeManager.Apply(this);
#if DESKTOP_TEST
                if (Tag as string=="preview")return;
#endif
                StartInfoLoad();
                // 设备概览同时展示接口设备清单，首次显示即后台扫描一次。
                if (!deviceLoaded && !deviceLoading) StartDeviceScan();
                if (deviceTimer != null) deviceTimer.Start();
                StartAssocChecks();
            };
            tabs.SelectedIndexChanged += delegate
            {
#if DESKTOP_TEST
                if(Tag as string=="preview")return;
#endif
                if (tabs.SelectedIndex == 0)
                {
                    if (infoSnapshot == null && !infoLoading) StartInfoLoad();
                    if (!deviceLoaded && !deviceLoading) StartDeviceScan();
                    if (deviceTimer != null) deviceTimer.Start();
                }
                else if (tabs.SelectedIndex == 1 || tabs.SelectedIndex == 2)
                {
                    if (!deviceLoaded && !deviceLoading) StartDeviceScan();
                    if (deviceTimer != null) deviceTimer.Start();
                }
                else if (tabs.SelectedIndex == 6 && IsHandleCreated) AssocScanUi();
                UpdateStatusForTab();
            };
            Resize += delegate { if (tabs.SelectedIndex == 0 && !infoLoading && WindowState != FormWindowState.Minimized) UpdateStatusForTab(); };
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (!exiting && settings.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    HideToTray();
                    return;
                }
                StopAssocChecks();
                SaveSettings(false);
                if (deviceTimer != null) deviceTimer.Stop();
                if (themeTimer != null) { themeTimer.Stop(); themeTimer.Dispose(); }
                if (overviewRowSpacer != null) { overviewRowSpacer.Dispose(); overviewRowSpacer = null; }
                if (hoverTip != null) { hoverTip.Dispose(); hoverTip = null; }
                if (tray != null) { tray.Visible = false; tray.Dispose(); }
                string closeReason = "未知";
                switch (e.CloseReason)
                {
                    case CloseReason.UserClosing: closeReason = "用户关闭"; break;
                    case CloseReason.WindowsShutDown: closeReason = "系统关机"; break;
                    case CloseReason.TaskManagerClosing: closeReason = "任务管理器结束"; break;
                    case CloseReason.ApplicationExitCall: closeReason = "程序退出调用"; break;
                    case CloseReason.MdiFormClosing: closeReason = "MDI 关闭"; break;
                }
                AppLog.EndSession("主窗口关闭（" + closeReason + "）");
            };
            if(tab=="changelog")Shown+=delegate{Navigate(tab);};
            else Navigate(tab);
            UpdateStatusForTab();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == GuardDesktop.Program.WM_SHOWME)
            {
                ShowMainWindow();
                return;
            }
            base.WndProc(ref m);
        }

        private void BuildMenu()
        {
            mainMenu = new MenuStrip();
            ToolStripMenuItem file = new ToolStripMenuItem("文件(&F)");
            file.DropDownItems.Add(Item("刷新本页", Keys.F5, delegate { RefreshCurrentPage(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("打开程序文件夹", Keys.None, delegate { OpenPath(appDir); }));
            file.DropDownItems.Add(Item("本地运行日志...", Keys.None, delegate { OpenLogKeeper(); }));
            file.DropDownItems.Add(Item("打开数据文件夹", Keys.None, delegate { OpenPath(DataDir()); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("空间整理（清垃圾 / 归档）...", Keys.None, delegate { ShowTidyTab(); }));
            file.DropDownItems.Add(Item("打开方式与首选应用...", Keys.None, delegate { ShowAssocTab(); }));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("退出", Keys.None, delegate { ExitApp(); }));
            mainMenu.Items.Add(file);

            ToolStripMenuItem tools = new ToolStripMenuItem("工具(&T)");
            tools.DropDownItems.Add(Item("环境检查", Keys.None, delegate { EnvironmentCheck(); }));
            tools.DropDownItems.Add(Item("复核默认应用", Keys.None, delegate { ShowAssocTab(); }));
            tools.DropDownItems.Add(Item("轻量复核（独立首选）", Keys.None, delegate { Process.Start(Application.ExecutablePath, "--quick"); }));
            tools.DropDownItems.Add(Item("离线检查更新…", Keys.None, delegate { CheckForUpdates(true); }));
            tools.DropDownItems.Add(Item("打开运行日志目录...", Keys.None, delegate { OpenLogKeeper(); }));
            ToolStripMenuItem maDesK = new ToolStripMenuItem("RayPort 睿港");
            maDesK.DropDownItems.Add(Item("启动 / 展开侧栏", Keys.None, delegate { RunMaDesK(MaDesKBridge.Command.Expand); }));
            maDesK.DropDownItems.Add(Item("收起 / 展开切换", Keys.None, delegate { RunMaDesK(MaDesKBridge.Command.Toggle); }));
            maDesK.DropDownItems.Add(Item("侧栏设置...", Keys.None, delegate { RunMaDesK(MaDesKBridge.Command.Settings); }));
            tools.DropDownItems.Add(maDesK);
            tools.DropDownItems.Add(new ToolStripSeparator());
            miAutoStart = Item("开机自动运行", Keys.None, delegate { ToggleAutoStart(); });
            miTray = Item("关闭时最小化到托盘", Keys.None, delegate { ToggleTray(); });
            tools.DropDownItems.Add(miAutoStart);
            tools.DropDownItems.Add(miTray);
            mainMenu.Items.Add(tools);

            ToolStripMenuItem settingsMenu = new ToolStripMenuItem("设置(&S)");
            settingsMenu.DropDownItems.Add(Item("导入自己的设备历史…",Keys.None,delegate{SelectHistory(true);}));
            settingsMenu.DropDownItems.Add(Item("导入自己的打开方式首选…",Keys.None,delegate{SelectHistory(false);}));
            settingsMenu.DropDownItems.Add(Item("创建或修复本版快捷方式…",Keys.None,delegate{OptionalTools.SaveShortcut(this);}));
            settingsMenu.DropDownItems.Add(Item("AI 服务与授权…", Keys.None, delegate { AiAccess.Edit(this); }));
            settingsMenu.DropDownItems.Add(Item("归档目录…", Keys.None, delegate { ChooseArchive(); }));
            settingsMenu.DropDownItems.Add(Item("管理员助手状态 / 安装…", Keys.None, delegate { ShowHelper(); }));
            settingsMenu.DropDownItems.Add(Item("Windows 权限说明", Keys.None, delegate { ShowPermissions(); }));
            settingsMenu.DropDownItems.Add(new ToolStripSeparator());
            settingsMenu.DropDownItems.Add(ThemeManager.CreateMenu());
            mainMenu.Items.Add(settingsMenu);

            ToolStripMenuItem help = new ToolStripMenuItem("帮助(&H)");
            help.DropDownItems.Add(Item("离线检查更新…", Keys.None, delegate { CheckForUpdates(true); }));
            help.DropDownItems.Add(Item("升级日志", Keys.F12, delegate { ShowChangelog(); }));
            help.DropDownItems.Add(Item("关于 RayGuard 睿管", Keys.F1, delegate { ShowAbout(); }));
            mainMenu.Items.Add(help);
            MainMenuStrip = mainMenu;
        }

        private ToolStripMenuItem Item(string text, Keys key, EventHandler h)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(text);
            if (key != Keys.None) i.ShortcutKeys = key;
            i.Click += h;
            return i;
        }

        private ToolStrip BuildToolbar()
        {
            ToolStrip tool = new ToolStrip();
            tool.GripStyle = ToolStripGripStyle.Hidden;
            tool.Padding = new Padding(6, 3, 6, 3);
            tool.Items.Add(ToolButton("刷新", delegate { RefreshCurrentPage(); }));
            tool.Items.Add(new ToolStripSeparator());
            tool.Items.Add(ToolButton("复制本页", delegate { CopyCurrentPage(); }));
            tool.Items.Add(ToolButton("运行日志", delegate { OpenLogKeeper(); }));
            ToolStripButton panelButton = ToolButton("RayPort 睿港", delegate { RunMaDesK(MaDesKBridge.Command.Expand); });
            panelButton.ToolTipText = "启动或展开 RayPort 睿港";
            tool.Items.Add(panelButton);
            tool.Items.Add(ToolButton("升级日志", delegate { ShowChangelog(); }));
            tool.Items.Add(new ToolStripSeparator());
            tool.Items.Add(ToolButton("环境检查", delegate { EnvironmentCheck(); }));
            return tool;
        }

        private ToolStripButton ToolButton(string text, EventHandler h)
        {
            ToolStripButton b = new ToolStripButton(text);
            b.DisplayStyle = ToolStripItemDisplayStyle.Text;
            b.AutoSize = true;
            b.Padding = new Padding(8, 3, 8, 3);
            b.Click += h;
            return b;
        }

        private void BuildStatus()
        {
            statusBar = new StatusStrip();
            lblStatus = new ToolStripStatusLabel();
            lblStatus.Text = "就绪";
            lblStatus.Spring = true;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblVersion = new ToolStripStatusLabel();
            lblVersion.Text = "RayGuard 睿管 · 独立版 v" + version + (string.IsNullOrEmpty(build) ? "" : " (build " + build + ")");
            lblVersion.ForeColor = Color.DimGray;
            statusBar.ShowItemToolTips = true;
            string fullVersion = lblVersion.Text;
            lblVersion.ToolTipText = fullVersion;
            EventHandler fitStatus = delegate
            {
                lblStatus.ToolTipText = lblStatus.Text;
                int room = statusBar.ClientSize.Width - UiMetrics.S(40);
                int text = TextRenderer.MeasureText(lblStatus.Text, lblStatus.Font).Width;
                string display = text + TextRenderer.MeasureText(fullVersion, lblVersion.Font).Width <= room
                    ? fullVersion : "v" + version;
                if (lblVersion.Text != display) lblVersion.Text = display;
            };
            statusBar.ClientSizeChanged += fitStatus;
            lblStatus.TextChanged += fitStatus;
            statusBar.Items.Add(lblStatus);
            statusBar.Items.Add(lblVersion);
        }

        private void BuildTray()
        {
            tray = new NotifyIcon();
            tray.Text = "RayGuard 睿管 · 独立版 v" + version;
            try
            {
                tray.Icon = AppIcon.Get() ?? SystemIcons.Application;
            }
            catch { tray.Icon = SystemIcons.Application; }
            tray.Visible = false;
            ContextMenuStrip cm = new ContextMenuStrip();
            cm.Items.Add(Item("显示主窗口", Keys.None, delegate { ShowMainWindow(); }));
            cm.Items.Add(Item("刷新本页", Keys.None, delegate { RefreshCurrentPage(); }));
            cm.Items.Add(Item("复制本页", Keys.None, delegate { CopyCurrentPage(); }));
            cm.Items.Add(Item("RayPort 睿港", Keys.None, delegate { RunMaDesK(MaDesKBridge.Command.Expand); }));
            cm.Items.Add(Item("切换 RayPort 收起状态", Keys.None, delegate { RunMaDesK(MaDesKBridge.Command.Toggle); }));
            cm.Items.Add(Item("RayPort 设置...", Keys.None, delegate { RunMaDesK(MaDesKBridge.Command.Settings); }));
            cm.Items.Add(Item("升级日志", Keys.None, delegate { ShowChangelog(); }));
            cm.Items.Add(new ToolStripSeparator());
            cm.Items.Add(Item("退出", Keys.None, delegate { ExitApp(); }));
            tray.ContextMenuStrip = cm;
            tray.DoubleClick += delegate { ShowMainWindow(); };
        }

    }
}
