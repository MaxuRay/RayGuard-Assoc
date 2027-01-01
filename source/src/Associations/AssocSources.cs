using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;

namespace GuardDesktop
{
    internal static class AssocSources
    {
        internal const string WpsAdvice =
            "先在 WPS 配置工具点「高级」。\r\n\r\n" +
            "1　升级设置\r\n取消「升级时检查文件关联，自动修复为默认用 WPS 打开」。可以保留软件自动更新。\r\n\r\n" +
            "2　兼容设置\r\n核对 Word、Excel 和 PowerPoint。只取消不希望交给 WPS 的类型，再检查「默认应用防篡改保护」。\r\n\r\n" +
            "3　回到睿管复核\r\n保存 WPS 设置后，到 Windows「默认应用」为仍未指定的扩展名选择程序。覆盖安装 WPS 后可再检查一次。";

        internal static string VerifiedWpsTool()
        {
            var versions=new SortedDictionary<Version,string>();
            foreach(var kind in new[]{Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86})
            {
                string root=Environment.GetFolderPath(kind);
                if(root.Length<3)continue;
                try
                {
                    var dir=Path.Combine(root,"Kingsoft","WPS Office");
                    if(!Directory.Exists(dir))continue;
                    foreach(var folder in Directory.GetDirectories(dir))
                    {
                        Version v;
                        if(!Version.TryParse(Path.GetFileName(folder),out v)) continue;
                        var exe=Path.Combine(folder,"office6","ksomisc.exe");
                        if(File.Exists(exe))versions[v]=exe;
                    }
                }
                catch(Exception) { }
            }
            string chosen="";
            foreach(var pair in versions)chosen=pair.Value;
            return chosen.Length>0 && IsKingsoft(chosen)?chosen:"";
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct WinFile
        {
            internal uint size;
            [MarshalAs(UnmanagedType.LPWStr)]internal string path;
            internal IntPtr file, subject;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct WinData
        {
            internal uint size;
            internal IntPtr callback,client;
            internal uint ui,revocation,choice;
            internal IntPtr data;
            internal uint state;
            internal IntPtr handle,url;
            internal uint flags,context;
            internal IntPtr signature;
        }
        [DllImport("wintrust.dll",ExactSpelling=true)]
        static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref WinData data);
        internal static bool IsKingsoft(string path)
        {
            IntPtr file=IntPtr.Zero;
            try
            {
                if(!string.Equals(Path.GetFileName(path),"ksomisc.exe",StringComparison.OrdinalIgnoreCase))return false;
                if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
                using(var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(path)))
                {
                    string name=cert.GetNameInfo(X509NameType.SimpleName,false);
                    if(!string.Equals(name,"Zhuhai Kingsoft Office Software Co., Ltd.",StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(name,"Beijing Kingsoft Office Software, Inc.",StringComparison.OrdinalIgnoreCase))return false;
                }
                WinFile target=new WinFile{size=(uint)Marshal.SizeOf(typeof(WinFile)),path=path};
                file=Marshal.AllocHGlobal((int)target.size);
                Marshal.StructureToPtr(target,file,false);
                var policy=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
                // No UI, no network. Trust is checked on the actual signed executable, not the name of a shortcut.
                WinData trust=new WinData{size=(uint)Marshal.SizeOf(typeof(WinData)),ui=2,choice=1,data=file,flags=0x1000};
                return WinVerifyTrust(new IntPtr(-1),ref policy,ref trust)==0;
            }
            catch(Exception){return false;}
            finally{if(file!=IntPtr.Zero){ Marshal.DestroyStructure(file,typeof(WinFile)); Marshal.FreeHGlobal(file); }}
        }
        internal static void OpenWps()
        {
            using(var user=WindowsIdentity.GetCurrent())
                if(new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                    throw new InvalidOperationException("请从开始菜单以普通权限打开 WPS 的「配置工具」。");
            var path=VerifiedWpsTool();
            if(path.Length==0)throw new InvalidOperationException("未核实 WPS 配置工具。请在 WPS 的全局设置中选择「配置和修复工具」。");
            using(var handle=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(!IsKingsoft(path))throw new InvalidOperationException("工具签名变化，请从 WPS 进入设置。");
                Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false});
            }
        }

        internal static void OpenSettings(AssocApp target)
        {
            string uri=target==null?"ms-settings:defaultapps":target.SettingsUri;
            try{Process.Start(new ProcessStartInfo(uri){UseShellExecute=true});}
            catch(Exception)
            {
                if(uri=="ms-settings:defaultapps")throw;
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps"){UseShellExecute=true});
            }
        }

        internal static int RunReport(string cmd,string dir)
        {
            try
            {
                var notes=new List<string>();
                var profile=AssocProfile.Load(dir);
                var history=AssocProfile.History(dir,notes);
                var report=AssocFix.Scan(profile,history,true,false);
                if(profile.Failure.Length>0)notes.Add(profile.Failure);
                report.Warnings.AddRange(notes);
                var body=new StringBuilder();
                if(cmd=="fix")
                {
                    body.AppendLine("待处理清单。未改动 Windows 默认应用。请在睿管「打开方式」选择首选，再由 Windows 确认。");
                    if(report.History>0)body.AppendLine("有反复处理的 WPS 记录。建议检查 WPS 升级时的关联设置。");
                }
                var rows=cmd=="fix"?report.Items.FindAll(e=>e.NeedsAction||e.Optional):report.Items;
                body.Append(AssocFix.ToText(report,rows));
                FamilyWrite.Text(Path.Combine(dir,cmd=="fix"?"cli-fix.txt":"cli-scan.txt"),body.ToString(),new UTF8Encoding(true));
                if(report.Warnings.Count>0||report.Unknown>0)return 2;
                if(cmd=="fix" && report.Pending>0) return 3;
                return 0;
            }
            catch(Exception){return 1;}
        }
    }
}
