using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

// Native ToolStrip still owns hit-testing, focus, shortcuts, clicks and all text measurement.
// Only its command background changes. Idle strips have no running frame timer.
internal static class FamilyCommandMotion
{
    private sealed class State
    {
        internal float From, Value, Target;
        internal long Start;
        internal int Duration;
    }
    private static readonly ConditionalWeakTable<ToolStripItem, State> States = new ConditionalWeakTable<ToolStripItem, State>();
    private static readonly HashSet<ToolStripItem> Active = new HashSet<ToolStripItem>();
    private static readonly List<ToolStripItem> Frame = new List<ToolStripItem>();
    private static Timer timer;

    private static bool Command(ToolStripItem i) { return i is ToolStripButton || i is ToolStripDropDownButton; }

    internal static void Attach(ToolStrip strip)
    {
        if (strip is MenuStrip || strip is StatusStrip || strip is ToolStripDropDown) return;
        // Idempotent across theme changes and items created after the initial pass.
        strip.ItemAdded -= Added;
        strip.ItemAdded += Added;
        foreach (ToolStripItem i in strip.Items) Register(i);
    }
    private static void Added(object sender, ToolStripItemEventArgs e) { Register(e.Item); }
    private static void Register(ToolStripItem item)
    {
        State old;
        if (!Command(item) || States.TryGetValue(item, out old)) return;
        States.Add(item, new State());
        item.Disposed += Disposed;
    }
    private static void Disposed(object sender, EventArgs e)
    {
        ToolStripItem i = (ToolStripItem)sender;
        Active.Remove(i); States.Remove(i);
        if (Active.Count == 0 && timer != null) timer.Stop();
    }
    private static float Sample(State s, long now)
    {
        float t = s.Duration <= 0 ? 1f : Math.Min(1f, (float)((now - s.Start) * 1000.0 / Stopwatch.Frequency / s.Duration));
        if (t >= 1f) return s.Target;
        // Ease out: a quick response followed by a short, soft settle.
        return s.Target + (s.From - s.Target) * (1f - t) * (1f - t);
    }
    private static void Tick(object sender, EventArgs e)
    {
        Frame.Clear(); Frame.AddRange(Active);
        long now = Stopwatch.GetTimestamp();
        foreach (ToolStripItem i in Frame)
        {
            State s; ToolStrip owner = i.GetCurrentParent();
            if (!States.TryGetValue(i, out s) || owner == null || owner.IsDisposed || !i.Available || !owner.Visible)
            { Active.Remove(i); if (s != null) s.Duration = 0; continue; }
            if (!ThemeManager.MotionEnabled) s.Duration = 0;
            s.Value = Sample(s, now);
            if (s.Value == s.Target) Active.Remove(i);
            owner.Invalidate(i.Bounds, false);
        }
        Frame.Clear();
        if (Active.Count == 0) timer.Stop();
    }

    internal static bool Paint(ToolStripItemRenderEventArgs e)
    {
        ToolStripItem i = e.Item; State s;
        if (i == null || !States.TryGetValue(i, out s)) return false;
        ToolStrip parent = i.GetCurrentParent();
        if (parent == null || parent is ToolStripDropDown) return false;
        ToolStripButton btn = i as ToolStripButton;
        bool on = btn != null && btn.CheckState != CheckState.Unchecked;
        float target = !i.Enabled ? 0f : i.Pressed ? 1f : i.Selected ? .65f : on ? .42f : 0f;
        long now = Stopwatch.GetTimestamp();
        if (!ThemeManager.MotionEnabled) { s.Value = s.Target = target; s.Duration = 0; Active.Remove(i); }
        else if (target != s.Target)
        {
            s.From = s.Value = Sample(s, now);
            s.Target = target; s.Start = now; s.Duration = i.Pressed ? 70 : 125;
            if (Active.Add(i) && timer == null) { timer = new Timer { Interval = 20 }; timer.Tick += Tick; }
            if (timer != null && !timer.Enabled) timer.Start();
        }
        else s.Value = Sample(s, now);
        if (s.Value <= .001f && !on) return true;
        Rectangle r = new Rectangle(1, 1, i.Width - 2, i.Height - 2);
        if (r.Width < 4 || r.Height < 4) return true;
        bool hc = SystemInformation.HighContrast;
        Color ink = hc ? SystemColors.WindowText : ThemeManager.Accent;
        if (!hc) using (SolidBrush fill = new SolidBrush(Color.FromArgb((int)(58 * s.Value), ink))) e.Graphics.FillRectangle(fill, r);
        int h = Math.Max(1, (int)Math.Round(e.Graphics.DpiY / 96f * 2));
        int w = Math.Max(1, (int)((r.Width - 4) * Math.Max(on ? .48f : 0f, s.Value)));
        using (SolidBrush rule = new SolidBrush(hc ? ink : Color.FromArgb(80 + (int)(175 * s.Value), ink)))
            e.Graphics.FillRectangle(rule, r.Left + (r.Width - w) / 2, r.Bottom - h, w, h);
        if (i.Selected && parent.ContainsFocus) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(r, -1, -1), ink, ThemeManager.MenuBack);
        return true;
    }
}
