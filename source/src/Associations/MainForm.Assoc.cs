using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace GuardDesktop
{
    public partial class MainForm
    {
        private sealed class AssocGrid : DataGridView, IThemeAware
        {
            internal AssocGrid(){DoubleBuffered=true;}
            public void ApplyTheme(bool dark)
            {
                BackgroundColor=ThemeManager.InputBack;GridColor=ThemeManager.Border;
                var header=ColumnHeadersDefaultCellStyle;
                header.BackColor=header.SelectionBackColor=ThemeManager.SurfaceAlt;
                header.ForeColor=header.SelectionForeColor=ThemeManager.Text;
                DefaultCellStyle.BackColor=ThemeManager.InputBack;
                DefaultCellStyle.ForeColor=ThemeManager.Text;
                DefaultCellStyle.SelectionBackColor=ThemeManager.Mix(ThemeManager.Surface,ThemeManager.Accent,25);
                DefaultCellStyle.SelectionForeColor=ThemeManager.Text;
                Invalidate();
            }
        }

        private AssocGrid assocGrid;
        private ComboBox assocFilter;
        private TextBox assocSearch;
        private Button assocScanBtn,assocChooseBtn,assocWindowsBtn,assocCauseBtn;
        private Label assocSummary,assocDetail,assocHint;
        private CheckBox assocWatch;
        private readonly List<AssocEntry> assocShown=new List<AssocEntry>();
        private AssocReport assocLast;
        private string assocNotice="",assocFooter="";
        private bool assocBusy,assocRendering,assocWatchSetting,assocDialog;
        private readonly HashSet<string> assocOffice=new HashSet<string>(AssocFix.OfficeTypes,AssocFix.IgnoreCase);

        private Button AssocButton(string text,int width,EventHandler action)
        {
            Button b=new Button{Text=text,AccessibleName=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                MinimumSize=new Size(Math.Max(UiMetrics.S(width),TextRenderer.MeasureText(text,Font).Width+UiMetrics.S(20)),UiMetrics.Reading(31)),
                Margin=new Padding(0,2,UiMetrics.S(6),2),Padding=new Padding(5,1,5,1)};
            b.Click+=action;
            return b;
        }
        private static FlowLayoutPanel AssocFlowRow()
        {
            return new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,
                FlowDirection=FlowDirection.LeftToRight,WrapContents=true,Margin=Padding.Empty};
        }
        private static Label AssocLabel(string value)
        {
            return new Label{Text=value,AutoSize=true,Dock=DockStyle.Fill,UseMnemonic=false,Tag="theme-muted",
                Margin=new Padding(0,2,0,3)};
        }
        private TabPage BuildAssocTab()
        {
            var page=new TabPage("打开方式"){BackColor=ThemeManager.FormBack};
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(8),ColumnCount=1,RowCount=5};
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<5;i++)root.RowStyles.Add(i==2?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.AutoSize));
            page.Controls.Add(root);
            var card=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,
                ColumnCount=1,RowCount=3,Padding=new Padding(11,7,11,8),Margin=new Padding(0,0,0,5),Tag="theme-card"};
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int i=0;i<3;i++)card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(card,0,0);
            var title=AssocLabel("打开方式 · 微软应用优先");
            title.Tag=null;title.Font=new Font("Microsoft YaHei UI",10.5F,FontStyle.Bold);
            card.Controls.Add(title,0,0);
            assocHint=AssocLabel("双击设置首选。在 Windows 确认后，返回此页复核实际打开方式。");
            card.Controls.Add(assocHint,0,1);
            var actions=AssocFlowRow();card.Controls.Add(actions,0,2);
            assocScanBtn=AssocButton("扫描复核",86,delegate{AssocScanUi();});
            assocChooseBtn=AssocButton("设置首选",90,delegate{AssocReview();});
            assocChooseBtn.Tag="theme-primary";
            assocWindowsBtn=AssocButton("默认应用",88,delegate{OpenAssocSettings(CurrentAssoc());});
            assocCauseBtn=AssocButton("WPS 排查",92,delegate{ShowAssocSource();});
            assocWatch=new CheckBox{Text="运行时监测",AutoSize=true,AccessibleName="运行时检查默认应用变化",
                Margin=new Padding(3,Math.Max(4,UiMetrics.S(7)),0,2)};
            assocWatch.CheckedChanged+=delegate{if(!assocWatchSetting)ChangeAssocWatch();};
            actions.Controls.AddRange(new Control[]{assocScanBtn,assocChooseBtn,assocWindowsBtn,assocCauseBtn,assocWatch});
            var searchRow=AssocFlowRow();
            searchRow.Margin=new Padding(0,0,0,4);
            assocFilter=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="打开方式筛选",
                Width=Math.Max(UiMetrics.S(125),TextRenderer.MeasureText("反复处理过",Font).Width+32),Margin=new Padding(0,3,7,2),
                DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Font.Height+4};
            assocFilter.DrawItem+=delegate(object sender,DrawItemEventArgs item)
            {
                if(item.Index<0 || item.Index>=assocFilter.Items.Count)return;
                bool selected=(item.State&DrawItemState.Selected)!=0;
                Color bg=selected?ThemeManager.Mix(ThemeManager.Surface,ThemeManager.Accent,22):ThemeManager.InputBack;
                using(var brush=new SolidBrush(bg)) item.Graphics.FillRectangle(brush,item.Bounds);
                TextRenderer.DrawText(item.Graphics,assocFilter.Items[item.Index].ToString(),assocFilter.Font,item.Bounds,
                    ThemeManager.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
                item.DrawFocusRectangle();
            };
            assocFilter.Items.AddRange(new object[]{"待处理","办公文档","反复处理过","其他可选","已暂缓","全部类型"});
            assocFilter.SelectedIndex=0;
            assocSearch=new TextBox{AccessibleName="按扩展名、程序或标识筛选",Width=UiMetrics.S(205),Margin=new Padding(0,6,5,2)};
            var search=AssocLabel("搜索");search.Margin=new Padding(0,5,6,1);
            var reset=new Button{Text="清空",AccessibleName="清空搜索",AutoSize=true,
                AutoSizeMode=AutoSizeMode.GrowAndShrink,Margin=new Padding(0,0,4,0),Padding=new Padding(5,0,5,0)};
            reset.Click+=delegate{assocSearch.Clear();assocSearch.Focus();};
            searchRow.Controls.AddRange(new Control[]{assocFilter,search,assocSearch,reset});
            root.Controls.Add(searchRow,0,1);
            assocGrid=new AssocGrid{Dock=DockStyle.Fill,Margin=new Padding(0,0,0,4),ReadOnly=true,VirtualMode=true,
                AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,RowHeadersVisible=false,
                SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,AccessibleName="默认程序与首选对照",
                EnableHeadersVisualStyles=false,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing};
            FitResultGrid(assocGrid);
            assocGrid.Font=new Font("Microsoft YaHei UI",9F);
            string[] heads={"格式","当前默认程序","首选应用","状态","来源"};
            int[] weights={13,26,26,18,17};int[] widths={57,116,118,88,76};
            for(int i=0;i<heads.Length;i++)
                assocGrid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=heads[i],FillWeight=weights[i],
                    MinimumWidth=UiMetrics.S(widths[i]),AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,
                    SortMode=DataGridViewColumnSortMode.NotSortable});
            assocGrid.CellValueNeeded+=delegate(object s,DataGridViewCellValueEventArgs e)
            {
                if(e.RowIndex<0 || e.RowIndex>=assocShown.Count)return;
                var row=assocShown[e.RowIndex];
                e.Value=e.ColumnIndex==0?row.Ext:e.ColumnIndex==1?row.HandlerText:e.ColumnIndex==2?row.DesiredText:
                    e.ColumnIndex==3?row.State:row.Scope;
            };
            assocGrid.CellFormatting+=delegate(object s,DataGridViewCellFormattingEventArgs e)
            {
                if(e.RowIndex<0||e.RowIndex>=assocShown.Count)return;
                var r=assocShown[e.RowIndex];
                if(e.ColumnIndex==3 && (r.Repeated || !r.Known))
                    e.CellStyle.ForeColor=ThemeManager.IsDark?Color.FromArgb(255,173,158):Color.FromArgb(153,53,33);
                else if(e.ColumnIndex==3 && r.NeedsAction)e.CellStyle.ForeColor=ThemeManager.Accent;
                else if(e.ColumnIndex==4)e.CellStyle.ForeColor=ThemeManager.SubText;
            };
            assocGrid.CellToolTipTextNeeded+=delegate(object s,DataGridViewCellToolTipTextNeededEventArgs e)
            {
                if(e.RowIndex>=0&&e.RowIndex<assocShown.Count)e.ToolTipText=assocShown[e.RowIndex].FullDetail;
            };
            assocGrid.CellDoubleClick+=delegate(object s,DataGridViewCellEventArgs e){if(e.RowIndex>=0)AssocReview();};
            assocGrid.KeyDown+=delegate(object s,KeyEventArgs e)
            {
                if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;AssocReview();}
                else if(e.Control&&e.KeyCode==Keys.F){e.SuppressKeyPress=true;assocSearch.Focus();assocSearch.SelectAll();}
            };
            assocGrid.SelectionChanged+=delegate{if(!assocRendering)AssocSelectionChanged();};
            assocGrid.ApplyTheme(ThemeManager.IsDark);
            root.Controls.Add(assocGrid,0,2);
            assocDetail=AssocLabel("选中一项查看原因，按回车设置首选。");
            assocSummary=AssocLabel("进入此页后自动扫描。");
            root.Controls.Add(assocDetail,0,3);root.Controls.Add(assocSummary,0,4);
            assocFilter.SelectedIndexChanged+=delegate{AssocRender();};
            assocSearch.TextChanged+=delegate{AssocRender();};
            assocSearch.KeyDown+=delegate(object sender,KeyEventArgs key)
            {
                if(key.KeyCode==Keys.Escape){assocSearch.Clear();key.SuppressKeyPress=true;}
                if(key.KeyCode==Keys.Enter&&assocShown.Count>0){assocGrid.Focus();key.SuppressKeyPress=true;}
            };
            page.SizeChanged+=delegate{AssocReflow(page,actions,searchRow);};
            page.VisibleChanged+=delegate{if(page.Visible)AssocReflow(page,actions,searchRow);};
            AssocReflow(page,actions,searchRow);
            if(hoverTip!=null)
            {
                hoverTip.SetToolTip(assocWatch,"睿管运行时每两分钟检查常用和曾反复处理的格式，记录变化并提醒，不会自动改写系统。");
                hoverTip.SetToolTip(assocWindowsBtn,"打开 Windows 设置并尝试填写选中扩展名。返回后自动复核。");
                hoverTip.SetToolTip(assocSearch,"输入扩展名、程序名称或标识，自动查找所有类型。");
            }
            AssocSelectionChanged();
            return page;
        }

        private void AssocReflow(Control p,FlowLayoutPanel buttons,FlowLayoutPanel filters)
        {
            int width=Math.Max(215,p.ClientSize.Width-UiMetrics.S(27));
            buttons.MaximumSize=assocHint.MaximumSize=new Size(Math.Max(192,width-UiMetrics.S(24)),0);
            assocSummary.MaximumSize=assocDetail.MaximumSize=filters.MaximumSize=new Size(width,0);
            foreach(var row in new[]{buttons,filters})
            {
                int needed=0;
                foreach(Control c in row.Controls)
                    needed+=Math.Max(c.MinimumSize.Width,c.AutoSize?c.GetPreferredSize(Size.Empty).Width:c.Width)+c.Margin.Horizontal;
                row.WrapContents=needed>row.MaximumSize.Width;
            }
            assocHint.Visible=p.ClientSize.Height>=UiMetrics.Reading(326);
        }
        private AssocEntry CurrentAssoc()
        {
            int idx=assocGrid==null||assocGrid.CurrentCell==null?-1:assocGrid.CurrentCell.RowIndex;
            return idx>=0&&idx<assocShown.Count?assocShown[idx]:null;
        }

        private void AssocSelectionChanged()
        {
            var row=CurrentAssoc();
            assocChooseBtn.Enabled=!assocBusy && row!=null && row.Known && !AssocFix.IsShellClass(row.Handler);
            assocWindowsBtn.Enabled=!assocBusy;
            assocScanBtn.Enabled=!assocBusy;
            assocWatch.Enabled=!assocBusy;
            if(assocRendering)return;
            if(row==null)
            {
                assocDetail.Text=assocLast==null?"":assocSearch.Text.Trim().Length>0 ? "没有匹配的格式或程序。" :
                    assocFilter.SelectedIndex==0?"当前待处理列表为空，可查看全部类型。":"此筛选下没有项目。";
            }
            else
            {
                string prior=row.History==0 ? "" : " · 旧版处理 "+row.History+" 次";
                if(row.Returns>0)prior+=" · 复发 "+row.Returns+" 次";
                if(row.LastChange.Length>0 && assocGrid.Parent.Height>UiMetrics.Reading(352))prior+=" · 最近变化 "+row.LastChange;
                assocDetail.Text=row.Ext+prior+"　"+row.Detail;
                if(hoverTip!=null)hoverTip.SetToolTip(assocDetail,row.FullDetail);
            }
        }

        internal static bool AssocVisible(AssocEntry e,int filter,string keyword,HashSet<string> office)
        {
            if(keyword.Length>0)
            {
                string values=e.Ext+" "+e.HandlerText+" "+e.Handler+" "+e.DesiredText+" "+e.Owner+" "+e.State+" "+e.Executable;
                return values.IndexOf(keyword,StringComparison.OrdinalIgnoreCase)>=0;
            }
            if(filter==0)return e.NeedsAction;
            if(filter==1)return office.Contains(e.Ext)||AssocWindows.Proprietary(e.Ext)||e.Ext==".pdf";
            if(filter==2)return e.History>=2 || e.Returns>0 || e.Repeated;
            if(filter==3)return e.Optional;
            if(filter==4)return e.Deferred;
            return true;
        }
        private void AssocRender()
        {
            if(assocGrid==null||assocLast==null || assocRendering)return;
            var selected=CurrentAssoc();
            int index=0;
            string query=assocSearch.Text.Trim();
            assocRendering=true;
            assocGrid.SuspendLayout();
            try
            {
                assocGrid.RowCount=0; assocShown.Clear();
                foreach(var e in assocLast.Items)
                {
                    if(!AssocVisible(e,assocFilter.SelectedIndex,query,assocOffice))continue;
                    if(selected!=null && AssocFix.Same(e.Ext,selected.Ext))index=assocShown.Count;
                    assocShown.Add(e);
                }
                assocGrid.RowCount=assocShown.Count;
                if(assocShown.Count>0)assocGrid.CurrentCell=assocGrid[0,index];
                assocGrid.Invalidate();
            }
            finally{assocRendering=false;assocGrid.ResumeLayout();}
            AssocSelectionChanged();
            string status=assocLast.Summary+" · "+(query.Length==0?"显示 ":"全表搜索 ")+assocShown.Count;
            if(assocLast.Warnings.Count>0)status+="　"+assocLast.Warnings[0];
            assocSummary.Text=assocNotice.Length>0?assocNotice:status;
            if(tabs!=null&&tabs.SelectedIndex==6)UpdateStatusForTab();
        }
        private void CopyAssoc()
        {
            if(assocLast==null || assocBusy){SetStatus("请先完成扫描。");return;}
            try
            {
                Clipboard.SetText(AssocFix.ToText(assocLast,assocShown));
                SetStatus("已复制当前列表，共 "+assocShown.Count+" 项。");
            }
            catch(Exception){SetStatus("剪贴板不可用，请稍后重试。");}
        }
        private void ShowAssocTab()
        {
            if(tabs!=null&&tabs.TabPages.Count>6)
            {
                if(tabs.SelectedIndex==6)AssocScanUi();
                else tabs.SelectedIndex=6;
            }
        }
        internal static void RunAssocCommand(string cmd)
        {
            Environment.ExitCode=AssocSources.RunReport(cmd,AssocFix.DataDir);
        }
    }
}
