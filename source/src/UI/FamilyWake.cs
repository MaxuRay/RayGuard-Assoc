using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Only a registered main form in this installation receives activation.
// No command, path or pointer is accepted from the sender.
internal sealed class FamilyWake : NativeWindow
{
    private delegate bool Visitor(IntPtr hwnd, IntPtr unused);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor fn, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr h,string key,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h,string key);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string key);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int how);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access,bool inherit,int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder name,ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    static readonly string exe=Path.GetFullPath(Application.ExecutablePath);
    static readonly string id="RayGuard.Public.Page.v2."+Path.GetFileNameWithoutExtension(exe);
    static readonly int message=RegisterWindowMessage(id);
    // Different copies share one profile. Refuse cross-path forwarding and concurrent profile writers.
    internal const string InstanceName="RayGuardAssoc_Desktop_v1";
    readonly Form form;
    readonly Action restore;
    readonly Action<string> navigate;
    readonly System.Windows.Forms.Timer pending=new System.Windows.Forms.Timer{Interval=150};
    string requested;
    bool showingLog;

    static bool SameImage(int pid)
    {
        IntPtr p=OpenProcess(0x1000,false,pid);
        if(p==IntPtr.Zero) return false;
        try {
            int n=32768;
            var path=new StringBuilder(n);
            if(QueryFullProcessImageName(p,0,path,ref n) &&
                string.Equals(exe,path.ToString(),StringComparison.OrdinalIgnoreCase)) return true;
            // ReplaceFile moves a running image into the rollback directory.
            // The process loader retains its launch path. Never match by basename alone.
            try {
                using(var app=Process.GetProcessById(pid))
                    return string.Equals(exe,app.MainModule.FileName,StringComparison.OrdinalIgnoreCase);
            } catch(System.ComponentModel.Win32Exception) { return false; }
              catch(InvalidOperationException) { return false; }
              catch(ArgumentException) { return false; }
        } finally { CloseHandle(p); }
    }

    internal static bool Forward(string page,int testTarget=0)
    {
        int code=PublicNavigation.Code(page);
        if(code<0 || message==0)return false;
        bool sent=false;
        EnumWindows(delegate(IntPtr h,IntPtr unused) {
            int pid;
            if(GetProp(h,id)!=new IntPtr(1) || GetWindowThreadProcessId(h,out pid)==0)return true;
#if DESKTOP_TEST
            if(pid!=testTarget)return true;
#endif
            if(!SameImage(pid))return true;
#if !DESKTOP_TEST
            AllowSetForegroundWindow(pid);
#endif
            sent=PostMessage(h,message,new IntPtr(code),IntPtr.Zero);
            return !sent;
        },IntPtr.Zero);
        return sent;
    }
    internal static bool Retry(string page)
    {
        for(int i=0;i<100;i++){
            if(Forward(page))return true;
            Thread.Sleep(60);
        }
        return false;
    }
    internal static void Run(Form main,Action show,Action<string> select)
    {
        var receiver=new FamilyWake(main,show,select);
        Application.Run(main);
        GC.KeepAlive(receiver);
    }
    internal FamilyWake(Form target,Action show,Action<string> select)
    {
        form=target; restore=show; navigate=select;
        form.HandleCreated+=delegate{Bind();};
        form.Disposed+=delegate{pending.Dispose();};
        pending.Tick+=delegate{Deliver();};
        if(form.IsHandleCreated)Bind();
    }
    void Bind()
    {
        if(Handle!=IntPtr.Zero)ReleaseHandle();
        AssignHandle(form.Handle);
        if(message!=0)SetProp(Handle,id,new IntPtr(1));
    }
    protected override void WndProc(ref Message m)
    {
        if(message!=0 && m.Msg==message){
            string page=PublicNavigation.Decode(m.WParam.ToInt64());
            if(page!=null && m.LParam==IntPtr.Zero && !form.IsDisposed && !form.Disposing)
                form.BeginInvoke((MethodInvoker)delegate{
                    if(page=="changelog" && showingLog)return;
                    if(page!="" || requested==null)requested=page;
                    Deliver();
                });
            return;
        }
        base.WndProc(ref m);
    }
    void Deliver()
    {
        if(form.IsDisposed || form.Disposing || requested==null)return;
        if(!IsWindowEnabled(form.Handle) || showingLog){
#if !DESKTOP_TEST
            if(!pending.Enabled){
                IntPtr popup=GetLastActivePopup(form.Handle);
                if(popup!=form.Handle && IsWindowVisible(popup)){
                    if(IsIconic(popup))ShowWindowAsync(popup,9);
                    SetForegroundWindow(popup);
                }
            }
#endif
            pending.Start();
            return;
        }
        pending.Stop();
        string page=requested;
        requested=null;
        restore();
#if !DESKTOP_TEST
        SetForegroundWindow(form.Handle);
#endif
        if(page=="")return;
        showingLog=page=="changelog";
        try{navigate(page);}finally{showingLog=false;}
    }
}
