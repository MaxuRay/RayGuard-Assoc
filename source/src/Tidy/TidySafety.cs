using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ComponentModel;
using Microsoft.Win32.SafeHandles;

namespace GuardDesktop
{
    // A row in the UI is a summary. Only these immutable, individually checked files can be acted on.
    internal sealed class TidyPlannedFile
    {
        internal readonly string Source, Category, Stamp, Target, Ticket, Partial;
        internal readonly long Length, WriteTime;
        internal readonly int Slot;
        internal readonly bool IsRetry;
        internal TidyPlannedFile(string path, string category, TidyNative.Info info, string stamp,
                                 string destination, string ticket, string partial, int slot, bool isRetry = false)
        {
            Source = path; Category = category; Stamp = stamp; Length = info.Length;
            WriteTime = info.Written; Target = destination; Ticket = ticket; Partial = partial; Slot = slot; IsRetry = isRetry;
        }
    }

    internal static class TidyNative
    {
        [StructLayout(LayoutKind.Sequential, Pack=4)]
        internal struct Info
        {
            public uint Attributes;
            public long Created, Accessed, Written;
            public uint Volume, High, Low, Links, IndexHi, IndexLo;
            internal long Length { get { return ((long)High << 32) | Low; } }
            internal string Id { get { return Volume.ToString("X8")+IndexHi.ToString("X8")+IndexLo.ToString("X8"); } }
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct BasicInfo { public long Birth, Accessed, Written, Changed; public uint Attributes; }
        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr sa, int mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError=true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle h, out Info info);
        [DllImport("kernel32.dll", SetLastError=true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int kind, out BasicInfo record, int size);
        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle h, StringBuilder name, uint count, uint flags);
        [DllImport("kernel32.dll", SetLastError=true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle h, int kind, ref int value, int size);

        [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)]
        private static extern bool MoveFileEx(string src,string dest,uint flags);
        [DllImport("kernel32.dll", SetLastError=true)]
        private static extern bool SetFileTime(SafeFileHandle h,IntPtr created,IntPtr accessed,ref long written);
        internal static void Promote(string src,string dest)
        {
            if(!MoveFileEx(src,dest,8u))throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        internal static void SetWriteTime(SafeFileHandle h,long value)
        {
            if(!SetFileTime(h,IntPtr.Zero,IntPtr.Zero,ref value))throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct StreamInfo
        {
            public long Bytes;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=296)] public string Name;
        }
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        private static extern IntPtr FindFirstStreamW(string name,int level,out StreamInfo info,int flags);
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        private static extern bool FindNextStreamW(IntPtr h,out StreamInfo info);
        [DllImport("kernel32.dll",SetLastError=true)]
        private static extern bool FindClose(IntPtr h);
        internal static List<string> Names(string path)
        {
            var names=new List<string>();
            StreamInfo info;
            var first=FindFirstStreamW(path,0,out info,0);
            if(first==new IntPtr(-1))
            {
                int code=Marshal.GetLastWin32Error();
                if(code==38)return names;
                if(code==1||code==87)
                {
                    string format=new DriveInfo(Path.GetPathRoot(path)).DriveFormat;
                    if(format=="FAT"||format=="FAT32"||format=="exFAT")return names;
                }
                throw new Win32Exception(code);
            }
            try
            {
                do
                {
                    if(info.Name=="::$DATA")continue;
                    if(!info.Name.StartsWith(":")||!info.Name.EndsWith(":$DATA")||info.Name.Length<=7)
                        throw new IOException("不支持的附加数据流");
                    string name=info.Name.Substring(1,info.Name.Length-7);
                    if(name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.Trim()!=name)throw new IOException("附加数据流名称异常");
                    names.Add(":"+name);
                }while(FindNextStreamW(first,out info));
                int code=Marshal.GetLastWin32Error();
                if(code!=38)throw new Win32Exception(code);
            }
            finally{FindClose(first);}
            names.Sort(StringComparer.Ordinal);
            return names;
        }
        internal static FileStream Named(string path,string suffix,string id,bool create)
        {
            CheckPath(path,false);
            var handle=CreateFile(path+suffix,create?0xc0000000u:0x80000000u,create?FileShare.None:FileShare.Read|FileShare.Delete,
                IntPtr.Zero,create?1:3,0x00200000u,IntPtr.Zero);
            try
            {
                if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());
                Info real;
                if(!GetFileInformationByHandle(handle,out real)||real.Id!=id||real.Links!=1)
                    throw new IOException("附加数据流所属文件已变");
                return new FileStream(handle,create?FileAccess.ReadWrite:FileAccess.Read);
            }
            catch{handle.Dispose();throw;}
        }
        internal static void CheckPath(string path, bool missingOK)
        {
            string full = Path.GetFullPath(path);
            if (!Path.IsPathRooted(path) || !String.Equals(path, full, StringComparison.OrdinalIgnoreCase) ||
                full.StartsWith(@"\\") || full.IndexOf(':', 2) >= 0)
                throw new IOException("仅支持规范的本地磁盘路径");
            string at = Path.GetPathRoot(full);
            foreach (string part in full.Substring(at.Length).Split('\\'))
            {
                if (part.Length == 0) continue;
                if (part.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) || part.EndsWith(".") || part.EndsWith(" "))
                    throw new IOException("受保护目录或路径别名");
                at = Path.Combine(at, part);
                try
                {
                    if ((File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0) throw new IOException("跳过重解析点");
                }
                catch (FileNotFoundException) { if (!missingOK) throw; }
                catch (DirectoryNotFoundException) { if (!missingOK) throw; }
            }
        }
        internal static SafeFileHandle Open(string path, bool deleting)
        {
            CheckPath(path, false);
            // OPEN_EXISTING + OPEN_REPARSE_POINT. Deny other readers/writers while authorizing removal.
            SafeFileHandle file = CreateFile(path, deleting ? 0x80010000u : 0x80u,
                deleting ? FileShare.None : FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero, 3, 0x00200000u, IntPtr.Zero);
            if (file.IsInvalid) { int error = Marshal.GetLastWin32Error(); file.Dispose(); throw new Win32Exception(error); }
            return file;
        }
        internal static Info Inspect(SafeFileHandle h, string path)
        {
            Info info;
            if (!GetFileInformationByHandle(h, out info)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if ((info.Attributes & (uint)(FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Offline)) != 0 ||
                info.Links != 1 || (info.IndexHi == 0 && info.IndexLo == 0)) throw new IOException("链接、占位符或身份不确定");
            var b = new StringBuilder(Math.Max(512,path.Length+8));
            uint n = GetFinalPathNameByHandle(h, b, (uint)b.Capacity, 0);
            if (n == 0 || n >= b.Capacity || !String.Equals(b.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase))
                throw new IOException("文件实际位置已改变");
            return info;
        }
        internal static string Stamp(SafeFileHandle h, Info info)
        {
            BasicInfo value;
            if (!GetFileInformationByHandleEx(h, 0, out value, Marshal.SizeOf(typeof(BasicInfo))))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return info.Id + ":" + info.Created + ":" + info.Written + ":" + value.Changed + ":" + info.Length;
        }
        internal static void VerifySource(SafeFileHandle h, TidyPlannedFile item)
        {
            CheckPath(item.Source, false);
            Info info = Inspect(h,item.Source);
            if (Stamp(h,info) != item.Stamp) throw new IOException("文件在预览后改变");
        }
        internal static void RemoveExact(SafeFileHandle h, TidyPlannedFile item)
        {
            VerifySource(h,item);
            int remove = 1;
            if (!SetFileInformationByHandle(h, 4, ref remove, sizeof(int))) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    internal sealed class TidyJournal : IDisposable
    {
        private readonly FileStream stream;
        internal readonly string FileName;
        internal TidyJournal(string folder, bool clean)
        {
            TidyNative.CheckPath(folder, false);
            FileName = Path.Combine(folder,(clean ? "清理-" : "归档-") + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" +
                Guid.NewGuid().ToString("N").Substring(0,8)+".csv");
            stream = new FileStream(FileName,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read);
            try
            {
                byte[] preamble = Encoding.UTF8.GetPreamble();
                stream.Write(preamble,0,preamble.Length);
                Append("源文件","目标文件","字节","结果","摘要或原因");
            }
            catch { stream.Dispose(); throw; }
        }
        internal static void Persist(FileStream fs, string value)
        {
            long start = fs.Position;
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            fs.Write(bytes,0,bytes.Length);
            fs.Flush(true);
            fs.Position = start;
            int pos=0;
            byte[] buffer=new byte[bytes.Length];
            while(pos<buffer.Length)
            {
                int read=fs.Read(buffer,pos,buffer.Length-pos);
                if(read<=0)throw new IOException("记录不完整");
                pos+=read;
            }
            for(int i=0;i<bytes.Length;i++) if(bytes[i]!=buffer[i])throw new IOException("台账回读不符");
        }
        internal void Append(params string[] fields)
        {
            for (int i=0;i<fields.Length;i++)
                fields[i]="\"" + (fields[i]??"").Replace("\"","\"\"").Replace("\r"," ").Replace("\n"," ") + "\"";
            Persist(stream,String.Join(",",fields)+"\r\n");
        }
        internal void Log(TidyPlannedFile file,string status,string reason)
        {
            Append(file.Source,file.Target,file.Length.ToString(),status,reason);
        }
        public void Dispose() { stream.Dispose(); }
    }

    internal static class TidySafety
    {
        private static string Digest(Stream stream)
        {
            using (SHA256 hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
        }
        private static string Key(string value)
        {
            using (MemoryStream m=new MemoryStream(Encoding.UTF8.GetBytes(value))) return Digest(m);
        }
        private static bool Exists(string p)
        {
            try {File.GetAttributes(p);return true;}
            catch(FileNotFoundException){return false;}
            catch(DirectoryNotFoundException){return false;}
        }
        private static string Candidate(string path, int slot)
        {
            if (slot<1 || slot>10000)throw new IOException("目标序号无效");
            if(slot==1)return path;
            return Path.Combine(Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path)+" ("+slot+")"+Path.GetExtension(path));
        }
        private static string[] Receipt(string ticket)
        {
            TidyNative.CheckPath(ticket,false);
            string[] parts=File.ReadAllText(ticket,Encoding.UTF8).Trim().Split('|');
            if (parts.Length!=6 || parts[0]!="2" || (parts[4]!="1" && parts[4]!="0") || (parts[5]!="1" && parts[5]!="0") || parts[2].Length!=24 || parts[3].Length!=64)
                throw new IOException("未完成事务的记录不完整，保留原件");
            return parts;
        }
        private static TidyPlannedFile Capture(string path,string cat,string target,HashSet<string> reserved)
        {
            using (SafeFileHandle h=TidyNative.Open(path,false))
            {
                TidyNative.Info info=TidyNative.Inspect(h,path);
                string stamp=TidyNative.Stamp(h,info);
                string ticket="",partial=""; int slot=1;
                bool retry=false;
                if (!String.IsNullOrEmpty(target))
                {
                    if((info.Attributes&(uint)FileAttributes.Encrypted)!=0)throw new IOException("加密文件请手动归档");
                    TidyNative.CheckPath(target,true);
                    if (path.Equals(target,StringComparison.OrdinalIgnoreCase)) throw new IOException("源文件与目标相同");
                    string key=Key(path+"\n"+stamp+"\n"+target);
                    ticket=Path.Combine(TidyUtil.DataDir,"pending",key+".txt");
                    partial=Path.Combine(Path.GetDirectoryName(target),".rayguard-"+key+".partial");
                    string proposed=target;
                    retry=Exists(ticket);
                    if (retry)
                    {
                        string[] saved=Receipt(ticket);
                        slot=Int32.Parse(saved[1]);
                        target=Candidate(proposed,slot);
                        if(!reserved.Add(target))throw new IOException("已存在未决归档事务");
                    }
                    else
                    {
                        while(Exists(target)||!reserved.Add(target)) target=Candidate(proposed,++slot);
                    }
                    TidyNative.CheckPath(target,true);
                }
                return new TidyPlannedFile(path,cat,info,stamp,target,ticket,partial,slot,retry);
            }
        }
        internal static void ScanCache(TidyScan scan,TidyRule rule,HashSet<string> visited)
        {
            if (rule.Group=="recycle" || rule.Category=="回收站")return;
            TidyItem group=new TidyItem{Category=rule.Category,Note=rule.Note,Path=rule.Path,IsDir=true,Verdict="可清理"};
            var dirs=new Stack<string>();dirs.Push(rule.Path);
            while(dirs.Count!=0)
            {
                string dir=dirs.Pop();
                try
                {
                    if (String.IsNullOrEmpty(dir)||!visited.Add(dir))continue;
                    if (!Exists(dir))continue;
                    TidyNative.CheckPath(dir,false);
                    foreach (string p in Directory.EnumerateFileSystemEntries(dir))
                    {
                        try
                        {
                            FileAttributes attrs=File.GetAttributes(p);
                            if((attrs&FileAttributes.ReparsePoint)!=0)throw new IOException("跳过链接");
                            if((attrs&FileAttributes.Directory)!=0){dirs.Push(p);continue;}
                            if(!visited.Add(p))continue;
                            if((attrs&(FileAttributes.ReadOnly|FileAttributes.Offline|FileAttributes.System))!=0)throw new IOException("只读、系统文件或占位符");
                            if(String.Equals(p,System.Windows.Forms.Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))continue;
                            // Opening with DELETE performs an access check. No disposition is set during preview.
                            using(var probe=TidyNative.Open(p,true)) TidyNative.Inspect(probe,p);
                            TidyPlannedFile file=Capture(p,rule.Category,"",null);
                            scan.Plan.Add(file);group.Bytes+=file.Length;group.Files++;
                        }
                        catch(Exception e) { scan.Problem(p,e); }
                    }
                }
                catch(Exception e) { scan.Problem(dir,e); }
            }
            if(group.Files!=0)scan.Add(group);
        }
        internal static void PlanArchive(TidyScan scan, TidyItem row, HashSet<string> reserved)
        {
            TidyPlannedFile file=Capture(row.Path,row.Category,row.Target,reserved);
            if(file.Length!=row.Bytes)throw new IOException("扫描时文件已改变");
            row.Target=file.Target;
            scan.Plan.Add(file);scan.Add(row);
        }

        private static void CheckStreams(TidyPlannedFile item,string dest,string id,bool copy)
        {
            string sourceId=item.Stamp.Substring(0,24);
            var names=TidyNative.Names(item.Source);
            var seen=TidyNative.Names(dest);
            foreach(string suffix in names)
            {
                using(var original=TidyNative.Named(item.Source,suffix,sourceId,false))
                {
                    if(copy && !seen.Contains(suffix))
                    {
                        using(var output=TidyNative.Named(dest,suffix,id,true))
                        {
                            original.CopyTo(output);output.Flush(true);
                            original.Position=0;
                        }
                    }
                    using(var verified=TidyNative.Named(dest,suffix,id,false))
                        if(Digest(original)!=Digest(verified))throw new IOException("附加数据流校验失败");
                }
            }
            if(String.Join("\n",names)!=String.Join("\n",TidyNative.Names(dest)))
                throw new IOException("附加数据流不完整");
        }
        private static void EnsureFolder(string dir)
        {
            TidyNative.CheckPath(dir,true);
            Directory.CreateDirectory(dir);
            TidyNative.CheckPath(dir,false);
        }

        // Resume only our own staged file or its promoted copy. No fallback to a similarly named file.
        private static void Archive(TidyPlannedFile item, FileStream source, TidyJournal log, TidyArchiveIntent intent)
        {
            EnsureFolder(Path.GetDirectoryName(item.Target));
            EnsureFolder(Path.GetDirectoryName(item.Ticket));
            TidyNative.CheckPath(item.Partial,true);
            TidyNative.CheckPath(item.Target,true);
            string hash=Digest(source);
            string id;
            bool track=intent!=null && intent.RequireTrack && PhotoJourney.SupportsTracking(item.Target);
            bool backup=intent!=null && intent.RequireBackup;
            bool resumed=Exists(item.Ticket);
            if(item.IsRetry && !resumed)throw new IOException("待续归档凭据已丢失，请重新预览");
            bool promoted=Exists(item.Target);
            if(resumed)
            {
                string[] saved=Receipt(item.Ticket);
                if (saved[1]!=item.Slot.ToString() || saved[3]!=hash)
                    throw new IOException("待续归档与源内容不符");
                id=saved[2];track=saved[4]=="1";backup=saved[5]=="1";
                if(promoted && Exists(item.Partial))throw new IOException("目标被占用，保留双方");
            }
            else
            {
                if (promoted || Exists(item.Partial)) throw new IOException("预览后目标已出现");
                id="";
            }
            // Preserve the original verification scope on every retry.
            string batch=Path.GetFileNameWithoutExtension(log.FileName);
            var task=PhotoJourney.Begin(batch,item.Source,item.Target,item.Stamp,hash,track,backup);
            if(!promoted)
            {
                using (FileStream staged=new FileStream(item.Partial,resumed?FileMode.Open:FileMode.CreateNew,
                    FileAccess.ReadWrite,FileShare.None,131072,FileOptions.SequentialScan))
                {
                    string identity=TidyNative.Inspect(staged.SafeFileHandle,item.Partial).Id;
                    if (!resumed)
                    {
                        id=identity;
                        using(var pending=new FileStream(item.Ticket,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                        {
                            TidyNative.Inspect(pending.SafeFileHandle,item.Ticket);
                            TidyJournal.Persist(pending,"2|"+item.Slot+"|"+id+"|"+hash+"|"+(track?"1":"0")+"|"+(backup?"1":"0"));
                        }
                    }
                    if(id!=identity)throw new IOException("临时副本已被替换");
                    source.Position=0;
                    staged.SetLength(0);
                    source.CopyTo(staged,131072);
                    staged.Flush(true);
                    // proof:full
                }
                CheckStreams(item,item.Partial,id,true);
                // proof:damage
                TidyNative.CheckPath(item.Partial,false);
                using (var check=new FileStream(item.Partial,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    VerifyCopy(check,item.Partial,id,item.Length,hash);
                    TidyNative.SetWriteTime(check.SafeFileHandle,item.WriteTime);
                    check.Flush(true);
                }
                // proof:before-move
                TidyNative.CheckPath(item.Target,true);
                TidyNative.Promote(item.Partial,item.Target);
                // proof:after-move
            }
            TidyNative.CheckPath(item.Target,false);
            using(var final=new FileStream(item.Target,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                VerifyCopy(final,item.Target,id,item.Length,hash);
                CheckStreams(item,item.Target,id,false);
                // proof:disconnect
                TidyNative.VerifySource(source.SafeFileHandle,item);
                // proof:commit
                log.Log(item,"已核验",hash);
                // proof:pre-delete
                TidyNative.CheckPath(item.Target,false);
                if(TidyNative.Inspect(final.SafeFileHandle,item.Target).Id!=id || final.Length!=item.Length)
                    throw new IOException("最终副本失效");
                task.Mark("copy");
                TidyNative.RemoveExact(source.SafeFileHandle,item);
            }
        }

        private static void VerifyCopy(FileStream stream,string path,string id,long length,string hash)
        {
            if(TidyNative.Inspect(stream.SafeFileHandle,path).Id!=id || stream.Length!=length || Digest(stream)!=hash)
                throw new IOException("副本身份、长度或 SHA-256 不符");
        }
        private static void Note(TidyOutcome result,string reason)
        {
            if(result.Failures.Count<12)result.Failures.Add(reason);
        }

        internal static TidyOutcome Run(TidyScan scan,bool clean,Action<string> progress)
        {
            if(scan==null || scan.IsClean!=clean || scan.TotalFiles!=scan.Plan.Count)
                throw new InvalidOperationException("扫描清单无效，请重新预览");
            var result=new TidyOutcome();
            result.ScanErrors=scan.Problems.Count;
            foreach(string issue in scan.Problems)Note(result,issue);
            try
            {
                // proof:ledger
                if(scan.Protected && !CleanupAccess.Elevated())throw new UnauthorizedAccessException("未授权系统缓存清理");
                string dir=scan.Weekly?CleanupAccess.Folder(true):Path.Combine(Standalone.Home,"tidy");
                TidyNative.CheckPath(dir,true);
                Directory.CreateDirectory(dir);
                using(TidyJournal log=new TidyJournal(dir,clean))
                {
                    result.LedgerPath=log.FileName;
                    foreach(string issue in scan.Problems)log.Append("","","","扫描未完成",issue);
                    foreach(TidyPlannedFile item in scan.Plan)
                    {
                        if(progress!=null)progress(item.Source);
                        var stats=result.Track(item.Category);
                        bool ready=false;
                        string status="",detail="";
                        if(!clean)log.Log(item,"准备归档","");
                        try
                        {
                            if(clean!=(item.Target.Length==0))throw new IOException("清单类型不匹配");
                            using (var handle=TidyNative.Open(item.Source,true))
                            {
                                TidyNative.VerifySource(handle,item);
                                ready=true;
                                if(clean) TidyNative.RemoveExact(handle,item);
                                else using(var stream=new FileStream(handle,FileAccess.Read))
                                {
                                    Archive(item,stream,log,scan.ArchiveIntent);
                                }
                            }
                            stats.Ok++;stats.Bytes+=item.Length;
                            result.Ok++;result.Bytes+=item.Length;
                            status=clean?"已清理":"已归档";
                        }
                        catch(Exception e)
                        {
                            if(ready){result.Failed++;status="失败";}
                            else{result.Skipped++;status="跳过";}
                            if(ready)stats.Failed++;else stats.Skipped++;
                            detail=CleanupAccess.Reason(e);if(stats.Reason=="")stats.Reason=detail;
                            Note(result,item.Source+" · "+detail);
                        }
                        log.Log(item,status,detail);
                    }
                }
            }
            catch(Exception e)
            {
                result.LedgerFault=true;
                result.Failed=scan.Plan.Count-result.Ok-result.Skipped;
                Note(result,"操作已暂停，请检查台账 · "+e.Message);
            }
            return result;
        }
    }
}
