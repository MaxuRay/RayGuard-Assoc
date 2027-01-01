using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Ma Software Family · Luminous Glass
// GDI+ material layer: cached atmosphere, local edge light and sparse particles.
// No per-frame blur, layered HWND, mouse capture or synthetic Click is used.
internal static class LuminousGlass
{
    internal static GraphicsPath Round(Rectangle r, int radius)
    {
        GraphicsPath path = new GraphicsPath();
        int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        if (r.Width <= 0 || r.Height <= 0) return path;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal static void Glow(Graphics g, RectangleF box, Color color, int alpha)
    {
        if (box.Width < 2 || box.Height < 2 || alpha <= 0) return;
        using (GraphicsPath path = new GraphicsPath())
        {
            path.AddEllipse(box);
            using (PathGradientBrush brush = new PathGradientBrush(path))
            {
                brush.CenterColor = Color.FromArgb(alpha, color);
                brush.SurroundColors = new Color[] { Color.FromArgb(0, color) };
                brush.FocusScales = new PointF(.06f, .06f);
                g.FillPath(brush, path);
            }
        }
    }

    // Thin surface controls share a single ink/fill pair through hover and press.
    internal static void DrawCommand(Graphics g, Button button, Rectangle bounds, bool primary, float hover, float press)
    {
        bool dark = ThemeManager.IsDark;
        bool main = primary && button.Enabled;
        Color face = main ? ThemeManager.Accent : button.BackColor;
        if (face.A != 255) face = ThemeManager.ButtonBack;
        int lift = (int)(hover * (main ? 6 : 5) + press * (main ? 8 : 4));
        if (button.Enabled) face = ThemeManager.Mix(face, dark ? Color.White : Color.Black, lift);
        Color rim = main ? face : ThemeManager.Mix(ThemeManager.Border, ThemeManager.SubText, (int)(hover * 28));
        using (var shape = Round(bounds, Math.Min(8, Math.Min(bounds.Height,bounds.Width)/2)))
        using (var brush = new SolidBrush(face))
        using (var border = new Pen(rim))
        {
            // The existing native Region clips regular controls, including their corners.
            g.FillRectangle(brush, button.ClientRectangle);
            g.DrawPath(border, shape);
        }
    }

    internal static void DrawSelectedTab(Graphics g, Rectangle bounds)
    {
        Color fill = ThemeManager.Mix(ThemeManager.Surface, ThemeManager.Accent, ThemeManager.IsDark ? 10 : 8);
        using (var shape = Round(bounds, Math.Min(7, Math.Min(bounds.Width,bounds.Height)/2)))
        using (var brush = new SolidBrush(fill)) g.FillPath(brush, shape);
        int span = Math.Max(1,bounds.Width / 3);
        using (var ink = new SolidBrush(ThemeManager.Accent))
            g.FillRectangle(ink, bounds.X + (bounds.Width-span)/2, bounds.Bottom-2, span, 2);
    }

    internal static void PaintStatic(Graphics g, Rectangle bounds, bool dark)
    {
        if (bounds.Width < 160 || bounds.Height < 100 || SystemInformation.HighContrast) return;
        GraphicsState saved = g.Save();
        try
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color ink = dark ? Color.FromArgb(3, 175, 193, 225) : Color.FromArgb(22, 87, 112, 153);
            // An extremely quiet optical grid; this is baked into the existing backdrop cache.
            for (int y = 30; y < bounds.Height; y += 52)
                for (int x = 30 + ((y / 52) % 2) * 26; x < bounds.Width; x += 52)
                    using (SolidBrush dot = new SolidBrush(ink)) g.FillEllipse(dot, x, y, 1, 1);
            using (Pen arc = new Pen(Color.FromArgb(dark ? 5 : 15, ThemeManager.GlassAccent), 1f))
            {
                g.DrawArc(arc, bounds.Width - 156, -91, 230, 230, 8, 165);
                g.DrawArc(arc, bounds.Width - 136, -71, 190, 190, 8, 165);
            }
        }
        finally { g.Restore(saved); }
    }

