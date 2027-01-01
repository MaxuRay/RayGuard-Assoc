using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace GuardDesktop
{
    public partial class MainForm
    {
        private TidyScan ConfirmTidy(TidyScan scan)
        {
            try
            {
                using (var dlg = BuildTidyReview(scan))
                    return dlg.ShowDialog(this) == DialogResult.OK ? dlg.Confirmed : null;
            }
            catch (InvalidOperationException ex)
            {
                tidyCleanPreview = tidyArchivePreview = null;
                MessageBox.Show(this, ex.Message, "清单未确认", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return null;
            }
        }

        internal sealed class TidyReviewForm : Form
        {
            internal TidyScan Confirmed;
        }

        private static string TidyAmount(int count, long bytes)
        {
            return count + " 个文件 · " + TidyUtil.FormatSize(bytes) +
                (bytes < 1024 ? "" : "（" + bytes.ToString("N0") + " 字节）");
        }

        private static string TidyReviewText(TidyReviewPlan plan, string name)
        {
            return FamilyTask.Risk("最终" + name + " " + TidyAmount(plan.Count, plan.Bytes),
                plan.IsClean ? "仅删除清单内未变化的文件，无法撤销。不含回收站。" :
                    "本地副本和台账核验通过才移除原件，不等待追踪或云备份。已变化的文件保留。") +
                "\r\n原计划 " + TidyAmount(plan.OriginalCount, plan.OriginalBytes) +
                "　用户排除 " + TidyAmount(plan.OriginalCount - plan.Count, plan.OriginalBytes - plan.Bytes) +
                "\r\n扫描排除 " + plan.Problems.Length + " 项（大小未核实，不计入原计划）　选中行只查看详情，用按钮排除或恢复。";
        }

        internal TidyReviewForm BuildTidyReview(TidyScan scan)
        {
            var plan = new TidyReviewPlan(scan);
            string name = plan.IsClean ? "清理" : "归档";
            var dlg = new TidyReviewForm();
            dlg.Text = (scan.Protected?"系统权限 · ":scan.IsClean?"当前用户 · ":"")+"确认" + name + "清单";
            dlg.StartPosition = FormStartPosition.CenterParent;
            dlg.MinimizeBox = false;
            dlg.ShowInTaskbar = false;
            dlg.ClientSize = new Size(UiMetrics.S(790), UiMetrics.S(plan.IsClean ? 500 : 580));
            dlg.Font = Font;
            var area = Screen.FromControl(this).WorkingArea.Size;
            dlg.MinimumSize = new Size(Math.Min(area.Width, UiMetrics.S(560)), Math.Min(area.Height, UiMetrics.S(plan.IsClean ? 390 : 490)));
            dlg.Size = new Size(Math.Min(area.Width, dlg.Width), Math.Min(area.Height, dlg.Height));
            var layout = new TableLayoutPanel { Dock=DockStyle.Fill, Padding=new Padding(UiMetrics.S(15)), ColumnCount=1, RowCount=6 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, UiMetrics.S(plan.IsClean ? 60 : 86)));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            dlg.Controls.Add(layout);
            var title = new Label { Dock=DockStyle.Fill, AutoSize=true, UseMnemonic=false, Padding=new Padding(0,0,0,10) };
            layout.Controls.Add(title, 0, 0);
            const string gridName = "执行计划，选中行只查看详情";
            var grid = new ListView { View=View.Details, VirtualMode=true, MultiSelect=false, AccessibleName=gridName,
                Dock=DockStyle.Fill, FullRowSelect=true, HideSelection=false, ShowItemToolTips=false };
            grid.Columns.Add("状态", UiMetrics.S(80));
            grid.Columns.Add("大小", UiMetrics.S(85));
            grid.Columns.Add("文件名", UiMetrics.S(190));
            grid.Columns.Add("原路径", UiMetrics.S(plan.IsClean ? 280 : 260));
            grid.Columns.Add(plan.IsClean ? "类别" : "归档位置", UiMetrics.S(plan.IsClean ? 96 : 320));
            bool problems = false;
            grid.RetrieveVirtualItem += delegate(object sender, RetrieveVirtualItemEventArgs a)
            {
                int i = a.ItemIndex;
                if (problems)
                {
                    a.Item = new ListViewItem(new[] { "扫描排除", plan.Problems[i], "", "", "" });
                    return;
                }
                var row = plan[i];
                a.Item = new ListViewItem(new[] { plan.IsExcluded(i) ? "用户排除" : "待" + name,
                    TidyUtil.FormatSize(row.Length), Path.GetFileName(row.Source), row.Source, plan.IsClean ? row.Category : row.Target });
            };
            grid.VirtualListSize = plan.OriginalCount;
            layout.Controls.Add(grid, 0, 1);
            var paths = new TextBox { Dock=DockStyle.Fill, ReadOnly=true, Multiline=true, WordWrap=true,
                ScrollBars=ScrollBars.Vertical, AccessibleName="完整路径" };
            layout.Controls.Add(paths, 0, 2);

            CheckBox track = null, backup = null;
            if (!plan.IsClean)
            {
                var choices = TidyFlowRow();
                track = new CheckBox { AutoSize=true, Checked=false };
                backup = new CheckBox { AutoSize=true, Checked=false };
                choices.Controls.AddRange(new Control[] { track, backup });
                layout.Controls.Add(choices, 0, 3);
                layout.Controls.Add(new Label { Dock=DockStyle.Fill, AutoSize=true, UseMnemonic=false,
                    Text="仅本批新任务采用以上要求，取消勾选后不等待对应核验。旧任务与重试沿用原保护。\r\n" +
                         "勾选后向本机睿序共享源路径、目标及核验记录，需自行设置监控与同步。" }, 0, 4);
            }

            var buttons = new FlowLayoutPanel { Dock=DockStyle.Fill, AutoSize=true, FlowDirection=FlowDirection.RightToLeft,
                Padding=new Padding(0,8,0,0) };
            var cancel = TidyButton("取消", 80);
            cancel.DialogResult = DialogResult.Cancel;
            var ok = TidyButton("确认" + name + " " + plan.Count + " 项", 140);
            var toggle = TidyButton("排除本项", 96);
            string viewProblems = "查看扫描排除 " + plan.Problems.Length;
            var jump = TidyButton(viewProblems, 136);
            jump.Visible = plan.Problems.Length > 0;
            Action showDetails = delegate
            {
                int index = grid.SelectedIndices.Count == 1 ? grid.SelectedIndices[0] : -1;
                toggle.Enabled = !problems && index >= 0;
                toggle.Text = toggle.Enabled && plan.IsExcluded(index) ? "恢复本项" : "排除本项";
                if (index < 0) { paths.Clear(); return; }
                if (problems) { paths.Text = "扫描排除　" + plan.Problems[index]; return; }
                var file = plan[index];
                string state = plan.IsExcluded(index) ? "用户排除，本次不执行" : "待" + name;
                if (!plan.IsClean)
                    state += file.IsRetry ? " · 待续事务，沿用原保护" :
                        PhotoJourney.SupportsTracking(file.Target) ? " · 支持追踪" : " · 格式不支持追踪";
                paths.Text = state + "　来源　" + file.Source + (plan.IsClean ? "" : "\r\n目标　" + file.Target);
            };
            Action refreshPlan = delegate
            {
                title.Text = TidyReviewText(plan, name);
                ok.Text = "确认" + name + " " + plan.Count + " 项";
                ok.Enabled = !problems && plan.Count > 0;
                if (!plan.IsClean)
                {
                    track.Text = "要求睿序路径追踪（支持格式 " + plan.Trackable + " 个）";
                    backup.Text = "要求云备份核验（新归档 " + plan.NewArchives + " 个）";
                    track.AccessibleName = track.Text;
                    backup.AccessibleName = backup.Text;
                    track.Enabled = !problems && plan.Trackable > 0;
                    backup.Enabled = !problems && plan.NewArchives > 0;
                }
                showDetails();
            };
            grid.SelectedIndexChanged += delegate { showDetails(); };
            // Native scroll bars settle after resizing. Keep the item named by the action button in view.
            bool scrollPending = false;
            grid.ClientSizeChanged += delegate
            {
                if (scrollPending || !grid.IsHandleCreated || grid.SelectedIndices.Count == 0) return;
                scrollPending = true;
                grid.BeginInvoke((MethodInvoker)delegate
                {
                    scrollPending = false;
                    if (!grid.IsDisposed && grid.IsHandleCreated && grid.ClientSize.Height > 0 && grid.SelectedIndices.Count == 1)
                        grid.EnsureVisible(grid.SelectedIndices[0]);
                });
            };
            toggle.Click += delegate
            {
                if (problems || grid.SelectedIndices.Count != 1) return;
                int index = grid.SelectedIndices[0];
                plan.Toggle(index);
                grid.RedrawItems(index, index, true);
                refreshPlan();
            };
            ok.Click += delegate
            {
                if (problems || plan.Count == 0) return;
                dlg.Confirmed = plan.Confirm(!plan.IsClean && track.Checked, !plan.IsClean && backup.Checked);
                if (dlg.Confirmed != null) dlg.DialogResult = DialogResult.OK;
            };

            // Switching to scan errors cannot change membership. Preserve each list's reading position.
            int[] selected = { 0, 0 }, tops = { 0, 0 }, cursors = { 0, 0 };
            int[] widths = new int[grid.Columns.Count];
            jump.Click += delegate
            {
                int from = problems ? 1 : 0;
                selected[from] = grid.SelectedIndices.Count == 0 ? -1 : grid.SelectedIndices[0];
                cursors[from] = grid.FocusedItem == null ? -1 : grid.FocusedItem.Index;
                var top = grid.TopItem;
                tops[from] = top == null ? 0 : top.Index;
                grid.BeginUpdate();
                try
                {
                    grid.SelectedIndices.Clear();
                    grid.VirtualListSize = 0;
                    problems = !problems;
                    jump.Text = problems ? "返回执行计划" : viewProblems;
                    grid.AccessibleName = problems ? "扫描排除项，不会执行" : gridName;
                    grid.Columns[1].Text = problems ? "排除原因" : "大小";
                    for (int i = 1; i < grid.Columns.Count; i++)
                    {
                        if (problems) widths[i] = grid.Columns[i].Width;
                        grid.Columns[i].Width = !problems ? widths[i] :
                            i == 1 ? Math.Max(UiMetrics.S(210), grid.ClientSize.Width - grid.Columns[0].Width - 28) : 0;
                    }
                    grid.VirtualListSize = problems ? plan.Problems.Length : plan.OriginalCount;
                    int restore = selected[1-from];
                    if (restore >= 0 && restore < grid.VirtualListSize) grid.SelectedIndices.Add(restore);
                }
                finally { grid.EndUpdate(); }
                if (grid.VirtualListSize > 0)
                {
                    grid.TopItem = grid.Items[Math.Min(tops[1-from], grid.VirtualListSize - 1)];
                    if (grid.SelectedIndices.Count > 0)
                    {
                        int index = grid.SelectedIndices[0];
                        grid.Items[index].Focused = true;
                        grid.EnsureVisible(index);
                    }
                    else if (cursors[1-from] >= 0 && cursors[1-from] < grid.VirtualListSize)
                        grid.Items[cursors[1-from]].Focused = true;
                }
                refreshPlan();
                cancel.Focus();
            };
            buttons.Controls.AddRange(new Control[] { cancel, ok, toggle, jump });
            layout.Controls.Add(buttons, 0, 5);
            dlg.CancelButton = cancel;
            dlg.AcceptButton = cancel;
            dlg.Shown += delegate { if (grid.VirtualListSize > 0) grid.SelectedIndices.Add(0); cancel.Focus(); };
            refreshPlan();
            return dlg;
        }

    }
}
