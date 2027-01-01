using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

public interface IThemeAware
{
    void ApplyTheme(bool dark);
}

public static class ThemeManager
{
    private static readonly string ConfigDir = Path.Combine(
        Standalone.Home);
    private static readonly string ConfigFile = Path.Combine(ConfigDir, "theme.txt");
    private static readonly Dictionary<Form, int> Applied = new Dictionary<Form, int>();
    private static readonly HashSet<TabControl> TabHooked = new HashSet<TabControl>();
    private static readonly HashSet<Control> LineHooked = new HashSet<Control>();
    private static readonly HashSet<Control> RoundedHooked = new HashSet<Control>();
    private static readonly HashSet<Control> NativeHooked = new HashSet<Control>();
    private static readonly HashSet<Panel> CardHooked = new HashSet<Panel>();
    private static readonly HashSet<Button> HoverHooked = new HashSet<Button>();
    private static readonly HashSet<Control> CanvasHooked = new HashSet<Control>();
    private static readonly HashSet<Control> RailSet = new HashSet<Control>();
    private static readonly HashSet<Control> ShadowHooked = new HashSet<Control>();
    private sealed class MotionState
    {
        internal float Hover, Press, Select, HoverTo, PressTo, SelectTo;
        internal bool MouseHeld, KeyHeld, ShowMnemonic, OverlayOnly;
        internal Point Pointer = new Point(-1, -1);
        internal int LastMove;
        internal float LightX, LightVelocity, LightTarget;
        internal bool LightActive;
        internal bool LightSettled { get { return !LightActive || (Math.Abs(LightTarget - LightX) < .15f && Math.Abs(LightVelocity) < .6f); } }
        internal bool Settled { get { return Hover == HoverTo && Press == PressTo && Select == SelectTo && LightSettled; } }
    }
    private static readonly Dictionary<Control, MotionState> States = new Dictionary<Control, MotionState>();
    private static readonly HashSet<Control> Active = new HashSet<Control>();
    // Eleven opacity levels share one tiny texture per level across all buttons, not one bitmap per control.
    private static readonly Bitmap[] spotCache = new Bitmap[11];
    private static int spotAccent, lastFrame;
    private static bool motionEnabled, highContrast;
    static ThemeManager() { ReadMotionPreference(); }
    public static bool MotionEnabled { get { return motionEnabled; } }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);
    private static void ReadMotionPreference()
    {
        try
        {
            highContrast = SystemInformation.HighContrast;
            int animations;
            motionEnabled = !highContrast && SystemInformation.UIEffectsEnabled &&
                SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out animations, 0) && animations != 0;
        }
        catch { motionEnabled = false; }
    }
    private static readonly Dictionary<Control, Bitmap> BackdropCache = new Dictionary<Control, Bitmap>();
    private static readonly Dictionary<Control, string> BackdropKey = new Dictionary<Control, string>();
    private static bool backdropRendering;
    private static readonly List<Control> animScratch = new List<Control>();
    private static Timer animator;

    private static string mode = "system";
    private static bool dark;
    private static int version;
    private static Timer timer;
    private static bool initialized;

    public static bool IsDark { get { return dark; } }
    public static string Mode { get { return mode; } }

    // Keep accent colors independent from neutral surfaces. Values are sRGB.
    public enum Finish { Indigo, Graphite, Iris, Marine, Jade }
    private struct Surfaces
    {
        public readonly Color Canvas, Panel, Alternate, Input, Ink, Muted, Line, Button, Menu;
        private static Color Rgb(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }
        public Surfaces(int canvas,int panel,int alternate,int input,int ink,int muted,int line,int button,int menu)
        {
            Canvas=Rgb(canvas); Panel=Rgb(panel); Alternate=Rgb(alternate); Input=Rgb(input);
            Ink=Rgb(ink); Muted=Rgb(muted); Line=Rgb(line); Button=Rgb(button); Menu=Rgb(menu);
        }
    }
    // Keep the frozen portal separate from the four neutral tool workspaces.
    private static readonly Surfaces[] portal = {
        new Surfaces(0xEDF0FA,0xFCFDFF,0xE1E6F6,0xF5F7FE,0x202840,0x525F7A,0xCBD3E8,0xEBEFFB,0xF4F6FD),
        new Surfaces(0x141829,0x1E253B,0x2B3550,0x101627,0xF1F4FF,0xB7C1DB,0x3E4A67,0x29324B,0x191F33)
    };
    private static readonly Surfaces[] workspace = {
        new Surfaces(0xF7F8FA,0xFFFFFF,0xEDF0F4,0xF4F6F8,0x1D232B,0x515D69,0xD9DEE5,0xEEF1F4,0xEDF0F4),
        new Surfaces(0x1B1D21,0x202226,0x292C31,0x191B1F,0xF3F5F8,0xADB4BD,0x383C42,0x2C3035,0x1C1F23)
    };
    private static Finish finish;
    internal static bool Refined { get { return finish != Finish.Indigo; } }
    private static Surfaces CurrentSurfaces { get { return (Refined ? workspace : portal)[dark ? 1 : 0]; } }
    public static Color FormBack { get { return CurrentSurfaces.Canvas; } }
    public static Color Surface { get { return CurrentSurfaces.Panel; } }
    public static Color SurfaceAlt { get { return CurrentSurfaces.Alternate; } }
    public static Color InputBack { get { return CurrentSurfaces.Input; } }
    public static Color Text { get { return CurrentSurfaces.Ink; } }
    public static Color SubText { get { return CurrentSurfaces.Muted; } }
    public static Color Border { get { return CurrentSurfaces.Line; } }
    public static Color ButtonBack { get { return CurrentSurfaces.Button; } }
    public static Color MenuBack { get { return CurrentSurfaces.Menu; } }
    public static Color GlassHighlight { get { return Color.FromArgb(dark ? 52 : 200, 255, 255, 255); } }
    public static Color GlassInner { get { return dark ? Mix(Surface, Color.White, 5) : Mix(Surface, FormBack, 24); } }
    public static Color GlassAccent { get { return Refined ? Mix(Accent, Surface, 15) : Mix(Accent, Color.FromArgb(134, 162, 255), dark ? 23 : 12); } }

    internal static Color Mix(Color basis, Color tint, int percent)
    {
        int rest = 100 - percent;
        return Color.FromArgb((basis.R * rest + tint.R * percent) / 100,
            (basis.G * rest + tint.G * percent) / 100, (basis.B * rest + tint.B * percent) / 100);
    }
    private static Color accentLight = Color.FromArgb(13, 110, 110);
    private static Color accentDark = Color.FromArgb(94, 234, 212);
    public static Color Accent { get { return dark ? accentDark : accentLight; } }
    public static Color GlassTop { get { return dark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(235, 255, 255, 255); } }

    public static void Prepare(Form form)
    {
        if (!initialized) Init();
        try
        {
            form.BackColor = FormBack;
            form.ForeColor = Text;
            LuminousGlass.AttachForm(form);
            System.Reflection.PropertyInfo pi = typeof(Control).GetProperty("DoubleBuffered",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (pi != null) pi.SetValue(form, true, null);
            form.Shown += delegate { Apply(form); };
        }
        catch { }
    }
    public static void SetAccent(Color light, Color darkColor)
    {
        SetPalette(light, darkColor, finish);
    }

    public static void SetPalette(Color light, Color darkColor, Finish style)
    {
        finish = style;
        accentLight = light;
        accentDark = darkColor;
        if (initialized) { version++; ApplyAll(); }
    }

    public static void Init()
    {
        if (initialized) return;
        initialized = true;
        mode = ReadModeFile();
        dark = ComputeDark();
        // Default renderer also reaches detached popups (notably NotifyIcon.ContextMenuStrip).
        // Keep the native ToolStripDropDownMenu layout, command routing and accessibility tree.
        ToolStripManager.Renderer = new DSHStripRenderer();
        timer = new Timer();
        timer.Interval = 1200;
        timer.Tick += delegate { Tick(); };
        timer.Start();
        ApplyAll();
    }

    private static string ReadModeFile()
    {
        try
        {
            if (File.Exists(ConfigFile))
            {
                string s = File.ReadAllText(ConfigFile, Encoding.UTF8).Trim().ToLowerInvariant();
                if (s == "light" || s == "dark" || s == "system") return s;
            }
        }
        catch { }
        return "system";
    }

    private static bool SystemDark()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
            {
                if (k != null)
                {
                    object v = k.GetValue("AppsUseLightTheme");
                    if (v != null) return Convert.ToInt32(v) == 0;
                }
            }
        }
        catch { }
        return false;
    }

    private static bool ComputeDark()
    {
        if (mode == "dark") return true;
        if (mode == "light") return false;
        return SystemDark();
    }

    private static void Tick()
    {
        try
        {
            bool oldMotion = MotionEnabled, oldContrast = highContrast;
            ReadMotionPreference(); // Reuse the existing settings poll; never query Windows in a paint or mouse-move handler.
            if (oldMotion && !MotionEnabled && Active.Count > 0) Animate();
            bool changed = oldMotion != MotionEnabled || oldContrast != highContrast;
            string fileMode = ReadModeFile();
            if (fileMode != mode) { mode = fileMode; changed = true; }
            bool sysDark = SystemDark();
            bool target = mode == "dark" || (mode == "system" && sysDark);
            if (target != dark) { dark = target; changed = true; }
            else if (changed) dark = target;
            if (changed)
            {
                version++;
                foreach (Form f in Application.OpenForms) LuminousGlass.SyncForm(f);
                ApplyAll();
                RefreshMenus();
            }
            else
            {
                foreach (Form f in Application.OpenForms)
                {
                    if (f != null && !f.IsDisposed && (!Applied.ContainsKey(f) || Applied[f] != version))
                        Apply(f);
                }
            }
        }
        catch { }
    }

    public static void SetMode(string m)
    {
        if (m != "light" && m != "dark") m = "system";
        mode = m;
        try
        {
            Directory.CreateDirectory(ConfigDir);
            File.WriteAllText(ConfigFile, mode, Encoding.UTF8);
        }
        catch { }
        dark = ComputeDark();
        version++;
        ApplyAll();
        RefreshMenus();
    }

    public static void ApplyAll()
    {
        foreach (Form f in Application.OpenForms)
        {
            if (f != null && !f.IsDisposed) Apply(f);
        }
    }

    public static void Apply(Form form)
    {
        if (form == null || form.IsDisposed) return;
        try
        {
            form.BackColor = FormBack;
            form.ForeColor = Text;
            LuminousGlass.AttachForm(form);
            HookCanvas(form, false);
            ApplyControls(form);
            TryDarkTitleBar(form);
            Applied[form] = version;
            form.Invalidate(true);
            form.FormClosed -= FormClosedHandler;
            form.FormClosed += FormClosedHandler;
            form.Disposed -= ForgetForm;
            form.Disposed += ForgetForm;
        }
        catch { }
    }

    private static void ForgetForm(object sender, EventArgs e) { Applied.Remove((Form)sender); }

    private static void FormClosedHandler(object sender, FormClosedEventArgs e)
    {
        Form f = sender as Form;
        if (f != null) Applied.Remove(f);
    }

    private static void ApplyControls(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (c == null) continue;
            string keep = c.Tag as string;
            if (keep == "theme-keep") continue;
            try
            {
                if(c is SplitContainer) AttachGrip((SplitContainer)c);
                ScrollableControl sc = c as ScrollableControl;
                if (sc != null && !(c is SplitContainer) && sc.AutoScroll && !(c is IThemeAware)) ThemeNative(c);
                IThemeAware aware = c as IThemeAware;
                if (aware != null)
                {
                    aware.ApplyTheme(dark);
                    continue;
                }
                if (c is MenuStrip || c is ToolStrip || c is StatusStrip)
                {
                    ToolStrip ts = c as ToolStrip;
                    if (ts != null)
                    {
                        ts.BackColor = MenuBack;
                        ts.ForeColor = Text;
                        FamilyCommandMotion.Attach(ts);
                        // Non-menu controls (e.g. a StatusLabel with an explicit ForeColor)
                        // retain the previous theme behaviour. Popups read colors at paint time.
                        foreach (ToolStripItem item in ts.Items)
                            if (!(item is ToolStripMenuItem)) { item.ForeColor = Text; item.BackColor = MenuBack; }
                        if (ts is StatusStrip && LineHooked.Add(ts))
                        {
                            ts.Paint += DrawStripLine;
                            ts.Disposed += delegate { LineHooked.Remove(ts); };
                        }
                        ts.Invalidate();
                    }
                }
                else if (c is TabControl)
                {
                    TabControl tc = (TabControl)c;
                    tc.BackColor = FormBack;
                    tc.ForeColor = Text;
                    FamilyTabControl familyTabs = tc as FamilyTabControl;
                    if (familyTabs == null || !familyTabs.SidebarNavigation) tc.Appearance = TabAppearance.FlatButtons;
                    ThemeNative(tc);
                    RemoveNativeEdges(tc);
                    // AttachTabChrome(tc); // 覆盖标签头的边缘面板会导致黑线，停用

                    if (TabHooked.Add(tc))
                    {
                        tc.DrawMode = TabDrawMode.OwnerDrawFixed;
                        tc.DrawItem += TabDraw;
                    }
                }
                else if (c is Form)
                {
                    c.BackColor = FormBack;
                    c.ForeColor = Text;
                }
                else if (c is TextBox || c is RichTextBox || c is ComboBox || c is NumericUpDown)
                {
                    c.BackColor = InputBack;
                    c.ForeColor = Text;
                    TextBox tb = c as TextBox;
                    if (tb != null) tb.BorderStyle = BorderStyle.None;
                    RichTextBox rtb = c as RichTextBox;
                    if (rtb != null) rtb.BorderStyle = BorderStyle.None;
                    NumericUpDown nud = c as NumericUpDown;
                    if (nud != null) nud.BorderStyle = BorderStyle.None;
                    ComboBox cb = c as ComboBox;
                    if (cb != null) cb.FlatStyle = FlatStyle.Flat;
                    ThemeNative(c);
                    
                }
                else if (c is Button)
                {
                    AttachButton((Button)c);
                }
                else if (c is CheckBox || c is RadioButton || c is LinkLabel)
                {
                    c.BackColor = Color.Transparent;
                    c.ForeColor = Text;
                }
                else if (c is Label)
                {
                    Color fc = c.ForeColor;
                    if (keep == "theme-accent") c.ForeColor = Accent;
                    else if (keep == "theme-muted") c.ForeColor = SubText;
                    else if (!IsAccentColor(fc)) c.ForeColor = Text;
                    c.BackColor = Color.Transparent;
                }
                else if (c is ListView || c is TreeView)
                {
                    ApplyListBorder(c);
                    c.BackColor = InputBack;
                    c.ForeColor = Text;
                    ThemeNative(c);
                    
                }
                else if (c is GroupBox || c is Panel || c is TableLayoutPanel || c is TabPage ||
                         c is SplitContainer || c is FlowLayoutPanel)
                {
                    bool canvas = keep == "theme-canvas" || c is TabPage;
                    bool rail = keep == "theme-rail";
                    Panel card = c as Panel;
                    bool isCard = card != null && (keep == "theme-card" || card.BorderStyle == BorderStyle.FixedSingle || CardHooked.Contains(card));
                    bool clear = !canvas && !rail && !isCard && c.BackColor.A == 0;
                    if (!clear) c.BackColor = canvas ? FormBack : rail ? MenuBack : Surface;
                    c.ForeColor = Text;
                    GroupBox gb = c as GroupBox;
                    if (gb != null) gb.FlatStyle = FlatStyle.Flat;
                    if (isCard)
                    {
                        card.BorderStyle = BorderStyle.None;
                        card.BackColor = Surface;
                        ApplyRounded(card, 16);
                        if (CardHooked.Add(card)) { HookCardMotion(card); card.Paint += CardPaint; }
                        LuminousGlass.AttachCard(card);
                        HookShadowHost(card.Parent);
                    }
                    else if (canvas || rail)
                    {
                        // 嵌套的画布/侧栏透出上层的极光，避免多层光斑叠加
                        Control glass = GlassAncestor(c);
                        bool nested = glass != null && RailSet.Contains(glass) == rail && !(c is SplitContainer);
                        if (nested && !CanvasHooked.Contains(c) && !HasForeignPaint(c)) c.BackColor = Color.Transparent;
                        else HookCanvas(c, rail);
                    }
                    else if (!clear && !(c is GroupBox) && !(c is SplitContainer) && InsideCard(c) && !HasForeignPaint(c))
                    {
                        // 卡片内部的容器透明，让玻璃渐变完整呈现
                        c.BackColor = Color.Transparent;
                    }
                }
                else if (c is PictureBox)
                {
                    c.BackColor = Color.Transparent;
                }
                // The theme-keep and IThemeAware branches own their entire subtree.
                FamilyInteraction.Attach(c);
            }
            catch { }
            ApplyControls(c);
        }
    }

    internal static void AttachButton(Button b)
    {
        if (b == null || b.IsDisposed || (b.Tag as string) == "theme-keep" || b is IThemeAware) return;
        b.UseVisualStyleBackColor = false;
        b.FlatStyle = FlatStyle.Flat;
        if (HoverHooked.Add(b))
        {
            if (!(b is FamilyNavButton)) ApplyRounded(b, (b.Tag as string)=="theme-nav" || (b.Tag as string)=="theme-selected" ? 12 : 9);
            HookButtonMotion(b);
        }
        StyleButton(b);
    }

    internal static void StyleButton(Button button)
    {
        string role = button.Tag as string;
        bool selected = role == "theme-selected";
        bool primary = role == "theme-primary";
        bool dropTarget = role == "theme-drop-target";
        Color fill = role == "theme-nav" ? MenuBack : ButtonBack;
        if (selected || primary) fill = Refined ? (primary ? Accent : Mix(Surface, Accent, dark ? 10 : 8)) : Mix(Surface, Accent, dark ? 18 : 11);
        if (dropTarget) fill = Mix(Surface, Accent, dark ? 28 : 20);
        button.BackColor = button.Enabled ? fill : Mix(ButtonBack, Surface, 65);
        button.ForeColor = button.Enabled && Refined && primary ? (dark ? Color.FromArgb(19,26,30) : Color.White) :
            button.Enabled && ((!Refined && (selected || primary)) || dropTarget) ? Accent : Text;
        button.FlatAppearance.BorderColor = Border;
        button.FlatAppearance.MouseOverBackColor = Mix(fill, Accent, dark ? 12 : 8);
        button.FlatAppearance.MouseDownBackColor = Mix(fill, Accent, dark ? 23 : 15);
        button.FlatAppearance.BorderSize = 0;
        if (highContrast)
        {
            button.BackColor = selected && button.Enabled ? SystemColors.Highlight : SystemColors.Control;
            button.ForeColor = !button.Enabled ? SystemColors.GrayText : selected ? SystemColors.HighlightText : SystemColors.ControlText;
            button.FlatAppearance.MouseOverBackColor = button.BackColor;
            button.FlatAppearance.MouseDownBackColor = SystemColors.Highlight;
        }
        MotionState state;
        if (States.TryGetValue(button, out state))
        {
            state.SelectTo = selected || dropTarget ? 1f : 0f;
            Wake(button, state);
        }
        button.Invalidate();
    }

    private static bool IsAccentColor(Color c)
    {
        try
        {
            return c.GetSaturation() > 0.28f && c.GetBrightness() > 0.25f && c.GetBrightness() < 0.93f;
        }
        catch { return false; }
    }

    private static readonly HashSet<TabControl> ChromeHooked = new HashSet<TabControl>();

    private static void AttachTabChrome(TabControl tc)
    {
        if (tc == null || !ChromeHooked.Add(tc)) return;
        Form form = tc.FindForm();
        if (form == null) return;

        Panel top = new Panel();
        Panel left = new Panel();
        Panel right = new Panel();
        Panel bottom = new Panel();
        Panel header = new Panel();
        Panel[] strips = new Panel[] { top, left, right, bottom, header };
        foreach (Panel p in strips)
        {
            p.BackColor = FormBack;
            p.Visible = false;
            form.Controls.Add(p);
            p.BringToFront();
        }

        EventHandler update = delegate
        {
            try
            {
                if (tc.TabCount == 0 || !tc.IsHandleCreated) return;
                Rectangle last = tc.GetTabRect(tc.TabCount - 1);
                int headerH = last.Bottom + 3;
                int lastRight = last.Right + 2;
                Point origin = form.PointToClient(tc.PointToScreen(Point.Empty));
                int x = origin.X, y = origin.Y, w = tc.Width, h = tc.Height;

                top.Bounds = new Rectangle(x + 1, y + headerH - 2, Math.Max(0, w - 2), 3);
                left.Bounds = new Rectangle(x, y + headerH, 3, Math.Max(0, h - headerH));
                right.Bounds = new Rectangle(x + w - 3, y + headerH, 3, Math.Max(0, h - headerH));
                bottom.Bounds = new Rectangle(x, y + h - 3, w, 3);
                header.Bounds = new Rectangle(x + lastRight, y, Math.Max(0, w - lastRight), headerH);
                foreach (Panel p in strips) p.Visible = true;
                foreach (Panel p in strips) p.BringToFront();
            }
            catch { }
        };

        tc.Resize += delegate { update(null, EventArgs.Empty); };
        tc.SelectedIndexChanged += delegate { update(null, EventArgs.Empty); };
        form.Resize += delegate { update(null, EventArgs.Empty); };
        tc.HandleCreated += delegate { update(null, EventArgs.Empty); };
        update(null, EventArgs.Empty);
    }
    private static void TabDraw(object sender, DrawItemEventArgs e)
    {
        TabControl tc = sender as TabControl;
        if (tc == null || e.Index < 0 || (tc is FamilyTabControl && ((FamilyTabControl)tc).SidebarNavigation)) return;
        Rectangle r = tc.GetTabRect(e.Index);
        bool selected = e.Index == tc.SelectedIndex;
        Graphics g = e.Graphics;
        SmoothingMode oldMode = g.SmoothingMode;
        try
        {
            using (SolidBrush bg = new SolidBrush(FormBack))
                g.FillRectangle(bg, r);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle pill = new Rectangle(r.X + 2, r.Y + 3, Math.Max(4, r.Width - 4), Math.Max(4, r.Height - 6));
            if (selected && Refined) LuminousGlass.DrawSelectedTab(g, pill);
            else if (selected)
            {
                GraphicsState oldClip = g.Save();
                g.SetClip(r);
                DrawGlow(g, new RectangleF(pill.X - 10f, pill.Y - 8f, pill.Width + 20f, pill.Height + 16f), Accent, dark ? 55 : 35);
                g.Restore(oldClip);
                using (GraphicsPath path = RoundedPath(pill, 9))
                {
                    using (LinearGradientBrush fill = new LinearGradientBrush(pill,
                        Mix(SurfaceAlt, Accent, dark ? 22 : 12), Mix(Surface, Accent, dark ? 8 : 4), 90f))
                        g.FillPath(fill, path);
                    Rectangle top = new Rectangle(pill.X + 1, pill.Y + 1, Math.Max(2, pill.Width - 2), Math.Max(2, pill.Height / 2));
                    using (LinearGradientBrush hi = new LinearGradientBrush(top, GlassTop, Alpha(GlassTop, 0), 90f))
                    using (GraphicsPath hp = RoundedPath(top, 8))
                        g.FillPath(hi, hp);
                    using (Pen border = new Pen(Alpha(Accent, dark ? 200 : 170), 1.2f))
                        g.DrawPath(border, path);
                }
                int bw = Math.Max(6, pill.Width / 3);
                Rectangle bar = new Rectangle(pill.X + (pill.Width - bw) / 2, pill.Bottom - 2, bw, 2);
                using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(bar.X - 1, bar.Y, bar.Width + 2, bar.Height), Alpha(Accent, 0), Accent, 0f))
                {
                    ColorBlend blend = new ColorBlend();
                    blend.Positions = new float[] { 0f, 0.5f, 1f };
                    blend.Colors = new Color[] { Alpha(Accent, 0), Accent, Alpha(Accent, 0) };
                    lb.InterpolationColors = blend;
                    g.FillRectangle(lb, bar);
                }
            }
            Color fc = selected ? (Refined ? Text : Accent) : SubText;
            TextRenderer.DrawText(g, tc.TabPages[e.Index].Text, tc.Font, r, fc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        catch { }
        finally { g.SmoothingMode = oldMode; }
    }

    private static GraphicsPath RoundedPath(Rectangle r, int radius)
    {
        GraphicsPath path = new GraphicsPath();
        int d = Math.Max(1,Math.Min(radius * 2,Math.Min(r.Width,r.Height)));
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void ApplyRounded(Control c, int radius)
    {
        if (!RoundedHooked.Add(c)) return;
        EventHandler update = delegate
        {
            if (c.Width < 2 || c.Height < 2) return;
            using (GraphicsPath path = RoundedPath(c.ClientRectangle, Math.Min(radius, Math.Min(c.Width, c.Height) / 2)))
                c.Region = new Region(path); // Control.Region releases the previously assigned region.
        };
        update(null, EventArgs.Empty);
        c.Resize += update;
        c.Disposed += delegate { RoundedHooked.Remove(c); };
    }

    private static void CardPaint(object sender, PaintEventArgs e)
    {
        Panel p = (Panel)sender;
        if (p.Width < 8 || p.Height < 8) return;
        Graphics g = e.Graphics;
        MotionState state = States[p];
        float h = state.Hover;
        Rectangle rect = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
        Color top = Refined ? Surface : dark ? Mix(Surface, Color.White, 7) : GlassInner;
        Color bottom = Refined ? Surface : dark ? Mix(Surface, Color.Black, 7) : Mix(Surface, Accent, 2);
        if (!state.OverlayOnly)
            using (LinearGradientBrush fill = new LinearGradientBrush(p.ClientRectangle, top, bottom, 145f))
                g.FillRectangle(fill, e.ClipRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool edgePaint = e.ClipRectangle.Y <= 1 || e.ClipRectangle.X <= 1 ||
            e.ClipRectangle.Right >= p.Width - 1 || e.ClipRectangle.Bottom >= p.Height - 1;
        if (edgePaint) using (GraphicsPath path = RoundedPath(rect, 16))
        {
            using (Pen border = new Pen(Lerp(Border, GlassAccent, h * (Refined ? .08f : .30f)))) g.DrawPath(border, path);
        }
    }

    private static void DrawStripLine(object sender, PaintEventArgs e)
    {
        ToolStrip ts = sender as ToolStrip;
        if (ts == null || !(ts is StatusStrip) || ts.Width < 4) return;
        if (Refined) { using (Pen edge = new Pen(Border)) e.Graphics.DrawLine(edge,0,0,ts.Width,0); return; }
        using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 0, ts.Width, 2), Alpha(Accent, 0), Accent, 0f))
        {
            ColorBlend blend = new ColorBlend(3);
            blend.Colors = new Color[] { Alpha(Accent, 30), Accent, Alpha(Accent, 30) };
            blend.Positions = new float[] { 0f, 0.5f, 1f };
            lb.InterpolationColors = blend;
            e.Graphics.FillRectangle(lb, 0, 0, ts.Width, 1);
        }
    }

    // ───────── 磨砂玻璃 · 光感 · 交互动效引擎 ─────────
    private static Color Alpha(Color c, int a)
    {
        return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B);
    }

    private static Color Lerp(Color a, Color b, float t)
    {
        if (t <= 0f) return a;
        if (t >= 1f) return b;
        return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t),
            (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    private static Color Aurora2
    {
        get { return Refined ? Mix(MenuBack, SubText, 28) : Mix(Accent, dark ? Color.FromArgb(129, 140, 248) : Color.FromArgb(99, 102, 241), 55); }
    }

    private static int ToColorRef(Color c)
    {
        return c.R | (c.G << 8) | (c.B << 16);
    }

    private static void SetDoubleBuffer(Control c)
    {
        try
        {
            System.Reflection.PropertyInfo pi = typeof(Control).GetProperty("DoubleBuffered",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (pi != null) pi.SetValue(c, true, null);
        }
        catch { }
    }

    private static object paintKey;
    private static System.Reflection.PropertyInfo eventsProp;

    // 控件已有产品自绘（如 MaFamily 的 hero/header）时不覆盖其艺术绘制
    private static bool HasForeignPaint(Control c)
    {
        try
        {
            if (paintKey == null)
            {
                System.Reflection.FieldInfo fi = typeof(Control).GetField("EventPaint",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                if (fi != null) paintKey = fi.GetValue(null);
                eventsProp = typeof(System.ComponentModel.Component).GetProperty("Events",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            }
            if (paintKey == null || eventsProp == null) return false;
            System.ComponentModel.EventHandlerList list = eventsProp.GetValue(c, null) as System.ComponentModel.EventHandlerList;
            return list != null && list[paintKey] != null;
        }
        catch { return false; }
    }

    private static Control GlassAncestor(Control c)
    {
        Control p = c == null ? null : c.Parent;
        while (p != null)
        {
            if (CanvasHooked.Contains(p)) return p;
            if (p.BackColor.A == 255) return null;
            p = p.Parent;
        }
        return null;
    }

    private static bool InsideCard(Control c)
    {
        Control p = c == null ? null : c.Parent;
        while (p != null)
        {
            Panel pp = p as Panel;
            if (pp != null && CardHooked.Contains(pp)) return true;
            if (p.BackColor.A == 255) return false;
            p = p.Parent;
        }
        return false;
    }

    private static void HookCanvas(Control c, bool rail)
    {
        if (c == null || CanvasHooked.Contains(c)) return;
        if (HasForeignPaint(c)) return;
        CanvasHooked.Add(c);
        if (rail) RailSet.Add(c);
        SetDoubleBuffer(c);
        LuminousGlass.AttachCanvas(c, rail);
        if (rail) c.Paint += RailPaint; else c.Paint += CanvasPaint;
        c.Resize += delegate { c.Invalidate(); };
        ScrollableControl sc = c as ScrollableControl;
        if (sc != null) sc.Scroll += delegate { c.Invalidate(); };
        c.Disposed += delegate { CanvasHooked.Remove(c); RailSet.Remove(c); };
    }

    private static void DrawCachedBackdrop(Control c, PaintEventArgs e)
    {
        Bitmap cached = GetBackdrop(c);
        if (cached == null) return; // Oversized or failed cache: keep the flat system-painted background.
        Rectangle cr = Rectangle.Intersect(e.ClipRectangle, new Rectangle(0, 0, cached.Width, cached.Height));
        if (cr.Width <= 0 || cr.Height <= 0) return;
        Graphics g = e.Graphics;
        GraphicsState saved = g.Save();
        try
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImage(cached, cr, cr, GraphicsUnit.Pixel);
        }
        finally { g.Restore(saved); }
    }

    private static void CanvasPaint(object sender, PaintEventArgs e)
    {
        Control c = sender as Control;
        if (c == null || Refined) return;
        if (!backdropRendering && CanvasHooked.Contains(c)) { DrawCachedBackdrop(c, e); return; }
        try
        {
            Rectangle r = c.ClientRectangle;
            if (r.Width < 4 || r.Height < 4) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = r.Width, h = r.Height;
            int big = Math.Max(w, h);
            DrawGlow(g, new RectangleF(w - big * .62f, -big * .48f, big * .92f, big * .85f), Accent, dark ? 10 : 22);
            DrawGlow(g, new RectangleF(w - big * .44f, -big * .30f, big * .52f, big * .52f), Color.FromArgb(108, 143, 255), dark ? 4 : 12);
            DrawGlow(g, new RectangleF(-big * .38f, h - big * .40f, big * .82f, big * .64f), Aurora2, dark ? 5 : 9);
            using (LinearGradientBrush sky = new LinearGradientBrush(new Rectangle(0, 0, w, Math.Min(h, 240) + 1),
                Color.FromArgb(dark ? 5 : 100, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                g.FillRectangle(sky, 0, 0, w, Math.Min(h, 240));
            LuminousGlass.PaintStatic(g, c.ClientRectangle, dark);
        }
        catch { }
    }

    // 玻璃侧栏：强调色染色渐变 + 柔光 + 右侧镜面边
    private static void RailPaint(object sender, PaintEventArgs e)
    {
        Control c = sender as Control;
        if (c == null) return;
        if (!backdropRendering && CanvasHooked.Contains(c)) { DrawCachedBackdrop(c, e); return; }
        try
        {
            Rectangle r = c.ClientRectangle;
            if (r.Width < 4 || r.Height < 4) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 0, r.Width, r.Height + 1),
                Mix(MenuBack, Accent, Refined ? 4 : dark ? 8 : 7), Mix(MenuBack, Surface, 34), 110f))
                g.FillRectangle(lb, r);
            // A restrained edge reflection, cached with the rail, never samples the desktop.
            using (var sheen = new LinearGradientBrush(r, Alpha(Color.White,Refined ? (dark ? 6 : 55) : dark ? 15 : 100),Alpha(Color.White,0),70f))
                g.FillRectangle(sheen,r);
            int big = Math.Max(r.Width, 160);
            DrawGlow(g, new RectangleF(-big * 0.5f, -big * 0.55f, big * 1.6f, big * 1.2f), Accent, Refined ? (dark ? 21 : 15) : dark ? 14 : 20);
            DrawGlow(g, new RectangleF(-big * 0.4f, r.Height - big * 0.7f, big * 1.4f, big * 1.1f), Aurora2, dark ? 6 : 10);
            using (Pen sheen = new Pen(Color.FromArgb(dark ? 18 : 150, 255, 255, 255)))
                g.DrawLine(sheen, r.Width - 2, 0, r.Width - 2, r.Height);
        }
        catch { }
    }

    private static void DrawGlow(Graphics g, RectangleF box, Color color, int alpha)
    {
        if (box.Width < 2 || box.Height < 2 || alpha <= 0) return;
        using (GraphicsPath path = new GraphicsPath())
        {
            path.AddEllipse(box);
            using (PathGradientBrush pb = new PathGradientBrush(path))
            {
                pb.CenterColor = Alpha(color, alpha);
                pb.SurroundColors = new Color[] { Alpha(color, 0) };
                pb.FocusScales = new PointF(0.08f, 0.08f);
                g.FillPath(pb, path);
            }
        }
    }

    // 卡片投影是静态的；交互不会触发宿主及子控件重绘。
    private static void HookShadowHost(Control host)
    {
        if (host == null || ShadowHooked.Contains(host)) return;
        ShadowHooked.Add(host);
        host.Paint += ShadowPaint;
        host.Disposed += delegate { ShadowHooked.Remove(host); };
    }

    private static void ShadowPaint(object sender, PaintEventArgs e)
    {
        Control host = (Control)sender;
        if (highContrast) return;
        Graphics g = e.Graphics;
        foreach (Control child in host.Controls)
        {
            Panel card = child as Panel;
            if (card == null || !card.Visible || !CardHooked.Contains(card)) continue;
            Rectangle b = card.Bounds;
            if (b.Width < 8 || b.Height < 8 || !Rectangle.Inflate(b, 7, 7).IntersectsWith(e.ClipRectangle) || b.Contains(e.ClipRectangle)) continue;
            // Draw thin outlines, not six filled paths the size of the entire card.
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = Refined ? 1 : 3; i > 0; --i)
            {
                Rectangle s = Rectangle.Inflate(b, i, i);
                s.Offset(0, 1);
                using (GraphicsPath path = RoundedPath(s, 10 + i))
                using (Pen pen = new Pen(Color.FromArgb((4 - i) * (dark ? 7 : 5), 0, 0, 0)))
                    g.DrawPath(pen, path);
            }
        }
    }

    private static void DirtyShadow(Control host, Rectangle bounds)
    {
        if (!host.IsHandleCreated || bounds.Width <= 0 || bounds.Height <= 0) return;
        // Only on layout changes, never on hover: invalidate the halo, not its card-sized interior.
        using (Region region = new Region(Rectangle.Inflate(bounds, 5, 5)))
        {
            region.Exclude(bounds);
            host.Invalidate(region, false);
        }
    }

    private static void HookCardMotion(Panel card)
    {
        SetDoubleBuffer(card);
        States[card] = new MotionState { OverlayOnly = HasForeignPaint(card) };
        ObserveCardSurface(card);
        Control oldHost = card.Parent;
        Rectangle oldBounds = card.Bounds;
        EventHandler moved = delegate
        {
            if (oldHost != null && !oldHost.IsDisposed) DirtyShadow(oldHost, oldBounds);
            oldHost = card.Parent; oldBounds = card.Bounds;
            if (oldHost != null && !oldHost.IsDisposed && card.Visible)
            {
                HookShadowHost(oldHost);
                DirtyShadow(oldHost, oldBounds);
            }
        };
        card.LocationChanged += moved; card.SizeChanged += moved; card.VisibleChanged += moved; card.ParentChanged += moved;
        card.VisibleChanged += delegate { if (!card.Visible) SetHover(card, false); };
        card.Disposed += delegate { CardHooked.Remove(card); Forget(card); };
    }

    // Shared handlers resolve the *current* card. Moved children retain no closure over a former card.
    private static void ObserveCardSurface(Control c)
    {
        if ((c.Tag as string) == "theme-keep" || c is IThemeAware) return;
        c.MouseEnter -= CardEnter; c.MouseEnter += CardEnter;
        c.MouseLeave -= CardLeave; c.MouseLeave += CardLeave;
        c.ControlAdded -= CardChildAdded; c.ControlAdded += CardChildAdded;
        foreach (Control child in c.Controls) ObserveCardSurface(child);
    }
    private static void CardChildAdded(object sender, ControlEventArgs e) { if (e.Control != null) ObserveCardSurface(e.Control); }
    private static Panel CardFor(Control c)
    {
        for (; c != null; c = c.Parent)
        {
            if (c is IThemeAware || (c.Tag as string) == "theme-keep") return null;
            Panel p = c as Panel;
            if (p != null && CardHooked.Contains(p)) return p;
        }
        return null;
    }
    private static void CardEnter(object sender, EventArgs e) { SetHover(CardFor((Control)sender), true); }
    private static void CardLeave(object sender, EventArgs e)
    {
        Panel card = CardFor((Control)sender);
        if (card != null && (!card.IsHandleCreated || !card.ClientRectangle.Contains(card.PointToClient(Cursor.Position)))) SetHover(card, false);
    }
    private static void SetHover(Control c, bool value)
    {
        MotionState state;
        if (c == null || !States.TryGetValue(c, out state)) return;
        state.HoverTo = c.Enabled && value ? 1f : 0f;
        Wake(c, state);
    }
    private static void ButtonPress(Button b, MotionState state)
    {
        state.PressTo = b.Enabled && (state.KeyHeld || (state.MouseHeld && state.HoverTo != 0f)) ? 1f : 0f;
        // Give even a click shorter than one timer interval immediate visual weight.
        if (state.PressTo > 0 && state.Press < .35f) { state.Press = .35f; b.Invalidate(); }
        Wake(b, state);
    }
    private static void HookButtonMotion(Button b)
    {
        MotionState s = new MotionState();
        s.Select = s.SelectTo = (b.Tag as string) == "theme-selected" ? 1f : 0f;
        States.Add(b, s);
        s.ShowMnemonic = SystemInformation.MenuAccessKeysUnderlined;
        b.ChangeUICues += delegate(object o, UICuesEventArgs e) { if (e.ChangeKeyboard) { s.ShowMnemonic = e.ShowKeyboard; b.Invalidate(); } };
        b.MouseEnter += delegate { SetHover(b, true); ButtonPress(b, s); };
        b.MouseLeave += delegate { SetHover(b, false); ButtonPress(b, s); };
        b.MouseDown += delegate(object o, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !b.Enabled) return;
            s.Pointer = e.Location; s.MouseHeld = true; SetHover(b, true); ButtonPress(b, s);
        };
        b.MouseUp += delegate(object o, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            s.MouseHeld = false; SetHover(b, b.ClientRectangle.Contains(e.Location)); ButtonPress(b, s);
        };
        b.MouseCaptureChanged += delegate { if (!b.Capture) { s.MouseHeld = false; ButtonPress(b, s); } };
        b.MouseMove += delegate(object o, MouseEventArgs e)
        {
            if (s.MouseHeld) { SetHover(b, b.ClientRectangle.Contains(e.Location)); ButtonPress(b, s); }
            if ((b.Tag as string) == "theme-primary" && MotionEnabled && b.Enabled)
            {
                s.LightActive = true;
                s.LightTarget = Math.Max(-b.Width / 2f - 12f, Math.Min(b.Width / 2f + 12f, e.X - b.Width / 2f));
                Wake(b, s);
            }
            if (!MotionEnabled || s.HoverTo == 0f || !b.Enabled || (b.Tag as string) == "theme-nav" || (b.Tag as string) == "theme-selected") return;
            int now = Environment.TickCount;
            if (s.Pointer.X >= 0 && (unchecked((uint)(now - s.LastMove)) < 30 || Math.Abs(s.Pointer.X - e.X) + Math.Abs(s.Pointer.Y - e.Y) < 4)) return;
            Rectangle prev = SpotBounds(b, s);
            s.LastMove = now; s.Pointer = e.Location;
            b.Invalidate(Rectangle.Intersect(b.ClientRectangle, Rectangle.Union(prev, SpotBounds(b, s))), false);
        };
        b.KeyDown += delegate(object o, KeyEventArgs e)
        {
            if (e.KeyData == Keys.Space && !s.KeyHeld) { s.KeyHeld = true; ButtonPress(b, s); }
        };
        b.KeyUp += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Space) { s.KeyHeld = false; ButtonPress(b, s); } };
        // Enter, a mnemonic and an accessibility invocation arrive through the native Click route.
        // Observe only: never synthesize a second Click or mark input handled.
        b.Click += delegate { if (MotionEnabled && !b.IsDisposed && b.Enabled && s.Press < .35f) { s.Press = .55f; Wake(b, s); } };
        b.GotFocus += delegate { b.Invalidate(); };
        b.LostFocus += delegate { s.KeyHeld = s.MouseHeld = false; ButtonPress(b, s); b.Invalidate(); };
        EventHandler reset = delegate
        {
            if (!b.Visible || !b.Enabled)
            {
                s.MouseHeld = s.KeyHeld = false; s.Press = s.PressTo = s.Hover = s.HoverTo = 0f; s.Pointer = new Point(-1, -1);
            }
            StyleButton(b);
        };
        b.EnabledChanged += reset; b.VisibleChanged += reset;
        b.Paint += ButtonPaint;
        b.Disposed += delegate { HoverHooked.Remove(b); Forget(b); };
    }

    private static Rectangle SpotBounds(Button b, MotionState state)
    {
        Point p = state.Pointer.X < 0 ? new Point(b.Width / 2, b.Height / 2) : state.Pointer;
        int radius = Math.Max(24, Math.Min(60, b.Height + 8));
        return new Rectangle(p.X - radius, p.Y - radius, radius * 2, radius * 2);
    }

    private static Bitmap Spot(int level)
    {
        int key = Accent.ToArgb();
        if (spotAccent != key)
        {
            for (int i = 0; i < spotCache.Length; i++)
            {
                if (spotCache[i] != null) spotCache[i].Dispose();
                spotCache[i] = null;
            }
            spotAccent = key;
        }
        if (spotCache[level] == null)
        {
            Bitmap tile = new Bitmap(72, 72, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(tile)) DrawGlow(g, new RectangleF(0, 0, 72, 72), Accent, level * 6);
            spotCache[level] = tile;
        }
        return spotCache[level];
    }

    internal static bool DrawRailItem(FamilyNavButton button, Graphics g)
    {
        MotionState state;
        if(highContrast || !States.TryGetValue(button,out state))return false;
        int width=button.Width,height=button.Height;
        if(width<20 || height<12)return true;
        bool drop=(button.Tag as string)=="theme-drop-target";
        float selected=state.Select, hover=state.Hover, press=state.Press;
        PaintBackdrop(button,g);
        Color ink=!button.Enabled ? SubText : Refined ? Lerp(SubText, Text, Math.Max(selected,hover)) : Lerp(Text,Accent,selected*.76f);
        Color icon=button.Enabled ? Lerp(SubText,Accent,Math.Max(selected,hover)) : SubText;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float amount=Math.Max(Math.Max(selected,press),hover*.5f);
        if(amount>.005f || drop)
        {
            Rectangle rect=new Rectangle(1,1,width-3,height-3);
            int radius=Math.Min(Refined ? 9 : 18,height/2-2);
            var fill=Mix(MenuBack,Accent,drop ? 30 : (Refined ? (dark?10:8) : (dark?16:10))+(int)(press*10+hover*3));
            int alpha=drop?255:(int)(amount*250);
            using(var shape=RoundedPath(rect,radius))
            using(var brush=new LinearGradientBrush(rect,Alpha(Mix(fill,Color.White,Refined ? (dark?2:8) : dark?6:28),alpha),Alpha(fill,alpha),94f))
            using(var edge=new Pen(Alpha(Accent,drop?205:(int)(amount*(Refined?12:55)))))
            {
                g.FillPath(brush,shape);
                g.DrawPath(edge,shape);
                using(var glint=new Pen(Alpha(Color.White,(int)(amount*(Refined ? (dark?16:60) : (dark?55:190))))))
                    g.DrawLine(glint,radius+2,2,width-radius-3,2);
            }
        }
        if(selected>0.01f)
        {
            int length=Math.Max(4,(int)((height-24)*selected));
            using(var p=RoundedPath(new Rectangle(6,(height-length)/2,3,length),1))
            using(var brush=new SolidBrush(Alpha(Accent,(int)(selected*255))))g.FillPath(brush,p);
        }
        int offset=press>.5f?1:0;
        int indent=Math.Min(width < 198 ? 10 : 24,button.Padding.Left);
        if(button.Parent!=null && button.Parent.Tag as string=="theme-rail")indent=0;
        const TextFormatFlags single=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix;
        int glyphWidth=Math.Max(24,FamilyNavButton.IconFont.Height+2);
        int left=indent+glyphWidth+17;
        string label=button.Caption;
        if(label.StartsWith("Ma Software Family")) label="OneRay 睿";
        if(button.Branch)
        {
            int x=width-16,y=height/2;
            using(var pen=new Pen(icon,1.6f))
                g.DrawLines(pen,button.Expanded ? new[]{new Point(x-4,y-2),new Point(x,y+2),new Point(x+4,y-2)} :
                    new[]{new Point(x-2,y-4),new Point(x+2,y),new Point(x-2,y+4)});
        }
        int right = button.Branch ? 25 : 7;
        int need = TextRenderer.MeasureText(g,label,button.Font,Size.Empty,single|TextFormatFlags.NoPadding).Width;
        if(!button.HideGlyph && need <= width-left-right)
            TextRenderer.DrawText(g,button.Glyph,FamilyNavButton.IconFont,new Rectangle(indent+11,offset,glyphWidth,height),icon,
                single|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding);
        else left = 13;
        TextRenderer.DrawText(g,label,button.Font,new Rectangle(left,offset,Math.Max(1,width-left-right),height),ink,
            single|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
        if(button.ShowRailFocus && button.Enabled)
        {
            using(var path=RoundedPath(new Rectangle(2,2,width-5,height-5),10))
            using(var pen=new Pen(Accent,1.4f))g.DrawPath(pen,path);
        }
        return true;
    }


    private static void ButtonPaint(object sender, PaintEventArgs e)
    {
        Button b = sender as Button;
        if (b == null || b.Width < 6 || b.Height < 6) return;
        try
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            string role = b.Tag as string;
            bool sideItem = role == "theme-nav" || role == "theme-selected";
            bool primary = role == "theme-primary";
            MotionState s = States[b];
            float h = b.Enabled ? s.Hover : 0f, press = b.Enabled ? s.Press : 0f, sel = s.Select;
            int inset = press >= .45f ? 1 : 0;
            Rectangle r = new Rectangle(0, 0, b.Width - 1, b.Height - 1);
            bool highlighted = b.Enabled && (sel > .5f || press > .1f);
            if (highContrast)
            {
                // Semantic system pairs remain legible under arbitrary user-defined HC palettes.
                using (SolidBrush fill = new SolidBrush(highlighted ? SystemColors.Highlight : SystemColors.Control)) g.FillRectangle(fill, b.ClientRectangle);
                using (Pen pen = new Pen(b.Enabled ? highlighted ? SystemColors.HighlightText : SystemColors.ControlText : SystemColors.GrayText, h > 0f ? 2f : 1f)) g.DrawRectangle(pen, r);
                if (sel > .5f) using (SolidBrush bar = new SolidBrush(b.Enabled ? SystemColors.HighlightText : SystemColors.GrayText)) g.FillRectangle(bar, 4, 5, 3, Math.Max(1, b.Height - 10));
            }
            else if (Refined && !sideItem) LuminousGlass.DrawCommand(g, b, r, primary, h, press);
            else if (sideItem)
            {
                PaintBackdrop(b, g);
                float a = Math.Max(press, Math.Max(sel, h * 0.56f));
                if (a > 0.01f)
                {
                    Color tint = Mix(MenuBack, Accent, (dark ? 16 : 10) + (int)(h * sel * 5 + press * 12));
                    using (GraphicsPath p = RoundedPath(r, 12))
                    using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 0, b.Width, b.Height + 1),
                        Alpha(Mix(tint, Color.White, dark ? 7 : 35), (int)(248 * a)), Alpha(tint, (int)(205 * a)), 115f))
                        g.FillPath(lb, p);
                    using (GraphicsPath p = RoundedPath(r, 12))
                    using (Pen pen = new Pen(Color.FromArgb((int)((dark ? 62 : 110) * a), dark ? 180 : 255, dark ? 190 : 255, 255)))
                        g.DrawPath(pen, p);
                    if (h > .02f) using (Pen top = new Pen(Alpha(GlassAccent, (int)(100 * h))))
                        g.DrawLine(top, 14, 1, Math.Max(15, b.Width - 15), 1);
                }
                if (sel > 0.01f)
                {
                    bool vertical = b.TextAlign==ContentAlignment.MiddleLeft;
                    int span = vertical ? Math.Min(b.Height-10,Math.Max(12,b.Height/2)) : Math.Max(8,b.Width/3);
                    int thickness = Math.Max(3,(int)Math.Round(g.DpiX/32f));
                    Rectangle indicator = vertical
                        ? new Rectangle(5,(b.Height-span)/2,thickness,span)
                        : new Rectangle((b.Width-span)/2,b.Height-thickness-2,span,thickness);
                    using (GraphicsPath mark=RoundedPath(indicator,thickness/2))
                    using (SolidBrush brush=new SolidBrush(Alpha(Accent,(int)(255*sel))))
                        g.FillPath(brush,mark);
                }
            }
            else
            {
                Color fill = b.BackColor;
                if (fill.A < 255) { PaintBackdrop(b, g); fill = ButtonBack; }
                Color cur = Lerp(fill, Mix(fill, Accent, dark ? 22 : 15), h);
                cur = Lerp(cur, Mix(fill, Accent, dark ? 38 : 26), press);
                Color top = Lerp(Mix(cur, Color.White, dark ? 11 : 58), Mix(cur, Color.Black, dark ? 14 : 7), press);
                using (SolidBrush under = new SolidBrush(cur))
                    g.FillRectangle(under, 0, 0, b.Width, b.Height);
                using (GraphicsPath p = RoundedPath(r, 10))
                using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 0, b.Width, b.Height + 1), top, cur, 115f))
                    g.FillPath(lb, p);
                int level = (int)(h * 10f + .5f);
                if (MotionEnabled && level > 0 && SpotBounds(b, s).IntersectsWith(e.ClipRectangle))
                    g.DrawImage(Spot(level), SpotBounds(b, s));
                using (Pen sheen = new Pen(Color.FromArgb(dark ? 56 : 225, 255, 255, 255)))
                    g.DrawLine(sheen, 11, 1, Math.Max(12, b.Width - 12), 1);
                Color bc = Lerp(Border, GlassAccent, Math.Max(h * .65f, primary ? 0.40f : 0f));
                if (b.Focused && b.Enabled) bc = Lerp(bc, Accent, 0.45f);
                using (GraphicsPath p = RoundedPath(r, 10))
                using (Pen pen = new Pen(bc))
                    g.DrawPath(pen, p);
                if (primary && s.LightActive && h > .01f)
                {
                    float bound = Math.Max(1f, b.Width / 2f + 12f);
                    float normalized = Math.Max(-1f, Math.Min(1f, s.LightX / bound));
                    float intensity = (float)Math.Pow(Math.Abs(normalized), .5f) * h;
                    int edge = normalized >= 0f ? b.Width - 3 : 1;
                    Rectangle beam = new Rectangle(edge - 1, 7, 3, Math.Max(8, b.Height - 14));
                    using (LinearGradientBrush light = new LinearGradientBrush(beam,
                        Alpha(Accent, 0), Alpha(GlassAccent, (int)(195 * intensity)), 90f))
                        g.FillRectangle(light, beam);
                    LuminousGlass.Glow(g, new RectangleF(edge - 19, 2, 36, b.Height - 4), GlassAccent, (int)(24 * intensity));
                }
            }
            Color fc = b.Enabled ? b.ForeColor : SubText;
            if (b.Enabled && sideItem) fc = Refined ? Text : Lerp(Lerp(Text, Accent, h * 0.35f), Accent, sel);
            if (highContrast) fc = !b.Enabled ? SystemColors.GrayText : highlighted ? SystemColors.HighlightText : SystemColors.ControlText;
            Rectangle tr = new Rectangle(b.Padding.Left, b.Padding.Top + inset,
                Math.Max(1, b.Width - b.Padding.Horizontal), Math.Max(1, b.Height - b.Padding.Vertical));
            if (sideItem && b.TextAlign==ContentAlignment.MiddleLeft) { tr.X += 10; tr.Width = Math.Max(1, tr.Width - 14); }
            if (b.Image != null)
            {
                Size isz = b.Image.Size;
                int ia = (int)b.ImageAlign;
                int ix;
                if (string.IsNullOrEmpty(b.Text) || (ia & 0x222) != 0) ix = (b.Width - isz.Width) / 2;
                else if ((ia & 0x444) != 0) ix = tr.Right - isz.Width - 4;
                else ix = tr.X + 4;
                int iy = (b.Height - isz.Height) / 2 + inset;
                if (b.Enabled) g.DrawImage(b.Image, ix, iy, isz.Width, isz.Height);
                else ControlPaint.DrawImageDisabled(g, b.Image, ix, iy, Color.Transparent);
                if (b.TextImageRelation == TextImageRelation.ImageBeforeText && (ia & 0x111) != 0)
                {
                    int right = tr.Right;
                    int nx = ix + isz.Width + 6;
                    tr.X = nx;
                    tr.Width = Math.Max(1, right - nx);
                }
            }
            if (!string.IsNullOrEmpty(b.Text))
            {
                TextFormatFlags flags = AlignFlags(b.TextAlign);
                flags |= b.AutoEllipsis ? (TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine) : TextFormatFlags.WordBreak;
                if (!b.UseMnemonic) flags |= TextFormatFlags.NoPrefix; else if (!s.ShowMnemonic) flags |= TextFormatFlags.HidePrefix;
                string caption = b.Text;
                if (sideItem && caption.TrimStart().StartsWith("Ma Software Family") && TextRenderer.MeasureText(caption,b.Font).Width>tr.Width)
                    caption="  OneRay 睿";
                TextRenderer.DrawText(g, caption, b.Font, tr, fc, flags);
            }
            if (b.Focused && b.Enabled && b.Width > 12 && b.Height > 12)
            {
                // Edge-only focus cue for regular, primary and nav buttons. No overlay on the caption.
                using (Pen ring = new Pen(highContrast || (Refined && primary) ? fc : Accent))
                {
                    if (highContrast) ring.DashStyle = DashStyle.Dot;
                    Rectangle cue = new Rectangle(2,2,b.Width-5,b.Height-5);
                    using (GraphicsPath focus=RoundedPath(cue, Math.Min(sideItem?10:7,Math.Min(cue.Width,cue.Height)/2)))
                        g.DrawPath(ring,focus);
                }
            }
        }
        catch { }
    }

    // Sample only our own off-screen canvas. Never call a parent's paint handler.
    private static void PaintBackdrop(Control c, Graphics g)
    {
        Control canvas = GlassAncestor(c);
        Control solid = c.Parent;
        while (solid != null && solid.BackColor.A != 255) solid = solid.Parent;
        Color fallback = solid == null ? FormBack : solid.BackColor;
        if (SystemInformation.HighContrast) {
            PaintSurface(g, c.ClientRectangle, SystemColors.Control, null, Point.Empty);
            return;
        }
        Point origin = Point.Empty;
        if (canvas != null) {
            for (Control item=c; item!=null && item!=canvas; item=item.Parent)
                origin.Offset(item.Left,item.Top);
        }
        PaintSurface(g, c.ClientRectangle, fallback, canvas==null?null:GetBackdrop(canvas), origin);
    }

    internal static void PaintSurface(Graphics g, Rectangle area, Color fallback, Bitmap canvas, Point origin)
    {
        if (area.Width<=0 || area.Height<=0) return;
        using (var brush=new SolidBrush(fallback)) g.FillRectangle(brush,area);
        if (canvas==null) return;
        Rectangle visible=Rectangle.Intersect(area,new Rectangle(-origin.X,-origin.Y,canvas.Width,canvas.Height));
        if (visible.Width<=0 || visible.Height<=0) return;
        GraphicsState state=g.Save();
        try {
            g.SetClip(visible,CombineMode.Intersect);
            g.DrawImageUnscaled(canvas,-origin.X,-origin.Y);
        } finally { g.Restore(state); }
    }

    // 背景位图缓存：同尺寸、同主题下只渲染一次极光/侧栏背景
    private static Bitmap GetBackdrop(Control host)
    {
        try
        {
            int w = host.ClientSize.Width, h = host.ClientSize.Height;
            if (w < 1 || h < 1 || (long)w * h > 16000000L) return null;
            string key = w + "x" + h + (dark ? "d" : "l") + Accent.ToArgb() + "/" + host.BackColor.ToArgb();
            Bitmap bmp;
            string k;
            bool known = BackdropCache.TryGetValue(host, out bmp);
            if (known && BackdropKey.TryGetValue(host, out k) && k == key && bmp != null) return bmp;
            if (bmp != null) bmp.Dispose();
            bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics bg = Graphics.FromImage(bmp))
            {
                Rectangle hr = new Rectangle(0, 0, w, h);
                using (SolidBrush sb = new SolidBrush(host.BackColor.A == 255 ? host.BackColor : FormBack))
                    bg.FillRectangle(sb, hr);
                PaintEventArgs pe = new PaintEventArgs(bg, hr);
                backdropRendering = true;
                try { if (RailSet.Contains(host)) RailPaint(host, pe); else CanvasPaint(host, pe); }
                finally { backdropRendering = false; }
            }
            BackdropCache[host] = bmp;
            BackdropKey[host] = key;
            if (!known)
            {
                host.Disposed += delegate
                {
                    Bitmap old;
                    if (BackdropCache.TryGetValue(host, out old) && old != null) old.Dispose();
                    BackdropCache.Remove(host);
                    BackdropKey.Remove(host);
                };
            }
            return bmp;
        }
        catch { return null; }
    }

    private static TextFormatFlags AlignFlags(ContentAlignment a)
    {
        int v = (int)a;
        TextFormatFlags f = TextFormatFlags.Left;
        if ((v & 0x444) != 0) f = TextFormatFlags.Right;
        else if ((v & 0x222) != 0) f = TextFormatFlags.HorizontalCenter;
        if ((v & 0x700) != 0) f |= TextFormatFlags.Bottom;
        else if ((v & 0x070) != 0) f |= TextFormatFlags.VerticalCenter;
        return f;
    }

    private static void Forget(Control c)
    {
        States.Remove(c); Active.Remove(c);
        if (Active.Count == 0 && animator != null) animator.Stop();
    }

    private static void Wake(Control c, MotionState s)
    {
        if (c.IsDisposed) return;
        if (s.Settled) { Active.Remove(c); return; }
        if (!MotionEnabled || !c.IsHandleCreated || !c.Visible)
        {
            s.Hover = s.HoverTo; s.Press = s.PressTo; s.Select = s.SelectTo;
            Active.Remove(c); Repaint(c); return;
        }
        Active.Add(c);
        if (animator == null)
        {
            animator = new Timer { Interval = 20 };
            animator.Tick += delegate { Animate(); };
        }
        if (!animator.Enabled) { lastFrame = Environment.TickCount; animator.Start(); }
    }
    private static float Approach(float value, float target, float distance)
    {
        return value < target ? Math.Min(target, value + distance) : Math.Max(target, value - distance);
    }
    private static void Animate()
    {
        int now = Environment.TickCount;
        float dt = Math.Min(250u, unchecked((uint)(now - lastFrame)));
        lastFrame = now;
        animScratch.Clear(); animScratch.AddRange(Active);
        foreach (Control c in animScratch)
        {
            MotionState s;
            if (!States.TryGetValue(c, out s) || c.IsDisposed) { Active.Remove(c); continue; }
            float ms = MotionEnabled && c.Visible && c.IsHandleCreated ? dt : 250f;
            s.Hover = Approach(s.Hover, s.HoverTo, ms / 145f);
            s.Press = Approach(s.Press, s.PressTo, ms / (s.PressTo > s.Press ? 90f : 160f));
            s.Select = Approach(s.Select, s.SelectTo, ms / 180f);
            Button edgeButton = c as Button;
            if (edgeButton != null && s.LightActive)
            {
                if ((edgeButton.Tag as string) != "theme-primary" || !MotionEnabled)
                {
                    s.LightActive = false; s.LightX = s.LightTarget = s.LightVelocity = 0f;
                }
                else
                {
                    // MicroKit Cursor Edge Glow: spring frequency 3.4, damping .78, capped 32 ms delta.
                    float seconds = Math.Min(dt / 1000f, .032f);
                    float omega = (float)(2 * Math.PI * 3.4);
                    s.LightVelocity += (omega * omega * (s.LightTarget - s.LightX) - 2f * .78f * omega * s.LightVelocity) * seconds;
                    s.LightX += s.LightVelocity * seconds;
                }
            }
            if (s.Settled) Active.Remove(c);
            Repaint(c);
        }
        animScratch.Clear();
        if (Active.Count == 0 && animator != null) animator.Stop();
    }
    private static void Repaint(Control c)
    {
        Panel card = c as Panel;
        if (card == null) { c.Invalidate(false); return; }
        // Hover changes the entire rounded outline, independently of the pointer patch.
        if (!card.IsHandleCreated || !card.Visible) return;
        Rectangle inner = Rectangle.Inflate(card.ClientRectangle, -2, -2);
        using (Region rim = new Region(card.ClientRectangle))
        {
            if (inner.Width > 32 && inner.Height > 32)
                using (GraphicsPath path = RoundedPath(inner, 14)) rim.Exclude(path);
            card.Invalidate(rim, false);
        }
    }

    public static ToolStripMenuItem CreateMenu()
    {
        ToolStripMenuItem root = new ToolStripMenuItem("界面主题");
        ToolStripMenuItem sys = new ToolStripMenuItem("跟随系统");
        sys.Tag = "theme:system";
        sys.Click += delegate { SetMode("system"); };
        root.DropDownItems.Add(sys);
        ToolStripMenuItem light = new ToolStripMenuItem("浅色");
        light.Tag = "theme:light";
        light.Click += delegate { SetMode("light"); };
        root.DropDownItems.Add(light);
        ToolStripMenuItem darkItem = new ToolStripMenuItem("深色");
        darkItem.Tag = "theme:dark";
        darkItem.Click += delegate { SetMode("dark"); };
        root.DropDownItems.Add(darkItem);
        root.DropDownOpening += delegate { UpdateMenuChecks(root); };
        UpdateMenuChecks(root);
        return root;
    }

    private static void UpdateMenuChecks(ToolStripMenuItem root)
    {
        foreach (ToolStripItem it in root.DropDownItems)
        {
            ToolStripMenuItem mi = it as ToolStripMenuItem;
            if (mi != null && mi.Tag is string)
            {
                string t = (string)mi.Tag;
                mi.Checked = t == "theme:" + mode;
            }
        }
    }

    public static void RefreshMenus()
    {
        foreach (Form f in Application.OpenForms)
        {
            if (f == null || f.MainMenuStrip == null) continue;
            foreach (ToolStripItem it in f.MainMenuStrip.Items) RefreshMenuItems(it);
        }
    }

    private static void RefreshMenuItems(ToolStripItem item)
    {
        ToolStripMenuItem mi = item as ToolStripMenuItem;
        if (mi == null || !mi.HasDropDownItems) return;
        if (mi.Text == "界面主题") UpdateMenuChecks(mi);
        foreach (ToolStripItem d in mi.DropDownItems) RefreshMenuItems(d);
    }

    private static void TryDarkTitleBar(Form form)
    {
        try
        {
            try
            {
                int ex = GetWindowLong(form.Handle, -20);
                ex &= ~(0x100 | 0x200); // WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE
                SetWindowLong(form.Handle, -20, ex);
                SetWindowPos(form.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0027);
            }
            catch { }            int val = dark ? 1 : 0;
            DwmSetWindowAttribute(form.Handle, 20, ref val, Marshal.SizeOf(typeof(int)));
            int border = ToColorRef(Mix(Border, Accent, 35));
            DwmSetWindowAttribute(form.Handle, 34, ref border, Marshal.SizeOf(typeof(int)));
            int corner = 2;
            DwmSetWindowAttribute(form.Handle, 33, ref corner, Marshal.SizeOf(typeof(int)));
            int backdrop = 2;
            DwmSetWindowAttribute(form.Handle, 38, ref backdrop, Marshal.SizeOf(typeof(int)));
            int caption = ToColorRef(FormBack);
            DwmSetWindowAttribute(form.Handle, 35, ref caption, Marshal.SizeOf(typeof(int)));
            int captionText = ToColorRef(Text);
            DwmSetWindowAttribute(form.Handle, 36, ref captionText, Marshal.SizeOf(typeof(int)));
        }
        catch { }
    }



    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    public static void RemoveNativeEdges(Control c)
    {
        try
        {
            if (c == null || !c.IsHandleCreated) return;
            int ex = GetWindowLong(c.Handle, -20);
            if((ex & 0x200)==0 && (GetWindowLong(c.Handle,-16)&0x00800000)==0)return;
            ex &= ~0x200; // WS_EX_CLIENTEDGE
            SetWindowLong(c.Handle, -20, ex);
            int style = GetWindowLong(c.Handle, -16);
            style &= ~0x00800000; // WS_BORDER
            SetWindowLong(c.Handle, -16, style);
            SetWindowPos(c.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0027); // NOMOVE|NOSIZE|NOZORDER|FRAMECHANGED
        }
        catch { }
    }
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string subAppName, string subIdList);

    // Keep the standard splitter width, drag behaviour and min/max panel sizes.
    private static void AttachGrip(SplitContainer split)
    {
        if (!NativeHooked.Add(split)) return;
        bool over=false;
        Action<bool> highlight=delegate(bool value) {
            if (value==over) return;
            over=value;
            if(!split.IsDisposed) split.Invalidate(split.SplitterRectangle);
        };
        split.MouseMove+=delegate(object o,MouseEventArgs e) {highlight(split.SplitterRectangle.Contains(e.Location));};
        split.MouseLeave+=delegate {highlight(false);};
        split.MouseCaptureChanged+=delegate {highlight(false);};
        split.Paint+=delegate(object o,PaintEventArgs e) {
            if (split.IsSplitterFixed || split.Panel1Collapsed || split.Panel2Collapsed || highContrast) return;
            Rectangle r=split.SplitterRectangle;
            if(!r.IntersectsWith(e.ClipRectangle))return;
            bool vertical=split.Orientation==Orientation.Vertical;
            int thickness=Math.Min(4,(vertical?r.Width:r.Height)-2);
            int length=Math.Min((vertical?r.Height:r.Width)/3,(int)(e.Graphics.DpiX*.45f));
            if(thickness<2 || length<6)return;
            Rectangle grip=new Rectangle(r.X+(r.Width-(vertical?thickness:length))/2,
                r.Y+(r.Height-(vertical?length:thickness))/2,vertical?thickness:length,vertical?length:thickness);
            using(GraphicsPath p=RoundedPath(grip,thickness/2))
            using(Brush b=new SolidBrush(over || split.Focused ? Accent : Mix(Surface,Text,45)))
            {
                var state=e.Graphics.Save();
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                e.Graphics.FillPath(b,p);
                e.Graphics.Restore(state);
            }
        };
        split.Disposed+=delegate {NativeHooked.Remove(split);};
    }


    // Keep the native scroll model, hit testing, accessibility and capture. Only
    // paint the non-client rectangles reported by USER32, including RTL layouts.
    private sealed class ScrollChrome : NativeWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct BarInfo
        {
            internal int Size;
            internal Bounds Area;
            internal int Arrow, Start, End, Reserved;
            internal int Bar, First, Before, Thumb, After, Last;
        }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Bounds rect);
        [DllImport("user32.dll")] private static extern bool GetScrollBarInfo(IntPtr hwnd, int id, ref BarInfo info);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int Style(IntPtr hwnd,int index);
        private readonly Control owner;
        private bool painting;
        private int over;
        private static readonly int BarSize=Marshal.SizeOf(typeof(BarInfo));
        private bool printing;
        internal ScrollChrome(Control c)
        {
            owner=c;
            c.HandleCreated += Attach;
            c.HandleDestroyed += Detach;
            if (c.IsHandleCreated) Attach(c,EventArgs.Empty);
        }
        private void Attach(object sender,EventArgs e)
        {
            if (Handle==IntPtr.Zero) AssignHandle(owner.Handle);
        }
        private void Detach(object sender,EventArgs e)
        {
            if (Handle!=IntPtr.Zero) ReleaseHandle();
        }
        protected override void WndProc(ref Message m)
        {
            bool print=m.Msg==0x317;
            bool nested=printing;
            if(print) printing=true;
            try { base.WndProc(ref m); } finally { printing=nested; }
            if (nested || painting || highContrast || Handle==IntPtr.Zero || owner.IsDisposed) return;
            switch(m.Msg)
            {
                case 0xA0: over=m.WParam.ToInt32(); break; // WM_NCMOUSEMOVE
                case 0x2A2: case 0x215: case 0xA2: over=0; break;
                case 0x200: if(over==0)return; over=0; break;
                case 0x85: case 0xF: case 0x115: case 0x114: case 0x20A:
                case 0x20E: case 0xA1: case 0x5: case 0x317: break;
                default: return;
            }
            int flags=Style(Handle,-16)&0x300000;
            if(flags==0)return;
            if(print && (m.LParam.ToInt64()&2)==0)return;
            IntPtr hwnd=Handle, dc=print ? m.WParam : GetWindowDC(hwnd);
            if(dc==IntPtr.Zero)return;
            painting=true;
            try
            {
                Bounds rect;
                if(!GetWindowRect(hwnd,out rect))return;
                using(Graphics g=Graphics.FromHdc(dc))
                {
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    Color back=owner.Name=="familySidebarNav" ? MenuBack :
                        owner is TextBoxBase || owner is ListView || owner is TreeView ? InputBack : Surface;
                    Rectangle v=Rectangle.Empty,h=Rectangle.Empty;
                    if((flags&0x200000)!=0)v=DrawBar(g,rect,true,back);
                    if((flags&0x100000)!=0)h=DrawBar(g,rect,false,back);
                    if(!v.IsEmpty && !h.IsEmpty)
                        using(var b=new SolidBrush(back))g.FillRectangle(b,v.X,h.Y,v.Width,h.Height);
                }
            }
            catch(ExternalException) { } // A native window can disappear during a theme change.
            finally {painting=false;if(!print)ReleaseDC(hwnd,dc);}
        }
        private Rectangle DrawBar(Graphics g,Bounds win,bool vertical,Color back)
        {
            BarInfo info=new BarInfo { Size=BarSize };
            if(!GetScrollBarInfo(Handle,vertical?-5:-6,ref info) || (info.Bar&0x8000)!=0)return Rectangle.Empty;
            Rectangle r=Rectangle.FromLTRB(info.Area.Left-win.Left,info.Area.Top-win.Top,info.Area.Right-win.Left,info.Area.Bottom-win.Top);
            int size=vertical?r.Width:r.Height, length=vertical?r.Height:r.Width;
            if(size<4 || length<4 || r.X<0 || r.Y<0 || r.Right>owner.Width || r.Bottom>owner.Height)return Rectangle.Empty;
            using(var b=new SolidBrush(back))g.FillRectangle(b,r);
            int mid=size/2, a=Math.Min(info.Arrow,length/2);
            bool hot=over==(vertical?7:6);
            int w=Math.Max(3,size*(hot?4:3)/10);
            int start=Math.Max(a,info.Start), end=Math.Min(length-a,info.End);
            if(end-start>=2 && (info.Thumb&0x8001)==0)
            {
                Rectangle thumb=vertical?new Rectangle(r.X+(size-w)/2,r.Y+start,w,end-start):
                    new Rectangle(r.X+start,r.Y+(size-w)/2,end-start,w);
                Color ink=hot ? Mix(SubText,Accent,65) : Mix(back,Text,52);
                using(var p=RoundedPath(thumb,Math.Min(w,end-start)/2))
                using(var b=new SolidBrush(ink))g.FillPath(b,p);
            }
            if(a>=8)
            using(var pen=new Pen(Mix(back,Text,52),Math.Max(1f,size/16f)))
            {
                pen.StartCap=pen.EndCap=LineCap.Round;
                int d=Math.Max(2,size/7);
                for(int i=-1;i<=1;i+=2)
                {
                    int at=i<0?a/2:length-a/2;
                    int x=r.X+(vertical?mid:at),y=r.Y+(vertical?at:mid);
                    g.DrawLines(pen,vertical?new[]{new Point(x-d,y-i*d/2),new Point(x,y+i*d/2),new Point(x+d,y-i*d/2)}:
                        new[]{new Point(x-i*d/2,y-d),new Point(x+i*d/2,y),new Point(x-i*d/2,y+d)});
                }
            }
            return r;
        }
    }

    private static readonly Dictionary<Control,BorderStyle> ListBorders = new Dictionary<Control,BorderStyle>();
    private static void ApplyListBorder(Control c)
    {
        var list = c as ListView;
        var tree = c as TreeView;
        BorderStyle current = list != null ? list.BorderStyle : tree.BorderStyle;
        BorderStyle target;
        if (highContrast)
        {
            if (!ListBorders.TryGetValue(c, out target)) return;
            ListBorders.Remove(c);
        }
        else
        {
            if (current == BorderStyle.None) return;
            ListBorders[c] = current;
            target = BorderStyle.None;
        }
        if (list != null) list.BorderStyle = target;
        else tree.BorderStyle = target;
    }

    private static readonly Dictionary<Control,int> NativeModes=new Dictionary<Control,int>();
    internal static void ThemeNative(Control c)
    {
        if (NativeHooked.Add(c))
        {
            if (!(c is ComboBox) && !(c is NumericUpDown) && !(c is TabControl)) new ScrollChrome(c);
            c.HandleDestroyed += delegate { NativeModes.Remove(c); };
            c.HandleCreated += delegate { ApplyNativeTheme(c); if(c is TabControl) RemoveNativeEdges(c); };
            c.Disposed += delegate { ListBorders.Remove(c); NativeModes.Remove(c); NativeHooked.Remove(c); if(c is TabControl) TabHooked.Remove((TabControl)c); };
        }
        ApplyNativeTheme(c);
    }


    private static void ApplyNativeTheme(Control c)
    {
        try
        {
            if (c == null || !c.IsHandleCreated) return;
            int modeCode=highContrast ? 2 : dark ? 1 : 0;
            int previous;
            if(NativeModes.TryGetValue(c,out previous) && previous==modeCode)return;
            NativeModes[c]=modeCode;
            SetWindowTheme(c.Handle,modeCode==2?null:dark ? "DarkMode_Explorer" : "Explorer", null);
            ListView lv = c as ListView;
            if (lv != null && !(lv.OwnerDraw && lv is IThemeAware)) ListHeaderTheme.Apply(lv, dark);
        }
        catch { }
    }

    // ListView 的列标题是独立子窗口，需要单独设深色主题，并在自绘阶段改文字颜色。
    private sealed class ListHeaderTheme : NativeWindow
    {
        private static readonly Dictionary<ListView, ListHeaderTheme> Hooks = new Dictionary<ListView, ListHeaderTheme>();
        private IntPtr header;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, IntPtr lp);
        [DllImport("gdi32.dll")]
        private static extern int SetTextColor(IntPtr hdc, int color);
        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr hWnd, IntPtr rect, bool erase);

        [StructLayout(LayoutKind.Sequential)]
        private struct NMHDR { public IntPtr hwndFrom; public IntPtr idFrom; public int code; }
        [StructLayout(LayoutKind.Sequential)]
        private struct NMCUSTOMDRAW { public NMHDR hdr; public int dwDrawStage; public IntPtr hdc; }

        internal static void Apply(ListView lv, bool isDark)
        {
            IntPtr h = SendMessage(lv.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero);
            if (h == IntPtr.Zero) return;
            SetWindowTheme(h, isDark ? "DarkMode_ItemsView" : "ItemsView", null);
            ListHeaderTheme hook;
            if (!Hooks.TryGetValue(lv, out hook) || hook.Handle != lv.Handle)
            {
                if (hook != null) hook.ReleaseHandle();
                hook = new ListHeaderTheme();
                hook.AssignHandle(lv.Handle);
                Hooks[lv] = hook;
                lv.HandleDestroyed += delegate { ListHeaderTheme x; if (Hooks.TryGetValue(lv, out x)) { x.ReleaseHandle(); Hooks.Remove(lv); } };
            }
            hook.header = h;
            InvalidateRect(h, IntPtr.Zero, true);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x004E /* WM_NOTIFY */ && m.LParam != IntPtr.Zero)
            {
                NMHDR nh = (NMHDR)Marshal.PtrToStructure(m.LParam, typeof(NMHDR));
                if (nh.hwndFrom == header && nh.code == -12 /* NM_CUSTOMDRAW */)
                {
                    NMCUSTOMDRAW cd = (NMCUSTOMDRAW)Marshal.PtrToStructure(m.LParam, typeof(NMCUSTOMDRAW));
                    if (cd.dwDrawStage == 0x1 /* CDDS_PREPAINT */) { m.Result = (IntPtr)0x20; return; }
                    if (cd.dwDrawStage == 0x10001 /* CDDS_ITEMPREPAINT */)
                    {
                        Color t = ThemeManager.Text;
                        SetTextColor(cd.hdc, t.R | (t.G << 8) | (t.B << 16));
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }
            }
            base.WndProc(ref m);
        }
    }
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private class DSHStripRenderer : ToolStripProfessionalRenderer
    {
        public DSHStripRenderer() : base(new ThemeColorTable()) { RoundedEdges = false; }

        protected override void InitializeItem(ToolStripItem item)
        {
            base.InitializeItem(item);
            if (!(item is ToolStripMenuItem) || !(item.Owner is ToolStripDropDownMenu) || !item.AutoSize) return;
            // A minimum inset, not a fixed row height or width. WinForms still measures
            // translated captions, shortcuts, icons and the cascade-arrow column together.
            Padding p = item.Padding;
            int v = Math.Max(4, item.Font.Height / 3);
            if (p.Top < v || p.Bottom < v)
                item.Padding = new Padding(p.Left, Math.Max(p.Top, v), p.Right, Math.Max(p.Bottom, v));
        }

        private static Rectangle CenterInRow(ToolStripItem item, Rectangle r)
        {
            r.Y = Math.Max(0, (item.Height - r.Height) / 2);
            return r;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item is ToolStripMenuItem)
            {
                if (e.Item.Owner is ToolStripDropDownMenu) e.TextRectangle = CenterInRow(e.Item, e.TextRectangle);
                e.TextColor = highContrast ? (!e.Item.Enabled ? SystemColors.GrayText :
                    e.Item.Selected || e.Item.Pressed ? SystemColors.HighlightText : SystemColors.MenuText)
                    : !e.Item.Enabled ? SubText : Text;
            }
            // Preserve the framework's mnemonic flags and left/right shortcut alignment.
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (e.Item != null && e.Item.Owner is ToolStripDropDownMenu)
            {
                e.ArrowRectangle = CenterInRow(e.Item, e.ArrowRectangle);
                e.ArrowColor = e.Item.Enabled && e.Item.Selected ? Accent : SubText;
            }
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Item.Owner is ToolStripDropDownMenu && e.Item is ToolStripMenuItem)
                e = new ToolStripItemImageRenderEventArgs(e.Graphics, e.Item, e.Image, CenterInRow(e.Item, e.ImageRectangle));
            base.OnRenderItemImage(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            ToolStripMenuItem mi = e.Item as ToolStripMenuItem;
            if (mi == null || !(mi.Owner is ToolStripDropDownMenu) || mi.Image != null)
            {
                base.OnRenderItemCheck(e);
                return;
            }
            // Use WinForms' allocated check column, also when it is on the right (RTL).
            Rectangle r = CenterInRow(mi, e.ImageRectangle);
            if (r.Width < 5 || r.Height < 5) return;
            Color ink = mi.Enabled ? Accent : SubText;
            using (SolidBrush b = new SolidBrush(Mix(Surface, ink, dark ? 25 : 13))) e.Graphics.FillRectangle(b, r);
            using (Pen pen = new Pen(ink, Math.Max(1.5f, r.Height / 8f)))
            {
                int y = r.Y + r.Height / 2;
                if (mi.CheckState == CheckState.Indeterminate) e.Graphics.DrawLine(pen, r.X + r.Width / 4, y, r.Right - r.Width / 4, y);
                else
                {
                    int x = r.X + r.Width * 2 / 5, tip = r.Y + r.Height * 2 / 3;
                    e.Graphics.DrawLine(pen, r.X + r.Width / 5, y, x, tip);
                    e.Graphics.DrawLine(pen, x, tip, r.Right - r.Width / 5, r.Y + r.Height / 3);
                }
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (!(e.ToolStrip is ToolStripDropDown) || e.ToolStrip.Width < 2 || e.ToolStrip.Height < 2) return;
            using (Pen line = new Pen(Border)) e.Graphics.DrawRectangle(line, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            if (e.Vertical || !(e.Item.Owner is ToolStripDropDownMenu)) { base.OnRenderSeparator(e); return; }
            int inset = Math.Max(5, e.Item.Font.Height / 2), y = e.Item.Height / 2;
            if (e.Item.Width > inset * 2)
                using (Pen pen = new Pen(Border)) e.Graphics.DrawLine(pen, inset, y, e.Item.Width - inset, y);
        }

        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (!FamilyCommandMotion.Paint(e)) base.OnRenderDropDownButtonBackground(e);
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (FamilyCommandMotion.Paint(e)) return;
            if (!(e.Item is ToolStripButton) && !(e.Item is ToolStripDropDownButton)) return;
            bool active = e.Item.Selected || e.Item.Pressed;
            if (!active) return;
            Rectangle r = new Rectangle(1, 1, e.Item.Width - 2, e.Item.Height - 2);
            using (GraphicsPath path = RoundedPath(r, 6))
            using (SolidBrush fill = new SolidBrush(SurfaceAlt))
                e.Graphics.FillPath(fill, path);
            using (GraphicsPath path = RoundedPath(r, 6))
            using (Pen border = new Pen(Accent, 1))
                e.Graphics.DrawPath(border, path);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled || (!e.Item.Selected && !e.Item.Pressed)) return;
            Rectangle r = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
            if (r.Width < 6 || r.Height < 6) return;
            if (highContrast)
            {
                e.Graphics.FillRectangle(SystemBrushes.Highlight,r);
                return;
            }
            var state=e.Graphics.Save();
            try
            {
                e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                int radius=Math.Min(12,Math.Min(r.Width,r.Height)/3);
                Color tone=Mix(SurfaceAlt,Accent,Refined ? (e.Item.Pressed ? 13 : 7) : e.Item.Pressed ? 24 : dark ? 18 : 10);
                using (var shape=RoundedPath(r,radius))
                using (var fill=new LinearGradientBrush(r,Mix(tone,Color.White,dark ? 5 : 24),tone,96f))
                using (var rim=new Pen(Alpha(Accent,Refined ? 23 : dark ? 70 : 54)))
                {
                    e.Graphics.FillPath(fill,shape);
                    e.Graphics.DrawPath(rim,shape);
                }
            }
            finally { e.Graphics.Restore(state); }
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown)
            {
                Rectangle area=e.ToolStrip.ClientRectangle;
                if (area.Width<2 || area.Height<2) return;
                if (highContrast) e.Graphics.FillRectangle(SystemBrushes.Menu,e.AffectedBounds);
                else using (var glass=new LinearGradientBrush(area,Mix(Surface,Color.White,dark ? 4 : 28),Mix(Surface,GlassAccent,4),108f))
                    e.Graphics.FillRectangle(glass,e.AffectedBounds);
                return;
            }
            if (highContrast) { e.Graphics.FillRectangle(SystemBrushes.Menu,e.AffectedBounds); return; }
            Rectangle r = new Rectangle(Point.Empty, e.ToolStrip.Size);
            if (r.Width < 2 || r.Height < 2) return;
            using (LinearGradientBrush lb = new LinearGradientBrush(new Rectangle(0, 0, r.Width, r.Height + 1),
                Mix(MenuBack, Color.White, dark ? 4 : 55), MenuBack, 90f))
                e.Graphics.FillRectangle(lb, r);
        }
    }
    private class ThemeColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return MenuBack; } }
        public override Color MenuBorder { get { return Border; } }
        public override Color MenuItemBorder { get { return Border; } }
        public override Color MenuItemSelected { get { return SurfaceAlt; } }
        public override Color MenuItemSelectedGradientBegin { get { return SurfaceAlt; } }
        public override Color MenuItemSelectedGradientEnd { get { return SurfaceAlt; } }
        public override Color ImageMarginGradientBegin { get { return MenuBack; } }
        public override Color ImageMarginGradientMiddle { get { return MenuBack; } }
        public override Color ImageMarginGradientEnd { get { return MenuBack; } }
        public override Color ToolStripGradientBegin { get { return MenuBack; } }
        public override Color ToolStripGradientMiddle { get { return MenuBack; } }
        public override Color ToolStripGradientEnd { get { return MenuBack; } }
        public override Color StatusStripGradientBegin { get { return MenuBack; } }
        public override Color StatusStripGradientEnd { get { return MenuBack; } }
        public override Color ButtonSelectedHighlight { get { return SurfaceAlt; } }
        public override Color ButtonSelectedBorder { get { return Border; } }
    }
}

public static class CrashGuard
{
    private static bool installed;
    public static Action<string, Exception> ExtraSink;

    public static void Install(string app)
    {
        if (installed) return;
        installed = true;
        try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); } catch { }
        Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
        {
            Report(app, e.Exception, true);
        };
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
        {
            Report(app, e.ExceptionObject as Exception, false);
        };
    }

    private static void Report(string app, Exception ex, bool canContinue)
    {
        string logPath = "";
        try
        {
            string dir = Standalone.Home;
            Directory.CreateDirectory(dir);
            logPath = Path.Combine(dir, "crash-" + app + "-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
            File.AppendAllText(logPath,
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + app + "]\r\n" +
                (ex == null ? "unknown" : ex.ToString()) + "\r\n\r\n", Encoding.UTF8);
        }
        catch { }
        if (canContinue)
        {
            try
            {
                MessageBox.Show("程序遇到错误，已记录日志：\r\n" + logPath + "\r\n\r\n可以继续使用。",
                    app + " 错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { }
        }
    }
}
