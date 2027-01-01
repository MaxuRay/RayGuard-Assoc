using System;
using System.IO;
using System.Text;

// Critical local state only. Optional hardware probes and telemetry do not use this path.
internal static class FamilyWrite
{
    public static void Diagnostic(string folder,Exception error)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder,"settings-"+DateTime.Today.ToString("yyyyMMdd")+".log"),
                DateTime.Now.ToString("s")+" "+(error.Message.StartsWith("未保存 · ")?error.Message:error.GetType().Name)+Environment.NewLine,Encoding.UTF8);
        }
        catch(Exception ex){System.Diagnostics.Trace.TraceWarning("save_log "+ex.GetType().Name);}
    }
    public static void Text(string path,string value,Encoding encoding)
    {
        string id=Guid.NewGuid().ToString("N");
        string tmp=null;
        try
        {
            string dest=Path.GetFullPath(path);
            string folder=Path.GetDirectoryName(dest);
            Directory.CreateDirectory(folder);
            tmp=Path.Combine(folder,".saving-"+id+".tmp");
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                byte[] preamble=encoding.GetPreamble();
                byte[] data=encoding.GetBytes(value);
                f.Write(preamble,0,preamble.Length);
                f.Write(data,0,data.Length);
                f.Flush(true);
            }
            if(!String.Equals(File.ReadAllText(tmp,encoding),value,StringComparison.Ordinal))
                throw new InvalidDataException();
            if(File.Exists(dest))
            {
                if((File.GetAttributes(dest)&(FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0)
                    throw new UnauthorizedAccessException();
                File.Replace(tmp,dest,null);
            }
            else File.Move(tmp,dest);
            tmp=null;
        }
        catch(Exception ex)
        {
            int code=ex.HResult&65535;
            string why=ex is UnauthorizedAccessException || code==5?"请检查写入权限和只读属性":
                code==32 || code==33?"文件被占用，请关闭占用后重试":
                code==112||code==39?"磁盘空间不足":"请检查目录、空间和文件权限";
            string msg="未保存 · "+why+" · "+id.Substring(0,10);
            System.Diagnostics.Trace.TraceWarning("save_failed "+msg+" "+ex.GetType().Name);
            throw new IOException(msg,ex);
        }
        finally
        {
            if(tmp!=null)try{File.Delete(tmp);}catch(Exception ex){System.Diagnostics.Trace.TraceWarning("staging "+id+" "+ex.GetType().Name);}
        }
    }
}
