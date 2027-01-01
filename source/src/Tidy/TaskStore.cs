using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Security.AccessControl;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using Plan=GuardDesktop.TidySchedule.Plan;
using Actual=GuardDesktop.TidySchedule.Actual;

namespace GuardDesktop
{
    internal sealed class Book
    {
        public Plan Current{get;set;}
        public Plan Previous{get;set;}
        public Plan Pending{get;set;}
        public bool Changing{get;set;}
        public Migration Transfer{get;set;}
        public bool Migrating{get;set;}
        internal void Validate(bool high)
        {
            if(Migrating && (Transfer==null || Changing))throw new InvalidDataException("迁移记录不完整。");
            if(Transfer!=null){
                if(high)throw new InvalidDataException("系统计划不接收迁移。");
                Transfer.Validate();
            }
            foreach(var p in new[]{Current,Previous,Pending})if(p!=null){
                p.Validate();if(p.High!=high)throw new InvalidDataException("计划权限记录不符。");
            }
        }
    }
    internal interface IWeeklyStore
    {
        Book Load();
        void Save(Book b);
        Actual Read();
        void Apply(Plan before,Plan after,bool run);
    }
    internal sealed class TaskStore : IWeeklyStore, ILegacyStore
    {
        readonly bool high;
        readonly string name,record;
        internal TaskStore(bool elevated)
        {
            high=elevated; name=TidySchedule.Name(high);
            record=Path.Combine(CleanupAccess.Folder(high),name+".json");
        }
        public Book Load()
        {
            TidyNative.CheckPath(record,true);
            if(!File.Exists(record))return new Book();
            if(new FileInfo(record).Length>16384)throw new InvalidDataException("计划记录太大。");
            var b=new JavaScriptSerializer().Deserialize<Book>(File.ReadAllText(record));
            b.Validate(high);return b;
        }
        public void Save(Book b)
        {
#if !DESKTOP_TEST
            WeeklyManager.RequireAccess(high);
#endif
            b.Validate(high);
            TidyNative.CheckPath(record,true);
            FamilyWrite.Text(record,new JavaScriptSerializer().Serialize(b),new UTF8Encoding(false));
        }
        static object Call(object o,string key,params object[] args)
        { return o.GetType().InvokeMember(key,System.Reflection.BindingFlags.InvokeMethod,null,o,args); }
        static object Get(object o,string key)
        { return o.GetType().InvokeMember(key,System.Reflection.BindingFlags.GetProperty,null,o,null); }
        static void Release(object o){if(o!=null&&Marshal.IsComObject(o))Marshal.ReleaseComObject(o);}
        Actual Access(bool write,Plan before,Plan after,bool run,bool legacy=false,Action<Actual> verify=null,bool enabled=false)
        {
#if DESKTOP_TEST
            throw new InvalidOperationException("隔离演示，未访问系统任务。");
#else
            if(write)WeeklyManager.RequireAccess(high);
            object service=null,folder=null,task=null,changed=null;
            try{
                service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
                Call(service,"Connect",Type.Missing,Type.Missing,Type.Missing,Type.Missing);
                folder=Call(service,"GetFolder",@"\");
                try{task=Call(folder,"GetTask",legacy?LegacyWeekly.Name:name);}
                catch(Exception ex){if(ex.GetBaseException().HResult!=unchecked((int)0x80070002))throw;}
                Actual current=null;
                if(task!=null){
                    var security=new RawSecurityDescriptor((string)Call(task,"GetSecurityDescriptor",1));
                    current=new Actual{Owner=security.Owner.Value,Xml=(string)Get(task,"Xml"),Enabled=(bool)Get(task,"Enabled"),
                        State=(int)Get(task,"State"),Next=Convert.ToDateTime(Get(task,"NextRunTime")),Last=Convert.ToDateTime(Get(task,"LastRunTime")),Result=(int)Get(task,"LastTaskResult")};
                }
                if(!write)return current;
                if(legacy){
                    if(high || CleanupAccess.Elevated() || task==null || verify==null)throw new UnauthorizedAccessException();
                    verify(current);
                    task.GetType().InvokeMember("Enabled",System.Reflection.BindingFlags.SetProperty,null,task,new object[]{enabled});
                    return current;
                }
                if(!TidySchedule.Matches(current,before,Application.ExecutablePath)||current!=null && current.State>=2 && current.State!=3)
                    throw new InvalidOperationException("任务变化或正在运行，未操作。");
                if(run)changed=Call(task,"Run",null as object);
                else if(after==null)Call(folder,"DeleteTask",name,0);
                else {
                    // TASK_CREATE and TASK_UPDATE are mutually exclusive. Never force-replace a namesake.
                    int flags=(before==null?2:4)|(after.Paused?8:0);
                    changed=Call(folder,"RegisterTask",name,TidySchedule.Xml(after,Application.ExecutablePath),flags,
                        TidySchedule.Sid,null,3,Type.Missing);
                }
                return current;
            }finally{Release(changed);Release(task);Release(folder);Release(service);}
#endif
        }
        public Actual ReadOld(){return Access(false,null,null,false,true);}
        public void SetOld(bool enabled,Action<Actual> verify){Access(true,null,null,false,true,verify,enabled);}
        public Actual Read(){return Access(false,null,null,false);}
        public void Apply(Plan before,Plan after,bool run){Access(true,before,after,run);}
    }

