using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace RayGuardAssoc
{
    internal sealed class SettingsSearch
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
        static readonly string settingsPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "ImmersiveControlPanel","SystemSettings.exe");
        int serial;
        internal void Cancel() { Interlocked.Increment(ref serial); }
        internal bool IsCurrent(int token) { return Volatile.Read(ref serial)==token; }

        // Do cheap foreground checks immediately. Avoid walking a half-built Settings
        // tree during navigation, where even read-only requests can block for seconds.
        internal static int Settle(long launchMs)
        {
            return launchMs<200 ? 60 : 300;
        }
        internal static int Delay(int attempt)
        {
            if (attempt==0) return 0;
            if (attempt<=3) return 35;
            if (attempt<=8) return 75;
            if (attempt<=15) return 125;
            return 220;
        }

        static bool ProcessMatches(int pid, string path)
        {
            using (var process=Process.GetProcessById(pid))
                return Review.Same(process.ProcessName,Path.GetFileNameWithoutExtension(path)) &&
                    Review.Same(process.MainModule.FileName,path);
        }

        static readonly Condition FocusedEdit=new AndCondition(
            new PropertyCondition(AutomationElement.HasKeyboardFocusProperty,true),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit));

        static AutomationElement FindInput(IntPtr handle)
        {
            var root=AutomationElement.FromHandle(handle);
            return root==null ? null : root.FindFirst(TreeScope.Descendants,FocusedEdit);
        }

        internal static bool FileSearch(string id, string label)
        {
            // This is the "file type or link type" field, never the app-name or global search.
            const string field="SystemSettings_DefaultApps_SetAnyDefault";
            string name=(label ?? "").Trim().TrimEnd('.','。',':','：');
            return id==field || (id!=null && id.StartsWith(field+"_",StringComparison.Ordinal)) ||
                id=="SettingsGroupDefaultAppsSetAny" ||
                name=="输入文件类型或链接类型" || name=="为文件类型或链接类型设置默认值" ||
                Review.Same(name,"Enter a file type or link type") ||
                Review.Same(name,"Set a default for a file type or link type");
        }

        static bool IsFileSearch(AutomationElement edit,int pid)
        {
            var current=edit.Current;
            if (current.ProcessId!=pid || current.ControlType!=ControlType.Edit || !current.IsEnabled ||
                current.IsPassword || current.IsOffscreen || !current.HasKeyboardFocus) return false;
            if (FileSearch(current.AutomationId,null) || FileSearch(null,edit.Current.Name) ||
                FileSearch(null,edit.Current.HelpText)) return true;
            var node=edit;
            for (int depth=0;depth<8;depth++)
            {
                node=TreeWalker.RawViewWalker.GetParent(node);
                if (node==null || node.Current.ProcessId!=pid) break;
                if (FileSearch(node.Current.AutomationId,null)) return true;
            }
            return false;
        }

        // Read the field again immediately before writing. Never send keys, submit or click.
        internal static bool Fill(string extension, Func<bool> valid, Func<string> value, Action<string> write)
        {
            if (!Review.ValidExt(extension) || !valid()) return false;
            var existing=value();
            if (Review.Same(existing,extension)) return true;
            if (existing!="" || !valid() || value()!="" || !valid()) return false;
            write(extension);
            return Review.Same(value(),extension);
        }

        // A blocked UI Automation provider must not leave the UI showing "locating".
        // The timer never touches the Windows field. Only this worker can write to it.
        internal void Begin(string extension, Stopwatch clock, Action<int,string> report)
        {
            int token=Interlocked.Increment(ref serial);
            if (!Review.ValidExt(extension)) return;
            long launchMs=clock.ElapsedMilliseconds;
            long readyAt=launchMs+Settle(launchMs);
            int caller;
            using (var me=Process.GetCurrentProcess()) caller=me.Id;
            string fallback="未自动定位，请在文件类型框搜索 "+extension+"。";
            int done=0;
            Action<string> finish=message=>{
                if (Interlocked.Exchange(ref done,1)==0 && IsCurrent(token)) report(token,message);
            };
            Func<bool> active=()=>IsCurrent(token) && Volatile.Read(ref done)==0 && clock.ElapsedMilliseconds<8000;
            var timeout=new Timer(_=>finish(fallback),null,(int)Math.Max(0,8000-launchMs),Timeout.Infinite);
            ThreadPool.QueueUserWorkItem(delegate {
                try
                {
                    bool filled=Locate(extension,caller,active,()=>clock.ElapsedMilliseconds>=readyAt);
                    finish(filled ? "已填入 "+extension+"。请在 Windows 设置中核对，返回后自动复核。" : fallback);
                }
                catch (Exception) { finish(fallback); }
                finally { timeout.Dispose(); }
            });
        }

        static bool Locate(string extension,int caller,Func<bool> active,Func<bool> settled)
        {
            IntPtr target=IntPtr.Zero;
            int targetPid=0;
            bool hosted=false;
            for (int attempt=0; active(); attempt++)
            {
                int wait=Delay(attempt);
                if (wait>0) Thread.Sleep(wait);
                if (!active()) break;
                IntPtr window=GetForegroundWindow();
                int pid;
                GetWindowThreadProcessId(window,out pid);
                if (target==IntPtr.Zero && (pid==caller || window==IntPtr.Zero)) continue;
                if (target==IntPtr.Zero)
                {
                    hosted=!ProcessMatches(pid,settingsPath);
                    if (hosted && !ProcessMatches(pid,Path.Combine(Environment.SystemDirectory,"ApplicationFrameHost.exe"))) break;
                    target=window;
                    targetPid=pid;
                }
                if (target!=window || targetPid!=pid) break;
                if (!settled()) continue;
                AutomationElement edit;
                object pattern;
                try
                {
                    edit=FindInput(window);
                    if (edit==null) continue;
                    int owner=edit.Current.ProcessId;
                    if (hosted ? !ProcessMatches(owner,settingsPath) : owner!=pid) continue;
                    if (!IsFileSearch(edit,owner)) continue;
                    if (!edit.TryGetCurrentPattern(ValuePattern.Pattern,out pattern)) continue;
                }
                catch (ElementNotAvailableException) { continue; }
                catch (COMException ex)
                {
                    // Retry a stale or disconnected element only during discovery.
                    if (ex.ErrorCode==unchecked((int)0x80040201) || ex.ErrorCode==unchecked((int)0x80010108)) continue;
                    throw;
                }
                var field=(ValuePattern)pattern;
                Func<bool> valid=()=>active() && GetForegroundWindow()==window &&
                    !field.Current.IsReadOnly && edit.Current.IsEnabled && !edit.Current.IsOffscreen &&
                    edit.Current.HasKeyboardFocus && GetForegroundWindow()==window && active();
                return Fill(extension,valid,()=>field.Current.Value,field.SetValue);
            }
            return false;
        }
    }
}
