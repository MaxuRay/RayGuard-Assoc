using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public static class FamilyMask
{
    public static string Apply(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string s = text;
        try
        {
            s = Regex.Replace(s, @"[A-Za-z]:\\Users\\[^\\\s""'<>]+", @"%USERPROFILE%", RegexOptions.IgnoreCase);
            string user = Environment.UserName;
            if (!string.IsNullOrEmpty(user) && user.Length > 1)
                s = Regex.Replace(s, Regex.Escape(user), "<用户>", RegexOptions.IgnoreCase);
            string host = Environment.MachineName;
            if (!string.IsNullOrEmpty(host) && host.Length > 1)
                s = Regex.Replace(s, Regex.Escape(host), "<主机>", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"[\w.+-]+@[\w-]+\.[\w.-]+", "<邮箱>");
            s = Regex.Replace(s, @"\b([0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}\b", "<MAC>");
            s = Regex.Replace(s, @"\b(\d{1,3}\.\d{1,3}\.\d{1,3})\.\d{1,3}\b", "$1.x");
            // 脱敏盘序列号等敏感标识（如 serial=XXXX / 序列号：XXXX）
            s = Regex.Replace(s, @"(serial(?:_number)?\s*[=:]\s*)([A-Za-z0-9_-]{6,})", "$1<SN>", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"(序列号\s*[：:]\s*)([A-Za-z0-9_-]{6,})", "$1<SN>");
        }
        catch { }
        return s;
    }

    public static string HashShort(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        unchecked
        {
            uint h = 2166136261u;
            for (int i = 0; i < raw.Length; i++)
            {
                h ^= raw[i];
                h *= 16777619u;
            }
            return h.ToString("x8");
        }
    }
}

public static class FamilyLogFormat
{
    public static string CleanToken(string value)
    {
        if (string.IsNullOrEmpty(value)) return "na";
        return value.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Replace(" ", "_").Trim();
    }

    public static string CleanMessage(string message)
    {
        if (string.IsNullOrEmpty(message)) return "";
        string s = message.Replace("\r", " ").Replace("\n", " | ").Trim();
        return FamilyMask.Apply(s);
    }

    /// <summary>
    /// 生成兼容现有正则且包含最小公共字段的标准日志行：
    /// yyyy-MM-dd HH:mm:ss [LEVEL] [module] ts=... app=... ver=... action=... result=... code=... session=... msg=...
    /// </summary>
    public static string FormatLine(
        string level,
        string app,
        string version,
        string module,
        string action,
        string result,
        string code,
        string session,
        string message)
    {
        DateTime now = DateTime.Now;
        string lvl = string.IsNullOrEmpty(level) ? "INFO" : level.Trim().ToUpperInvariant();
        string mod = string.IsNullOrEmpty(module) ? "通用" : module.Replace("\r", " ").Replace("\n", " ").Replace("]", "").Trim();
        StringBuilder sb = new StringBuilder();
        sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.Append(" [").Append(lvl).Append("] [").Append(mod).Append("] ");
        sb.Append("ts=").Append(now.ToString("yyyy-MM-ddTHH:mm:sszzz"));
        sb.Append(" app=").Append(CleanToken(app));
        sb.Append(" ver=").Append(CleanToken(version));
        sb.Append(" module=").Append(CleanToken(mod));
        sb.Append(" action=").Append(CleanToken(action));
        sb.Append(" result=").Append(CleanToken(result));
        if (!string.IsNullOrEmpty(code)) sb.Append(" code=").Append(CleanToken(code));
        if (!string.IsNullOrEmpty(session)) sb.Append(" session=").Append(CleanToken(session));
        sb.Append(" msg=").Append(CleanMessage(message));
        return sb.ToString();
    }
}

// MaDesK（基于 DeskPanel）保留独立进程。宿主只发命令，不读取侧栏配置或写入侧栏日志。
internal static class MaDesKBridge
{
    internal enum Command { Expand, Toggle, Settings }

    private static string EventName(Command command)
    {
        switch (command)
        {
            case Command.Expand: return @"Local\RayPort.Public.Expand";
            case Command.Toggle: return @"Local\RayPort.Public.ToggleCollapse";
            case Command.Settings: return @"Local\RayPort.Public.OpenSettings";
            default: throw new ArgumentOutOfRangeException("command");
        }
    }