    internal sealed class WeeklyManager
    {
        readonly IWeeklyStore store;
        readonly bool high;
        readonly string exe=Application.ExecutablePath;
        readonly Func<bool> allowed;
        internal const string OrdinaryHint="当前睿管已用管理员权限启动。普通周计划只能在普通权限下管理。请完全退出睿管（含托盘），再直接双击程序启动，不要选择「以管理员身份运行」。";
        internal const string SystemHint="系统周计划需要同一账户的管理员授权和受保护的程序目录。请从「系统周计划」重新进入。";
        internal static bool Permitted(bool high,bool elevated,Func<bool> protectedLocation)
        {
            return high==elevated && (!high || protectedLocation());
        }
        internal static bool CanAccess(bool high)
        {
            return Permitted(high,CleanupAccess.Elevated(),()=>CleanupAccess.SafeLocation(Application.ExecutablePath));
        }
        internal static void RequireAccess(bool high)
        {
            if(!CanAccess(high))throw new UnauthorizedAccessException(high?SystemHint:OrdinaryHint);
        }
        internal static bool BlocksCommand(string command,bool elevated)
        {
            return elevated && (command=="schedule-on" || command=="schedule-off" ||
                command=="schedule-run" || command=="schedule-status");
        }
        internal WeeklyManager(bool elevated) : this(elevated,new TaskStore(elevated),()=>CanAccess(elevated)) {}
        internal WeeklyManager(bool elevated,IWeeklyStore s,Func<bool> access){high=elevated;store=s;allowed=access;}
        static bool Same(Plan a,Plan b){return a==null?b==null:a.Same(b);}
        internal Book Inspect(out string detail)
        {
            if(!allowed())throw new UnauthorizedAccessException(high?SystemHint:OrdinaryHint);
            Book b=store.Load();b.Validate(high);
            if(b.Migrating)throw new IOException("迁移中断，请在「旧计划迁移」中核对并回退。");
            var a=store.Read();
            bool old=TidySchedule.Matches(a,b.Current,exe);
            if(b.Changing){
                if(!old&&!TidySchedule.Matches(a,b.Pending,exe))throw new IOException("中断后发现其他任务，保留记录。请手动核查。");
                detail="上次修改中断，请点「恢复中断」核对并还原。";return b;
            }
            if(!old)throw new IOException("同名任务、程序路径、参数、账户、权限或登记不符。已锁定，请在任务计划程序核查。");
            if(a==null){detail=b.Previous==null?"尚未创建":"已删除，可还原上次配置";return b;}
            detail=b.Current.Text+(a.State==4?" · 运行中":a.State==2?" · 已排队":a.Next.Year>=2000?" · 下次 "+a.Next.ToString("MM-dd HH:mm"):"");
            detail+=a.Last.Year<2000?" · 尚未运行":a.Result==0?" · 上次成功":" · 上次返回 0x"+a.Result.ToString("X8");
            return b;
        }
        internal string Status(){try{string s;Inspect(out s);return s;}catch(Exception e){return "未核实 · "+e.GetBaseException().Message;}}
        internal bool FromCli(string op,out string message)
        {
            try{string s;var b=Inspect(out s);return Change(op,null,b.Current,out message);}
            catch(Exception e){message=e.Message;return false;}
        }
        void RollBack(Book b)
        {
            var a=store.Read();
            if(!TidySchedule.Matches(a,b.Current,exe)){
                if(!TidySchedule.Matches(a,b.Pending,exe))throw new IOException("任务已被替换，拒绝覆盖。");
                store.Apply(b.Pending,b.Current,false);
                if(!TidySchedule.Matches(store.Read(),b.Current,exe))throw new IOException("未能确认恢复结果。");
            }
            store.Save(new Book{Transfer=b.Transfer,Current=b.Current,Previous=b.Previous});
        }
        internal bool Change(string op,Plan requested,Plan expected,out string message)
        {
            message="未执行";
            try{
                if(!allowed())throw new UnauthorizedAccessException(high?SystemHint:OrdinaryHint);
                using(var gate=new Mutex(false,@"Local\"+TidySchedule.Name(high))){
                    try{if(!gate.WaitOne(0))throw new IOException("另一窗口正在调整计划。");}catch(AbandonedMutexException){}
                    try{
                        string detail;
                        Book b=Inspect(out detail);
                        var old=b.Current;
                        if(!Same(expected,old))throw new IOException("确认期间计划已变化，请刷新。");
                        if(b.Changing){
                            if(op!="recover")throw new IOException(detail);
                            RollBack(b);message="已恢复修改前的计划。";return true;
                        }
                        Plan next=old==null?null:old.Copy();
                        if(old==null && op!="create"&&op!="restore")throw new IOException("没有可操作的计划。");
                        if(op=="create" && old!=null)throw new IOException("同名计划已存在。");
                        switch(op){
                            case "create":case "edit":
                                if(requested==null || requested.High!=high)throw new IOException("权限选择不符。");
                                next=requested.Copy();next.Validate();next.Paused=old!=null&&old.Paused;break;
                            case "pause":next.Paused=true;break;
                            case "resume":next.Paused=false;break;
                            case "delete":next=null;break;
                            case "restore":
                                if(b.Previous==null || !Same(requested,b.Previous))throw new IOException("上次配置不可用或已变化。");
                                next=b.Previous.Copy();break;
                            case "run":
                                if(old.Paused)throw new IOException("请先恢复计划。");
                                store.Apply(old,old,true);message="已请求执行，请核对结果。";return true;
                            default:throw new IOException("不支持的操作。");
                        }
                        if(Same(old,next))throw new IOException("设置未变化。");
                        var pending=new Book{Transfer=b.Transfer,Current=old,Previous=b.Previous,Pending=next,Changing=true};
                        store.Save(pending);
                        try{
                            store.Apply(old,next,false);
                            var readback=store.Read();
                            if(!TidySchedule.Matches(readback,next,exe) || next!=null&&!next.Paused&&readback.State!=4&&readback.Next.Year<2000)
                                throw new IOException("修改后核验失败。");
                            store.Save(new Book{Transfer=b.Transfer,Current=next,Previous=old??b.Previous});
                        }catch(Exception e){
                            try{RollBack(pending);message="操作失败，已恢复原状。"+e.GetBaseException().Message;}
                            catch(Exception failure){message="操作未确认，保留恢复记录。"+failure.GetBaseException().Message;}
                            return false;
                        }
                        message=next==null?"已删除计划，可还原上一份配置。":"已核验 · "+next.Text;return true;
                    }finally{gate.ReleaseMutex();}
                }
            }catch(Exception e){message=e.GetBaseException().Message;return false;}
        }
        internal Plan CheckRun(string[] args,bool elevated)
        {
            if(!allowed())return null;
            var b=store.Load();b.Validate(high);
            return !b.Migrating && !b.Changing && TidySchedule.Authorize(store.Read(),b.Current,exe,args,elevated)?b.Current:null;
        }
    }
}
