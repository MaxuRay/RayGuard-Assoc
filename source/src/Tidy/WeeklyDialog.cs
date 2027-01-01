using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;
using Plan=GuardDesktop.TidySchedule.Plan;

namespace GuardDesktop
{
    internal sealed class WeeklyDialog:Form
    {
        internal const string LocationHint="系统计划需要受保护的程序副本。请自行将可信版本放在 Program Files 下由管理员管理的独立目录，确保普通账户不可写，再从该目录启动。普通计划和单次复核无需此步骤。";
        readonly bool high;
        readonly WeeklyManager manager;
        readonly Label status=new Label{AutoSize=true,UseMnemonic=false};
        readonly ComboBox day=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList};
        readonly DateTimePicker time=new DateTimePicker{Format=DateTimePickerFormat.Custom,CustomFormat="HH:mm",ShowUpDown=true};
        readonly CheckBox driver=new CheckBox{Text="包含已安装驱动的安装包缓存",AutoSize=true};
        readonly Button save=Btn("创建"),pause=Btn("暂停"),restore=Btn("还原上次设置"),remove=Btn("删除"),recover=Btn("恢复中断"),run=Btn("立即运行");
        Book book;
        static Button Btn(string label){return new Button{AutoSize=true,Text=label,Padding=new Padding(5,3,5,3)};}
        static Label Note(string text){return new Label{Text=text,AutoSize=true,MaximumSize=new Size(UiMetrics.S(610),0),Padding=new Padding(2,6,2,6),UseMnemonic=false};}
        internal static void Open(IWin32Window owner,bool high)
        {
            if(!WeeklyManager.CanAccess(high)){
                MessageBox.Show(owner,high?WeeklyManager.SystemHint:WeeklyManager.OrdinaryHint,
                    "周计划权限不匹配",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return;
            }
            using(var f=new WeeklyDialog(high,new WeeklyManager(high)))f.ShowDialog(owner);
        }
        internal WeeklyDialog(bool elevated,WeeklyManager service)
        {
            high=elevated;manager=service;
            Text=(high?"系统缓存":"当前用户缓存")+" · 独立周计划";
            Font=new Font("Microsoft YaHei UI",9.5f);
            StartPosition=FormStartPosition.CenterParent;MinimizeBox=false;MaximizeBox=false;ShowInTaskbar=false;
            ClientSize=new Size(UiMetrics.S(680),UiMetrics.S(468));AutoScroll=true;
            var layout=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,Dock=DockStyle.Top,Padding=new Padding(16)};
            Controls.Add(layout);
            layout.Controls.Add(Note(high?"最高可用权限 · 仅系统临时文件、更新缓存、错误报告、预读和内核日志。不会遍历个人目录。":
                "普通权限 · 仅当前用户临时文件、显卡缓存、崩溃转储和包管理器缓存。系统缓存需要单独设置。"));
            status.MaximumSize=new Size(UiMetrics.S(605),0);layout.Controls.Add(status);
            foreach(var d in TidySchedule.Days)day.Items.Add("周"+TidySchedule.DayZh(d));
            var selectors=new FlowLayoutPanel{AutoSize=true,Margin=new Padding(0,12,0,2)};
            selectors.Controls.AddRange(new Control[]{day,time});layout.Controls.Add(selectors);
            if(high)layout.Controls.Add(driver);
            layout.Controls.Add(Note("仅登录时执行，错过后可补跑。任务按当时的规则重新扫描，直接删除可清理文件，不经过回收站。本次手动排除不适用于周计划。"));
            var actions=new FlowLayoutPanel{AutoSize=true,MaximumSize=new Size(UiMetrics.S(615),0)};
            actions.Controls.AddRange(new Control[]{save,pause,restore,remove,recover,run});
            layout.Controls.Add(actions);
            var refresh=Btn("刷新");var result=Btn("上次结果");var close=Btn("关闭");
            var footer=new FlowLayoutPanel{AutoSize=true};footer.Controls.AddRange(new Control[]{refresh,result,close});layout.Controls.Add(footer);
            if(!high){
                var migrate=Btn("旧计划迁移");
                migrate.Click+=delegate{LegacyDialog.Open(this);Reload();};
                footer.Controls.Add(migrate);
            }
            close.DialogResult=DialogResult.Cancel;CancelButton=close;
            refresh.Click+=delegate{Reload();};
            result.Click+=delegate{
                try{
                    var file=Path.Combine(CleanupAccess.Folder(high),"last-run.txt");
                    TidyNative.CheckPath(file,false);
                    if(new FileInfo(file).Length>1048576)throw new IOException("报告过长，请在本机查看。");
                    CleanupAccess.ShowReport(this,"上次计划结果",File.ReadAllText(file));
                }catch(Exception ex){MessageBox.Show(this,"暂无可读取的报告。"+ex.Message);}
            };
            save.Click+=delegate{Change(book.Current==null?"create":"edit",save.Text);};
            pause.Click+=delegate{Change(book.Current.Paused?"resume":"pause",pause.Text);};
            restore.Click+=delegate{Change("restore",restore.Text);};remove.Click+=delegate{Change("delete",remove.Text);};
            recover.Click+=delegate{Change("recover",recover.Text);};run.Click+=delegate{Change("run",run.Text);};
            Reload();
        }
        void Reload()
        {
            string detail;
            try{book=manager.Inspect(out detail);}catch(Exception e){book=null;detail="已锁定 · "+e.GetBaseException().Message;}
            status.Text=detail;
            bool ready=book!=null&&!book.Changing;
            var p=book==null?null:book.Current;
            save.Enabled=day.Enabled=time.Enabled=driver.Enabled=ready;
            remove.Enabled=pause.Enabled=ready&&p!=null;
            run.Enabled=ready&&p!=null&&!p.Paused;restore.Enabled=ready&&book.Previous!=null;
            recover.Enabled=book!=null&&book.Changing;
            save.Text=p==null?"创建计划":"保存改期";pause.Text=p!=null&&p.Paused?"恢复执行":"暂停";
            day.SelectedIndex=Array.IndexOf(TidySchedule.Days,p==null?"FRI":p.Day);
            time.Value=DateTime.Today.Add(TimeSpan.ParseExact(p==null?"20:00":p.Time,@"hh\:mm",System.Globalization.CultureInfo.InvariantCulture));
            driver.Checked=p!=null&&p.Driver;
        }
        void Change(string op,string action)
        {
            var plan=op=="restore"?book.Previous:book.Current;
            if(op=="edit"||op=="create"){
                plan=TidySchedule.New(high,TidySchedule.Days[day.SelectedIndex],time.Value.ToString("HH:mm",System.Globalization.CultureInfo.InvariantCulture),driver.Checked);
                plan.Paused=book.Current!=null&&book.Current.Paused;
            }
            if(op=="resume"||op=="pause"){plan=plan.Copy();plan.Paused=op=="pause";}
            string prompt=action+" · "+(plan==null?"恢复到未登记状态":plan.Text)+"\r\n范围为"+(high?"系统缓存，使用最高可用权限":"当前用户缓存，使用普通权限")+
                "。\r\n"+Application.ExecutablePath+"\r\n"+(op=="run"?"将立即请求删除符合规则的缓存，无法撤销。":"请核对账户、时刻和权限。")+"\r\n"+TidySchedule.Sid;
            if(book.Transfer!=null && op!="run")prompt+="\r\n更改后需恢复到迁移时的配置才能回退旧计划。";
            if(MessageBox.Show(this,prompt,"确认周计划",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            string message;bool ok=manager.Change(op,plan,book.Current,out message);
            Reload();MessageBox.Show(this,message,ok?"周计划":"未完成");
        }
        internal static string FallbackText(bool plan,string reason)
        {
            return reason+"\r\n系统权限不会转给普通操作。是否仅打开"+(plan?"普通周计划管理窗口":"普通权限范围预览")+"？";
        }
        internal static void OfferOrdinary(bool plan,Func<bool> accept,Action schedule,Action review)
        {
            if(!accept())return;
            if(plan)schedule();else review();
        }
        static void Fallback(MainForm owner,bool plan,string reason)
        {
            if(owner.IsDisposed || owner.Disposing)return;
            if(CleanupAccess.Elevated()){
                MessageBox.Show(owner,reason+"\r\n"+(plan?WeeklyManager.OrdinaryHint:"如需普通预览，请以普通权限重新打开睿管。"),"系统操作未完成");
                return;
            }
            OfferOrdinary(plan,()=>MessageBox.Show(owner,FallbackText(plan,reason),"系统操作未完成",
                MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)==DialogResult.Yes,
                ()=>Open(owner,false),owner.AccessDetails);
        }
        internal static void Request(MainForm owner,bool plan,bool driver=false)
        {
            if(plan){
                string issue=CleanupAccess.LocationIssue(Application.ExecutablePath);
                if(issue!=""){
                    Fallback(owner,true,issue+"\r\n当前位置 "+Application.ExecutablePath+"\r\n\r\n"+LocationHint+
                        "\r\n请先校验下载包摘要。退出所有副本，再从受保护目录启动并重新检查。程序不会自行复制或修改权限。");
                    return;
                }
            }
            string prompt=plan?"打开独立的系统计划管理窗口。创建任务仍需单独确认。":"仅扫描固定系统缓存。扫描后可排除单项，确认清单前不删除文件。";
            if(driver)prompt+="本次包含已安装驱动包缓存。";
            if(MessageBox.Show(owner,prompt+"\r\n是否继续请求 Windows 管理员授权？","按需授权",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            Process child=null;
            try{
                child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,(plan?"--system-week ":"--system-review ")+TidySchedule.Sid+(driver?" driver":""))
                    {UseShellExecute=true,Verb="runas",WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory});
                if(child==null)throw new IOException("未收到授权窗口的启动回执。");
                child.Exited+=delegate{
                    int exit=-1;
                    try{exit=child.ExitCode;}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                    finally{child.Dispose();}
                    if(exit!=0)try{owner.BeginInvoke((MethodInvoker)delegate{Fallback(owner,plan,"系统窗口未成功完成，请核对授权账户和权限。");});}
                    catch(InvalidOperationException){}
                };
                child.EnableRaisingEvents=true;
            }catch(Exception e){
                if(child!=null)child.Dispose();
                Fallback(owner,plan,"授权已取消或无法确认启动。"+e.Message);
            }
        }
    }
    public partial class MainForm
    {
        // Narrow elevated process, no overview, log reader, AI, scheduler creation or profile load.
        MainForm(bool reviewOnly)
        {
            if(!reviewOnly)throw new ArgumentException();
            Font=new Font("Microsoft YaHei UI",9F);
        }
        internal static void SystemReview(bool driver)
        {
            var scan=CleanupAccess.Scan(TidyEngine.BuildRules(),true,driver,null);
            CleanupAccess.Explain(null,scan,"系统缓存权限与扫描结果 · 关闭后核对清单");
            if(scan.Plan.Count==0)return;
            using(var host=new MainForm(true))
            using(var dlg=host.BuildTidyReview(scan)){
                if(dlg.ShowDialog()!=DialogResult.OK||dlg.Confirmed==null)return;
                var report=TidyEngine.Clean(dlg.Confirmed,null);
                CleanupAccess.ShowReport(null,"系统缓存结果",report.Summary("系统清理")+"\r\n"+String.Join("\r\n",report.Failures)+"\r\n"+report.LedgerPath);
            }
        }
        internal void AccessDetails()
        {
            if(tidyBusy)return;
            if(tidyCleanPreview!=null){CleanupAccess.Explain(this,tidyCleanPreview,"清理范围 · 上次预览");return;}
            TidySetBusy(true,"正在核对权限…");
            System.Threading.ThreadPool.QueueUserWorkItem(delegate{
                TidyScan scan=null;string error="";
                try{scan=TidyEngine.ScanJunk(tidySettings,null);}catch(Exception e){error=e.Message;}
                try{BeginInvoke((MethodInvoker)delegate{
                    TidySetBusy(false,"权限核对结束");
                    if(scan!=null)CleanupAccess.Explain(this,scan,"清理范围与权限");
                    else MessageBox.Show(this,error);
                });}catch(InvalidOperationException){}
            });
        }
    }
}
