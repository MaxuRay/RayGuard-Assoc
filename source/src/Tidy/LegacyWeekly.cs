using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using System.Security.Cryptography;
using System.Security.Principal;
using Plan=GuardDesktop.TidySchedule.Plan;
using Actual=GuardDesktop.TidySchedule.Actual;
using X=GuardDesktop.TidySchedule;

namespace GuardDesktop
{
    internal interface ILegacyStore
    {
        Actual ReadOld();
        void SetOld(bool enabled,Action<Actual> verify);
    }

    // Never persist or execute a task's XML. The receipt only identifies a verified pair.
    internal sealed class Migration
    {
        public string Path{get;set;}
        public string Stamp{get;set;}
        public Plan Target{get;set;}
        internal void Validate()
        {
            if(String.IsNullOrEmpty(Path)||String.IsNullOrEmpty(Stamp)||Target==null || Target.High ||
                Target.Day!="FRI" || Target.Time!="20:00")throw new InvalidDataException("迁移凭据不完整。");
            Target.Validate();
        }
        internal bool Same(Migration other)
        {
            return other!=null && Path==other.Path && Stamp==other.Stamp && Target.Same(other.Target);
        }
    }
    internal sealed class LegacyWeekly
    {
        internal const string Name="RayGuard-Assoc-TidyWeekly";
        const string Description="RayGuard 睿管 · 每周自动清理缓存垃圾";
        readonly IWeeklyStore store;
        readonly ILegacyStore legacy;
        readonly Func<string,string> digest;
        readonly Func<bool> ordinary;
        readonly string exe=Application.ExecutablePath;
        internal LegacyWeekly(TaskStore tasks):this(tasks,tasks,FileDigest,()=>!CleanupAccess.Elevated()){}
        internal LegacyWeekly(IWeeklyStore tasks,ILegacyStore old,Func<string,string> fingerprint,Func<bool> access)
        {store=tasks;legacy=old;digest=fingerprint;ordinary=access;}

