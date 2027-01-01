using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace GuardDesktop
{
    public partial class MainForm
    {
        internal sealed class AssocChoice
        {
            internal string Title,Hint;
            internal AssocApp App;
            internal bool Auto, Later, Other;
            public override string ToString(){return Title;}
        }
        internal static List<AssocChoice> ChoicesFor(AssocEntry entry,List<AssocApp> options)
        {
            var values=new List<AssocChoice>();
            if(entry.Native!=null)
                values.Add(new AssocChoice{App=entry.Native,Title=entry.Native.Name+"　·　微软首选",Auto=true,
                    Hint="按这台电脑的微软应用登记复核。进入系统设置后选择 "+entry.Native.Name+"。"});
            foreach(var option in options)
            {
                if(entry.Native!=null && AssocFix.Same(entry.Native.Id,option.Id))continue;
                string tail=AssocFix.Same(option.Id,entry.Handler)?"　·　当前使用":"　·　已登记";
                values.Add(new AssocChoice{App=option,Title=option.Name+tail,
                    Hint="只为 "+entry.Ext+" 记住此偏好，实际关联由 Windows 确认。标识 "+option.Id});
            }
            values.Add(new AssocChoice{Other=true,Title="在 Windows 中选择其他应用…",
                Hint="按格式查找应用。完成选择后回到睿管，复核实际程序，必要时将它记为首选。"});
            values.Add(new AssocChoice{Later=true,Title="暂不指定　·　保留现状",
                Hint="暂缓本项，不改动现有程序。可在「已暂缓」中重新选择。"});
            return values;
        }

        private Form AssocDialogForm(string title,int width,int height)
        {
            var form=new Form{Text=title,StartPosition=FormStartPosition.CenterParent,Font=Font,
                MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,AutoScaleMode=AutoScaleMode.None};
            ThemeManager.Prepare(form);
            var area=Screen.FromControl(this).WorkingArea;
            form.MinimumSize=new Size(Math.Min(area.Width,UiMetrics.S(425)),Math.Min(area.Height,UiMetrics.S(315)));
            form.ClientSize=new Size(Math.Min(area.Width-38,UiMetrics.Reading(width)),
                Math.Max(230,Math.Min(area.Height-75,UiMetrics.Reading(height))));
            return form;
        }

        private static TableLayoutPanel DialogLayout(Form form)
        {
            var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(UiMetrics.S(13)),ColumnCount=1,RowCount=3};
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            form.Controls.Add(root);return root;
        }
        private static void LimitWidth(Control parent,params Control[] items)
        {
            EventHandler fit=delegate
            {
                int width=Math.Max(184,parent.ClientSize.Width-parent.Padding.Horizontal-UiMetrics.S(22));
                foreach(Control c in items)c.MaximumSize=new Size(width,0);
            };
            parent.ClientSizeChanged+=fit;fit(null,EventArgs.Empty);
        }
        internal sealed class AssocPicker
        {
            internal Form Window;
            internal ListBox List;
            internal Button Apply,Go,Cancel;
            internal AssocChoice Pick { get{return List.SelectedItem as AssocChoice;} }
        }
        internal AssocPicker BuildAssocPicker(AssocEntry entry,List<AssocApp> options)
        {
            var dlg=AssocDialogForm("打开方式 · "+entry.Ext,524,365);
            var layout=DialogLayout(dlg);
            var title=AssocLabel(entry.Ext+"    当前默认程序  "+entry.HandlerText);
            title.Tag=null;title.Font=new Font(Font,FontStyle.Bold);
            layout.Controls.Add(title,0,0);
            var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
            layout.Controls.Add(scroll,0,1);
            var body=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,RowCount=5};
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            for(int n=0;n<body.RowCount;n++)body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            scroll.Controls.Add(body);
            string why=entry.History>0?"旧版处理过 "+entry.History+" 次。":"";
            if(entry.TargetMissing)why+="原首选已不可用。";
            if(entry.Native==null)why+="没有找到支持此格式的微软应用，请自行选择。";
            else why+="系统候选为 "+entry.Native.Name+"。";
            var desc=AssocLabel(why);
            var instruction=AssocLabel("为 "+entry.Ext+" 选择首选应用");
            instruction.Tag=null;
            var choice=new ListBox{Dock=DockStyle.Top,IntegralHeight=false,BorderStyle=BorderStyle.None,
                BackColor=ThemeManager.InputBack,ForeColor=ThemeManager.Text,AccessibleName=instruction.Text,
                ItemHeight=Math.Max(UiMetrics.Reading(28),Font.Height+8),DrawMode=DrawMode.OwnerDrawFixed,
                Margin=new Padding(0,4,2,8)};
            choice.DrawItem+=delegate(object sender,DrawItemEventArgs item)
            {
                if(item.Index<0||item.Index>=choice.Items.Count)return;
                bool selected=(item.State&DrawItemState.Selected)!=0;
                Color bg=selected?ThemeManager.Mix(ThemeManager.Surface,ThemeManager.Accent,26):ThemeManager.InputBack;
                using(var brush=new SolidBrush(bg))item.Graphics.FillRectangle(brush,item.Bounds);
                int edge=UiMetrics.S(14);
                var oval=new Rectangle(item.Bounds.Left+UiMetrics.S(10),item.Bounds.Top+(item.Bounds.Height-edge)/2,edge,edge);
                var state=item.Graphics.Save();
                item.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var pen=new Pen(selected?ThemeManager.Accent:ThemeManager.SubText,1.5f))item.Graphics.DrawEllipse(pen,oval);
                if(selected)using(var brush=new SolidBrush(ThemeManager.Accent))
                    item.Graphics.FillEllipse(brush,Rectangle.Inflate(oval,-3,-3));
                item.Graphics.Restore(state);
                var text=Rectangle.FromLTRB(oval.Right+UiMetrics.S(8),item.Bounds.Top,item.Bounds.Right-3,item.Bounds.Bottom);
                TextRenderer.DrawText(item.Graphics,choice.Items[item.Index].ToString(),choice.Font,text,ThemeManager.Text,
                    TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
                item.DrawFocusRectangle();
            };
            var hint=AssocLabel("");
            var next=AssocLabel("保存首选只更新睿管记录。更改实际程序请在 Windows 中确认。");
            body.Controls.Add(desc,0,0);body.Controls.Add(instruction,0,1);body.Controls.Add(choice,0,2);
            body.Controls.Add(hint,0,3);body.Controls.Add(next,0,4);
            var bar=AssocFlowRow();layout.Controls.Add(bar,0,2);
            var save=AssocButton("保存首选",85,delegate{dlg.DialogResult=DialogResult.OK;});
            var go=AssocButton("保存并去设置",117,delegate{dlg.DialogResult=DialogResult.Yes;});
            go.Tag="theme-primary";
            var cancel=AssocButton("取消",68,delegate{dlg.DialogResult=DialogResult.Cancel;});
            bar.Controls.AddRange(new Control[]{save,go,cancel});
            dlg.CancelButton=cancel;
            LimitWidth(layout,title,bar); LimitWidth(scroll,desc,instruction,hint,next);
            var model=new AssocPicker{Window=dlg,List=choice,Apply=save,Go=go,Cancel=cancel};
            choice.SelectedIndexChanged+=delegate
            {
                var val=model.Pick;
                hint.Text=val==null?"你可选已登记的程序，也可暂不指定。":val.Hint;
                go.Enabled=val!=null&&!val.Later;
                save.Enabled=val!=null&&!val.Other;
                go.Text=val!=null&&val.Other?"去系统设置":"保存并去设置";
                save.Text=val!=null&&val.Later?"暂不指定":"保存首选";
            };
            var values=ChoicesFor(entry,options);
            foreach(var c in values)choice.Items.Add(c);
            choice.Height=Math.Min(values.Count,5)*choice.ItemHeight+2;
            int initial=entry.Deferred?values.FindIndex(v=>v.Later):
                entry.Target==null?-1:values.FindIndex(v=>v.App!=null&&AssocFix.Same(v.App.Id,entry.Target.Id));
            // An unsupported extension must never default to the first third-party registration.
            choice.SelectedIndex=initial;
            if(initial<0){save.Enabled=go.Enabled=false;hint.Text="请先选择一项。取消会保留现状。";}
            ThemeManager.Apply(dlg);
            return model;
        }
        private void AssocReview()
        {
            var row=CurrentAssoc();
            if(assocBusy||assocDialog||row==null||!row.Known||AssocFix.IsShellClass(row.Handler))return;
            assocDialog=true;
            bool launch=false,refresh=false;
            AssocApp target=null;
            try
            {
                var profile=AssocProfile.Load(AssocFix.DataDir);
                if(profile.Failure.Length>0)throw new InvalidOperationException(profile.Failure);
                List<AssocApp> choices;
                using(var windows=new AssocWindows(new List<string>()))
                {
                    var now=windows.Read(row.Ext);
                    if(!SameAssocSource(row,now))throw new InvalidOperationException("关联已经变化，请重新复核。");
                    choices=windows.Options(now);
                }
                var picker=BuildAssocPicker(row,choices);
                using(picker.Window)
                {
                    DialogResult answer=picker.Window.ShowDialog(this);
                    var decision=picker.Pick;
                    if(answer!=DialogResult.Yes && answer!=DialogResult.OK)return;
                    if(decision==null)return;
                    if(!decision.Other)
                    {
                        using(var windows=new AssocWindows(new List<string>()))
                        {
                            var current=windows.Read(row.Ext);
                            if(!SameAssocSource(row,current))throw new InvalidOperationException("选择期间默认程序已变化，请核对新结果。");
                            if(!decision.Auto&&!decision.Later&&windows.ResolveChoice(current,AssocGoal.From(decision.App))==null)
                                throw new InvalidOperationException("候选已失效，请重新选择。");
                        }
                        var goal=AssocGoal.From(decision.App);
                        goal.Automatic=decision.Auto;
                        if(decision.Later)goal.WhenDeferred=row.Handler;
                        profile.Choose(row.Ext,goal);
                        profile.Save(AssocFix.DataDir);
                        assocAwaiting=row.Ext;
                        refresh=true;
                    }
                    launch=answer==DialogResult.Yes&&!decision.Later;
                    target=decision.App;
                }
            }
            catch(Exception ex)
            {
                refresh=true;
                MessageBox.Show(this,ex.Message,"首选未保存",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            finally{assocDialog=false;}
            if(launch)GoToWindows(row.Ext,target);
            else if(refresh)AssocScanUi();
        }
        internal static bool SameAssocSource(AssocEntry old,AssocEntry now)
        {
            return old.Known && now.Known && AssocFix.Same(old.Ext,now.Ext) && AssocFix.Same(old.Handler,now.Handler)
                && AssocFix.Same(old.Executable,now.Executable)
                && AssocFix.Same(old.Native==null?"":old.Native.Id,now.Native==null?"":now.Native.Id);
        }
        private void OpenAssocSettings(AssocEntry entry)
        {
            if(assocBusy||assocDialog)return;
            GoToWindows(entry==null?"*":entry.Ext,entry==null?null:entry.Target);
        }
        readonly RayGuardAssoc.SettingsSearch locator=new RayGuardAssoc.SettingsSearch();
        private void GoToWindows(string ext,AssocApp target)
        {
            try
            {
                assocAwaiting=ext;
                assocFooter=ext=="*"?"返回后将重新核实。":"请在 Windows 中选择 "+ext+" 的应用，返回后复核。";
                UpdateStatusForTab();
                locator.Cancel();
                bool byType=RayGuardAssoc.Review.ValidExt(ext);
                var clock=System.Diagnostics.Stopwatch.StartNew();
                AssocSources.OpenSettings(byType ? null : target);
                if(byType) locator.Begin(ext,clock,delegate(int token,string message) {
                    try {
                        BeginInvoke((MethodInvoker)delegate {
                            if(!locator.IsCurrent(token)||assocStopping||assocAwaiting!=ext)return;
                            assocFooter=message;
                            if(tabs.SelectedIndex==6) UpdateStatusForTab();
                        });
                    } catch(InvalidOperationException) {}
                });
            }
            catch(Exception)
            {
                assocAwaiting="";
                MessageBox.Show(this,"无法打开系统设置。请前往 Windows 设置 → 应用 → 默认应用，按扩展名选择后点「扫描复核」。",
                    "打开方式",MessageBoxButtons.OK,MessageBoxIcon.Information);
                AssocScanUi();
            }
        }
        internal Form BuildWpsReview()
        {
            var dlg=AssocDialogForm("WPS · 防止重复关联",535,385);
            var layout=DialogLayout(dlg);
            var title=AssocLabel("先检查 WPS 的升级设置，再复核默认应用");
            title.Tag=null; title.Font=new Font(Font,FontStyle.Bold);
            layout.Controls.Add(title,0,0);
            var guide=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,WordWrap=true,
                Text=AssocSources.WpsAdvice,AccessibleName="WPS 文件关联排查步骤",Dock=DockStyle.Fill,Margin=new Padding(0,6,0,7)};
            layout.Controls.Add(guide,0,1);
            var buttons=AssocFlowRow();layout.Controls.Add(buttons,0,2);
            var tool=AssocButton("打开 WPS 配置工具",155,delegate{dlg.DialogResult=DialogResult.OK;});
            var close=AssocButton("关闭",70,delegate{dlg.DialogResult=DialogResult.Cancel;});
            tool.Tag="theme-primary";buttons.Controls.AddRange(new Control[]{tool,close});
            dlg.CancelButton=close;
            LimitWidth(layout,title,buttons);
            ThemeManager.Apply(dlg);
            return dlg;
        }
        private void ShowAssocSource()
        {
            if(assocDialog)return;
            assocDialog=true;
            try
            {
                using(var dlg=BuildWpsReview())
                {
                    if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                }
                AssocSources.OpenWps();
                assocAwaiting="*";
            }
            catch(Exception ex)
            {
                MessageBox.Show(this,ex.Message,"WPS 关联设置",MessageBoxButtons.OK,MessageBoxIcon.Information);
            }
            finally{assocDialog=false;}
        }
    }
}
