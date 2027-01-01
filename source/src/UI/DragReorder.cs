using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

/// <summary>
/// 家族共享拖拽重排控件（P1-2）：
/// 为纵向流式导航按钮提供实时落位线、目标高亮、边缘自动滚动与防误触点击。
/// </summary>
public sealed class FlowDragReorder
{
    private readonly Panel host;
    private readonly FlowLayoutPanel container;
    private readonly List<int> order;
    private readonly Func<Button, int> getItemId;
    private readonly Func<Button, bool> isSelected;
    private readonly Action<List<int>, Button> onReordered;

    private Button draggedButton;
    private Point dragStart = Point.Empty;
    private bool dragActive;
    private int dropInsertIndex = -1;
    private Button dropTargetButton;
    private int dragGeneration;
    private int autoScrollDirection;
    private readonly Timer autoScrollTimer;
    private readonly Panel dropMarker;

    private FlowDragReorder(
        Panel hostPanel,
        FlowLayoutPanel flowContainer,
        List<int> itemOrder,
        Func<Button, int> itemIdSelector,
        Func<Button, bool> selectedPredicate,
        Action<List<int>, Button> reorderedCallback)
    {
        host = hostPanel;
        container = flowContainer;
        order = itemOrder;
        getItemId = itemIdSelector;
        isSelected = selectedPredicate;
        onReordered = reorderedCallback;

        autoScrollTimer = new Timer { Interval = 55 };
        dropMarker = new Panel { Height = 2, Visible = false, BackColor = ThemeManager.Accent, Enabled = false };
        host.Controls.Add(dropMarker);
        dropMarker.BringToFront();

        autoScrollTimer.Tick += delegate
        {
            if (!dragActive || draggedButton == null || autoScrollDirection == 0 || container.IsDisposed) return;
            int current = container.VerticalScroll.Value;
            int maximum = container.VerticalScroll.Maximum - container.VerticalScroll.LargeChange + 1;
            int next = Math.Max(container.VerticalScroll.Minimum, Math.Min(maximum, current + autoScrollDirection * 10));
            if (next == current) { autoScrollDirection = 0; autoScrollTimer.Stop(); return; }
            container.AutoScrollPosition = new Point(-container.AutoScrollPosition.X,next);
            UpdateDropPreview();
        };
        container.Disposed += delegate
        {
            autoScrollTimer.Stop();
            autoScrollTimer.Dispose();
        };
    }

    public static FlowDragReorder Attach(
        Panel hostPanel,
        FlowLayoutPanel flowContainer,
        List<int> itemOrder,
        Func<Button, int> itemIdSelector,
        Func<Button, bool> selectedPredicate,
        Action<List<int>, Button> reorderedCallback)
    {
        return new FlowDragReorder(hostPanel, flowContainer, itemOrder, itemIdSelector, selectedPredicate, reorderedCallback);
    }

    public bool ConsumeJustDragged(Button b)
    {
        // A native Button raises Click before MouseUp. Suppress only this gesture.
        return draggedButton == b && dragActive;
    }

