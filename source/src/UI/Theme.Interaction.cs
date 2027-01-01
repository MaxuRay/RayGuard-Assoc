using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

// Purely additive feedback: no overlay HWND, capture, timer or native owner drawing.
internal static class FamilyInteraction
{
    private sealed class Surface
    {
        internal Rectangle Light, Mark;
        internal bool Painting;
    }
    private sealed class Field
    {
        internal Control Host;
        internal bool Tracking;
    }
    private static readonly ConditionalWeakTable<Control, Surface> surfaces = new ConditionalWeakTable<Control, Surface>();
    private static readonly ConditionalWeakTable<Control, Field> fields = new ConditionalWeakTable<Control, Field>();
    [ThreadStatic] private static Observer observer;

    private static readonly object paintKey = GetPaintKey();
    private static readonly PropertyInfo eventList = typeof(Component).GetProperty("Events", BindingFlags.NonPublic | BindingFlags.Instance);
    private static object GetPaintKey()
    {
        FieldInfo f = typeof(Control).GetField("EventPaint", BindingFlags.NonPublic | BindingFlags.Static);
        return f == null ? null : f.GetValue(null);
    }
    private static bool IsPlainSurface(Control c)
    {
        // White-list stock background painters only. A product hero/chart may also be a plain Panel
        // with a Paint subscriber: do not paint over it. Fail closed on a different WinForms ABI.
        Type t = c.GetType();
        if (t != typeof(Panel) && t != typeof(FlowLayoutPanel) && t != typeof(TableLayoutPanel) &&
            t != typeof(SplitterPanel) && t != typeof(TabPage)) return false;
        if (eventList == null || paintKey == null || c.BackgroundImage != null) return false;
        EventHandlerList list = (EventHandlerList)eventList.GetValue(c, null);
        Delegate subscribers = list == null ? null : list[paintKey];
        if (subscribers != null)
            foreach (Delegate d in subscribers.GetInvocationList())
                if (d.Method.DeclaringType != typeof(ThemeManager)) return false;
        return true;
    }

    internal static void Attach(Control c)
    {
        if (c == null || c.IsDisposed || (c.Tag as string) == "theme-keep") return;
        Surface s;
        if (surfaces.TryGetValue(c, out s))
        {
            if (!ThemeManager.MotionEnabled) SetLight(c, s, Rectangle.Empty);
        }
        else if (IsPlainSurface(c))
        {
            surfaces.Add(c, new Surface());
            if (observer == null)
            {
                observer = new Observer();
                Application.AddMessageFilter(observer);
                Application.ThreadExit += EndThread;
            }
        }
        else if (c is TextBoxBase || c is ComboBox || c is UpDownBase || c is ListBox || c is ListView || c is TreeView)
        {
            Field f;
            if (!fields.TryGetValue(c, out f))
            {
                fields.Add(c, new Field());
                c.Enter += FieldChanged;
                c.Leave += FieldLeft;
            }
            if (c.ContainsFocus) FieldChanged(c, EventArgs.Empty);
        }
    }
    private static void EndThread(object sender, EventArgs e)
    {
        if (observer == null) return;
        Application.RemoveMessageFilter(observer);
        observer = null;
        Application.ThreadExit -= EndThread;
    }

