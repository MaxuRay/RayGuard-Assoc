using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace GuardDesktop
{
    public partial class MainForm
    {
        private TabPage BuildPreferences()
        {
            TabPage page = new TabPage("设置");
            Preferences view = new Preferences();
            page.Controls.Add(view);
            chkAutoStart = view.AddSwitch("开机自动运行", "当前用户登录时启动睿管");
            chkTray = view.AddSwitch("关闭窗口时最小化到托盘", "在后台继续统计接口设备");
            chkRemember = view.AddSwitch("记住窗口位置与大小", "");
            foreach (CheckBox option in new[] { chkAutoStart, chkTray, chkRemember })
                option.CheckedChanged += delegate { OnOptionChanged(); };

            nRefresh = view.Interval;
            nRefresh.Value = Math.Min(nRefresh.Maximum, Math.Max(nRefresh.Minimum, settings.RefreshSeconds));
            nRefresh.ValueChanged += delegate { OnOptionChanged(); };
            view.Save.Click += delegate { SaveSettings(true); };
            view.Open.Click += delegate { if(!File.Exists(settingsPath))SaveSettings(false); if(File.Exists(settingsPath))OpenPath(settingsPath); };
            lblSettingsTip = view.Status;
            view.AddPath("程序目录", appDir);
            view.AddPath("设置文件", settingsPath);
            view.AddPath("运行日志", AppLog.LogDir);
            view.AddPath("接口历史", Path.Combine(DataDir(), "devices.tsv") + "（保留 " + DeviceCollector.HistoryRetentionDays + " 天）");
            view.AddPath("主题配置", @"%LOCALAPPDATA%\RayGuard-Assoc\theme.txt");
            view.Initialize();
            return page;
        }

        // Only this page owns these colors. Keep the family accent and Windows contrast mode.
        private static class PrefStyle
        {
            internal static int CardRadius { get { return S(14); } }
            internal static int ControlRadius { get { return S(9); } }
            internal static int S(int n) { return UiMetrics.S(n); }
            internal static bool HC { get { return SystemInformation.HighContrast; } }
            internal static Color Canvas { get { return HC ? SystemColors.Window : ThemeManager.FormBack; } }
            internal static Color Face { get { return HC ? SystemColors.Window : ThemeManager.Surface; } }
            internal static Color Ink { get { return HC ? SystemColors.WindowText : ThemeManager.Text; } }
            internal static Color Soft { get { return HC ? Ink : ThemeManager.IsDark ? Color.FromArgb(190,199,212) : ThemeManager.SubText; } }
            internal static Color Accent { get { return HC ? SystemColors.Highlight : ThemeManager.Accent; } }
            internal static Color Edge { get { return HC ? Ink : ThemeManager.Border; } }
            internal static GraphicsPath Round(Rectangle r, int radius)
            {
                int d = Math.Max(1, Math.Min(Math.Min(r.Width, r.Height), radius * 2));
                GraphicsPath path = new GraphicsPath();
                path.AddArc(r.Left, r.Top, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }
            internal static void Box(Graphics g, Rectangle r, int radius, Color fill, Color edge)
            {
                using (GraphicsPath p = Round(r, radius))
                using (Brush brush = new SolidBrush(fill))
                using (Pen pen = new Pen(edge))
                {
                    g.FillPath(brush, p);
                    g.DrawPath(pen, p);
                }
            }
            internal static void Focus(Graphics g, Rectangle r)
            {
                r.Inflate(-S(2), -S(2));
                using (GraphicsPath p = Round(r, ControlRadius))
                using (Pen pen = new Pen(HC ? Ink : Accent, S(2))) g.DrawPath(pen, p);
            }
        }

        private sealed class PrefCard : Panel
        {
            internal readonly List<int> Lines = new List<int>();
            internal PrefCard(string title)
            {
                AccessibleName = title;
                AccessibleRole = AccessibleRole.Grouping;
                DoubleBuffered = ResizeRedraw = true;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (Width < 8 || Height < 8) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                PrefStyle.Box(g, new Rectangle(1, 1, Width-3, Height-3), PrefStyle.CardRadius, PrefStyle.Face, PrefStyle.Edge);
                int inset = UiMetrics.S(16);
                if (Width <= inset * 2) return;
                if (!PrefStyle.HC)
                    using (Pen p = new Pen(Color.FromArgb(ThemeManager.IsDark ? 38 : 180, Color.White)))
                        g.DrawLine(p, inset*2, 2, Width-inset*3, 2);
                g.SmoothingMode = SmoothingMode.None;
                Color hair = PrefStyle.HC ? PrefStyle.Ink : ThemeManager.Mix(PrefStyle.Face, PrefStyle.Ink, 10);
                using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(inset,0,Width-inset*2,1), hair, hair, 0F))
                {
                    b.InterpolationColors = new ColorBlend {
                        Positions = new[] { 0F,.14F,.86F,1F },
                        Colors = new[] { PrefStyle.Face,hair,hair,PrefStyle.Face }
                    };
                    using (Pen p = new Pen(b))
                        foreach (int y in Lines) g.DrawLine(p, inset, y, Width-inset, y);
                }
                base.OnPaint(e);
            }
        }

        private sealed class PrefSwitch : CheckBox
        {
            private readonly Font hint;
            private bool hover, pressing;
            internal double Position;
            internal PrefSwitch(string title, string description, Font small)
            {
                AutoSize = false;
                Text = AccessibleName = title;
                AccessibleDescription = description;
                hint = small;
                DoubleBuffered = ResizeRedraw = true;
                Cursor = Cursors.Hand;
            }
            private static int S(int n) { return UiMetrics.S(n); }
            private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak;
            private int titleHeight, subHeight;
            internal int MeasureRow(int width)
            {
                Size space = new Size(Math.Max(1,width-S(64)),int.MaxValue);
                titleHeight = TextRenderer.MeasureText(Text, Font, space, Flags).Height;
                subHeight = String.IsNullOrEmpty(AccessibleDescription) ? 0 :
                    S(3) + TextRenderer.MeasureText(AccessibleDescription, hint, space, Flags).Height;
                return Math.Max(S(42),titleHeight + subHeight + S(16));
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover=true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover=false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressing=e.Button==MouseButtons.Left; Invalidate(); }
            protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); pressing=false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(PrefStyle.Face);
                int x = Width-S(51), y = (Height-S(26))/2;
                int top = (Height-titleHeight-subHeight)/2;
                if (e.ClipRectangle.Left < x-S(6))
                {
                    TextRenderer.DrawText(g,Text,Font,new Rectangle(S(5),top,Width-S(64),titleHeight),PrefStyle.Ink,Flags);
                    if (subHeight>0)
                        TextRenderer.DrawText(g,AccessibleDescription,hint,new Rectangle(S(5),top+titleHeight+S(3),Width-S(64),subHeight),PrefStyle.Soft,Flags);

                }
                Color off = PrefStyle.HC ? PrefStyle.Face : ThemeManager.Mix(PrefStyle.Face,PrefStyle.Ink,12);
                Color track = ThemeManager.Mix(off,PrefStyle.Accent,(int)(Position*100));
                Color rim = hover && Enabled ? PrefStyle.Accent : Checked ? track : PrefStyle.Soft;
                if (!PrefStyle.HC && !Checked && !hover)
                    rim = ThemeManager.Mix(PrefStyle.Face,PrefStyle.Ink,55);
                PrefStyle.Box(g,new Rectangle(x,y,S(46),S(26)),S(13),track,rim);
                int stretch = pressing && hover && ThemeManager.MotionEnabled && !PrefStyle.HC ? S(4) : 0;
                int left = x+S(3)+(int)Math.Round((S(46)-S(20)-2*S(3)-stretch)*Position);
                Color knob = PrefStyle.HC ? (Checked ? SystemColors.HighlightText : PrefStyle.Ink)
                    : Checked ? (ThemeManager.IsDark ? PrefStyle.Canvas : Color.White) : PrefStyle.Soft;
                PrefStyle.Box(g,new Rectangle(left,y+S(3),S(20)+stretch,S(20)),S(10),knob,knob);
                if (Focused) PrefStyle.Focus(g,ClientRectangle);
            }
        }

        private sealed class PrefButton : Button
        {
            private readonly bool primary;
            private bool hot, down;
            internal PrefButton(string caption, bool main)
            {
                Text = AccessibleName = caption;
                primary = main;
                DoubleBuffered = ResizeRedraw = true;
                Cursor = Cursors.Hand;
            }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot=true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot=false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down=e.Button==MouseButtons.Left; Invalidate(); }
            protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); down=false; Invalidate(); }
            protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if(e.KeyCode==Keys.Space) { down=true; Invalidate(); } }
            protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); down=false; Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); down=false; Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Parent is PrefCard ? PrefStyle.Face : PrefStyle.Canvas);
                Color fill = primary ? PrefStyle.Accent : BackColor==PrefStyle.Face && !PrefStyle.HC ? ThemeManager.ButtonBack : PrefStyle.Face;
                Color ink = !primary ? PrefStyle.Ink : PrefStyle.HC ? SystemColors.HighlightText :
                    ThemeManager.IsDark ? PrefStyle.Canvas : Color.White;
                if (!PrefStyle.HC && (hot || down))
                    fill = ThemeManager.Mix(fill,primary ? ink : PrefStyle.Accent,down ? 14 : 7);
                Rectangle r = ClientRectangle;
                r.Inflate(-UiMetrics.S(5),-UiMetrics.S(5));
                PrefStyle.Box(g,r,PrefStyle.ControlRadius,fill,primary ? fill : hot ? PrefStyle.Accent : ThemeManager.Mix(PrefStyle.Face,PrefStyle.Ink,55));
                TextRenderer.DrawText(g,Text,Font,r,ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
                if (Focused) PrefStyle.Focus(g,ClientRectangle);
            }
        }

        
        // The native viewport still handles wheel, focus scrolling and accessibility.
        // Only the visible track is replaced. High contrast keeps the system scrollbar.
        private sealed class PrefRail : Control
        {
            private readonly Panel view, content;
            private int grip=-1;
            private bool hot;
            internal PrefRail(Panel viewport, Panel body)
            {
                view=viewport; content=body;
                TabStop=false; AccessibleRole=AccessibleRole.ScrollBar; AccessibleName="设置内容滚动条";
                DoubleBuffered=ResizeRedraw=true;
                body.LocationChanged += delegate { Invalidate(); };
                body.SizeChanged += delegate { Invalidate(); };
            }
            private int Limit { get { return Math.Max(0,content.Height-view.ClientSize.Height); } }
            private int Gap { get { return UiMetrics.S(7); } }
            private int Track { get { return Math.Max(1,Height-2*Gap); } }
            private int Thumb { get { return Math.Min(Track, Math.Max(UiMetrics.S(32),Track*view.ClientSize.Height/Math.Max(1,content.Height))); } }
            private int TopY { get { return Gap+(int)Math.Round((Track-Thumb)*(-content.Top/(double)Math.Max(1,Limit))); } }
            private void Go(int value) { view.AutoScrollPosition=new Point(0,Math.Max(0,Math.Min(Limit,value))); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button!=MouseButtons.Left) return;
                if (e.Y>=TopY && e.Y<TopY+Thumb) { grip=e.Y-TopY; Capture=true; Invalidate(); }
                else Go(-content.Top+(e.Y<TopY ? -1 : 1)*view.ClientSize.Height);
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (grip>=0 && Capture)
                    Go((int)Math.Round((e.Y-Gap-grip)*(double)Limit/Math.Max(1,Track-Thumb)));
            }
            protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); grip=-1; Invalidate(); }
            protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot=true; Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot=false; Invalidate(); }
            protected override void OnMouseWheel(MouseEventArgs e) { Go(-content.Top-e.Delta*UiMetrics.S(48)/120); }
            protected override void OnPaint(PaintEventArgs e)
            {
                if (Limit==0) return;
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                int w=UiMetrics.S(hot || grip>=0 ? 7 : 5);
                int x=(Width-w)/2;
                Color rail=ThemeManager.Mix(BackColor,PrefStyle.Ink,10);
                Color thumb=grip>=0 ? PrefStyle.Accent : ThemeManager.Mix(BackColor,PrefStyle.Ink,hot ? 70 : 52);
                PrefStyle.Box(e.Graphics,new Rectangle(x,Gap,w,Track),w,rail,rail);
                PrefStyle.Box(e.Graphics,new Rectangle(x,TopY,w,Thumb),w,thumb,thumb);
            }
        }

        // Keep the native editor, validation, wheel and arrow keys. The two buttons
        // take the place of the stock stacked arrows without touching the value model.
        private sealed class PrefNumber : NumericUpDown
        {
            internal int ArrowWidth
            {
                get
                {
                    foreach (Control c in Controls) if (!(c is TextBoxBase)) return c.Width;
                    return 0;
                }
            }
            // Exclude the hidden native arrows from the editable area and its custom border.
            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                int w = Width - ArrowWidth;
                if (w > 0 && Height > 0) Region = new Region(new Rectangle(0, 0, w, Height));
            }
            internal PrefNumber()
            {
                foreach (Control c in Controls) if (!(c is TextBoxBase)) c.Visible=false;
            }
        }

        private sealed class Preferences : Panel, IThemeAware
        {
            private readonly Panel scroll = new Panel { AutoScroll=true, TabIndex=0 };
            private readonly PrefRail rail;
            private readonly Panel viewport=new Panel { TabIndex=0 };
            private readonly Button less=new PrefButton("−",false) { TabIndex=4, AccessibleName="减少一秒" };
            private readonly Button more=new PrefButton("+",false) { TabIndex=5, AccessibleName="增加一秒" };
            private readonly Panel body = new Panel();
            private readonly Panel footer = new Panel { TabIndex=1 };
            private readonly PrefCard options = new PrefCard("通用选项");
            private readonly PrefCard paths = new PrefCard("数据位置");
            private readonly Font small = new Font("Microsoft YaHei UI",8.5F);
            private readonly Font heading = new Font("Microsoft YaHei UI",10.5F,FontStyle.Bold);
            private readonly List<PrefSwitch> switches = new List<PrefSwitch>();
            private readonly List<Label> entries = new List<Label>();
            private readonly Label general = Caption("通用选项");
            private readonly Label storage = Caption("数据位置");
            private readonly Label intervalText = Caption("接口设备自动刷新间隔");
            private readonly Label range = Caption("15 至 3600 秒");
            private readonly Label note = Caption("磁盘与移动存储由 RayDisk 睿存管理，本程序不记录。");
            internal readonly PrefNumber Interval = new PrefNumber {
                BorderStyle=BorderStyle.None, Minimum=15, Maximum=3600, TextAlign=HorizontalAlignment.Center,
                AccessibleName="接口设备自动刷新间隔（秒）", TabIndex=3
            };
            internal readonly Button Save = new PrefButton("保存设置",true) { TabIndex=0 };
            internal readonly Button Open = new PrefButton("打开设置文件",false) { TabIndex=1 };
            internal readonly Label Status = Caption("设置保存在用户数据目录 settings.ini");
            private readonly System.Windows.Forms.Timer motion = new System.Windows.Forms.Timer { Interval=16 };
            private readonly Stopwatch clock = new Stopwatch();
            private bool ready, arranging;
            private static int S(int n) { return UiMetrics.S(n); }
            private static Label Caption(string text)
            {
                return new Label { Text=text, UseMnemonic=false, TextAlign=ContentAlignment.MiddleLeft, AutoSize=false };
            }
            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if ((keyData==Keys.PageDown || keyData==Keys.PageUp) && scroll.VerticalScroll.Visible && !Interval.ContainsFocus)
                {
                    int distance=Math.Max(1,scroll.ClientSize.Height-S(24));
                    scroll.AutoScrollPosition=new Point(0,Math.Max(0,-scroll.AutoScrollPosition.Y+(keyData==Keys.PageDown ? distance : -distance)));
                    return true;
                }
                return base.ProcessCmdKey(ref msg,keyData);
            }
            internal Preferences()
            {
                Dock=DockStyle.Fill;
                DoubleBuffered=true;
                rail=new PrefRail(scroll,body);
                Controls.AddRange(new Control[]{viewport,footer,rail});
                viewport.Controls.Add(scroll);

                scroll.Controls.Add(body);
                less.Click += delegate { if (Interval.Value>Interval.Minimum) Interval.DownButton(); };
                more.Click += delegate { if (Interval.Value<Interval.Maximum) Interval.UpButton(); };
                less.BackColor=more.BackColor=PrefStyle.Face;
                options.Paint += delegate(object s, PaintEventArgs e) {
                    Rectangle frame=Interval.Bounds;
                    frame.X-=Interval.ArrowWidth/2;
                    frame.Inflate(S(6),S(5));
                    e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                    PrefStyle.Box(e.Graphics,frame,PrefStyle.ControlRadius,Interval.BackColor,Interval.ContainsFocus ? PrefStyle.Accent : ThemeManager.Mix(PrefStyle.Face,PrefStyle.Ink,55));
                    if (Interval.ContainsFocus) { frame.Inflate(S(5),S(5)); PrefStyle.Focus(e.Graphics,frame); }
                };
                Interval.Enter += delegate { options.Invalidate(); };
                Interval.Leave += delegate { options.Invalidate(); };
                body.Controls.AddRange(new Control[]{general,options,storage,paths,note});
                options.Controls.AddRange(new Control[]{intervalText,range,Interval,less,more});
                footer.Controls.AddRange(new Control[]{Status,Save,Open});
                general.Font=storage.Font=heading;
                note.Font=range.Font=Status.Font=small;
                Status.AccessibleRole=AccessibleRole.StatusBar;
                Status.TextChanged += delegate { Status.AccessibleName=Status.Text; Arrange(); };
                Status.AccessibleName=Status.Text;
                scroll.ClientSizeChanged += delegate { Arrange(); };
                motion.Tick += delegate { Advance(false); };
                VisibleChanged += delegate { if (!Visible) Advance(true); else Arrange(); };
                body.Paint += delegate(object s, PaintEventArgs e) {
                    using (Brush b=new SolidBrush(PrefStyle.Accent))
                        foreach (Label label in new[]{general,storage})
                            {
                                var mark=new Rectangle(options.Left+S(2),label.Top+(label.Height-S(14))/2,S(3),S(14));
                                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                                using (GraphicsPath shape=PrefStyle.Round(mark,mark.Width)) e.Graphics.FillPath(b,shape);
                            }
                };
                footer.Paint += delegate(object s, PaintEventArgs e) {
                    using (Pen pen=new Pen(PrefStyle.Edge)) e.Graphics.DrawLine(pen,0,0,footer.Width,0);
                };
            }
            internal CheckBox AddSwitch(string text,string detail)
            {
                var sw = new PrefSwitch(text,detail,small) { TabIndex=switches.Count };
                switches.Add(sw);
                options.Controls.Add(sw);
                sw.CheckedChanged += delegate {
                    if (!Visible || !IsHandleCreated || !ThemeManager.MotionEnabled || PrefStyle.HC)
                        Advance(true);
                    else if (!motion.Enabled) { clock.Restart(); motion.Start(); }
                };
                return sw;
            }
            private void Advance(bool finish)
            {
                double change = finish || !ThemeManager.MotionEnabled || PrefStyle.HC ? 1 : clock.Elapsed.TotalMilliseconds/160;
                bool pending=false;
                foreach (PrefSwitch sw in switches)
                {
                    double target=sw.Checked ? 1 : 0;
                    if (sw.Position==target) continue;
                    sw.Position=sw.Checked ? Math.Min(1,sw.Position+change) : Math.Max(0,sw.Position-change);
                    pending |= sw.Position!=target;
                    sw.Invalidate(new Rectangle(sw.Width-S(55),0,S(55),sw.Height));
                }
                if (pending) clock.Restart();
                else { clock.Reset(); motion.Stop(); }
            }
            internal void AddPath(string title,string value)
            {
                Label k=Caption(title), v=Caption(value);
                v.UseCompatibleTextRendering=true;
                v.AccessibleName=title+" "+value;
                entries.Add(k); entries.Add(v);
                paths.Controls.AddRange(new Control[]{k,v});
            }
            internal void Initialize() { ready=true; ApplyTheme(ThemeManager.IsDark); Arrange(); }
            public void ApplyTheme(bool dark)
            {
                BackColor=scroll.BackColor=body.BackColor=footer.BackColor=PrefStyle.Canvas;
                ForeColor=PrefStyle.Ink;
                note.ForeColor=range.ForeColor=Status.ForeColor=PrefStyle.Soft;
                intervalText.BackColor=range.BackColor=PrefStyle.Face;
                foreach (PrefSwitch sw in switches) sw.BackColor=PrefStyle.Face;
                for(int i=0;i<entries.Count;i++){
                    entries[i].BackColor=PrefStyle.Face;
                    entries[i].ForeColor=i%2==0 ? PrefStyle.Soft : PrefStyle.Ink;
                }
                Interval.BackColor=PrefStyle.HC ? SystemColors.Window : ThemeManager.InputBack;
                Interval.ForeColor=PrefStyle.Ink;
                less.BackColor=more.BackColor=PrefStyle.Face;
                rail.BackColor=PrefStyle.Canvas;
                Arrange();
                Advance(true);
                Invalidate(true);
            }
            protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
            protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Arrange(); }
            private static int Need(Label label,int width)
            {
                return label.GetPreferredSize(new Size(Math.Max(1,width),0)).Height;
            }
            private static int Measure(Button button)
            {
                return TextRenderer.MeasureText(button.Text,button.Font).Width+S(38);
            }
            private void Arrange()
            {
                if (!ready || arranging || Width<S(200) || Height<S(100)) return;
                arranging=true;
                try
                {
                    int margin=Width<S(710) ? S(12) : S(20);
                    int w=Width-margin*2, a=Measure(Save), b=Measure(Open);
                    int h=Math.Max(S(44),Font.Height+S(22));
                    int room=w-a-b-S(10);
                    bool stack=room<Math.Max(S(150),TextRenderer.MeasureText(Status.Text,Status.Font).Width);
                    int tipH=Need(Status,stack ? w : room)+S(4);
                    int fh=stack ? h+tipH+S(10) : Math.Max(h,tipH)+S(8);
                    footer.SetBounds(0,Height-fh,Width,fh);
                    Status.SetBounds(margin,stack ? S(5) : 1,stack ? w : room,stack ? tipH : fh-2);
                    int right=Width-margin+S(5);
                    Save.SetBounds(right-a,fh-h-S(4),a,h);
                    Open.SetBounds(right-a-b,Save.Top,b,h);
                    scroll.SetBounds(0,0,Width,Height-fh);
                    // First measure without the scrollbar, then reserve its actual width if necessary.
                    int total=ArrangeBody(Width,margin);
                    int usable=Width-(total>scroll.ClientSize.Height ? SystemInformation.VerticalScrollBarWidth : 0);
                    if (usable!=Width) total=ArrangeBody(usable,margin);
                    body.Size=new Size(usable,total);
                    viewport.SetBounds(0,0,PrefStyle.HC ? Width : usable,scroll.Height);
                    rail.SetBounds(usable,0,Width-usable,scroll.Height);
                    rail.Visible=usable<Width && !PrefStyle.HC;
                    body.Invalidate();
                }
                finally { arranging=false; }
            }
            private int ArrangeBody(int width,int margin)
            {
                int w=width-2*margin, pad=S(16), inner=w-pad*2;
                int header=Math.Max(S(36),heading.Height+S(12));
                general.SetBounds(margin+S(12),S(4),w-S(12),header);
                options.Lines.Clear();
                int y=S(5);
                foreach(PrefSwitch sw in switches)
                {
                    int rowWidth=inner+S(10);
                    sw.SetBounds(pad-S(5),y,rowWidth,sw.MeasureRow(rowWidth));
                    options.Lines.Add(y=sw.Bottom);
                    y++;
                }
                int step=Interval.PreferredHeight+S(20);
                int editor=Math.Max(S(54),TextRenderer.MeasureText("3600",Interval.Font).Width+S(10)+Interval.ArrowWidth);
                int field=editor+2*step+S(12);
                bool stack=field+Math.Max(S(150),Font.Height*8)>inner;
                int room=stack ? inner : inner-field-S(12);
                int top=y+S(8);
                intervalText.SetBounds(pad,top,room,Need(intervalText,room));
                range.SetBounds(pad,intervalText.Bottom+S(3),room,Need(range,room));
                int left=stack ? pad : w-pad-field;
                int cy=stack ? range.Bottom+S(4)+step/2 : top+(range.Bottom-top)/2;
                less.SetBounds(left,cy-step/2,step,step);
                Interval.SetBounds(less.Right+S(6)+Interval.ArrowWidth/2,cy-Interval.PreferredHeight/2,editor,Interval.PreferredHeight);
                more.SetBounds(less.Right+editor+S(12),less.Top,step,step);
                options.SetBounds(margin,general.Bottom,w,Math.Max(range.Bottom,more.Bottom)+S(13));
                storage.SetBounds(general.Left,options.Bottom+S(6),general.Width,header);
                int col=S(84);
                for (int i=0;i<entries.Count;i+=2)
                    col=Math.Max(col,TextRenderer.MeasureText(entries[i].Text,Font).Width+S(12));
                bool vertical=inner-col<S(280);
                y=S(5);
                paths.Lines.Clear();
                for (int i=0;i<entries.Count;i+=2)
                {
                    Label key=entries[i], value=entries[i+1];
                    int available=vertical ? inner : inner-col;
                    int vh=Need(value,available)+S(3), kh=Font.Height+S(3);
                    int rh=Math.Max(S(33),(vertical ? kh+vh : Math.Max(kh,vh))+S(8));
                    key.SetBounds(pad,y+(vertical ? S(4) : 0),vertical ? inner : col,vertical ? kh : rh);
                    value.SetBounds(vertical ? pad : pad+col,vertical ? key.Bottom : y,available,vertical ? vh : rh);
                    y+=rh;
                    if(i+2<entries.Count) paths.Lines.Add(y++);
                }
                paths.SetBounds(margin,storage.Bottom,w,y+S(5));
                note.SetBounds(margin+S(3),paths.Bottom+S(8),w-S(6),Need(note,w-S(6))+S(2));
                return note.Bottom+S(12);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) { ready=false; motion.Dispose(); small.Dispose(); heading.Dispose(); }
                base.Dispose(disposing);
            }
        }
    }
}
