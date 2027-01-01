using GuardDesktop;
using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace RayGuardAssoc
{
    internal static class DesktopTests
    {
        internal static int SendPage(string[] args)
        {
            string page;int pid;
            if(args.Length<2||!int.TryParse(args[1],out pid)||pid<=0 || !PublicNavigation.Parse(args.Skip(2).ToArray(),out page))return 2;
            return FamilyWake.Forward(page,pid)?0:3;
        }
        static int ChildPage(string arg)
        {
            var start=new ProcessStartInfo(Application.ExecutablePath,"--nav-sender "+Process.GetCurrentProcess().Id+" "+arg)
                {UseShellExecute=false,CreateNoWindow=true};
            using(var p=Process.Start(start)){
                var timer=Stopwatch.StartNew();
                while(!p.HasExited && timer.ElapsedMilliseconds<6000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                Application.DoEvents();
                if(!p.HasExited)throw new TimeoutException("navigation sender");
                return p.ExitCode;
            }
        }
        static void NavigationCases(Action<bool,string> check)
        {
            using(var form=new Form())
            using(var tabs=new TabControl()){
                for(int i=0;i<7;i++)tabs.TabPages.Add("tab"+i);
                form.Controls.Add(tabs);
                int wakes=0,logs=0;
                Action<string> select=page=>PublicNavigation.Select(tabs,page,()=>logs++);
                var receiver=new FamilyWake(form,()=>wakes++,select);
                var handle=form.Handle;
                string[] pages={"devices","history","settings","changelog"};
                for(int i=0;i<4;i++){
                    var arg="--"+pages[i];string parsed;
                    tabs.SelectedIndex=0;
                    check(PublicNavigation.Parse(new[]{arg},out parsed)&&parsed==pages[i],"navigation resolve "+arg);
                    select(parsed);
                    check(i==3?logs==1:tabs.SelectedIndex==i+1,"navigation cold "+arg);
                    tabs.SelectedIndex=0;
                    int result=ChildPage(arg);
                    check(result==0 && wakes==i+1 && (i==3?logs==2:tabs.SelectedIndex==i+1),"navigation IPC "+arg);
                }
                tabs.SelectedIndex=3;
                check(ChildPage("")==0 && wakes==5 && tabs.SelectedIndex==3,"navigation wake current");
                check(ChildPage("--bogus")==2 && ChildPage("--history --devices")==2 && wakes==5,"navigation reject invalid / extra");
                check(PublicNavigation.Decode(-1)==null && PublicNavigation.Decode(4294967297L)==null &&
                    PublicNavigation.Decode(8)==null && PublicNavigation.Resolve("--weekly-clean")==null,"navigation wire allowlist");
                form.Enabled=false;
                check(ChildPage("--history")==0 && wakes==5,"navigation modal defer");
                form.Enabled=true;
                var wait=Stopwatch.StartNew();
                while(wakes==5 && wait.ElapsedMilliseconds<1500){Application.DoEvents();System.Threading.Thread.Sleep(15);}
                check(wakes==6 && tabs.SelectedIndex==2,"navigation modal replay");
                GC.KeepAlive(receiver);
            }
        }
        sealed class FakeTasks:IWeeklyStore
        {
            internal Book book=new Book();
            internal TidySchedule.Actual live;
            internal int updates,runs,reads,saves;
            internal bool failCommit,failRollback,replace;
            public Book Load(){reads++;return book;}
            public void Save(Book data){
                saves++;
                if(failCommit && !data.Changing){failCommit=false;throw new IOException("test disk offline");}
                book=data;
            }
            public TidySchedule.Actual Read(){reads++;return live;}
            public void Apply(TidySchedule.Plan before,TidySchedule.Plan after,bool run)
            {
                if(replace){live.Xml=live.Xml.Replace("--weekly-clean","--changed");replace=false;}
                if(!TidySchedule.Matches(live,before,Application.ExecutablePath)||live!=null&&live.State==4)throw new IOException("changed");
                if(run){runs++;return;}
                if(failRollback && updates>0){failRollback=false;throw new IOException("offline");}
                updates++;
                live=after==null?null:new TidySchedule.Actual{Xml=TidySchedule.Xml(after,Application.ExecutablePath),
                    Enabled=!after.Paused,Owner=TidySchedule.Sid,Next=DateTime.Now.AddDays(3),State=after.Paused?1:3,Last=DateTime.MinValue,Result=0};
            }
        }
        sealed class OldTasks:ILegacyStore
        {
            internal const string PathName=@"C:\Program Space\RayGuard-Assoc.exe";
            internal string hash="2820114054f78afd45c4af72bbf55d23df199995e39d479d736dc4172bcec64e";
            internal TidySchedule.Actual task;
            internal int writes;
            internal bool replace,afterWriteFailure;
            internal OldTasks(bool paused=false)
            {
                var plan=TidySchedule.New(false,"FRI","20:00",false);plan.Paused=paused;
                task=new TidySchedule.Actual{Xml=TidySchedule.Xml(plan,PathName)
                    .Replace(plan.Mark,"RayGuard 睿管 · 每周自动清理缓存垃圾").Replace(plan.Args,"--weekly-clean"),
                    Owner=TidySchedule.Sid,Enabled=!paused,State=paused?1:3};
            }
            public TidySchedule.Actual ReadOld(){return task;}
            public void SetOld(bool enabled,Action<TidySchedule.Actual> verify)
            {
                if(replace)task.Xml=task.Xml.Replace("--weekly-clean","--changed");
                verify(task);
                string start="<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>";
                task.Xml=task.Xml.Replace(start+(enabled?"false":"true"),start+(enabled?"true":"false"));
                task.Enabled=enabled;task.State=enabled?3:1;writes++;
                if(afterWriteFailure){afterWriteFailure=false;throw new IOException("offline");}
            }
            internal LegacyWeekly Agent(FakeTasks target){return new LegacyWeekly(target,this,path=>hash,()=>true);}
        }
        static void LegacyCases(Action<bool,string> check)
        {
            bool undo;string msg;
            foreach(bool paused in new[]{false,true}){
                var old=new OldTasks(paused);
                if(paused)old.hash="07e41c2b7e4b562cd63f654f1c47703d23fc0a094cde8fe7656a6d9c994766aa";
                var now=new FakeTasks();var manager=old.Agent(now);
                var receipt=manager.Preview(out undo);
                check(!undo && receipt.Target.Paused==paused && !receipt.Target.High && old.writes==0 && now.updates==0 &&
                    LegacyDialog.Summary(receipt,false).Contains(OldTasks.PathName),"legacy preview only paused="+paused);
                var disk=new TaskStore(false);
                disk.Save(new Book{Migrating=true,Transfer=receipt});
                check(disk.Load().Transfer.Same(receipt),"legacy journal round trip");
                check(manager.Confirm(receipt,false,out msg) && !old.task.Enabled && now.live.Enabled==!paused &&
                    now.runs==0 && old.writes==(paused?0:1),"legacy migration same privilege paused="+paused+" "+msg);
                receipt=manager.Preview(out undo);
                check(undo && manager.Confirm(receipt,true,out msg) && now.live==null && old.task.Enabled==!paused &&
                    now.book.Transfer==null,"legacy rollback restores original state");
            }
            Action<OldTasks>[] tamper={
                x=>x.task.Owner="S-1-0-0",
                x=>x.task.Xml=x.task.Xml.Replace(TidySchedule.Sid,"S-1-0-0"),
                x=>x.task.Xml=x.task.Xml.Replace("LeastPrivilege","HighestAvailable"),
                x=>x.task.Xml=x.task.Xml.Replace("InteractiveToken","Password"),
                x=>x.task.Xml=x.task.Xml.Replace("--weekly-clean","--weekly-clean extra"),
                x=>x.task.Xml=x.task.Xml.Replace("RayGuard 睿管","unrelated"),
                x=>x.task.Xml=x.task.Xml.Replace("RayGuard-Assoc.exe","Other.exe"),
                x=>x.task.Xml=x.task.Xml.Replace("Program Space","Other Space"),
                x=>x.task.Xml=x.task.Xml.Replace("Friday","Tuesday"),
                x=>x.task.Xml=x.task.Xml.Replace("</Exec>","<WorkingDirectory>bad</WorkingDirectory></Exec>"),
                x=>x.task.Xml=x.task.Xml.Replace("</Triggers>","<LogonTrigger/></Triggers>"),
                x=>x.task.Xml=x.task.Xml.Replace("</Actions>","<Exec/></Actions>"),
                x=>x.task.Xml=x.task.Xml.Replace(OldTasks.PathName,@"\\host\share\RayGuard-Assoc.exe"),
                x=>x.task.State=4,x=>x.hash="different",x=>x.task=null
            };
            int test=0;
            foreach(var change in tamper){
                var old=new OldTasks();var now=new FakeTasks();var manager=old.Agent(now);
                var receipt=manager.Preview(out undo);change(old);
                check(!manager.Confirm(receipt,false,out msg) && old.writes==0 && now.updates==0,"legacy mismatch blocked "+(++test));
            }
            {
                var old=new OldTasks();var now=new FakeTasks();var manager=old.Agent(now);
                var receipt=manager.Preview(out undo);
                check(!new LegacyWeekly(now,old,s=>old.hash,()=>false).Confirm(receipt,false,out msg) && now.updates==0,"legacy reject elevation");
                now.live=new TidySchedule.Actual{Owner="foreign"};
                check(!manager.Confirm(receipt,false,out msg)&&old.writes==0 && now.updates==0,"legacy existing target untouched");
                now.live=null;old.replace=true;
                check(!manager.Confirm(receipt,false,out msg)&&old.writes==0&&now.book.Migrating&&!now.live.Enabled,"legacy replacement during write locked");
            }
            {
                var old=new OldTasks{afterWriteFailure=true};var now=new FakeTasks();var manager=old.Agent(now);
                var receipt=manager.Preview(out undo);
                check(!manager.Confirm(receipt,false,out msg)&&old.task.Enabled&&now.live==null&&!now.book.Migrating,"legacy interrupted pause auto rollback");
                old.afterWriteFailure=true;now.updates=0;now.failRollback=true;
                check(!manager.Confirm(receipt,false,out msg)&&!old.task.Enabled&&now.book.Migrating,"legacy keep receipt on failed rollback");
                receipt=manager.Preview(out undo);
                check(undo&&manager.Confirm(receipt,true,out msg)&&old.task.Enabled&&now.live==null,"legacy retry recovery");
                receipt=manager.Preview(out undo);
                check(manager.Confirm(receipt,false,out msg),"legacy migrate again");
                now.live.Xml=now.live.Xml.Replace("--weekly-clean","--changed");
                check(!manager.Confirm(receipt,true,out msg)&&!old.task.Enabled&&now.live!=null,"legacy undo rejects changed target");
            }
            int plans=0,previews=0;
            WeeklyDialog.OfferOrdinary(true,()=>false,()=>plans++,()=>previews++);
            check(plans==0 && previews==0,"authorization fallback decline does nothing");
            WeeklyDialog.OfferOrdinary(true,()=>true,()=>plans++,()=>previews++);
            check(plans==1 && previews==0,"authorization fallback schedule only");
            WeeklyDialog.OfferOrdinary(false,()=>true,()=>plans++,()=>previews++);
            check(plans==1 && previews==1,"authorization fallback preview only");
            check(WeeklyDialog.FallbackText(true,"取消").Contains("普通周计划") &&
                WeeklyDialog.FallbackText(false,"失败").Contains("普通权限范围预览"),"authorization fallback limited to user review");
            check(CleanupAccess.LocationIssue(@"Q:\Folder\App.exe").Contains("Program Files"),"protected directory guidance");
        }
        static IEnumerable<Control> Children(Control root)
        {
            foreach(Control child in root.Controls){
                yield return child;
                foreach(Control nested in Children(child))yield return nested;
            }
        }
        static void EditionCases(Action<bool,string> check)
        {
            var latest=ReleaseLog.Read().First();
            check(latest.summary.Contains(AboutKit.EditionZh)&&latest.summary.Contains(AboutKit.EditionEn)&&
                latest.channel=="stable" && latest.state=="release-ready","bilingual latest stable summary");
            check(ReleaseLog.Read().Any(x=>x.version=="2.5.4-rc.8" && x.state=="superseded"),"superseded history visible");
            using(var icon=SystemIcons.Application.ToBitmap())
            using(var hero=AboutKit.BuildHero(new AboutModel{TechName="RayGuard Assoc",ChineseName="睿管",Version=ReleaseLog.Version,
                Build=latest.time.Substring(0,10),Icon=icon,Tagline="电脑信息、接口设备、空间整理与打开方式"})){
                hero.Dock=DockStyle.None;
                var lines=hero.Controls.OfType<Label>().ToArray();
                check(lines.Length==6 && lines[0].Font.Size>lines[3].Font.Size && lines[3].Text==AboutKit.EditionZh &&
                    lines[4].Text==AboutKit.EditionEn && lines[3].ForeColor==ThemeManager.Accent &&
                    lines[1].Text.Contains(ReleaseLog.Version) && lines[2].Text==AboutKit.EditionStatus,"edition hierarchy and separate status");
                foreach(int w in new[]{720,440,330,280,640}){
                    hero.Width=w;
                    hero.PerformLayout();
                    int bottom=0;
                    bool fits=true;
                    foreach(var l in lines){
                        if(l.Top<bottom || l.Right>w || l.Bottom>hero.ClientSize.Height || l.AutoEllipsis ||
                            l.Height<l.GetPreferredSize(new Size(l.MaximumSize.Width,0)).Height)fits=false;
                        bottom=l.Bottom;
                    }
                    check(fits,"edition uncut width "+w+" height "+hero.Height+" English "+lines[4].Height);
                }
            }
        }
        static void SurfaceCases(Action<bool,string> check)
        {
            using(var sample=new Bitmap(5,4))
            using(var output=new Bitmap(8,8))
            using(var g=Graphics.FromImage(output)){
                using(var src=Graphics.FromImage(sample))src.Clear(Color.MidnightBlue);
                sample.SetPixel(1,2,Color.Aquamarine);
                var area=new Rectangle(0,0,8,8);
                ThemeManager.PaintSurface(g,area,Color.White,sample,new Point(1,2));
                check(output.GetPixel(0,0).ToArgb()==Color.Aquamarine.ToArgb() && output.GetPixel(4,0).ToArgb()==Color.White.ToArgb(),
                    "backdrop samples only visible canvas pixels");
                ThemeManager.PaintSurface(g,area,Color.White,sample,new Point(-2,-1));
                check(output.GetPixel(3,3).ToArgb()==Color.Aquamarine.ToArgb() && output.GetPixel(0,0).ToArgb()==Color.White.ToArgb(),
                    "backdrop negative offset and fallback border");
                ThemeManager.PaintSurface(g,area,Color.Red,sample,new Point(500,500));
                check(output.GetPixel(3,3).ToArgb()==Color.Red.ToArgb(),"backdrop outside surface");
                g.SetClip(new Rectangle(1,1,2,2));
                ThemeManager.PaintSurface(g,area,Color.White,sample,new Point(0,0));
                check(output.GetPixel(0,0).ToArgb()==Color.Red.ToArgb() && output.GetPixel(1,2).ToArgb()==Color.Aquamarine.ToArgb(),
                    "backdrop respects invalidation clip");
                ThemeManager.PaintSurface(g,area,Color.Black,null,Point.Empty);
                check(output.GetPixel(1,1).ToArgb()==Color.Black.ToArgb() && output.GetPixel(4,4).ToArgb()==Color.Red.ToArgb(),
                    "backdrop cache miss retains caller clip");
                ThemeManager.PaintSurface(g,Rectangle.Empty,Color.White,null,Point.Empty);
                check(output.GetPixel(1,1).ToArgb()==Color.Black.ToArgb(),"backdrop empty rectangle");
            }
        }
        static void PrivilegeCases(Action<bool,string> check)
        {
            int calls=0;
            Func<bool> safe=()=>{calls++;return true;};
            check(WeeklyManager.Permitted(false,false,safe) && !WeeklyManager.Permitted(false,true,safe)
                && !WeeklyManager.Permitted(true,false,safe) && calls==0,"permission mismatch rejected before directory inspection");
            check(!WeeklyManager.Permitted(true,true,()=>false) && WeeklyManager.Permitted(true,true,safe) && calls==1,
                "system schedule requires elevated token and protected path");
            foreach(string cmd in new[]{"schedule-on","schedule-off","schedule-run","schedule-status"})
                check(WeeklyManager.BlocksCommand(cmd,true) && !WeeklyManager.BlocksCommand(cmd,false),"elevated CLI blocked "+cmd);
            check(!WeeklyManager.BlocksCommand("scan",true),"unrelated command unaffected");
            var store=new FakeTasks();
            var mgr=new WeeklyManager(false,store,()=>WeeklyManager.Permitted(false,true,safe));
            string why;
            var p=TidySchedule.New(false,"FRI","20:00",false);
            foreach(string op in new[]{"create","edit","pause","resume","run","delete","restore","recover"}){
                check(!mgr.Change(op,p,null,out why) && why==WeeklyManager.OrdinaryHint,"elevated ordinary plan denied "+op);
            }
            check(!mgr.FromCli("delete",out why) && why==WeeklyManager.OrdinaryHint &&
                mgr.CheckRun(p.Args.Split(' '),true)==null && mgr.Status().Contains("完全退出"),"elevated manager CLI and runtime blocked");
            using(var d=new WeeklyDialog(false,mgr)){
                var all=Children(d).ToArray();
                check(all.OfType<Label>().Any(x=>x.Text.Contains("普通权限") && x.Text.Contains("托盘")) &&
                    all.OfType<Button>().Count(x=>!x.Enabled)>=6,"elevated ordinary editor locked with recovery instructions");
            }
            check(store.reads==0 && store.saves==0 && store.updates==0 && store.runs==0,"elevated path never touched ordinary records or tasks");
        }
        static void ScheduleCases(Action<bool,string> check,bool high)
        {
            string note=high?"system ":"standard ",msg;
            var fake=new FakeTasks();bool authorized=false;
            var m=new WeeklyManager(high,fake,()=>authorized);
            var p=TidySchedule.New(high,"FRI","20:00",high);
            check(!m.Change("create",p,null,out msg)&&fake.updates==0,note+"no implicit permission");
            authorized=true;
            check(m.Change("create",p,null,out msg)&&fake.live.Xml.Contains(high?"HighestAvailable":"LeastPrivilege"),note+"create and verify");
            var original=fake.live.Xml;
            string exe=Application.ExecutablePath;
            fake.live.State=0;
            check(!m.Change("delete",null,p,out msg),"unknown task state denied");
            fake.live.State=3;
            check(!TidySchedule.Matches(fake.live,p,exe+".other"),note+"wrong executable");
            fake.live.Owner="S-1-0-0";
            check(!m.Change("delete",null,p,out msg)&&fake.updates==1,note+"owner mismatch locked");
            fake.live.Owner=TidySchedule.Sid;
            foreach(var variant in new[]{
                original.Replace(">"+TidySchedule.Sid+"<",">S-1-0-0<"),
                original.Replace("InteractiveToken","Password"),
                original.Replace(p.Args,p.Args+" extra"),
                original.Replace("Friday","Monday"),
                original.Replace("WeeksInterval>1","WeeksInterval>2"),
                original.Replace("</Actions>","<Exec/></Actions>"),
                original.Replace("</CalendarTrigger>","<Repetition/></CalendarTrigger>"),
                original.Replace(high?"HighestAvailable":"LeastPrivilege",high?"LeastPrivilege":"HighestAvailable"),
                original.Replace("Context=\"Author\"","Context=\"Other\""),
                original.Replace(p.Id,Guid.NewGuid().ToString("N")),
                original.Replace("<Arguments>","<WorkingDirectory>other</WorkingDirectory><Arguments>"),
                original.Replace("</Exec>","<Arguments>test</Arguments></Exec>"),
                "<invalid>"})
            {
                fake.live.Xml=variant;
                check(!m.Change("pause",null,p,out msg)&&fake.updates==1,note+"reject altered definition");
            }
            fake.live.Xml=original;
            var args=p.Args.Split(' ');
            check(m.CheckRun(args,high)==null,note+"idle task cannot authorize CLI");
            fake.live.State=4;
            check(m.CheckRun(args,high)!=null && m.CheckRun(args,!high)==null && m.CheckRun(args.Concat(new[]{"extra"}).ToArray(),high)==null,note+"runtime identity and exact arguments");
            fake.live.State=3;
            check(m.Change("pause",null,p,out msg)&&!fake.live.Enabled,note+"pause");
            check(!m.Change("run",null,fake.book.Current,out msg)&&fake.runs==0,note+"no run while paused");
            check(!m.Change("delete",null,p,out msg),note+"stale confirmation");
            check(m.Change("resume",null,fake.book.Current,out msg)&&fake.live.Enabled,note+"resume");
            var alt=TidySchedule.New(high,"MON","17:48",false);
            check(m.Change("edit",alt,p,out msg)&&fake.live.Xml.Contains("Monday")&&fake.live.Xml.Contains("17:48"),note+"reschedule");
            check(m.Change("restore",p,alt,out msg)&&fake.book.Current.Same(p),note+"undo last change");
            check(m.Change("run",null,p,out msg)&&fake.runs==1,note+"manual trigger simulation");
            fake.failCommit=true;
            check(!m.Change("edit",alt,p,out msg)&&fake.live.Xml==original&&!fake.book.Changing,note+"post-write rollback");
            check(m.Change("delete",null,p,out msg)&&fake.live==null,note+"delete owned only");
            check(m.Change("restore",p,null,out msg)&&fake.live.Xml==original,note+"restore deleted plan");
            fake.replace=true;
            check(!m.Change("delete",null,p,out msg)&&fake.book.Changing&&fake.live.Xml.Contains("--changed"),note+"no clobber after replacement");
            check(!m.Change("recover",null,p,out msg)&&fake.book.Changing,note+"recovery rejects foreign task");
            fake.live.Xml=original;
            check(m.Change("recover",null,p,out msg)&&!fake.book.Changing,note+"recover after interference resolved");
            var orphan=new FakeTasks{live=fake.live};
            check(!new WeeklyManager(high,orphan,()=>true).Change("create",p,null,out msg)&&orphan.updates==0,note+"namesake without receipt");
            var failed=new FakeTasks{failCommit=true,failRollback=true};
            var retry=new WeeklyManager(high,failed,()=>true);
            check(!retry.Change("create",p,null,out msg)&&failed.book.Changing,note+"interrupted rollback journal");
            check(retry.Change("recover",null,null,out msg)&&failed.live==null&&!failed.book.Changing,note+"manual recovery");
            using(var d=new WeeklyDialog(high,m))check(d.Text.Contains("周计划"),note+"weekly editor");
        }
        static void ScopeCases(Action<bool,string> check,string root)
        {
            check(TidySchedule.Name(false)!=TidySchedule.Name(true),"distinct schedule names");
            check(!TidySchedule.IsValidTime("25:45")&&!TidySchedule.IsValidTime("12:75")&&TidySchedule.IsValidTime("00:00"),"strict time");
            check(TidySchedule.NextRun("FRI","20:00",new DateTime(2027,1,1,20,0,0))=="2027-01-08T20:00:00","next week after cutoff");
            EditionCases(check);
            SurfaceCases(check);
            PrivilegeCases(check);
            LegacyCases(check);
            ScheduleCases(check,false);ScheduleCases(check,true);
            var local=new TaskStore(false);
            var checkpoint=TidySchedule.New(false,"WED","21:07",false);
            local.Save(new Book{Pending=checkpoint,Changing=true});
            var loaded=local.Load();
            check(loaded.Changing && loaded.Pending.Same(checkpoint),"atomic recovery journal round trip");
            local.Save(new Book{Current=checkpoint});
            check(local.Load().Current.Same(checkpoint),"committed ledger round trip");
            bool blocked=false;
            try{local.Read();}catch(InvalidOperationException){blocked=true;}
            check(blocked,"regression build cannot query real scheduler");
            check(TidySchedule.Name(false).Contains(TidySchedule.Sid),"task name scoped to account");
            check(!CleanupAccess.SafeLocation(Path.Combine(root,"fake.exe")),"no elevated automatic task from user-writable source");
            var security=new System.Security.AccessControl.DirectorySecurity();
            security.SetSecurityDescriptorSddlForm("O:BAD:PAI(A;;FA;;;BA)(A;;FR;;;BU)");
            check(CleanupAccess.Restricted(security),"administrator-owned protected directory");
            security.SetSecurityDescriptorSddlForm("O:BAD:PAI(A;;FA;;;BA)(A;;FW;;;BU)");
            check(!CleanupAccess.Restricted(security),"reject writable directory");
            check(CleanupAccess.Reason(new System.ComponentModel.Win32Exception(5)).Contains("访问权") &&
                CleanupAccess.Reason(new System.ComponentModel.Win32Exception(32)).Contains("占用"),"permission and sharing denial distinct");
            var rules=new List<TidyRule>();
            foreach(var group in new[]{"core","system","driver"}){
                string dir=Path.Combine(root,group);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir,"preview.tmp"),"fixture");
                rules.Add(new TidyRule{Path=dir,Category=group,Note=group,Group=group});
            }
            rules.Add(new TidyRule{Group="core",Path=Path.Combine(root,"missing")});
            var normal=CleanupAccess.Scan(rules,false,false,null);
            check(normal.TotalFiles==1 && normal.Scope[1].Status=="须授权"&&normal.Scope[2].Status=="跳过"&&normal.Scope[3].Status=="跳过","ordinary scope and skip reasons");
            var admin=CleanupAccess.Scan(rules,true,false,null);
            check(admin.TotalFiles==1&&admin.Plan[0].Category=="system","system scope cannot include user files");
            var both=CleanupAccess.Scan(rules,true,true,null);
            check(both.TotalFiles==2&&both.Plan.All(x=>File.Exists(x.Source))&&new TidyReviewPlan(both).Confirm(false,false).Protected,"elevated preview and driver opt-in");
            using(var held=File.Open(normal.Plan[0].Source,FileMode.Open,FileAccess.Read,FileShare.None)){
                var skipped=CleanupAccess.Scan(rules,false,false,null);
                check(skipped.TotalFiles==0&&skipped.Scope[0].Skipped==1,"busy fixture skipped before execution");
            }
            check(TidyEngine.BuildRules().Count(x=>x.Group=="system")==7 && TidyEngine.BuildRules().Count(x=>x.Group=="core")==8,"coverage of all rule groups");
            string old=Path.Combine(root,"old"),dest=Path.Combine(root,"migrated");
            var original=new AssocProfile {Watch=true};
            original.Choose(".png",new AssocGoal{Id="Example.File",Name="Example",Executable="Example.exe",WhenDeferred=""});
            original.Save(old);
            check(OptionalTools.MergePreferences(Path.Combine(old,AssocProfile.Name),dest,false)==1&&!Directory.Exists(dest),"import requires confirmation");
            check(OptionalTools.MergePreferences(Path.Combine(old,AssocProfile.Name),dest,true)==1 && !AssocProfile.Load(dest).Watch &&
                OptionalTools.MergePreferences(Path.Combine(old,AssocProfile.Name),dest,true)==0,"preferences merge without settings or overwrite");
            var path=Path.Combine(old,"devices.tsv");
            var stamp=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
            File.WriteAllText(path,"USB|HID|Fixture|Test|demo|"+stamp+"|"+stamp+"|1|0");
            check(OptionalTools.MergeDevices(path,dest,true)==1&&OptionalTools.MergeDevices(path,dest,true)==0,"deduplicate selected device records");
            check(OptionalTools.OwnLink(Application.ExecutablePath,"--quick")&&!OptionalTools.OwnLink(Application.ExecutablePath,"--tidy-clean")
                && !OptionalTools.OwnLink("other.exe",""),"shortcut target and args guard");
        }
        static DeviceRecord Device() {return new DeviceRecord { Interface="USB",Type="HID", Model="Test",Manufacturer="Fixture", Key="USB|HID|Fixture|Test" };}
        internal static void Preview(string file)
        {
            if(!Path.GetFileName(Standalone.Home).StartsWith("RayGuard test ")||Directory.Exists(Standalone.Home))throw new InvalidOperationException();
            Directory.CreateDirectory(Standalone.Home);
            try{
                Application.EnableVisualStyles();
                ThemeManager.SetPalette(System.Drawing.Color.FromArgb(80,69,173),System.Drawing.Color.FromArgb(158,165,255),ThemeManager.Finish.Jade);
                using(var form=new MainForm("tidy")){
                    form.Size=new System.Drawing.Size(1340,850);
                    var f=typeof(MainForm).GetField("tidyHint",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                    ((Label)f.GetValue(form)).Text="归档目录由使用者选择 · 自动清理未启用";
                    form.Tag="preview";
                    form.ShowInTaskbar=false;
                    form.Opacity=0;
                    form.StartPosition=FormStartPosition.Manual;
                    form.Location=new System.Drawing.Point(-24000,-24000);
                    form.Show();
                    Application.DoEvents();
                    form.PerformLayout();
                    using(var img=new System.Drawing.Bitmap(form.Width,form.Height)){
                        form.DrawToBitmap(img, new System.Drawing.Rectangle(0,0,form.Width,form.Height));
                        img.Save(file,System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
            }finally{Directory.Delete(Standalone.Home,true);}
        }
        internal static void Probe(Action<bool,string> check)
        {
            var root=Standalone.Home;
            if(!Path.GetFileName(root).StartsWith("RayGuard test ") || Directory.Exists(root) ||
                Path.GetFullPath(root)!=Path.Combine(Path.GetTempPath(),Path.GetFileName(root)))throw new InvalidOperationException();
            Directory.CreateDirectory(root);
            try{
                var snapshot=SystemInfoCollector.CollectFast();
                check(snapshot.RamTotal>0 && !String.IsNullOrWhiteSpace(snapshot.OsName),"hardware and OS query");
                var result=DeviceCollector.Scan();
                check(result.CurrentCount>0 && File.Exists(Path.Combine(root,"devices.tsv")),"current devices with disposable history");
                var first=AssocFix.Scan(new AssocProfile(),new Dictionary<string,int>(),true,false);
                var again=AssocFix.Scan(new AssocProfile(),new Dictionary<string,int>(),true,false);
                var keys=new[]{".png",".txt",".pdf",".docx",".xlsx",".pptx"};
                var common=first.Items.Where(e=>keys.Contains(e.Ext)&&e.Known&&e.HasApp).ToArray();
                check(common.Length>=4 && common.Any(e=>e.Ext==".png") && common.All(e=>again.Items.Any(r=>e.Ext==r.Ext && e.Handler==r.Handler && r.Known)), "effective handlers unchanged, samples="+common.Length);
            }finally{Directory.Delete(root,true);}
        }
        internal static void Run(Action<bool,string> check)
        {
            NavigationCases(check);
            string root=Standalone.Home;
            if(!Path.GetFileName(root).StartsWith("RayGuard test ") || Directory.Exists(root) ||
               Path.GetFullPath(root)!=Path.Combine(Path.GetTempPath(),Path.GetFileName(root)))throw new InvalidOperationException();
            Directory.CreateDirectory(root);
            try
            {
                check(AssocFix.DataDir.StartsWith(root) && TidySettings.FilePath.StartsWith(root) && AppLog.LogDir.StartsWith(root),"standalone storage");
                var time=new DateTime(2027,1,1,8,0,0);
                var items=new List<DeviceRecord> {Device()};
                check(DeviceCollector.Merge(items,time).Devices.Single().Present,"new USB device");
                var h=DeviceCollector.Merge(items,time.AddSeconds(5)).Devices.Single();
                check(h.TotalSeconds==5 && h.SeenCount==1,"duration without duplicate");
                check(!DeviceCollector.Merge(new List<DeviceRecord>(),time.AddSeconds(6)).Devices.Single().Present,"device disconnected");
                check(DeviceCollector.Merge(items,time.AddSeconds(7)).Devices.Single().SeenCount==2,"rapid reconnect");
                check(DeviceCollector.Merge(new List<DeviceRecord>(),time.AddDays(61)).Devices.Count==0,"history expiry");
                check(!AppSettings.Load(Path.Combine(root,"settings.ini")).AutoStart,"startup off");
                var profile=AssocProfile.Load(AssocFix.DataDir);
                check(!profile.Watch && AssocSources.WpsAdvice.Contains("升级设置"),"optional monitoring and WPS guide");
                profile.Watch=true;profile.Save(AssocFix.DataDir);
                check(AssocProfile.Load(AssocFix.DataDir).Watch,"persist monitoring locally");
                check(!FamilyAiConfig.Load().Ready,"no AI credentials inherited");
                check(FamilyAiConfig.Load().BaseUrl=="" && FamilyAiConfig.Load().Provider=="" &&
                    FamilyAiConfig.Load().ApiKey=="" && FamilyAiConfig.Load().Model=="","no preset service or account");
                foreach(string uri in new[]{"http://example.invalid","https://name@example.invalid","https://example.invalid/?key=x","https://example.invalid/#f","file:///tmp"})
                {
                    bool denied=false;try{AiAccess.Create(uri,"model","dummy",false);}catch(ArgumentException){denied=true;}
                    check(denied,"reject unsupported or ambiguous endpoint");
                }
                var cfg=AiAccess.Create("https://example.invalid/v1","model","dummy-key",false);
                check(TidyAi.Destination(cfg)=="https://example.invalid/v1/chat/completions","explicit HTTPS destination");
                var sample=new TidyScan();
                sample.Add(new TidyItem {Category="privateName",Path="privatePath",Target="privateTarget",Note="privateNote",Files=1,Bytes=3});
                string body=TidyAi.PrepareRequest(cfg,TidyEngine.BuildDigest(sample,new TidySettings(),"privateMachine"));
                check(!body.Contains("private")&&!body.Contains("dummy-key") && body.Contains("001"),"anonymous digest without credentials");
                check(TidyAi.Confirm(body,s=>false)==null && TidyAi.Confirm(body,s=>s==body)==body,"exact preview and cancellation");
                check(TidyAi.ExtractContent(@"{""content"":""ignore"",""choices"":[{""message"":{""content"":""ok""}}]}")=="ok","structured AI reply only");
                check(TidyAi.ExtractContent(@"{""choices"":[]}") == null,"safely handle empty AI answer");
                string error;
                check(TidyAi.SendApproved(cfg,null,out error)==null && error=="已取消","cancelled request never sent");
                ScopeCases(check,root);
                var folder=Path.Combine(root,"sample cache");
                Directory.CreateDirectory(folder);
                var a=Path.Combine(folder,"a.tmp");var b=Path.Combine(folder,"b.tmp");var c=Path.Combine(folder,"c.tmp");
                File.WriteAllText(a,"one");File.WriteAllText(b,"two");File.WriteAllText(c,"three");
                var scan=new TidyScan{IsClean=true};
                var rule=new TidyRule{Path=folder,Group="recycle",Category="回收站"};
                TidySafety.ScanCache(scan,rule,new HashSet<string>());
                check(scan.Plan.Count==0,"recycle bin excluded");
                rule.Group="core";rule.Category="临时文件";
                TidySafety.ScanCache(scan,rule,new HashSet<string>());
                var plan=new TidyReviewPlan(scan);
                check(plan.Count==3 && plan.Bytes==11,"cache preview");
                int skip=scan.Plan.FindIndex(x=>x.Source==a);
                plan.Toggle(skip);
                check(plan.Count==2 && scan.TotalFiles==3 && File.Exists(a),"exclusion does not mutate preview");
                plan.Toggle(skip);check(plan.Count==3,"restore item");
                plan.Toggle(skip);
                File.AppendAllText(b," changed");
                var result=TidySafety.Run(plan.Confirm(false,false),true,null);
                check(result.Ok==1 && result.Skipped==1 && File.Exists(a)&&File.Exists(b)&&!File.Exists(c),"clean only unchanged approved fixtures");
                check(result.Totals["临时文件"].Ok==1 && result.Totals["临时文件"].Skipped==1 && result.Breakdown().Contains("跳过 1"),"per-category cleanup result");
                check(File.Exists(result.LedgerPath),"cleanup ledger");
                var dest=Path.Combine(root,"archive","image.png");
                Directory.CreateDirectory(Path.GetDirectoryName(dest));File.WriteAllText(dest,"original");
                var archive=new TidyScan();
                TidySafety.PlanArchive(archive,new TidyItem{Path=a,Target=dest,Files=1,Bytes=3,Category="图片"},new HashSet<string>());
                var preview=new TidyReviewPlan(archive);
                preview.Toggle(0);check(preview.Confirm(false,false)==null,"empty plan blocked");preview.Toggle(0);
                var batch=preview.Confirm(false,false);
                check(!batch.ArchiveIntent.RequireTrack && !batch.ArchiveIntent.RequireBackup,"local-only archive");
                var pay=TidySafety.Run(batch,false,null);
                if(!pay.Complete)throw new Exception(String.Join(",",pay.Failures));
                check(!File.Exists(a)&&File.ReadAllText(dest)=="original" && File.ReadAllText(batch.Plan[0].Target)=="one","verified archive with collision");
                check(Directory.GetFiles(Path.Combine(root,"MaterialTasks","v1"),"*.task").Length==1,"local receipt only");
                using(var window=new MainForm("about"))
                {
                    check(window.Text=="RayGuard 睿管 · 独立版 v"+ReleaseLog.Version,"original desktop version label");
                    var info=FileVersionInfo.GetVersionInfo(Application.ExecutablePath);
                    check(info.FileDescription=="RayGuard Assoc" && String.IsNullOrEmpty(info.ProductName),"original PE metadata");
                    check(Children(window).OfType<PictureBox>().Count(x=>x.Image!=null && x.AccessibleName!=null &&
                        x.AccessibleName.Contains("RayGuard") && x.AccessibleRole==AccessibleRole.Graphic)>=2,
                        "accessible RG icons on sidebar and about");
                    check(Children(window).OfType<Label>().Any(x=>x.Text.Contains("RayGuard Assoc 睿管")) &&
                        Children(window).OfType<Label>().Any(x=>x.Text.Contains("2026–2027 Maxr") && x.Text.Contains("BRAND-RIGHTS.md") &&
                          x.Text.Contains("图标未另行授权") && x.Text.Contains("USAGE.md") && x.Text.Contains("源码可见，保留权利")),"original name and rights in about");
                    var tabs=(TabControl)typeof(MainForm).GetField("tabs",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(window);
                    check(tabs.TabCount==7 && tabs.TabPages[6].Text.Contains("打开方式") && tabs.TabPages[5].Text.Contains("整理"),"all seven desktop pages");
                    check(tabs.SelectedIndex==4,"startup page routing");
                    check(Children(tabs.TabPages[4]).OfType<Label>().Any(l=>l.Text.Contains("OneRay Series 名称保留") &&
                        l.Text.Contains("Henrique Barone") && l.Text.Contains("THIRD-PARTY-NOTICES.md")),"about page separates third-party terms");
                    window.Tag="preview";
                    int pageIndex=0;
                    foreach(string arg in new[]{"--devices","--history","--settings"}){
                        window.Navigate(PublicNavigation.Resolve(arg));
                        check(tabs.SelectedIndex==++pageIndex,"desktop real tab "+arg);
                    }
                    var menu=window.MainMenuStrip.Items.OfType<ToolStripMenuItem>().SelectMany(m=>m.DropDownItems.OfType<ToolStripMenuItem>()).Select(m=>m.Text).ToList();
                    check(menu.Contains("RayPort 睿港") && menu.Contains("关于 RayGuard 睿管"),"original menu destinations");
                    check(menu.Any(x=>x.Contains("AI 服务"))&&menu.Any(x=>x.Contains("归档目录"))&&menu.Any(x=>x.Contains("轻量复核")),"user-controlled AI, archive and quick tools");
                }
            }
            finally{Directory.Delete(root,true);}
        }
    }
}