    private sealed class Observer : IMessageFilter
    {
        private readonly WeakReference last = new WeakReference(null);
        private int lastTick;
        public bool PreFilterMessage(ref Message m)
        {
            const int move = 0x200, leave = 0x2a3, ncMove = 0xa0;
            if (m.Msg != move && m.Msg != leave && m.Msg != ncMove) return false;
            Control before = last.Target as Control;
            if (m.Msg == leave && (before == null || !before.IsHandleCreated || m.HWnd != before.Handle)) return false;
            Control c = m.Msg == move && ThemeManager.MotionEnabled && (m.WParam.ToInt64() & 0x73) == 0 ? Control.FromHandle(m.HWnd) : null;
            Surface s = null;
            if (c != null && (!c.Enabled || !surfaces.TryGetValue(c, out s))) c = null;
            if (before != c)
            {
                Surface old;
                if (before != null && surfaces.TryGetValue(before, out old)) SetLight(before, old, Rectangle.Empty);
                last.Target = c;
            }
            if (c == null) return false;
            long xy = m.LParam.ToInt64();
            int x = unchecked((short)xy), y = unchecked((short)(xy >> 16));
            int now = Environment.TickCount;
            if (before == c && !s.Light.IsEmpty && unchecked((uint)(now - lastTick)) < 24) return false;
            int rx = Dips(c, 38), ry = Dips(c, 25);
            Rectangle r = new Rectangle(x - rx, y - ry, rx * 2, ry * 2);
            if (!s.Light.IsEmpty && Math.Abs(s.Light.X - r.X) < 3 && Math.Abs(s.Light.Y - r.Y) < 3) return false;
            lastTick = now;
            SetLight(c, s, r);
            return false; // Always deliver the original message.
        }
    }
    private static int Dips(Control c, int value) { return Math.Max(1, (int)Math.Round(value * (double)c.DeviceDpi / 96)); }
    private static void Dirty(Control c, Rectangle r)
    {
        if (r.IsEmpty || c.IsDisposed || !c.IsHandleCreated) return;
        r.Intersect(c.ClientRectangle);
        if (r.Width > 0 && r.Height > 0) c.Invalidate(r, false);
    }
    private static void SetLight(Control c, Surface s, Rectangle r)
    {
        if (s.Light == r) return;
        Rectangle old = s.Light;
        s.Light = r;
        SyncPaint(c, s);
        Dirty(c, old); Dirty(c, r); // Never union distant patches into a window-sized repaint.
    }
    private static void SyncPaint(Control c, Surface s)
    {
        bool wanted = !s.Mark.IsEmpty || !s.Light.IsEmpty;
        if (wanted == s.Painting) return;
        s.Painting = wanted;
        if (wanted) c.Paint += PaintSurface; else c.Paint -= PaintSurface;
    }
    private static void FieldChanged(object sender, EventArgs e)
    {
        Control c = (Control)sender;
        Field f = fields.GetValue(c, delegate { return new Field(); });
        Control host = c.Parent;
        Surface s;
        if (c.IsDisposed || !ThemeManager.MotionEnabled || host == null || !surfaces.TryGetValue(host, out s))
        { FieldLeft(c, e); return; }
        if (f.Host != null && f.Host != host) FieldLeft(c, e);
        f.Host = host;
        if (!f.Tracking)
        {
            f.Tracking = true;
            c.LocationChanged += FieldChanged; c.SizeChanged += FieldChanged;
            c.ParentChanged += FieldChanged; c.Disposed += FieldLeft;
        }
        Rectangle box = c.Bounds, area = host.ClientRectangle;
        int h = Dips(c, 2), w = Math.Min(Dips(c, 56), box.Width);
        Rectangle r = new Rectangle(box.X + (box.Width - w) / 2, box.Bottom, w, h);
        if (!area.Contains(r)) r.Y = box.Top - h;
        if (!area.Contains(r) || w <= 0) r = Rectangle.Empty;
        if (s.Mark != r)
        {
            Rectangle old = s.Mark; s.Mark = r;
            SyncPaint(host, s); Dirty(host, old); Dirty(host, r);
        }
    }
    private static void FieldLeft(object sender, EventArgs e)
    {
        Control c = (Control)sender;
        Field f;
        if (!fields.TryGetValue(c, out f) || !f.Tracking) return;
        f.Tracking = false;
        c.LocationChanged -= FieldChanged; c.SizeChanged -= FieldChanged;
        c.ParentChanged -= FieldChanged; c.Disposed -= FieldLeft;
        Control host = f.Host; f.Host = null;
        Surface s;
        if (host == null || !surfaces.TryGetValue(host, out s)) return;
        Rectangle old = s.Mark; s.Mark = Rectangle.Empty;
        SyncPaint(host, s); Dirty(host, old);
    }
    private static void PaintSurface(object sender, PaintEventArgs e)
    {
        Control c = (Control)sender;
        Surface s;
        if (!ThemeManager.MotionEnabled || !surfaces.TryGetValue(c, out s)) return;
        bool light = !s.Light.IsEmpty && e.ClipRectangle.IntersectsWith(s.Light);
        bool mark = !s.Mark.IsEmpty && e.ClipRectangle.IntersectsWith(s.Mark);
        if (!light && !mark) return;
        Graphics g = e.Graphics;
        GraphicsState saved = g.Save();
        try
        {
            // A transparent Label can ask its parent to paint into the label's DC. Exclude
            // child bounds explicitly, rather than relying on the normal child HWND clip.
            foreach (Control child in c.Controls)
                if (child.Visible && ((light && child.Bounds.IntersectsWith(s.Light)) || (mark && child.Bounds.IntersectsWith(s.Mark))))
                    g.ExcludeClip(child.Bounds);
            Color accent = ThemeManager.Accent;
            if (light)
            {
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddEllipse(s.Light);
                    using (PathGradientBrush b = new PathGradientBrush(path))
                    {
                        b.CenterColor = Color.FromArgb(ThemeManager.IsDark ? 54 : 40, accent);
                        b.SurroundColors = new Color[] { Color.FromArgb(0, accent) };
                        g.FillPath(b, path);
                    }
                }
            }
            if (mark)
                using (LinearGradientBrush b = new LinearGradientBrush(s.Mark, Color.FromArgb(42, accent), accent, 0f))
                {
                    b.SetBlendTriangularShape(0.5f);
                    g.FillRectangle(b, s.Mark);
                }
        }
        finally { g.Restore(saved); }
    }
}
