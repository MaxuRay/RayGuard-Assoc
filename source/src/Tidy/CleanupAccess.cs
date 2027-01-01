using System;
using System.IO;
using System.Collections.Generic;
using System.ComponentModel;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace GuardDesktop
{
    internal sealed class ScopeRow
    {
        internal string Category,Note,Path,Status,Reason;
        internal int Count,Skipped;
        internal long Bytes;
        internal string Describe()
        {
            return Category+" · "+Note+"   "+Status+"   "+Count+" 个 / "+TidyUtil.FormatSize(Bytes)+
                (Skipped>0?" · 跳过 "+Skipped+" 项":"")+"   "+Reason;
        }
    }
    internal sealed class CategoryStats
    {
        internal int Ok,Skipped,Failed;
        internal long Bytes;
        internal string Reason="";
    }
    internal static class CleanupAccess
    {
        internal static bool Elevated()
        {
            using(var who=WindowsIdentity.GetCurrent())return new WindowsPrincipal(who).IsInRole(WindowsBuiltInRole.Administrator);
        }
        internal static string Folder(bool high)
        {
            return high?Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"RayGuard-Plans",TidySchedule.Sid):Path.Combine(Standalone.Home,"plans");
        }
        static bool Trusted(SecurityIdentifier sid)
        {
            return sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) ||
              sid.Value=="S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
        }
        internal static bool Restricted(FileSystemSecurity security)
        {
            if(!Trusted((SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier))))return false;
            const FileSystemRights writes=FileSystemRights.Write | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles |
                FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
            foreach(FileSystemAccessRule rule in security.GetAccessRules(true,true,typeof(SecurityIdentifier)))
                if(rule.AccessControlType==AccessControlType.Allow && (rule.PropagationFlags&PropagationFlags.InheritOnly)==0 &&
                   (rule.FileSystemRights&writes)!=0 && !Trusted((SecurityIdentifier)rule.IdentityReference))return false;
            return true;
        }
        internal static bool SafeLocation(string exe){return LocationIssue(exe)=="";}
        internal static string LocationIssue(string exe)
        {
            try{
                string root=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if(String.IsNullOrEmpty(root) || !exe.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase) ||
                    Path.GetDirectoryName(exe).Equals(root,StringComparison.OrdinalIgnoreCase))
                    return "程序不在 Program Files 的独立子目录。";
                TidyNative.CheckPath(exe,false);
                if(!Restricted(File.GetAccessControl(exe)))return "程序所有者或写入权限不符合要求。";
                for(var dir=new DirectoryInfo(Path.GetDirectoryName(exe));dir!=null&&dir.FullName.Length>root.Length;dir=dir.Parent)
                    if(!Restricted(dir.GetAccessControl()))return "目录所有者或写入权限不符合要求。\r\n"+dir.FullName;
                var cfg=exe+".config";
                if(File.Exists(cfg)){TidyNative.CheckPath(cfg,false);if(!Restricted(File.GetAccessControl(cfg)))return "程序配置文件缺少保护。";}
                var plans=Folder(true);
                TidyNative.CheckPath(plans,true);
                foreach(var path in new[]{Path.GetDirectoryName(plans),plans})
                    if(Directory.Exists(path)&&!Restricted(Directory.GetAccessControl(path)))return "计划目录缺少保护。\r\n"+path;
                return "";
            }catch(Exception e){return "无法核验路径或权限。"+e.Message;}
        }
        internal static string Reason(Exception ex)
        {
            var err=ex as Win32Exception;
            if(ex is UnauthorizedAccessException || err!=null && err.NativeErrorCode==5)return "当前账户没有所需访问权";
            if(err!=null && (err.NativeErrorCode==32||err.NativeErrorCode==33))return "文件被占用";
            if(ex is DirectoryNotFoundException||ex is FileNotFoundException)return "目录不存在或文件已移走";
            return ex.Message;
        }
        internal static ScopeRow Classify(TidyRule rule,bool high,bool driver)
        {
            var row=new ScopeRow{Category=rule.Category,Note=rule.Note,Path=rule.Path,Reason="",Status="待核验"};
            if(rule.Group!="core"&&rule.Group!="system"&&rule.Group!="driver"){row.Status="跳过";row.Reason="范围未获支持";}
            else if(rule.Group=="driver"&&!driver){row.Status="跳过";row.Reason="尚未选择驱动包";}
            else if(rule.Group=="core"&&high){row.Status="跳过";row.Reason="只由普通计划处理";}
            else if(rule.Group!="core"&&!high){row.Status="须授权";row.Reason="只在系统缓存窗口或独立系统计划中扫描";}
            return row;
        }
        internal static TidyScan Scan(IEnumerable<TidyRule> rules,bool high,bool driver,Action<string> progress)
        {
            var scan=new TidyScan{IsClean=true,Protected=high};
            var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var rule in rules){
                ScopeRow row=Classify(rule,high,driver);scan.Scope.Add(row);
                if(row.Status!="待核验")continue;
                if(progress!=null)progress("核对权限 · "+rule.Note);
                int start=scan.TotalFiles,issues=scan.Problems.Count;
                long bytes=scan.TotalBytes;
                try{
                    TidyNative.CheckPath(rule.Path,false);
                    TidySafety.ScanCache(scan,rule,visited);
                    row.Count=scan.TotalFiles-start;row.Bytes=scan.TotalBytes-bytes;
                    row.Skipped=scan.Problems.Count-issues;
                    row.Status=row.Count>0?(row.Skipped>0?"部分可清理":"可清理"):"跳过";
                    row.Reason=row.Skipped>0?scan.Problems[issues]:row.Count==0?"目录为空或已统计":high?"系统权限已核验":"普通范围已核验";
                }catch(Exception ex){
                    row.Status="跳过";row.Reason=Reason(ex);
                    if(!(ex is FileNotFoundException||ex is DirectoryNotFoundException))scan.Problem(rule.Path,ex);
                }
            }
            return scan;
        }
        internal static string Describe(TidyScan scan)
        {
            var text=new StringBuilder();
            foreach(var r in scan.Scope)text.AppendLine(r.Describe()).AppendLine("   "+r.Path);
            text.AppendLine("回收站 · 永久排除。占用、链接、无法确认身份或权限的项目不会执行。");
            return text.ToString();
        }
        internal static void Explain(IWin32Window owner,TidyScan scan,string title)
        {
            ShowReport(owner,title,Describe(scan));
        }
        internal static void ShowReport(IWin32Window owner,string title,string body)
        {
            using(var f=new Form{Text=title,Width=UiMetrics.S(840),Height=UiMetrics.S(550),StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false}){
                var close=new Button{Text="关闭",Dock=DockStyle.Bottom,Height=UiMetrics.S(38),DialogResult=DialogResult.Cancel};
                f.Controls.Add(new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,Text=body});
                f.Controls.Add(close);f.CancelButton=close;f.ShowDialog(owner);
            }
        }
        internal static bool Dispatch(string[] args)
        {
            if(args.Length==0)return false;
            bool scheduled=args[0]=="--weekly-clean";
            if(!scheduled && args[0]!="--system-week" && args[0]!="--system-review")return false;
            Environment.ExitCode=2;
            try{
                bool high=Elevated();
                if(scheduled){
                    if(args.Length!=3 || args[1]!=(high?"system":"user"))return true;
                    using(var once=new System.Threading.Mutex(false,@"Local\"+TidySchedule.Name(high)+".Run")){
                        try{if(!once.WaitOne(0))return true;}catch(System.Threading.AbandonedMutexException){}
                        try{
                            var manager=new WeeklyManager(high);
                            var p=manager.CheckRun(args,high);
                            if(p==null)return true;
                            var scan=Scan(TidyEngine.BuildRules(),high,p.Driver,null);
                            if(!p.Same(manager.CheckRun(args,high)))return true;
                            if(high)scan.Weekly=true;
                            var outcome=TidyEngine.Clean(scan,null);
                            var report=DateTime.Now.ToString("s")+"\r\n"+outcome.Summary("周计划")+"\r\n"+Describe(scan)+"\r\n"+outcome.LedgerPath;
                            FamilyWrite.Text(Path.Combine(Folder(high),"last-run.txt"),report,new UTF8Encoding(true));
                            Environment.ExitCode=outcome.Complete?0:1;return true;
                        }finally{once.ReleaseMutex();}
                    }
                }
                bool driver=!scheduled && args.Length==3 && args[0]=="--system-review" && args[2]=="driver";
                if(!high || (!driver && args.Length!=2) || args[1]!=TidySchedule.Sid)throw new UnauthorizedAccessException("授权账户不同或未提升，已取消。");
                Application.EnableVisualStyles();
                if(args[0]=="--system-week"){
                    if(!SafeLocation(Application.ExecutablePath))throw new UnauthorizedAccessException(WeeklyDialog.LocationHint);
                    WeeklyDialog.Open(null,true);
                }else MainForm.SystemReview(driver);
                Environment.ExitCode=0;
            }catch(Exception e){if(!scheduled)MessageBox.Show(e.GetBaseException().Message,"未执行");}
            return true;
        }
    }
}
