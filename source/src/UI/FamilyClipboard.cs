using System;
using System.Windows.Forms;

internal static class FamilyClipboard
{
    // The caller owns the formatted text. Never log text, paths, or exception messages.
    internal static bool TryCopy(string text, Action<string> writer, Func<string,bool> retry,
        Action<string> status)
    {
        if(String.IsNullOrWhiteSpace(text)){status("没有可复制的内容");return false;}
        while(true){
            try{writer(text);}
            catch(Exception error){
                string message=error is System.Runtime.InteropServices.ExternalException
                    ? "剪贴板正忙，请释放占用后重试。" : "暂时无法写入剪贴板，请检查访问权限后重试。";
                if(retry(message))continue;
                status("未复制，请重试");return false;
            }
            status("已复制");return true;
        }
    }

    internal static void Copy(IWin32Window owner,string text,Action<string> status)
    {
        TryCopy(text,Clipboard.SetText,delegate(string message){
            return MessageBox.Show(owner,message,"复制未完成",MessageBoxButtons.RetryCancel,
                MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Retry;
        },status);
    }
    internal static void CopyButton(Button button,string text)
    {
        Copy(button,text,delegate(string status){
            if(button.IsDisposed)return;
            var tip=new ToolTip();
            var timer=new Timer{Interval=2200};
            EventHandler clear=null;
            clear=delegate{
                button.Disposed-=clear;
                timer.Stop();timer.Dispose();tip.Dispose();
            };
            button.Disposed+=clear;timer.Tick+=clear;
            button.AccessibleDescription=status;
            tip.Show(status,button,0,-button.Height,2000);
            timer.Start();
        });
    }
}
