using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace GuardDesktop
{
    public partial class MainForm
    {
        private Form ReviewRequest(string destination,string body)
        {
            var f=new Form();
            ThemeManager.Prepare(f);
            f.Text="AI 复核 · 发送前确认";f.Font=Font;f.ShowInTaskbar=false;
            f.StartPosition=FormStartPosition.CenterParent;f.MinimizeBox=false;
            var area=Screen.FromControl(this).WorkingArea;
            f.Size=new Size(Math.Min(800,area.Width-40),Math.Min(590,area.Height-40));
            f.MinimumSize=new Size(460,340);
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Padding=new Padding(16)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            f.Controls.Add(layout);
            layout.Controls.Add(new Label{Text="发送至 "+destination+"\r\n以下是完整请求正文。编号按扫描顺序排列，不含路径、备注和文件名。",UseMnemonic=false,AutoSize=true,Dock=DockStyle.Fill,Padding=new Padding(0,0,0,10)},0,0);
            layout.Controls.Add(new TextBox{AccessibleName="待发送的请求正文",Multiline=true,ReadOnly=true,MaxLength=0,Text=body,WordWrap=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill},0,1);
            var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(0,8,0,0)};
            var cancel=new Button{Text="取消",AutoSize=true,DialogResult=DialogResult.Cancel};
            var send=new Button{Text="确认发送",AutoSize=true,DialogResult=DialogResult.OK};
            bar.Controls.Add(cancel);bar.Controls.Add(send);layout.Controls.Add(bar,0,2);
            f.CancelButton=cancel;f.AcceptButton=cancel;
            f.HandleCreated+=delegate{ThemeManager.Apply(f);};f.Shown+=delegate{cancel.Focus();};
            return f;
        }
        private TidySettings tidySettings;
        private TidyScan tidyScan, tidyCleanPreview, tidyArchivePreview;
        private TidyGrid tidyList;

        // The grid uses the family palette while keeping scan paths readable.
        private sealed class TidyGrid : DataGridView, IThemeAware
        {
            public void ApplyTheme(bool dark)
            {
                BackgroundColor = ThemeManager.InputBack;
                GridColor = ThemeManager.Border;
                ColumnHeadersDefaultCellStyle.BackColor = ThemeManager.SurfaceAlt;
                ColumnHeadersDefaultCellStyle.ForeColor = ThemeManager.Text;
                ColumnHeadersDefaultCellStyle.SelectionBackColor = ThemeManager.SurfaceAlt;
                ColumnHeadersDefaultCellStyle.SelectionForeColor = ThemeManager.Text;
                DefaultCellStyle.BackColor = ThemeManager.InputBack;
                DefaultCellStyle.ForeColor = ThemeManager.Text;
                DefaultCellStyle.SelectionBackColor = ThemeManager.Mix(ThemeManager.Surface, ThemeManager.Accent, 25);
                DefaultCellStyle.SelectionForeColor = ThemeManager.Text;
                foreach (DataGridViewRow row in Rows)
                {
                    TidyItem item = row.Tag as TidyItem;
                    if (item != null && item.Verdict == "归档")
                        row.DefaultCellStyle.ForeColor = dark ? Color.FromArgb(130, 220, 170) : Color.FromArgb(30, 100, 60);
                }
                Invalidate();
            }
        }
        private Label tidySummary;
        private Label tidyTitle;
        private Label tidyHint;
        private Button tidyScanBtn, tidyCleanBtn, tidyOrganizeBtn, tidyAiBtn, tidyLedgerBtn;
        private CheckBox tidyChkDriver;
        private bool tidyBusy;


        private string TidyLastRun
        {
            get { return TidyUtil.LastRunText(); }
        }

        private TabPage BuildTidyTab()
        {
            tidySettings = TidySettings.Load();

            TabPage page = new TabPage("空间整理");
            page.BackColor = ThemeManager.FormBack;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.Padding = new Padding(8);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            page.Controls.Add(root);

            // ---- 头部卡片 ----
            TableLayoutPanel card = new TableLayoutPanel();
            card.Tag = "theme-card";
            card.AutoSize = true;
            card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            card.Dock = DockStyle.Top;
            card.Padding = new Padding(12, 8, 12, 8);
            card.Margin = new Padding(0, 0, 0, 6);
            card.ColumnCount = 1;
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            card.RowCount = 4;
            for (int i = 0; i < card.RowCount; ++i) card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(card, 0, 0);

            FlowLayoutPanel btns = TidyFlowRow();
            card.Controls.Add(btns, 0, 3);

            tidyAiBtn = TidyButton("AI 复核", 92);
            tidyAiBtn.Click += delegate { TidyAskAi(); };

            tidyOrganizeBtn = TidyButton("一键整理", 96);
            tidyOrganizeBtn.Click += delegate { TidyOrganize(); };
            tidyCleanBtn = TidyButton("清理用户缓存", 118);
            tidyCleanBtn.Click += delegate { TidyClean(); };
            tidyScanBtn = TidyButton("扫描预览", 92);
            tidyScanBtn.Tag = "theme-primary";
            tidyScanBtn.Click += delegate { TidyScanAll(); };
            var setup=TidyButton("AI 授权",92);
            setup.Click+=delegate{if(!tidyBusy)AiAccess.Edit(this);};
            var folder=TidyButton("归档目录",98);
            folder.Click+=delegate{ChooseArchive();};
            btns.Controls.AddRange(new Control[] { tidyScanBtn, tidyCleanBtn, tidyOrganizeBtn, tidyAiBtn, setup, folder });

            tidyTitle = new Label();
            tidyTitle.Text = "空间整理 · 用户缓存与系统缓存分开授权";
            tidyTitle.AutoSize = true;
            tidyTitle.Dock = DockStyle.Fill;
            tidyTitle.Margin = new Padding(0, 0, 0, 4);
            tidyTitle.Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
            card.Controls.Add(tidyTitle, 0, 0);

            tidyHint = new Label();
            tidyHint.AutoSize = true;
            card.ClientSizeChanged += delegate
            {
                int available = card.ClientSize.Width - card.Padding.Horizontal;
                if (available > 0 && tidyHint.MaximumSize.Width != available) tidyHint.MaximumSize = new Size(available, 0);
            };
            tidyHint.Dock = DockStyle.Fill;
            tidyHint.UseMnemonic = false;
            tidyHint.Margin = new Padding(0, 0, 0, 4);
            tidyHint.Tag = "theme-muted";
            tidyHint.Text = "正在核对自动清理计划";
            card.Controls.Add(tidyHint, 0, 1);

            FlowLayoutPanel opts = TidyFlowRow();
            card.Controls.Add(opts, 0, 2);

            tidyChkDriver = new CheckBox();
            tidyChkDriver.Text = "系统检查含驱动包";
            tidyChkDriver.Checked = tidySettings.CleanDriverPackages;
            tidyChkDriver.AutoSize = true;
            tidyChkDriver.Padding = new Padding(0, 4, 14, 0);
            tidyChkDriver.CheckedChanged += delegate { TidySaveSettings(); };
            opts.Controls.Add(tidyChkDriver);

            Button recycle = TidyButton("查看回收站…",116);
            recycle.Click += delegate
            {
                if (MessageBox.Show(this,RecycleSummary()+"\r\n手动和自动清理都排除回收站。可前往系统回收站先恢复文件，清空后无法撤销。是否打开？",
                    "单独管理回收站",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                try { Process.Start("explorer.exe","shell:RecycleBinFolder"); }
                catch(Exception e) { MessageBox.Show(this,e.Message,"无法打开回收站"); }
            };
            opts.Controls.Add(recycle);

            var scope=TidyButton("权限与范围",108);
            var system=TidyButton("授权检查系统缓存",145);
            var plan=TidyButton("普通周计划",104);
            var elevated=TidyButton("系统周计划",104);
            scope.Click+=delegate{AccessDetails();};
            system.Click+=delegate{if(!tidyBusy)WeeklyDialog.Request(this,false,tidyChkDriver.Checked);};
            plan.Click+=delegate{if(!tidyBusy){WeeklyDialog.Open(this,false);tidyHint.Text=TidyHintText();}};
            elevated.Click+=delegate{if(!tidyBusy)WeeklyDialog.Request(this,true);};
            opts.Controls.AddRange(new Control[]{scope,system,plan,elevated});
            tidyHint.Text=TidyHintText();
            tidyHint.AutoEllipsis=true;

            // ---- 列表 ----
            tidyList = new TidyGrid();
            tidyList.Dock = DockStyle.Fill;
            tidyList.AutoGenerateColumns = false;
            tidyList.AllowUserToAddRows = false;
            tidyList.AllowUserToDeleteRows = false;
            tidyList.AllowUserToResizeRows = false;
            tidyList.ReadOnly = true;
            tidyList.MultiSelect = false;
            tidyList.RowHeadersVisible = false;
            tidyList.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            tidyList.BorderStyle = BorderStyle.None;
            tidyList.BackgroundColor = ThemeManager.InputBack;
            tidyList.EnableHeadersVisualStyles = false;
            FitResultGrid(tidyList);
            tidyList.Font = new Font("Microsoft YaHei UI", 9F);
            tidyList.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "判定", DataPropertyName = "Verdict", Name = "Verdict", Width = 76, SortMode = DataGridViewColumnSortMode.NotSortable });
            tidyList.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "类别", DataPropertyName = "Category", Name = "Category", Width = 112, SortMode = DataGridViewColumnSortMode.NotSortable });
            tidyList.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "大小", DataPropertyName = "Size", Name = "Size", Width = 96, SortMode = DataGridViewColumnSortMode.NotSortable });
            tidyList.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文件数", DataPropertyName = "Files", Name = "Files", Width = 76, SortMode = DataGridViewColumnSortMode.NotSortable });
            tidyList.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "路径", DataPropertyName = "Path", Name = "Path", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 220, SortMode = DataGridViewColumnSortMode.NotSortable });
            foreach (DataGridViewColumn column in tidyList.Columns)
                if (column.AutoSizeMode != DataGridViewAutoSizeColumnMode.Fill) column.Width = UiMetrics.S(column.Width);
            tidyList.ApplyTheme(ThemeManager.IsDark);
            root.Controls.Add(tidyList, 0, 1);

            // ---- 底部 ----
            Panel foot = new Panel();
            foot.Dock = DockStyle.Fill;
            foot.Height = Math.Max(UiMetrics.S(40), Font.Height * 2 + UiMetrics.S(8));
            root.Controls.Add(foot, 0, 2);

            tidyLedgerBtn = new Button();
            tidyLedgerBtn.Text = "打开台账";
            tidyLedgerBtn.Size = new Size(Math.Max(UiMetrics.S(92), TextRenderer.MeasureText(tidyLedgerBtn.Text, Font).Width + UiMetrics.S(20)), UiMetrics.S(36));
            tidyLedgerBtn.Dock = DockStyle.Right;
            tidyLedgerBtn.Margin = new Padding(6, 0, 0, 0);
            tidyLedgerBtn.Click += delegate { TidyOpenLedger(); };
            foot.Controls.Add(tidyLedgerBtn);

            tidySummary = new Label();
            tidySummary.Text = "点击「扫描预览」看看现在有多少可清理、多少待归档";
            tidySummary.Dock = DockStyle.Fill;
            tidySummary.TextAlign = ContentAlignment.MiddleLeft;
            tidySummary.Font = new Font("Microsoft YaHei UI", 9F);
            tidySummary.ForeColor = ThemeManager.SubText;
            tidySummary.AutoEllipsis = true;
            tidySummary.Padding = new Padding(4, 0, 8, 0);
            tidySummary.UseMnemonic = false;
            foot.Controls.Add(tidySummary);
            tidySummary.BringToFront();

            return page;
        }

        private static void FitResultGrid(DataGridView grid)
        {
            grid.ColumnHeadersHeight = UiMetrics.Reading(34);
            grid.RowTemplate.Height = UiMetrics.Reading(31);
            grid.BorderStyle = BorderStyle.None;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(UiMetrics.S(6), 0, 0, 0);
            grid.DefaultCellStyle.Padding = new Padding(UiMetrics.S(6), 0, 0, 0);
            grid.ShowCellToolTips = true;
        }

        private string TidyHintText(string schedule=null)
        {
            return "归档到 " + tidySettings.ArchiveRoot + " · 下载目录 " + TidyUtil.DownloadsFolder()
                + " · 上次：" + TidyLastRun + " · 普通周计划：" + (schedule??TidySchedule.Status());
        }

        private FlowLayoutPanel TidyFlowRow()
        {
            FlowLayoutPanel row = new FlowLayoutPanel();
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.Dock = DockStyle.Top;
            row.FlowDirection = FlowDirection.LeftToRight;
            row.WrapContents = true;
            row.Margin = new Padding(0, 0, 0, 2);
            return row;
        }

        private Button TidyButton(string text, int width)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = new Size(Math.Max(UiMetrics.S(width), TextRenderer.MeasureText(text, Font).Width + UiMetrics.S(24)), UiMetrics.S(36));
            b.Margin = new Padding(6, 1, 0, 1);
            return b;
        }

        private bool restoringDriver;
        private void TidySaveSettings()
        {
            if(restoringDriver)return;
            bool old=tidySettings.CleanDriverPackages;
            try
            {
                tidySettings.CleanDriverPackages = tidyChkDriver.Checked;
                tidySettings.CleanRecycleBin = false;
                tidyCleanPreview=tidyArchivePreview=tidyScan=null;
                if(tidyList!=null)tidyList.Rows.Clear();
                if(tidySummary!=null)tidySummary.Text="范围已变更，请重新预览";
                tidySettings.Save();
            }
            catch(Exception ex)
            {
                restoringDriver=true;
                try{tidyChkDriver.Checked=tidySettings.CleanDriverPackages=old;}
                finally{restoringDriver=false;}
                AppLog.Error("整理设置",ex);
                tidySummary.Text=FamilyTask.Setting(false,false,false)+" · 已恢复原选项 · "+ex.Message;
                MessageBox.Show(this,tidySummary.Text,"整理设置",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }

        private string tidyNotice = "";
        private void TidyStatus(string message)
        {
            tidyNotice=message ?? "";
            if (tabs!=null && tabs.SelectedIndex==5 && lblStatus!=null) lblStatus.Text=tidyNotice;
        }

        private void TidySetBusy(bool busy, string text)
        {
            tidyBusy = busy;
            if(tidyChkDriver!=null)tidyChkDriver.Enabled=!busy;
            if (tidyScanBtn != null) tidyScanBtn.Enabled = !busy;
            if (tidyCleanBtn != null) tidyCleanBtn.Enabled = !busy;
            if (tidyOrganizeBtn != null) tidyOrganizeBtn.Enabled = !busy;
            if (tidyAiBtn != null) tidyAiBtn.Enabled = !busy;
            TidyStatus(text);
        }

        private void TidyScanAll()
        {
            if (tidyBusy) return;
            TidySetBusy(true, "正在扫描…");
            tidySummary.Text = "正在扫描缓存目录与零散文件…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                TidyScan result = null, junk = null, loose = null;
                string err = "";
                try
                {
                    junk = TidyEngine.ScanJunk(tidySettings, null);
                    loose = TidyEngine.ScanLoose(tidySettings, null);
                    result = new TidyScan();
                    foreach(TidyItem row in junk.Items)result.Add(row);
                    foreach(TidyItem row in loose.Items)result.Add(row);
                    result.Scope.AddRange(junk.Scope);
                    result.Problems.AddRange(junk.Problems);
                    result.Problems.AddRange(loose.Problems);
                }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        tidyScan = result;
                        tidyCleanPreview = result==null ? null : junk;
                        tidyArchivePreview = result==null ? null : loose;
                        TidyFillList();
                        TidySetBusy(false, err.Length > 0 ? "扫描失败：" + err : "扫描完成");
                        if (err.Length > 0) MessageBox.Show(this, "扫描失败：" + err, "睿管", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                }
                catch { }
            });
        }

        private void TidyFillList()
        {
            tidyList.Rows.Clear();
            if (tidyScan == null) return;
            foreach (TidyItem it in tidyScan.Items)
            {
                int index = tidyList.Rows.Add(it.Verdict, it.Category, TidyUtil.FormatSize(it.Bytes), it.Files.ToString(), it.Path);
                DataGridViewRow row = tidyList.Rows[index];
                row.Tag = it;
                row.Cells[4].ToolTipText = it.Path + (it.Note.Length > 0 ? "\r\n" + it.Note : "") + (it.Target.Length > 0 ? "\r\n→ " + it.Target : "");
                if (it.Verdict == "归档")
                    row.DefaultCellStyle.ForeColor = ThemeManager.IsDark ? Color.FromArgb(130, 220, 170) : Color.FromArgb(30, 100, 60);
            }
            long junkBytes = 0;
            long looseBytes = 0;
            int junkCount = 0;
            int looseCount = 0;
            foreach (TidyItem it in tidyScan.Items)
            {
                if (it.Verdict == "归档") { looseBytes += it.Bytes; looseCount++; }
                else { junkBytes += it.Bytes; junkCount++; }
            }
            if(!tidyScan.IsClean)
                foreach(var item in tidyScan.Scope){
                    if(item.Status=="可清理")continue;
                    int idx=tidyList.Rows.Add(item.Status,item.Category,"—","—",item.Note+" · "+item.Reason);
                    tidyList.Rows[idx].Cells[4].ToolTipText=item.Path;
                }
            tidySummary.Text = "可清理 " + junkCount + " 项 / " + TidyUtil.FormatSize(junkBytes)
                + "　待归档 " + looseCount + " 个文件 / " + TidyUtil.FormatSize(looseBytes) + (tidyScan.Problems.Count==0 ? "" : " · 扫描异常 " + tidyScan.Problems.Count);
        }

        private void TidyClean()
        {
            if (tidyBusy) return;
            TidySetBusy(true, "正在扫描垃圾…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                TidyScan junk = null;
                string err = "";
                try { junk = tidyCleanPreview ?? TidyEngine.ScanJunk(tidySettings, null); }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (junk == null)
                        {
                            TidySetBusy(false, "扫描失败");
                            MessageBox.Show(this, "扫描失败：" + err, "睿管", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        if (junk.Items.Count == 0)
                        {
                            TidySetBusy(false, "没有可清理的垃圾");
                            CleanupAccess.Explain(this,junk,"当前无可清理文件 · 核对跳过原因");
                            return;
                        }
                        tidyCleanPreview = junk;
                        TidyScan confirmed = ConfirmTidy(junk);
                        if (confirmed == null)
                        {
                            TidySetBusy(false, "已取消");
                            return;
                        }
                        tidyScan = confirmed;
                        TidyFillList();
                        TidyRunClean(confirmed);
                    });
                }
                catch { }
            });
        }

        private void TidyRunClean(TidyScan scan)
        {
            TidySetBusy(true, "正在清理…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                TidyOutcome o = null;
                string err = "";
                try { o = TidyEngine.Clean(scan, null); }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        TidySetBusy(false, o!=null && o.Complete ? "清理完成" : "清理未全部完成");
                        if (o == null)
                        {
                            MessageBox.Show(this, "清理失败：" + err, "睿管", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        ShowTidyResult(o,"清理");
                    });
                }
                catch { }
            });
        }

        private void TidyOrganize()
        {
            if (tidyBusy) return;
            TidySetBusy(true, "正在扫描零散文件…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                TidyScan loose = null;
                string err = "";
                try { loose = tidyArchivePreview ?? TidyEngine.ScanLoose(tidySettings, null); }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (loose == null)
                        {
                            TidySetBusy(false, "扫描失败");
                            MessageBox.Show(this, "扫描失败：" + err, "睿管", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        if (loose.Items.Count == 0)
                        {
                            TidySetBusy(false, "没有需要整理的文件");
                            MessageBox.Show(this, "没有可安全归档的文件。" + loose.Warnings(), "睿管", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }
                        tidyArchivePreview = loose;
                        TidyScan confirmed = ConfirmTidy(loose);
                        if (confirmed == null)
                        {
                            TidySetBusy(false, "已取消");
                            return;
                        }
                        tidyScan = confirmed;
                        TidyFillList();
                        TidyRunOrganize(confirmed);
                    });
                }
                catch { }
            });
        }

        private void TidyRunOrganize(TidyScan scan)
        {
            TidySetBusy(true, "正在移动…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                TidyOutcome o = null;
                string err = "";
                try { o = TidyEngine.Organize(scan, tidySettings, null); }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        TidySetBusy(false, o!=null && o.Complete ? "整理完成" : "整理未全部完成");
                        if (o == null)
                        {
                            MessageBox.Show(this, "整理失败：" + err, "睿管", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        ShowTidyResult(o,"归档");
                    });
                }
                catch { }
            });
        }

        private void TidyOpenLedger()
        {
            try { Process.Start("explorer.exe", "\"" + TidyUtil.DataDir + "\""); }
            catch { }
        }

        private void ShowTidyTab()
        {
            try
            {
                if (tabs != null && tabs.TabPages.Count > 5) tabs.SelectedIndex = 5;
            }
            catch { }
        }

        private void TidyAskAi()
        {
            if (tidyBusy) return;
            if (tidyScan == null || tidyScan.Items.Count == 0)
            {
                MessageBox.Show(this, "先点「扫描预览」，让 AI 有东西可看。", "睿管", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            FamilyAiConfig cfg = FamilyAiConfig.Load();
            if (!cfg.Ready) {
                if(!AiAccess.Edit(this))return;
                cfg=FamilyAiConfig.Load();
                if(!cfg.Ready)return;
            }
            string body = TidyAi.PrepareRequest(cfg,TidyEngine.BuildDigest(tidyScan,tidySettings,""));
            string destination;
            try {destination=TidyAi.Destination(cfg);}
            catch {MessageBox.Show(this,"请先检查 AI 服务地址。","无法发送");return;}
            body=TidyAi.Confirm(body,delegate(string request) {
                using(var preview=ReviewRequest(destination,request))
                    return preview.ShowDialog(this)==DialogResult.OK;
            });
            if(body==null)return;
            TidySetBusy(true, "AI 复核中…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = "";
                string md = TidyAi.SendApproved(cfg, body, out error);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        TidySetBusy(false, md == null ? "AI 失败" : "AI 完成");
                        if (md == null)
                        {
                            MessageBox.Show(this, "AI 分析失败：" + error, "睿管", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        using (TidyAiForm f = new TidyAiForm("AI 复核 · " + (tidyScan.IsClean ? "垃圾清理" : "零散文件归档"), md))
                            f.ShowDialog(this);
                    });
                }
                catch { }
            });
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,Pack=1)]
        private struct BinInfo { public int Size; public long Bytes,Count; }
        [System.Runtime.InteropServices.DllImport("shell32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string path,ref BinInfo data);
        private static string RecycleSummary()
        {
            try
            {
                var bin=new BinInfo();bin.Size=System.Runtime.InteropServices.Marshal.SizeOf(bin);
                if(SHQueryRecycleBin(null,ref bin)==0)return "回收站约有 "+bin.Count+" 项 · "+TidyUtil.FormatSize(bin.Bytes);
            }
            catch { }
            return "请在系统回收站核对数量和内容。";
        }
        private void ShowTidyResult(TidyOutcome o,string action)
        {
            tidyCleanPreview=tidyArchivePreview=tidyScan=null;
            tidyList.Rows.Clear();
            tidySummary.Text=o.Summary(action).Split(new[]{(char)13,(char)10})[0];
            if(!o.Complete)tidySummary.Text+=" · "+FamilyTask.State(false,o.Failed+o.ScanErrors,o.Skipped,o.LedgerFault,false);
            bool stamped=true;
            string stamp=DateTime.Now.ToString("yyyy-MM-dd HH:mm")+" "+tidySummary.Text;
            while(true)
            {
                try{TidyUtil.StampLastRun(stamp);break;}
                catch(Exception ex)
                {
                    AppLog.Error("整理结果",ex);
                    if(MessageBox.Show(this,ex.Message+"。仅重试保存结果，不重复整理。","记录未保存",
                       MessageBoxButtons.RetryCancel,MessageBoxIcon.Warning)==DialogResult.Retry)continue;
                    stamped=false;tidySummary.Text+=" · 记录未保存";break;
                }
            }
            if(tidyHint!=null)tidyHint.Text=TidyHintText();
            string detail=tidySummary.Text+o.Breakdown()+"\r\n"+String.Join("\r\n",o.Failures);
            if(o.LedgerPath.Length>0)detail+="\r\n台账："+o.LedgerPath;
            CleanupAccess.ShowReport(this,action+(!stamped?" · 记录未保存":o.Complete?"完成":"未全部完成"),detail);
        }

        internal static void RunTidyCommand(string cmd)
        {
            TidySettings s = TidySettings.Load();
            StringBuilder report = new StringBuilder();
            try
            {
                if (cmd == "scan")
                {
                    TidyScan junk = TidyEngine.ScanJunk(s, null);
                    TidyScan loose = TidyEngine.ScanLoose(s, null);
                    if(junk.Problems.Count+loose.Problems.Count!=0)
                    {
                        Environment.ExitCode=1;
                        report.AppendLine(junk.Warnings()+loose.Warnings());
                    }
                    report.AppendLine(CleanupAccess.Describe(junk));
                    report.AppendLine("垃圾 " + junk.Items.Count + " 项 / " + TidyUtil.FormatSize(junk.TotalBytes));
                    foreach (TidyItem it in junk.Items)
                        report.AppendLine("  [垃圾] " + it.Category + " " + TidyUtil.FormatSize(it.Bytes) + " " + it.Path);
                    report.AppendLine("待归档 " + loose.Items.Count + " 个 / " + TidyUtil.FormatSize(loose.TotalBytes));
                    foreach (TidyItem it in loose.Items)
                        report.AppendLine("  [归档] " + it.Category + " " + it.Path + " -> " + it.Target);
                }
                else if (cmd == "clean")
                {
                    TidyScan junk = TidyEngine.ScanJunk(s, null);
                    TidyOutcome o = TidyEngine.Clean(junk, null);
                    report.AppendLine(o.Summary("清理"));
                    report.AppendLine(CleanupAccess.Describe(junk));
                    foreach(string e in o.Failures)report.AppendLine(e);
                    if(!o.Complete)Environment.ExitCode=1;
                    report.AppendLine("台账 " + o.LedgerPath);
                }
                else if (cmd == "organize")
                {
                    TidyScan loose = TidyEngine.ScanLoose(s, null);
                    TidyOutcome o = TidyEngine.Organize(loose, s, null);
                    report.AppendLine(o.Summary("归档"));
                    foreach(string e in o.Failures)report.AppendLine(e);
                    if(!o.Complete)Environment.ExitCode=1;
                    report.AppendLine("台账 " + o.LedgerPath);
                }
                else if (cmd == "schedule-on")
                {
                    string msg = "";
                    bool ok = TidySchedule.Enable(TidySchedule.DefaultDay, TidySchedule.DefaultTime, out msg);
                    if(!ok)Environment.ExitCode=1;
                    report.AppendLine((ok ? "OK " : "FAIL ") + msg);
                    report.AppendLine("状态：" + TidySchedule.Status());
                }
                else if (cmd == "schedule-off")
                {
                    string msg = "";
                    bool ok = TidySchedule.Disable(out msg);
                    if(!ok)Environment.ExitCode=1;
                    report.AppendLine((ok ? "OK " : "FAIL ") + msg);
                }
                else if (cmd == "schedule-run")
                {
                    string msg = "";
                    bool ok = TidySchedule.RunNow(out msg);
                    if(!ok)Environment.ExitCode=1;
                    report.AppendLine((ok ? "OK " : "FAIL ") + msg);
                }
                else if (cmd == "schedule-status")
                {
                    report.AppendLine("任务：" + TidySchedule.TaskName);
                    report.AppendLine("状态：" + TidySchedule.Status());
                }
                else
                {
                    report.AppendLine("未知命令：" + cmd);
                }
            }
            catch (Exception ex)
            {
                Environment.ExitCode=1;
                report.AppendLine("异常：" + ex.Message);
            }
            try
            {
                FamilyWrite.Text(Path.Combine(TidyUtil.DataDir, "cli-" + cmd + ".txt"), report.ToString(), new UTF8Encoding(true));
                // 追加一行运行历史，便于回看每次自动清理
                string sum = "";
                foreach (string line in report.ToString().Split('\n'))
                {
                    string t = line.Trim();
                    if (t.Length == 0) continue;
                    if (t.StartsWith("清理 ") || t.StartsWith("归档 ") || t.StartsWith("OK ") || t.StartsWith("FAIL ") || t.StartsWith("状态："))
                    {
                        sum += " " + t;
                        if (sum.Length > 120) break;
                    }
                }
                File.AppendAllText(Path.Combine(TidyUtil.DataDir, "运行历史.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + cmd + "] " + sum.Trim() + "\r\n",
                    new UTF8Encoding(false));
            }
            catch (Exception ex) { Environment.ExitCode=1;AppLog.Error("整理回执",ex); }
        }
    }
}