    internal static void Pill(Graphics g, Rectangle r, string text, Font font, Color color, bool dark)
    {
        if (r.Width < 8 || r.Height < 8) return;
        using (GraphicsPath path = Round(r, r.Height / 2))
        using (LinearGradientBrush fill = new LinearGradientBrush(r,
            Color.FromArgb(dark ? 32 : 155, color), Color.FromArgb(dark ? 12 : 75, color), 90f))
        using (Pen edge = new Pen(Color.FromArgb(dark ? 76 : 108, color)))
        {
            g.FillPath(fill, path); g.DrawPath(edge, path);
            TextRenderer.DrawText(g, text, font, r, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal static void EdgeLight(Graphics g, Rectangle r, int radius, Color accent, bool dark)
    {
        if (r.Width < 12 || r.Height < 12) return;
        Rectangle line = new Rectangle(r.X + radius, r.Y, Math.Max(1, r.Width - radius * 2), 1);
        using (LinearGradientBrush brush = new LinearGradientBrush(line,
            Color.FromArgb(0, 255, 255, 255), Color.FromArgb(dark ? 55 : 175, 255, 255, 255), 0f))
        {
            ColorBlend blend = new ColorBlend(3);
            blend.Positions = new float[] { 0f, .35f, 1f };
            blend.Colors = new Color[] { Color.FromArgb(0, 255, 255, 255),
                Color.FromArgb(dark ? 62 : 180, 255, 255, 255), Color.FromArgb(0, accent) };
            brush.InterpolationColors = blend;
            g.FillRectangle(brush, line);
        }
    }

    private sealed class CardLight
    {
        internal Rectangle Current = Rectangle.Empty;
        internal int LastMove;
    }
    private static readonly Dictionary<Panel, CardLight> cardLights = new Dictionary<Panel, CardLight>();

    internal static void AttachCard(Panel card)
    {
        if (ThemeManager.Refined || card == null || cardLights.ContainsKey(card)) return;
        CardLight state = new CardLight();
        cardLights.Add(card, state);
        card.MouseMove += MoveLight;
        card.MouseLeave += LeaveLight;
        foreach (Control child in card.Controls) WatchText(child, true);
        card.ControlAdded += delegate(object sender, ControlEventArgs e) { WatchText(e.Control, true); };
        card.ControlRemoved += delegate(object sender, ControlEventArgs e) { WatchText(e.Control, false); };
        card.VisibleChanged += delegate { if (!card.Visible) ClearLight(card); };
        card.Paint += delegate(object sender, PaintEventArgs e)
        {
            if (state.Current.IsEmpty || !e.ClipRectangle.IntersectsWith(state.Current) ||
                !ThemeManager.MotionEnabled || SystemInformation.HighContrast) return;
            GraphicsState saved = e.Graphics.Save();
            try
            {
                // Transparent labels replay the parent's paint behind their own text.
                // Cutting holes for their HWNDs leaves bright strips between rows.
                foreach (Control child in card.Controls)
                    if (child.Visible && !IsText(child) && child.Bounds.IntersectsWith(state.Current))
                        e.Graphics.ExcludeClip(child.Bounds);
                Glow(e.Graphics, state.Current, ThemeManager.GlassAccent, ThemeManager.IsDark ? 20 : 16);
            }
            finally { e.Graphics.Restore(saved); }
        };
        card.Disposed += delegate { cardLights.Remove(card); };
    }
    private static bool IsText(Control c)
    {
        return c is Label && c.BackColor.A == 0 && (c.Tag as string) != "theme-keep";
    }
    private static void WatchText(Control c, bool attach)
    {
        if (!(c is Label)) return;
        c.MouseMove -= MoveLight;
        c.MouseLeave -= LeaveLight;
        if (attach) { c.MouseMove += MoveLight; c.MouseLeave += LeaveLight; }
    }
    private static void MoveLight(object sender, MouseEventArgs e)
    {
        Control source = (Control)sender;
        Panel card = source as Panel ?? source.Parent as Panel;
        CardLight state;
        if (card == null || !cardLights.TryGetValue(card, out state)) return;
        if (!ThemeManager.MotionEnabled || SystemInformation.HighContrast ||
            (source != card && !IsText(source))) { ClearLight(card); return; }
        Point pt = e.Location;
        if (source != card) pt.Offset(source.Left, source.Top);
        Rectangle next = new Rectangle(pt.X - 110, pt.Y - 110, 220, 220);
        int now = Environment.TickCount;
        Rectangle old = state.Current;
        if (old == next || (!old.IsEmpty && old.IntersectsWith(next) &&
            unchecked((uint)(now - state.LastMove)) < 24)) return;
        state.LastMove = now;
        state.Current = next;
        Invalidate(card, old); Invalidate(card, next);
    }
    private static void LeaveLight(object sender, EventArgs e)
    {
        Control source = (Control)sender;
        Panel card = source as Panel ?? source.Parent as Panel;
        if (card == null || card.IsDisposed || !card.IsHandleCreated) return;
        Point pt = card.PointToClient(Cursor.Position);
        if (card.ClientRectangle.Contains(pt))
        {
            Control next = card.GetChildAtPoint(pt);
            if (next == null || IsText(next)) return;
        }
        ClearLight(card);
    }
    private static void ClearLight(Panel card)
    {
        CardLight state;
        if (!cardLights.TryGetValue(card, out state)) return;
        Rectangle old = state.Current;
        state.Current = Rectangle.Empty;
        Invalidate(card, old);
    }
    private static void Invalidate(Control c, Rectangle r)
    {
        if (c == null || c.IsDisposed || !c.IsHandleCreated || r.IsEmpty) return;
        r.Intersect(c.ClientRectangle);
        if (r.Width <= 0 || r.Height <= 0) return;
        c.Invalidate(r, false);
        foreach (Control child in c.Controls)
        {
            if (!child.Visible || !IsText(child) || !child.Bounds.IntersectsWith(r)) continue;
            Rectangle part = Rectangle.Intersect(child.Bounds, r);
            part.Offset(-child.Left, -child.Top);
            child.Invalidate(part, false);
        }
    }

    private sealed class Particle
    {
        internal float X, Y, VX, VY, Size;
        internal int Alpha, ColorIndex;
    }
    private sealed class ParticleLayer : IMessageFilter
    {
        private const int WmMouseMove = 0x0200;
        private readonly Control host;
        private readonly List<Particle> particles = new List<Particle>();
        private readonly Timer clock;
        private int lastActivity;
        private Point lastMousePosition;
        private bool mousePositionInitialized;
        private bool filterRegistered;
        private const int ActiveInterval = 55;
        private const int IdleInterval = 320;
        private const int IdleAfterMilliseconds = 1200;
        public bool PreFilterMessage(ref Message message)
        {
            if (message.Msg != WmMouseMove || host.IsDisposed || !host.IsHandleCreated) return false;
            Point position = Cursor.Position;
            if (!host.RectangleToScreen(host.ClientRectangle).Contains(position)) return false;
            if (!mousePositionInitialized || position != lastMousePosition)
            {
                mousePositionInitialized = true;
                lastMousePosition = position;
                lastActivity = Environment.TickCount;
                if (clock != null && clock.Enabled && clock.Interval != ActiveInterval) clock.Interval = ActiveInterval;
            }
            return false;
        }
        internal ParticleLayer(Control owner)
        {
            host = owner;
            lastActivity = Environment.TickCount;
            Random random = new Random(20261211);
            for (int i = 0; i < 12; i++)
                particles.Add(new Particle { X = (float)random.NextDouble(), Y = (float)random.NextDouble(),
                    VX = .0005f + (float)random.NextDouble() * .0012f,
                    VY = -.0003f - (float)random.NextDouble() * .0007f,
                    Size = 1.1f + (float)random.NextDouble() * 1.7f,
                    Alpha = 28 + random.Next(44), ColorIndex = i % 4 });
            clock = new Timer { Interval = 55 };
            clock.Tick += delegate { Step(); };
            host.Paint += Paint;
            host.Disposed += delegate { Dispose(); };
            host.VisibleChanged += delegate { Sync(); };
            Sync();
        }
        private bool Active()
        {
            Form form = host.FindForm();
            return !host.IsDisposed && host.Visible && host.Width > 320 && host.Height > 170 &&
                form != null && Form.ActiveForm == form && form.WindowState != FormWindowState.Minimized && form.Opacity >= .05;
        }
        internal void Sync()
        {
            bool active = Active() && ThemeManager.MotionEnabled && !SystemInformation.HighContrast;
            if (active)
            {
                if (!filterRegistered) { Application.AddMessageFilter(this); filterRegistered = true; }
                UpdateInterval();
                clock.Start();
            }
            else
            {
                clock.Stop();
                if (filterRegistered) { Application.RemoveMessageFilter(this); filterRegistered = false; }
                mousePositionInitialized = false;
            }
        }
        private void UpdateInterval()
        {
            uint idleFor = unchecked((uint)(Environment.TickCount - lastActivity));
            int interval = idleFor >= IdleAfterMilliseconds ? IdleInterval : ActiveInterval;
            if (clock.Interval != interval) clock.Interval = interval;
        }
        private void Step()
        {
            if (!Active() || !ThemeManager.MotionEnabled || SystemInformation.HighContrast) { Sync(); return; }
            UpdateInterval();
            // Redraw just the sparse particle patches, never the full host and never children.
            using (Region region = new Region(Rectangle.Empty))
            {
                foreach (Particle p in particles)
                {
                    float oldX = p.X * host.Width, oldY = p.Y * host.Height;
                    p.X += p.VX; p.Y += p.VY;
                    if (p.X > 1.03f) p.X = -.03f;
                    if (p.Y < -.03f) p.Y = 1.03f;
                    region.Union(new Rectangle((int)oldX - 12, (int)oldY - 12, 24, 24));
                    region.Union(new Rectangle((int)(p.X * host.Width) - 12, (int)(p.Y * host.Height) - 12, 24, 24));
                }
                host.Invalidate(region, false);
            }
        }
        private void Paint(object sender, PaintEventArgs e)
        {
            if (SystemInformation.HighContrast || !host.Visible) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (Particle p in particles)
            {
                float x = p.X * host.Width, y = p.Y * host.Height;
                if (!e.ClipRectangle.Contains((int)x, (int)y)) continue;
                Color color = p.ColorIndex == 0 ? Color.FromArgb(132, 165, 255) : ThemeManager.GlassAccent;
                using (SolidBrush dot = new SolidBrush(Color.FromArgb(ThemeManager.IsDark ? p.Alpha : p.Alpha / 2, color)))
                    e.Graphics.FillEllipse(dot, x, y, p.Size, p.Size);
                if (p.ColorIndex == 0)
                    using (Pen ring = new Pen(Color.FromArgb(ThemeManager.IsDark ? 36 : 28, color)))
                        e.Graphics.DrawEllipse(ring, x - 4, y - 4, p.Size + 8, p.Size + 8);
            }
        }
        internal void Dispose()
        {
            if (clock == null) return;
            if (filterRegistered) { Application.RemoveMessageFilter(this); filterRegistered = false; }
            clock.Stop(); clock.Dispose(); host.Paint -= Paint;
        }
    }

    private static readonly Dictionary<Form, ParticleLayer> forms = new Dictionary<Form, ParticleLayer>();

    internal static void AttachForm(Form form)
    {
        if (ThemeManager.Refined || form == null || forms.ContainsKey(form)) return;
        forms.Add(form, null);
        EventHandler attach = delegate
        {
            if (form.IsDisposed || forms[form] != null) return;
            Control host = FindHost(form);
            if (host == null) return;
            ParticleLayer layer = new ParticleLayer(host);
            forms[form] = layer;
            form.Activated += delegate { layer.Sync(); };
            form.Deactivate += delegate { layer.Sync(); };
            form.VisibleChanged += delegate { layer.Sync(); };
            form.Resize += delegate { layer.Sync(); };
        };
        form.Shown += attach;
        form.Disposed += delegate
        {
            ParticleLayer layer;
            if (forms.TryGetValue(form, out layer) && layer != null) layer.Dispose();
            forms.Remove(form);
        };
    }

    private static Control FindHost(Control root)
    {
        if (root == null || !root.Visible || (root.Tag as string) == "theme-rail") return null;
        if (root != null && (root.Tag as string) == "theme-canvas")
        {
            ScrollableControl scroll = root as ScrollableControl;
            if (scroll != null && scroll.AutoScroll) return root;
        }
        Control best = null;
        int area = 0;
        foreach (Control child in root.Controls)
        {
            Control found = FindHost(child);
            if (found == null) continue;
            int a = found.Width * found.Height;
            if (a > area) { best = found; area = a; }
        }
        if (best != null) return best;
        return (root.Tag as string) == "theme-canvas" ? root : null;
    }

    internal static void SyncForm(Form form)
    {
        ParticleLayer layer;
        if (form != null && forms.TryGetValue(form, out layer) && layer != null) layer.Sync();
    }

    internal static void AttachCanvas(Control canvas, bool rail)
    {
        // A form owns at most one sparse layer. Nested canvases use the same cached atmosphere.
        // Detached controls (unit tests) never need an animation clock.
    }
}
