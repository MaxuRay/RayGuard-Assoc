using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace GuardDesktop
{
    public partial class MainForm
    {
        private System.Windows.Forms.Timer assocTicker;
        private bool assocPendingScan, assocWatching, assocStopping;
        private string assocAwaiting="";
        private DateTime assocLastCheck=DateTime.MinValue;

        private void StartAssocChecks()
        {
            if(assocTicker!=null||assocStopping)return;
            assocTicker=new System.Windows.Forms.Timer{Interval=120000};
            assocTicker.Tick+=delegate
            {
                if(!assocWatching || assocBusy || assocDialog || assocStopping || tidyBusy)return;
                if((DateTime.UtcNow-assocLastCheck).TotalSeconds<40)return;
                BeginAssocCheck(tabs.SelectedIndex==6 && Visible && WindowState!=FormWindowState.Minimized,true);
            };
            assocTicker.Start();
            Activated+=OnAssocReturn;
            if(!assocBusy) BeginAssocCheck(tabs.SelectedIndex==6,tabs.SelectedIndex!=6);
        }
        private void StopAssocChecks()
        {
            locator.Cancel(); assocStopping=true;
            Activated-=OnAssocReturn;
            if(assocTicker!=null){assocTicker.Stop();assocTicker.Dispose();assocTicker=null;}
        }
        private void OnAssocReturn(object sender,EventArgs args)
        {
            locator.Cancel();
            if(assocStopping||assocDialog||tabs==null||tabs.SelectedIndex!=6)return;
            if(assocAwaiting.Length>0 || (DateTime.UtcNow-assocLastCheck).TotalSeconds>=30)AssocScanUi();
        }
        private void AssocScanUi()
        {
            locator.Cancel();
            if(assocStopping||assocDialog||!IsHandleCreated)return;
            if(assocBusy){assocPendingScan=true;return;}
            BeginAssocCheck(true,false);
        }
        private void ShowAssocBusy(bool busy,string message)
        {
            assocBusy=busy;
            assocNotice=message;
            if(assocSummary!=null && message.Length>0)assocSummary.Text=message;
            AssocSelectionChanged();
            if(tabs!=null&&tabs.SelectedIndex==6)UpdateStatusForTab();
        }

        private void BeginAssocCheck(bool full,bool automatic)
        {
            if(assocBusy||assocStopping||assocDialog)return;
            string folder=AssocFix.DataDir;
            string toVerify=full && !automatic?assocAwaiting:"";
            assocFooter="";
            ShowAssocBusy(true,full?"正在核对 Windows 实际打开方式…":"");
            ThreadPool.QueueUserWorkItem(delegate
            {
                AssocReport report=null;
                AssocProfile settings=null;
                string problem="";
                try
                {
                    settings=AssocProfile.Load(folder);
                    var warnings=new List<string>();
                    if(settings.Failure.Length!=0)warnings.Add(settings.Failure);
                    if(full || settings.Watch)
                    {
                        var history=AssocProfile.History(folder,warnings);
                        report=AssocFix.Scan(settings,history,full,settings.Watch);
                        report.Warnings.InsertRange(0,warnings);
                        if(settings.Dirty && settings.Watch)
                        {
                            try{settings.Save(folder);}
                            catch(Exception ex){report.Warnings.Insert(0,"变化记录未保存。"+ex.Message);settings.Watch=false;}
                        }
                    }
                }
                catch(Exception ex){ problem="读取默认应用失败，未改动系统。"+ex.GetType().Name; }
                try
                {
                    if(!IsHandleCreated||IsDisposed||Disposing||assocStopping)return;
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if(IsDisposed||Disposing||assocStopping)return;
                        assocLastCheck=DateTime.UtcNow;
                        if(settings!=null)SetAssocWatch(settings.Watch);
                        if(full && problem.Length==0)
                        {
                            assocLast=report;
                            if(toVerify.Length>0 && report!=null)
                            {
                                assocFooter=VerifyAssocMessage(report,toVerify);
                                if(assocAwaiting==toVerify)assocAwaiting="";
                            }
                            else assocFooter="";
                        }
                        if(problem.Length>0)
                        {
                            if(full)assocLast=null;
                            AppLog.Info("打开方式",problem);
                        }
                        if(report!=null)
                        {
                            if(report.Changed>0)NotifyAssocChanges(report);
                            if(report.Warnings.Count>0)AppLog.Info("打开方式",report.Warnings[0]);
                        }
                        ShowAssocBusy(false,problem);
                        if(full && assocLast!=null)AssocRender();
                        else if(full)
                        {
                            assocShown.Clear();assocGrid.RowCount=0;
                            assocDetail.Text="请重新扫描。"; AssocSelectionChanged();
                        }
                        else if(tabs.SelectedIndex==6 && assocLast!=null)AssocRender();
                        if(assocPendingScan)
                        {
                            assocPendingScan=false;
                            if(tabs.SelectedIndex==6)AssocScanUi();
                        }
                    });
                }
                catch(InvalidOperationException){ }
            });
        }

        internal static string VerifyAssocMessage(AssocReport report,string ext)
        {
            if(ext=="*")return "已重新读取系统默认应用，待处理 "+report.Pending+" 项。";
            AssocEntry e=report.Items.Find(x=>AssocFix.Same(x.Ext,ext));
            if(e==null || !e.Known)return ext+" 未能核实，请重试。";
            if(e.Deferred)return ext+" 已暂缓，未改系统。";
            if(!e.HasApp)return ext+" 仍未指定，请在 Windows 中完成选择。";
            if(e.Target!=null && AssocFix.Same(e.Handler,e.Target.Id))return ext+" 已核实，当前默认应用为 "+e.HandlerText+"。";
            if(e.Target!=null)return ext+" 仍由 "+e.HandlerText+" 打开，与首选不同。";
            return ext+" 当前为 "+e.HandlerText+"，请核对首选。";
        }

        private void NotifyAssocChanges(AssocReport report)
        {
            var changed=report.Items.FindAll(e=>e.WasChanged && e.NeedsAction);
            if(changed.Count==0)return;
            string text=changed[0].Ext+" 等 "+changed.Count+" 项默认应用发生变化，请在「打开方式」复核。";
            if(changed.Count==1)text=changed[0].Ext+" 默认应用发生变化，请在「打开方式」复核。";
            AppLog.Info("打开方式",text);
            if(assocFooter.Length==0)assocFooter=text;
            if(tray!=null && tray.Visible)
            {
                try{tray.ShowBalloonTip(5000,"睿管 · 打开方式",text,ToolTipIcon.Warning);}
                catch(InvalidOperationException){ }
            }
            else if(tabs!=null&&tabs.SelectedIndex!=6&&!tidyBusy && lblStatus!=null)
            {
                lblStatus.Text=text;
            }
        }
        private void SetAssocWatch(bool value)
        {
            assocWatchSetting=true;
            try{assocWatching=value;assocWatch.Checked=value;}
            finally{assocWatchSetting=false;}
        }
        private void ChangeAssocWatch()
        {
            bool desired=assocWatch.Checked;
            if(assocBusy || assocStopping){SetAssocWatch(assocWatching);return;}
            try
            {
                var p=AssocProfile.Load(AssocFix.DataDir);
                if(p.Failure.Length>0)throw new InvalidOperationException(p.Failure);
                p.Watch=desired;
                p.Save(AssocFix.DataDir);
                SetAssocWatch(desired);
                if(desired)AssocScanUi();
                else SetStatus("已暂停运行时监测，仍可手动复核。");
            }
            catch(Exception ex)
            {
                SetAssocWatch(assocWatching);
                MessageBox.Show(this,ex.Message,"监测设置未保存",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
        private string AssocStatus()
        {
            if(assocNotice.Length>0)return assocNotice;
            if(assocFooter.Length>0)return assocFooter;
            if(assocLast==null)return "打开方式 · 扫描后查看实际默认应用";
            return "打开方式 · "+(assocWatching?"运行时监测":"仅手动复核")+" · "+assocLast.Pending+" 项待处理";
        }
    }
}