    private static bool Signal(string name)
    {
        try
        {
            using (EventWaitHandle ev = EventWaitHandle.OpenExisting(name, System.Security.AccessControl.EventWaitHandleRights.Modify))
                return ev.Set();
        }
        catch (WaitHandleCannotBeOpenedException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return false; }
    }

    private static Dictionary<string, object> ReadObject(string path)
    {
        // All hosts target Framework 4. Do not require a reference in the frozen portal.
        Type t = Type.GetType("System.Web.Script.Serialization.JavaScriptSerializer, System.Web.Extensions, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35", true);
        return (Dictionary<string,object>)t.GetMethod("DeserializeObject").Invoke(Activator.CreateInstance(t),new object[]{ File.ReadAllText(path) });
    }
    static Dictionary<string,object> Child(Dictionary<string,object> d, string key)
    {
        return (Dictionary<string,object>)d[key];
    }
    internal static bool Complete(string exe)
    {
        try
        {
            string prefix = Path.ChangeExtension(exe,null);
            if ((File.GetAttributes(Path.GetDirectoryName(exe)) & FileAttributes.ReparsePoint)!=0) return false;
            foreach (string ext in new string[]{".exe",".dll",".deps.json",".runtimeconfig.json"})
                if ((File.GetAttributes(prefix+ext) & (FileAttributes.Directory|FileAttributes.ReparsePoint))!=0) return false;
            string dll = prefix+".dll";
            var assembly = System.Reflection.AssemblyName.GetAssemblyName(dll);
            string version = assembly.Version.ToString(4);
            if (assembly.Name!="RayPort" || System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileVersion!=version ||
                System.Diagnostics.FileVersionInfo.GetVersionInfo(dll).FileVersion!=version) return false;
            string release=System.Diagnostics.FileVersionInfo.GetVersionInfo(dll).ProductVersion;
            if(release!=System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductVersion ||
                !System.Text.RegularExpressions.Regex.IsMatch(release,@"^\d+\.\d+\.\d+(?:-rc\.[1-9]\d*)?\z"))return false;
            string key="RayPort/"+release;
            var dep=ReadObject(prefix+".deps.json");
            string net=".NETCoreApp,Version=v8.0";
            if (!net.Equals(Child(dep,"runtimeTarget")["name"]) ||
                !Child(Child(Child(Child(dep,"targets"),net),key),"runtime").ContainsKey("RayPort.dll") ||
                !"project".Equals(Child(Child(dep,"libraries"),key)["type"])) return false;
            var cfg=Child(ReadObject(prefix+".runtimeconfig.json"),"runtimeOptions");
            if(!"net8.0".Equals(cfg["tfm"]))return false;
            foreach(Dictionary<string,object> fx in (object[])cfg["frameworks"]){
                Version required=new Version((string)fx["version"]);
                if("Microsoft.WindowsDesktop.App".Equals(fx["name"])&&required.Major==8&&required.Minor==0)return true;
            }
            return false;
        }
        catch (Exception) { return false; }
    }
    internal static string FindExe(string appDir)
    {
        using(var picker=new System.Windows.Forms.OpenFileDialog {Title="选择自己安装的 RayPort.exe",Filter="RayPort|RayPort.exe",CheckFileExists=true}) {
            if(picker.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return null;
            return Complete(picker.FileName)?picker.FileName:null;
        }
    }
    static bool Running()
    {
        Mutex instance;
        if (Mutex.TryOpenExisting(@"Local\RayPort.Public.Desktop", out instance))
        {
            instance.Dispose(); return true;
        }
        return false;
    }
    internal static string Run(string appDir, Command command)
    {
        string name=EventName(command);
        string label = command == Command.Settings ? "打开设置" : command == Command.Toggle ? "切换收起状态" : "展开侧栏";
        using (Mutex launch = new Mutex(false,@"Local\RayPort.Public.Start"))
        {
            try { if (!launch.WaitOne(350)) return "睿港正在启动，请稍后重试"; }
            catch (AbandonedMutexException) { }
            try
            {
                if (Signal(name)) return "已向 RayPort 睿港发送请求：" + label;
                if (!Running())
                {
                    string exe=FindExe(appDir);
                    if (exe == null) return "已取消或所选睿港不完整";
                    using (var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
                        { UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(exe) }))
                        if (process==null) throw new InvalidOperationException("无法启动睿港，请重试。");
                }
            }
            finally { launch.ReleaseMutex(); }
        }
        ThreadPool.QueueUserWorkItem(delegate
        {
            for (int i=0;i<60;i++)
            {
                if (Signal(name)) return;
                Thread.Sleep(200);
            }
        });
        return "等待睿港就绪 · "+label+"，如无响应请重试";
    }
}

