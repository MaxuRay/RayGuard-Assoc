using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace RayGuardAssoc
{
    internal interface ISource
    {
        Snapshot Read(Record item);
    }

    internal sealed class WindowsSource : ISource, IDisposable
    {
        // IApplicationAssociationRegistration, only its first (query) method.
        [ComImport, Guid("4E530B0A-E611-4C77-A3AC-9031D022281B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IQuery
        {
            [PreserveSig] int QueryCurrentDefault([MarshalAs(UnmanagedType.LPWStr)] string ext,
                int type, int level, out IntPtr id);
        }
        [DllImport("shlwapi.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int AssocQueryStringW(uint flags, int kind, string ext, string verb, StringBuilder value, ref uint size);

        readonly IQuery api;
        internal WindowsSource()
        {
            api=(IQuery)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("591209C7-767B-42B2-9FBA-44EE4615F2C7")));
        }
        public void Dispose() { Marshal.ReleaseComObject(api); }

        internal static Snapshot Interpret(int hr,string id)
        {
            var result=new Snapshot();
            if (hr==unchecked((int)0x80070483)) return result;
            if (hr!=0 || !Review.ValidId(id))
                result.Error="Windows 未能确认有效关联（0x"+hr.ToString("X8")+"）。请稍后重试。";
            else if (!Review.Same(id,"Unknown") && !Review.Same(id,@"Applications\OpenWith.exe") &&
                     !Review.Same(id,@"Applications\OpenWithLauncher.exe")) result.Id=id;
            return result;
        }
        Snapshot Effective(string ext)
        {
            IntPtr p=IntPtr.Zero;
            try
            {
                int hr=api.QueryCurrentDefault(ext,0,1,out p); // AT_FILEEXTENSION, AL_EFFECTIVE
                return Interpret(hr,hr==0 && p!=IntPtr.Zero ? Marshal.PtrToStringUni(p) : null);
            }
            finally { if (p!=IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
        }

        static string Text(RegistryKey root,string key,string value)
        {
            using(var k=root.OpenSubKey(key,false))
                return k==null ? "" : (k.GetValue(value,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "").Trim();
        }

        // Never execute a verb, resolve a network path, or save a command in the profile.
        internal static string LocalExe(string command)
        {
            string value=Environment.ExpandEnvironmentVariables(command).Trim();
            bool quoted=value.StartsWith("\"");
            int end=quoted ? value.IndexOf('"',1) : value.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);
            if (end<1) return null;
            if (!quoted && end+4<value.Length && !Char.IsWhiteSpace(value[end+4])) return null;
            string path=quoted ? value.Substring(1,end-1) : value.Substring(0,end+4);
            if (path.Length<7 || path.Length>1024 || !Char.IsLetter(path[0]) || path[1]!=':' || path[2]!='\\' ||
                !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || path.Contains("..") ||
                path.IndexOfAny(new[]{'*','?','%','"','|','\r','\n','\t','/'})>=0 || path.IndexOf(':',2)>=0) return null;
            return path;
        }

        enum Support { Unknown, Present, Missing }
        static Support Inspect(string id,out string label)
        {
            label=id;
            using (var key=Registry.ClassesRoot.OpenSubKey(id,false))
                if (key==null) return Support.Missing;
            if (Text(Registry.ClassesRoot,id+@"\Application","AppUserModelID")!="" ||
                Text(Registry.ClassesRoot,id+@"\shell\open\command","DelegateExecute")!="" ||
                Text(Registry.ClassesRoot,id+@"\CLSID","")!="") return Support.Present;
            string path=LocalExe(Text(Registry.ClassesRoot,id+@"\shell\open\command",""));
            if (path==null || new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed) return Support.Unknown;
            try
            {
                if ((File.GetAttributes(path)&FileAttributes.Directory)!=0) return Support.Missing;
            }
            catch (FileNotFoundException) { return Support.Missing; }
            catch (DirectoryNotFoundException) { return Support.Missing; }
            label=Path.GetFileNameWithoutExtension(path);
            return Support.Present;
        }

        static IEnumerable<string> Candidates(string ext)
        {
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ids.Add(Text(Registry.ClassesRoot,ext,""));
            using (var key=Registry.ClassesRoot.OpenSubKey(ext+@"\OpenWithProgids",false))
                if (key!=null) ids.UnionWith(key.GetValueNames());
            using (var key=Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\"+ext+@"\OpenWithProgids",false))
                if (key!=null) ids.UnionWith(key.GetValueNames());
            return ids;
        }

        public Snapshot Read(Record item)
        {
            if (!Review.ValidExt(item.Extension)) throw new ArgumentException();
            var s=Effective(item.Extension);
            if (s.Error!="") return s;
            if (s.Id!="")
            {
                var buf=new StringBuilder(256);
                uint length=256;
                if (AssocQueryStringW(0x10,4,item.Extension,null,buf,ref length)==0 &&
                    buf.Length>0 && buf.ToString().IndexOfAny(new[]{'\\','/','\r','\n','\t'})<0)
                    s.Name=buf.ToString().Trim();
                if (s.Name=="") s.Name=s.Id;
                s.Options.Add(new AppChoice {Id=s.Id,Name=s.Name});
            }

            var goal=item.Preferred;
            if (goal!=null)
            {
                try
                {
                    string label;
                    var support=Inspect(goal.Id,out label);
                    s.Missing=support==Support.Missing;
                    if (support==Support.Unknown && !Review.Same(goal.Id,s.Id))
                        s.Error="无法核实首选应用的登记，请在 Windows 设置中检查。";
                    if (support==Support.Present && !Review.Same(goal.Id,s.Id)) s.Options.Add(goal);
                }
                catch (Exception) { s.Error="无法读取首选应用的登记，请稍后重试。"; }
            }
            // Optional candidates never override the effective result.
            try
            {
                foreach (string id in Candidates(item.Extension))
                {
                    if (!Review.ValidId(id) || Review.Same(id,s.Id) || (goal!=null && Review.Same(id,goal.Id))) continue;
                    string label;
                    if (Inspect(id,out label)==Support.Present)
                        s.Options.Add(new AppChoice { Id=id, Name=label });
                }
            }
            catch (Exception) { /* Keep the current handler when optional keys are inaccessible. */ }
            return s;
        }
    }
}
