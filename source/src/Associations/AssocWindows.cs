using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace GuardDesktop
{
    // No default setters. QueryCurrentDefault with AL_EFFECTIVE is the source of truth, including NO_ASSOCIATION.
    internal sealed class AssocWindows : IDisposable
    {
        const string FileExts = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts";
        const string Classes = @"Software\Classes";
        const int NoAssociation = unchecked((int)0x80070483);
        const int Effective = 1;
        const int Extension = 0;
        const uint NoResolveUnknown = 0x10;
        const int ExeName = 2, AppName = 4, ProgramId = 20;
        [ComImport, Guid("4E530B0A-E611-4C77-A3AC-9031D022281B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IQuery
        {
            [PreserveSig] int QueryCurrentDefault([MarshalAs(UnmanagedType.LPWStr)] string name, int type,
                int level, out IntPtr pid);
        }
        [DllImport("shlwapi.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int AssocQueryStringW(uint flags, int kind, string ext, string verb, StringBuilder result, ref uint count);

        readonly Dictionary<string,AssocApp> normal = new Dictionary<string,AssocApp>(AssocFix.IgnoreCase);
        readonly Dictionary<string,string> pathCache = new Dictionary<string,string>(AssocFix.IgnoreCase);
        readonly List<string> warnings;
        readonly IQuery api;
        readonly HashSet<string> office = new HashSet<string>(AssocFix.OfficeTypes,AssocFix.IgnoreCase);
        readonly HashSet<string> web = new HashSet<string>(".htm .html .xhtml .xht .shtml .shtm .svg .pdf".Split(' '),AssocFix.IgnoreCase);
        readonly HashSet<string> photos = new HashSet<string>(
            ".jpg .jpeg .jfif .jpe .png .webp .gif .bmp .heic .heif .tiff .tif .avif .dng .cr2 .cr3 .nef .arw .orf .rw2 .raf".Split(' '),AssocFix.IgnoreCase);
        readonly HashSet<string> media = new HashSet<string>(
            (".mp4 .m4v .mov .avi .wmv .mkv .webm .mpg .mpeg .mpe .m1v .m2v .mpv2 .mp4v .mpeg1 .mpeg2 .mpeg4 .mp2v .mp41 " +
            ".3gp .3g2 .3gpp .3gp2 .asf .wm .dvr-ms .wtv .m2ts .mts .mp3 .wav .flac .m4a .m4b .m4r .m4p .aac .adts .ac3 .eac3 " +
            ".ec3 .ogg .oga .opus .mka .amr .aif .aiff .aifc .au .mp2 .mpa").Split(' '),AssocFix.IgnoreCase);

        internal AssocWindows(List<string> warnings)
        {
            this.warnings=warnings;
            try { api=(IQuery)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("591209C7-767B-42B2-9FBA-44EE4615F2C7"))); }
            catch(Exception) { Warn("默认程序接口不可用，已改用 Windows Shell 查询。"); }
            LoadMicrosoftRegistrations();
        }

        public void Dispose()
        {
            if (api!=null && Marshal.IsComObject(api)) Marshal.ReleaseComObject(api);
        }
        void Warn(string text){if(!warnings.Contains(text))warnings.Add(text);}

        static string ReadText(RegistryKey root,string path,string name)
        {
            using(var key=root.OpenSubKey(path,false))
                return key==null ? "" : (key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "").Trim();
        }
        static string[] Names(RegistryKey root,string path, bool keys)
        {
            using(var sub=root.OpenSubKey(path,false))
                return sub==null ? new string[0] : keys ? sub.GetSubKeyNames() : sub.GetValueNames();
        }
        void Include(HashSet<string> types, RegistryKey hive, string path, bool needsDefault)
        {
            try
            {
                using(var reg=hive.OpenSubKey(path,false))
                {
                    if(reg==null)return;
                    foreach (string ext in reg.GetSubKeyNames())
                    {
                        if(!AssocFix.IsExt(ext)||types.Contains(ext))continue;
                        try
                        {
                            if(!needsDefault || ReadText(reg,ext,"").Length>0) types.Add(ext.ToLowerInvariant());
                        }
                        catch(Exception){types.Add(ext.ToLowerInvariant()); Warn("部分扩展名登记无法读取。");}
                    }
                }
            }
            catch(Exception) { Warn("有一类扩展名登记无法枚举，结果可能不全。"); }
        }
        internal void Enumerate(HashSet<string> types)
        {
            Include(types,Registry.CurrentUser,FileExts,false);
            Include(types,Registry.CurrentUser,Classes,true);
            Include(types,Registry.LocalMachine,Classes,true);
            types.UnionWith(normal.Keys);
        }
        static int Shell(string ext, int what, out string value)
        {
            uint length=1024; var buf=new StringBuilder(1024);
            int hr=AssocQueryStringW(NoResolveUnknown,what,ext,null,buf,ref length);
            if(hr==1 && length>1024 && length<=32768)
            {
                buf=new StringBuilder((int)length);
                hr=AssocQueryStringW(NoResolveUnknown,what,ext,null,buf,ref length);
            }
            value=hr==0 ? buf.ToString().Trim() : "";
            return hr;
        }
        static bool IsPlaceholder(string id)
        {
            return AssocFix.Same(id,"Unknown") || AssocFix.Same(id,"Applications\\OpenWith.exe") ||
                AssocFix.Same(id,"Applications\\OpenWithLauncher.exe");
        }
        internal static string Interpret(int hr, string id, out string error)
        {
            error="";
            if(hr==NoAssociation || (hr==0 && (string.IsNullOrWhiteSpace(id) || IsPlaceholder(id))))return "";
            if(hr!=0 || !AssocFix.ValidId(id))
            {
                error="Windows 未能确认有效关联（0x"+hr.ToString("X8")+"）。请稍后重试。";
                return "";
            }
            return id;
        }
        string EffectiveId(string ext, out string error, out bool alternate)
        {
            alternate=false;
            if(api!=null)
            {
                IntPtr p=IntPtr.Zero;
                try
                {
                    int hr=api.QueryCurrentDefault(ext,Extension,Effective,out p);
                    string id=p!=IntPtr.Zero ? Marshal.PtrToStringUni(p) : "";
                    if(hr==0 || hr==NoAssociation) return Interpret(hr,id,out error);
                    if(hr==unchecked((int)0x80070005)) return Interpret(hr,"",out error);
                }
                catch(COMException) { }
                finally{if(p!=IntPtr.Zero)Marshal.FreeCoTaskMem(p);}
            }
            alternate=true;
            string shell;
            int status=Shell(ext,ProgramId,out shell);
            return Interpret(status,shell,out error);
        }

        internal AssocEntry Read(string ext)
        {
            if(!AssocFix.IsExt(ext))throw new ArgumentException("无效扩展名");
            var row=new AssocEntry(ext);
            bool fallback;
            row.Handler=EffectiveId(ext,out row.Error,out fallback);
            string user="",local="",system="";
            try
            {
                user=ReadText(Registry.CurrentUser,FileExts+"\\"+ext+@"\UserChoice","ProgId");
                local=ReadText(Registry.CurrentUser,Classes+"\\"+ext,"");
                system=ReadText(Registry.LocalMachine,Classes+"\\"+ext,"");
            }
            catch(Exception) {Warn("部分来源无法读取，已保留系统实际查询结果。");}
            if(!row.Known)row.Scope="读取失败";
            else if(!row.HasApp)row.Scope=(system.Length+local.Length+user.Length)>0 ? "仅有登记" : "无默认";
            else if(fallback)row.Scope="系统查询";
            else if(AssocFix.Same(row.Handler,user))row.Scope="用户选择";
            else if(AssocFix.Same(row.Handler,local))row.Scope="用户类";
            else if(AssocFix.Same(row.Handler,system))row.Scope="系统级";
            else row.Scope="当前生效";
            if (row.HasApp && !AssocFix.IsShellClass(row.Handler))
            {
                string label,path;
                Shell(ext,AppName,out label);
                Shell(ext,ExeName,out path);
                if(!IsPlaceholder(label)&&label.Length<=120&&label.IndexOfAny(new char[]{'\r','\n','\t','\\','/'})<0)
                    row.Friendly=label;
                row.Executable=Leaf(path);
                if(row.Executable.Length==0) row.Executable=Leaf(CommandPath(row.Handler));
            }
            row.Native=MicrosoftOption(ext,system,row.Handler);
            if(row.Native!=null&&AssocFix.Same(row.Handler,row.Native.Id))row.Friendly=row.Native.Name;
            return row;
        }
        static string Leaf(string path)
        {
            try{return string.IsNullOrEmpty(path)?"":Path.GetFileName(path);}catch{return "";}
        }
        internal static string ExtractPath(string command)
        {
            if(string.IsNullOrWhiteSpace(command))return "";
            string s=Environment.ExpandEnvironmentVariables(command).Trim();
            int end;
            if(s[0]=='"')
            {
                end=s.IndexOf('"',1);
                if(end<2)return "";
                s=s.Substring(1,end-1);
            }
            else
            {
                end=s.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
                if(end<0 || (end+4<s.Length && !char.IsWhiteSpace(s[end+4])))return "";
                s=s.Substring(0,end+4);
            }
            if(s.Length<7||s.Length>580||!char.IsLetter(s[0])||s[1]!=':'||s[2]!='\\'||
                !s.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || s.Contains("..") || s.Contains("%") ||
                s.IndexOfAny(new char[]{'*','?','\"','|','\t','\r','\n'})>=0)return "";
            return s;
        }
        string CommandPath(string id)
        {
            if(!AssocFix.ValidId(id))return "";
            string path;
            if(pathCache.TryGetValue(id,out path))return path;
            try{ path=ExtractPath(ReadText(Registry.ClassesRoot,id+@"\shell\open\command","")); }
            catch(Exception){path="";}
            pathCache[id]=path;
            return path;
        }
        static bool Installed(string file)
        {
            try{return file.Length>3 && new DriveInfo(file.Substring(0,3)).DriveType==DriveType.Fixed && File.Exists(file);}
            catch(Exception){return false;}
        }
        static bool StandardLocation(string path)
        {
            foreach (var root in new string[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Environment.GetFolderPath(Environment.SpecialFolder.Windows)})
                if(root.Length>3 && path.StartsWith(root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))return true;
            return false;
        }
        static string OfficeExe(string id)
        {
            if(id.StartsWith("Word.",StringComparison.OrdinalIgnoreCase))return "WINWORD.EXE";
            if(id.StartsWith("PowerPoint.",StringComparison.OrdinalIgnoreCase))return "POWERPNT.EXE";
            if(id.StartsWith("Excel.",StringComparison.OrdinalIgnoreCase)||AssocFix.Same(id,"iqyfile"))return "EXCEL.EXE";
            if(id.StartsWith("MSEdge",StringComparison.OrdinalIgnoreCase))return "msedge.exe";
            return "";
        }
        static string ProductName(string exe)
        {
            switch(exe.ToUpperInvariant())
            {
                case "WINWORD.EXE":return "Microsoft Word";
                case "POWERPNT.EXE":return "Microsoft PowerPoint";
                case "EXCEL.EXE":return "Microsoft Excel";
                case "MSEDGE.EXE":return "Microsoft Edge";
            }
            return "";
        }
        AssocApp OfficeOrEdge(string ext,string id,string reg)
        {
            if(!AssocFix.ValidId(id))return null;
            string file=CommandPath(id);
            string exe=OfficeExe(id);
            if(exe=="" && reg.StartsWith("Excel.Application.",StringComparison.OrdinalIgnoreCase)) exe="EXCEL.EXE";
            if(exe.Length==0 || !AssocFix.Same(Leaf(file),exe) || !StandardLocation(file) || !Installed(file))return null;
            if(AssocFix.Same(exe,"msedge.exe") ? !web.Contains(ext) : !office.Contains(ext))return null;
            return new AssocApp(id,ProductName(exe),true,reg,exe);
        }
        void LoadMicrosoftRegistrations()
        {
            try
            {
                using(var keys=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\RegisteredApplications",false))
                {
                    if(keys==null)return;
                    foreach(string name in keys.GetValueNames())
                    {
                        if(!System.Text.RegularExpressions.Regex.IsMatch(name,@"^((Word|Excel|PowerPoint)\.Application\.\d+|Microsoft Edge)$",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase))continue;
                        string path=keys.GetValue(name) as string;
                        if(string.IsNullOrEmpty(path)||!path.StartsWith(@"Software\",StringComparison.OrdinalIgnoreCase))continue;
                        using(var mapping=Registry.LocalMachine.OpenSubKey(path+@"\FileAssociations",false))
                        {
                            if(mapping==null) continue;
                            foreach(string ext in mapping.GetValueNames())
                            {
                                if(!AssocFix.IsExt(ext) || !(office.Contains(ext)||web.Contains(ext)))continue;
                                var option=OfficeOrEdge(ext,mapping.GetValue(ext) as string,name);
                                if(option!=null)normal[ext.ToLowerInvariant()]=option;
                            }
                        }
                    }
                }
            }
            catch(Exception){Warn("部分 Microsoft 应用登记不可用。");}
        }
        static string AppModel(string id)
        {
            if(!id.StartsWith("AppX",StringComparison.OrdinalIgnoreCase) || !AssocFix.ValidId(id))return "";
            try { return ReadText(Registry.ClassesRoot,id+@"\Application","AppUserModelID"); }
            catch(Exception) { return ""; }
        }
        AssocApp Packaged(string ext,string id)
        {
            if(string.IsNullOrEmpty(id))return null;
            string model=AppModel(id);
            if(model.Length==0)return null;
            string app="";
            if(photos.Contains(ext) && model.StartsWith("Microsoft.Windows.Photos_8wekyb3d8bbwe!",StringComparison.OrdinalIgnoreCase))
                app="Microsoft 照片";
            else if(media.Contains(ext) && model.StartsWith("Microsoft.ZuneMusic_8wekyb3d8bbwe!",StringComparison.OrdinalIgnoreCase))
                app="媒体播放器";
            else if(ext==".txt" && model.StartsWith("Microsoft.WindowsNotepad_8wekyb3d8bbwe!",StringComparison.OrdinalIgnoreCase))
                app="记事本";
            if(app!="")return new AssocApp(id,app,true,"","");
            return null;
        }
        internal static bool Proprietary(string ext)
        {
            return Array.Exists(AssocFix.WpsSpecific,delegate(string x){return AssocFix.Same(ext,x);});
        }
        AssocApp MicrosoftOption(string ext,string system,string actual)
        {
            if(Proprietary(ext))return null;
            AssocApp officeOrEdge;
            if(normal.TryGetValue(ext,out officeOrEdge))return officeOrEdge;
            if(office.Contains(ext)||web.Contains(ext))
            {
                officeOrEdge=OfficeOrEdge(ext,system,"");
                if(officeOrEdge!=null)return officeOrEdge;
            }
            if(ext==".zip" && !string.IsNullOrEmpty(ReadText(Registry.ClassesRoot,@"CompressedFolder\CLSID","")) &&
                Installed(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")))
                return new AssocApp("CompressedFolder","Windows 资源管理器",true,"","explorer.exe");
            if(media.Contains(ext)||photos.Contains(ext)||ext==".txt")
            {
                AssocApp pkg=Packaged(ext,actual);
                if(pkg!=null)return pkg;
                foreach (string id in Candidates(ext))
                {
                    pkg=Packaged(ext,id);
                    if(pkg!=null)return pkg;
                }
                if(ext==".txt" && AssocFix.Same(system,"txtfile") && AssocFix.Same(Leaf(CommandPath(system)),"notepad.exe") &&
                    StandardLocation(CommandPath(system)) && Installed(CommandPath(system)))
                    return new AssocApp(system,"记事本",true,"","notepad.exe");
            }
            return null;
        }
        static IEnumerable<string> Candidates(string ext)
        {
            var ids=new HashSet<string>(AssocFix.IgnoreCase);
            foreach(string id in Names(Registry.ClassesRoot,ext+@"\OpenWithProgids",false))
                if(AssocFix.ValidId(id))ids.Add(id);
            foreach(string id in Names(Registry.CurrentUser,FileExts+"\\"+ext+@"\OpenWithProgids",false))
                if(AssocFix.ValidId(id))ids.Add(id);
            string system=ReadText(Registry.LocalMachine,Classes+"\\"+ext,"");
            if(AssocFix.ValidId(system))ids.Add(system);
            return ids;
        }
        internal List<AssocApp> Options(AssocEntry e)
        {
            var result=new List<AssocApp>();
            var seen=new HashSet<string>(AssocFix.IgnoreCase);
            if(e.Native!=null){result.Add(e.Native);seen.Add(e.Native.Id);}
            if(e.HasApp && seen.Add(e.Handler))
                result.Add(new AssocApp(e.Handler,e.HandlerText,false,"",e.Executable));
            foreach(string id in Candidates(e.Ext))
            {
                if(!seen.Add(id))continue;
                var packaged=Packaged(e.Ext,id);
                if(packaged!=null){result.Add(packaged);continue;}
                string cmd=CommandPath(id);
                string exe=Leaf(cmd);
                if(!Installed(cmd) || IsPlaceholder(id) || AssocFix.Same(exe,"rundll32.exe") ||
                    AssocFix.Same(exe,"OpenWith.exe") || AssocFix.Same(exe,"cmd.exe") || AssocFix.Same(exe,"powershell.exe"))continue;
                string title=AssocFix.Vendor(id,exe);
                if(title.Length==0)title=Path.GetFileNameWithoutExtension(exe);
                if(title.Length>0)result.Add(new AssocApp(id,title,false,"",exe));
            }
            return result;
        }
        internal AssocApp ResolveChoice(AssocEntry e, AssocGoal goal)
        {
            foreach(AssocApp option in Options(e))
                if(AssocFix.Same(goal.Id,option.Id) && (string.IsNullOrEmpty(goal.Executable) ||
                    AssocFix.Same(goal.Executable,option.Executable)))return option;
            return null;
        }
    }
}