    public void Bind(Button b)
    {
        if (b == null) return;
        b.AllowDrop = true;
        b.MouseDown += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) { CancelDrag(); return; }
            dragGeneration++;
            draggedButton = b;
            dragStart = e.Location;
            dragActive = false;
            dropInsertIndex = -1;
        };
        b.MouseMove += delegate(object sender, MouseEventArgs e)
        {
            if (draggedButton != b || (Control.MouseButtons & MouseButtons.Left) == 0) return;
            Point pointer = container.PointToClient(Cursor.Position);
            if (!dragActive)
            {
                Point startInContainer = container.PointToClient(b.PointToScreen(dragStart));
                if (Math.Abs(pointer.X - startInContainer.X) < Math.Max(3, SystemInformation.DragSize.Width / 3) &&
                    Math.Abs(pointer.Y - startInContainer.Y) < Math.Max(3, SystemInformation.DragSize.Height / 3))
                    return;
                dragActive = true;
                b.Capture = true;
                b.Cursor = Cursors.SizeAll;
            }

            UpdateDropPreview();
            int edgeThreshold = Math.Max(18, container.ClientSize.Height / 8);
            autoScrollDirection = pointer.Y < edgeThreshold ? -1 : (pointer.Y > container.ClientSize.Height - edgeThreshold ? 1 : 0);
            if (autoScrollDirection == 0) autoScrollTimer.Stop();
            else if (!autoScrollTimer.Enabled) autoScrollTimer.Start();
        };
        b.MouseCaptureChanged += delegate {
            if(draggedButton!=b || b.Capture || !b.IsHandleCreated || b.Disposing)return;
            // Some WinForms controls release capture immediately before MouseUp.
            int generation=dragGeneration;
            b.BeginInvoke((MethodInvoker)delegate {
                if(generation==dragGeneration && draggedButton==b && !b.Capture) CancelDrag();
            });
        };
        b.PreviewKeyDown += delegate(object sender, PreviewKeyDownEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && draggedButton == b) e.IsInputKey = true;
        };
        b.KeyDown+=delegate(object sender,KeyEventArgs e) {
            if(e.KeyCode==Keys.Escape && draggedButton==b) { CancelDrag(); e.Handled=true; }
        };
        b.MouseUp += delegate(object sender, MouseEventArgs e)
        {
            if (draggedButton != b || e.Button!=MouseButtons.Left) return;
            bool inside=container.ClientRectangle.Contains(container.PointToClient(b.PointToScreen(e.Location)));
            draggedButton=null;
            b.Capture = false;
            b.Cursor = Cursors.Hand;
            autoScrollDirection = 0;
            autoScrollTimer.Stop();
            bool moved = dragActive;
            dragActive = false;
            if (moved && inside && dropInsertIndex >= 0)
            {
                int itemId = getItemId(b);
                int source = order.IndexOf(itemId);
                int target = dropInsertIndex;
                if (source >= 0 && target >= 0 && source != target)
                {
                    order.RemoveAt(source);
                    target = Math.Max(0, Math.Min(order.Count, target));
                    order.Insert(target, itemId);

                    container.SuspendLayout();
                    container.Controls.SetChildIndex(b, target);
                    container.ResumeLayout(true);
                    if (onReordered != null) onReordered(order, b);
                }
            }
            ClearDropPreview();
            draggedButton = null;
        };
    }

    private void CancelDrag()
    {
        Button old=draggedButton;
        draggedButton=null;
        dragActive=false;
        autoScrollDirection=0;
        autoScrollTimer.Stop();
        ClearDropPreview();
        if(old!=null && !old.IsDisposed) { old.Capture=false; old.Cursor=Cursors.Hand; }
    }

    private void ClearDropPreview()
    {
        if (dropTargetButton != null)
        {
            dropTargetButton.Tag = (isSelected != null && isSelected(dropTargetButton)) ? "theme-selected" : "theme-nav";
            ThemeManager.StyleButton(dropTargetButton);
            dropTargetButton = null;
        }
        dropMarker.Visible = false;
        dropInsertIndex = -1;
    }

    private void UpdateDropPreview()
    {
        if (!dragActive || draggedButton == null || draggedButton.IsDisposed) return;
        Point pointer = container.PointToClient(Cursor.Position);
        int insert = 0;
        int markerY = container.ClientSize.Height - 3;
        Button target = null;
        foreach (Control item in container.Controls)
        {
            Button candidate = item as Button;
            if (candidate == null || candidate == draggedButton) continue;
            if (pointer.Y < candidate.Top + candidate.Height / 2)
            {
                markerY = candidate.Top;
                target = candidate;
                break;
            }
            insert++;
            markerY = candidate.Bottom + candidate.Margin.Bottom / 2;
            target = candidate;
        }
        int remainingCount = Math.Max(0, order.Count - 1);
        dropInsertIndex = Math.Max(0, Math.Min(remainingCount, insert));
        if (dropTargetButton != target)
        {
            if (dropTargetButton != null)
            {
                dropTargetButton.Tag = (isSelected != null && isSelected(dropTargetButton)) ? "theme-selected" : "theme-nav";
                ThemeManager.StyleButton(dropTargetButton);
            }
            dropTargetButton = target;
            if (target != null)
            {
                target.Tag = "theme-drop-target";
                ThemeManager.StyleButton(target);
            }
        }
        dropMarker.BackColor = ThemeManager.Accent;
        dropMarker.SetBounds(
            container.Left + 7,
            container.Top + Math.Max(1, Math.Min(container.ClientSize.Height-3,markerY-1)),
            Math.Max(1, container.ClientSize.Width - 14),
            2);
        dropMarker.Visible = container.ClientRectangle.Contains(pointer);
        dropMarker.BringToFront();
    }
}