        static string Hash(Stream stream)
        {
            using(var alg=SHA256.Create())return BitConverter.ToString(alg.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        static string FileDigest(string path)
        {
            if(new DriveInfo(System.IO.Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)throw new IOException("旧程序必须位于本机固定磁盘。");
            TidyNative.CheckPath(path,false);
            using(var f=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(f.Length>33554432)throw new IOException("旧程序大小异常。");
                return Hash(f);
            }
        }
        static void Require(bool pass)
        {
            if(!pass)throw new IOException("任务身份、版本、状态或内容不符。请在任务计划程序核查，未接管同名任务。");
        }

        // Reuse the v2 validator after checking exactly the three different fields of v1.
        Migration Identify(Actual a,Migration expected)
        {
            if(a==null)throw new IOException("未找到旧独立版周计划。");
            Require(a.Owner==X.Sid && a.State==(a.Enabled?3:1));
            var doc=new XmlDocument{XmlResolver=null};
            using(var r=XmlReader.Create(new StringReader(a.Xml),new XmlReaderSettings{
                DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=131072}))doc.Load(r);
            var root=doc.DocumentElement;
            var info=X.One(root,"RegistrationInfo");
            var who=X.One(X.One(root,"Principals"),"Principal");
            var action=X.One(X.One(root,"Actions"),"Exec");
            var user=X.Value(who,"UserId");
            if(user!=X.Sid)using(var current=WindowsIdentity.GetCurrent())
                Require(String.Equals(user,current.Name,StringComparison.OrdinalIgnoreCase));
            Require(X.Value(info,"Description")==Description && X.Value(action,"Arguments")=="--weekly-clean");
            string path=X.Value(action,"Command");
            Require(path.Length>3 && path[1]==':' && path[2]=='\\' && path.IndexOf(':',2)<0 &&
                String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase) &&
                String.Equals(Path.GetFileName(path),"RayGuard-Assoc.exe",StringComparison.OrdinalIgnoreCase));
            if(expected!=null)Require(expected.Path==path);
            var target=expected==null?X.New(false,"FRI","20:00",false):expected.Target.Copy();
            if(expected==null)target.Paused=!a.Enabled;
            var probe=target.Copy();
            probe.Start=X.Value(X.One(X.One(root,"Triggers"),"CalendarTrigger"),"StartBoundary");
            probe.Paused=!a.Enabled;
            probe.Validate();
            Require(probe.Time=="20:00");
            X.One(info,"Description").InnerText=probe.Mark;
            X.One(who,"UserId").InnerText=X.Sid;
            X.One(action,"Arguments").InnerText=probe.Args;
            Require(X.Matches(new Actual{Xml=root.OuterXml,Owner=a.Owner,Enabled=a.Enabled,State=a.State},probe,path));
            var settings=X.One(root,"Settings");
            var flag=X.One(settings,"Enabled",true);
            if(flag!=null)settings.RemoveChild(flag);
            var hash=digest(path);
            Require(hash=="07e41c2b7e4b562cd63f654f1c47703d23fc0a094cde8fe7656a6d9c994766aa" ||
                    hash=="2820114054f78afd45c4af72bbf55d23df199995e39d479d736dc4172bcec64e");
            using(var bytes=new MemoryStream(Encoding.UTF8.GetBytes(hash+root.OuterXml))){
                var receipt=new Migration{Path=path,Stamp=Hash(bytes),Target=target};
                if(expected!=null)Require(expected.Same(receipt));
                return receipt;
            }
        }
        Plan Current(Migration receipt,bool interrupted)
        {
            var actual=store.Read();
            if(actual==null && interrupted)return null;
            var p=receipt.Target.Copy();
            if(interrupted && actual!=null && !actual.Enabled)p.Paused=true;
            Require(X.Matches(actual,p,exe) && actual.State==(p.Paused?1:3));
            return p;
        }
        internal Migration Preview(out bool undo)
        {
            if(!ordinary())throw new IOException("请用普通用户权限打开迁移。");
            Book b=store.Load();b.Validate(false);
            undo=b.Transfer!=null;
            Require(!b.Changing);
            var old=legacy.ReadOld();
            if(!undo){
                if(b.Current!=null || b.Previous!=null || store.Read()!=null)
                    throw new IOException("已有普通计划、同名任务或可还原记录。为保留现状，未自动合并。");
                return Identify(old,null);
            }
            var receipt=Identify(old,b.Transfer);
            if(!b.Migrating)Require(receipt.Target.Same(b.Current) && !old.Enabled);
            Current(receipt,b.Migrating);
            return receipt;
        }
        void SetEnabled(Migration receipt,bool enabled)
        {
            legacy.SetOld(enabled,delegate(Actual a){Identify(a,receipt);Require(a.Enabled!=enabled);});
            var check=legacy.ReadOld();Identify(check,receipt);Require(check.Enabled==enabled);
        }
        void Restore(Migration receipt)
        {
            var a=legacy.ReadOld();Identify(a,receipt);
            var current=Current(receipt,true);
            if(current!=null)store.Apply(current,null,false);
            Require(store.Read()==null);
            if(a.Enabled!=!receipt.Target.Paused)SetEnabled(receipt,!receipt.Target.Paused);
            var verify=legacy.ReadOld();Identify(verify,receipt);
            Require(verify.Enabled==!receipt.Target.Paused && store.Read()==null);
            store.Save(new Book());
        }
        internal bool Confirm(Migration receipt,bool undo,out string message)
        {
            try{
                using(var gate=new Mutex(false,@"Local\"+X.TaskName)){
                    try{if(!gate.WaitOne(0))throw new IOException("另一窗口正在调整周计划。");}catch(AbandonedMutexException){}
                    try{
                        receipt.Validate();
                        bool rollback;
                        var check=Preview(out rollback);
                        Require(undo==rollback);
                        if(undo)Require(check.Same(receipt));
                        else{
                            Require(check.Target.Paused==receipt.Target.Paused && check.Target.Start==receipt.Target.Start);
                            var old=legacy.ReadOld();Identify(old,receipt);Require(old.Enabled==!receipt.Target.Paused);
                        }
                        store.Save(new Book{Migrating=true,Transfer=receipt});
                        if(undo){
                            Restore(receipt);
                            message="已回退，新计划已撤销，旧计划已恢复原启停状态。";return true;
                        }
                        try{
                            var paused=receipt.Target.Copy();paused.Paused=true;
                            store.Apply(null,paused,false);
                            Require(paused.Same(Current(receipt,true)));
                            if(!receipt.Target.Paused){
                                SetEnabled(receipt,false);
                                store.Apply(paused,receipt.Target,false);
                            }
                            var old=legacy.ReadOld();Identify(old,receipt);Require(!old.Enabled);
                            Current(receipt,false);
                            store.Save(new Book{Current=receipt.Target,Transfer=receipt});
                            message="已核验新普通计划。旧计划已暂停并保留，可在此入口回退。";return true;
                        }catch(Exception failure){
                            try{Restore(receipt);}
                            catch(Exception e){throw new IOException("迁移中断，已保留记录。请重新核对并回退。"+e.Message);}
                            message="迁移未完成，已回退。"+failure.Message;return false;
                        }
                    }finally{gate.ReleaseMutex();}
                }
            }catch(Exception ex){message=ex.Message;return false;}
        }
    }
}