// Local-only receipts. Immutable intent first, then independently verifiable stages.
public static class PhotoJourney
{
    static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OneRay.Public","MaterialTasks","v1");
    const string Gate=@"Local\OneRay.Public.MaterialTasks.v1";
    static readonly StringComparer CI=StringComparer.OrdinalIgnoreCase;
    // Match the embedded photo scanner. XMP files need the user's sidecar option.
    static readonly HashSet<string> Trackable=new HashSet<string>(
        ".jpg .jpeg .png .tif .tiff .psd .psb .dng .nef .nrw .cr2 .cr3 .crw .arw .raf .rw2 .orf .pef .heic .heif .avif .webp .raw .srw .3fr .iiq .rwl .jxl .bmp .xmp".Split(' '),CI);
    public static bool SupportsTracking(string path)
    {
        return !String.IsNullOrWhiteSpace(path) && Trackable.Contains(Path.GetExtension(path));
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    static extern bool GetVolumeInformation(string root,IntPtr name,int size,out uint serial,out uint max,out uint flags,IntPtr fs,int len);
    static string Volume(string path)
    {
        uint id,m,f;
        if(!GetVolumeInformation(Path.GetPathRoot(path),IntPtr.Zero,0,out id,out m,out f,IntPtr.Zero,0))
            throw new IOException("无法读取素材卷标识");
        return id.ToString("X8");
    }
    public sealed class Lease:IDisposable
    {
        readonly Mutex mutex=new Mutex(false,Gate);
        public Lease()
        {
            try { if (!mutex.WaitOne(5000)) { mutex.Dispose(); throw new IOException("素材核验中，请稍后重试"); } }
            catch(AbandonedMutexException) {}
        }
        public void Dispose() { mutex.ReleaseMutex();mutex.Dispose(); }
    }
    static string Key(Stream input)
    {
        using(var hash=System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(input)).Replace("-","");
    }
    static string Key(string value) { using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(value)))return Key(stream); }
    // Only the creator of a task can attach its plan. A missing plan (including
    // interruption between the writes) always keeps the original two checks.
    static bool Save(string file,string value)
    {
        if(File.Exists(file))return false;
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                byte[] b=Encoding.UTF8.GetBytes(value);
                stream.Write(b,0,b.Length);stream.Flush(true);
            }
            try { File.Move(tmp,file); return true; }
            catch(IOException) { if(!File.Exists(file))throw; return false; }
        }
        finally { if(File.Exists(tmp))File.Delete(tmp); }
    }
    public sealed class Receipt
    {
        internal readonly string FileBase,Hash,FromVol,ToVol,From;
        public readonly string Target,Batch,Started;
        internal readonly bool HasPlan,RequireTrack=true,RequireBackup=true;
        internal static string PlanText(string id,string proof,bool track,bool backup)
        {
            string choice="1|"+(track?"1":"0")+"|"+(backup?"1":"0");
            return choice+"\n"+Key(id+"\n"+proof+"\n"+choice);
        }
        internal Receipt(string path)
        {
            string[] a=File.ReadAllLines(path,Encoding.UTF8);
            if(a.Length!=9 || Key(String.Join("\n",a,0,8))!=a[8] || !Regex.IsMatch(a[6],"^[A-F0-9]{64}$"))
                throw new InvalidDataException("素材索引不完整，暂停移出");
            Started=a[0];Batch=a[1];From=a[2];Target=a[3];FromVol=a[4];ToVol=a[5];Hash=a[6];
            FileBase=Path.ChangeExtension(path,null);
            if(Path.GetFileName(FileBase)!=Key(a[7]+"\n"+From+"\n"+Target+"\n"+Hash))
                throw new InvalidDataException("素材标识不符");
            string plan;
            try { plan=File.ReadAllText(FileBase+".plan",Encoding.UTF8); }
            catch(FileNotFoundException){return;}
            if(!Regex.IsMatch(plan,@"\A1\|[01]\|[01]\n[A-F0-9]{64}\z") ||
               plan!=PlanText(Path.GetFileName(FileBase),a[8],plan[2]=='1',plan[4]=='1'))
                throw new InvalidDataException("素材核验要求不完整，请核对原始任务");
            HasPlan=true;
            RequireTrack=plan[2]=='1';
            RequireBackup=plan[4]=='1';
        }
        internal string Status(string step)
        {
            string file=FileBase+"."+step;
            if(!File.Exists(file))return "";
            string[] a=File.ReadAllLines(file);
            if(a.Length!=2 || Key(Path.GetFileName(file)+Hash+a[0])!=a[1])throw new InvalidDataException("素材回执不完整");
            return a[0];
        }
        internal void Mark(string step)
        {
            if((step=="track"&&!RequireTrack)||(step=="backup"&&!RequireBackup))
                throw new InvalidOperationException("本次归档未安排该项核验");
            string now=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            string file=FileBase+"."+step;
            Save(file,now+"\n"+Key(Path.GetFileName(file)+Hash+now));
        }
        internal bool Pending { get { return Status("copy")=="" || (RequireTrack&&Status("track")=="") || (RequireBackup&&Status("backup")==""); } }
        internal string PendingIdentity()
        {
            bool copy=Status("copy")=="",track=RequireTrack&&Status("track")=="",backup=RequireBackup&&Status("backup")=="";
            if(!copy&&!track&&!backup)return "";
            return Path.GetFileName(FileBase)+(copy?"C":"-")+(track?"T":"-")+(backup?"B":"-");
        }
        internal bool Matches()
        {
            if(Volume(Target)!=ToVol || (File.GetAttributes(Target)&FileAttributes.ReparsePoint)!=0)return false;
            using(var stream=File.Open(Target,FileMode.Open,FileAccess.Read,FileShare.Read))return Key(stream)==Hash;
        }
        public void Backup()
        {
            if(RequireBackup && Status("copy")!="" && Status("backup")=="" && Matches())Mark("backup");
        }
        internal string Describe()
        {
            var b=new StringBuilder();
            foreach(string step in new[]{"copy","track","backup"})
            {
                bool optional=(step=="track"&&!RequireTrack)||(step=="backup"&&!RequireBackup);
                string state=optional?(step=="track"&&!SupportsTracking(Target)?"不适用":"未安排"):Status(step);
                if(state=="")state="待核验";
                if(step=="track"&&state=="待核验"&&CI.Equals(Path.GetExtension(Target),".xmp"))
                    state+="（请核对旁车文件选项）";
                b.Append("   ").Append(step=="copy"?"归档":step=="track"?"路径追踪":"备份核验").Append(" · ").Append(state);
            }
            return Started+"   "+Batch+(HasPlan?"":"   原有任务，保留双项核验")+"\r\n["+FromVol+"] "+From+"\r\n→ ["+ToVol+"] "+Target+"\r\n"+b;
        }
    }
    public static Receipt Begin(string batch,string source,string target,string stamp,string hash)
    {
        return BeginCore(batch,source,target,stamp,hash,true,false,false);
    }
    public static Receipt Begin(string batch,string source,string target,string stamp,string hash,bool requireTrack,bool requireBackup)
    {
        return BeginCore(batch,source,target,stamp,hash,true,requireTrack&&SupportsTracking(target),requireBackup);
    }
    static Receipt BeginCore(string batch,string source,string target,string stamp,string hash,bool explicitPlan,bool track,bool backup)
    {
        using(new Lease())
        {
            string folder=track||backup ? Home : Path.Combine(Standalone.Home,"MaterialTasks","v1");
            Directory.CreateDirectory(folder);
            if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new IOException("素材目录异常");
            string id=Key(stamp+"\n"+source+"\n"+target+"\n"+hash);
            string file=Path.Combine(folder,id+".task"),plan=Path.Combine(folder,id+".plan");
            if(!File.Exists(file)&&File.Exists(plan))throw new IOException("素材任务缺少原始记录，保留原件");
            string v=String.Join("\n",new[]{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),batch,source,target,Volume(source),Volume(target),hash,stamp});
            string proof=Key(v);
            bool created=Save(file,v+"\n"+proof);
            if(created&&explicitPlan&&!Save(plan,Receipt.PlanText(id,proof,track,backup)))
                throw new IOException("素材核验要求冲突，保留原件");
            var r=new Receipt(file);
            if(r.FromVol!=Volume(source)||r.ToVol!=Volume(target))throw new IOException("素材卷已变化，保留原件");
            if(explicitPlan&&r.HasPlan&&(r.RequireTrack!=track||r.RequireBackup!=backup))
                throw new IOException("与原任务核验要求不一致，请按原要求续办");
            return r;
        }
    }
}
