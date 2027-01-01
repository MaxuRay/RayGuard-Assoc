using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace GuardDesktop
{
    internal sealed class AssocGoal
    {
        internal const string Later = "{defer}";
        public string Id {get;set;}
        public string Name {get;set;}
        public string Executable {get;set;}
        public string WhenDeferred {get;set;}
        public bool Automatic {get;set;}
        internal static AssocGoal From(AssocApp app)
        {
            return app==null
                ? new AssocGoal { Id=Later, Name="暂不指定", Executable="" }
                : new AssocGoal { Id=app.Id, Name=app.Name, Executable=app.Executable };
        }
    }

    internal sealed class AssocSeen
    {
        public string Handler {get;set;}
        public string Wanted {get;set;}
        public string Changed {get;set;}
        public int Returns {get;set;}
        public bool Met {get;set;}
        public bool Again {get;set;}
    }

    // Only store program identifiers and local decisions. Do not copy open commands or user files.
    internal sealed class AssocProfile
    {
        public int Version {get;set;}
        public bool Watch {get;set;}
        public Dictionary<string,AssocGoal> Choices {get;set;}
        public Dictionary<string,AssocSeen> Seen {get;set;}
        internal string Failure = "";
        internal bool Dirty;
        internal string Original;
        internal const string Name="preferences-v1.json";
        public AssocProfile()
        {
            Version=1; Watch=false;
            Choices=new Dictionary<string,AssocGoal>(AssocFix.IgnoreCase);
            Seen=new Dictionary<string,AssocSeen>(AssocFix.IgnoreCase);
        }

        internal void Observe(AssocEntry entry)
        {
            var ext=entry.Ext;
            AssocSeen old;
            Seen.TryGetValue(ext,out old);
            if(!entry.Known || entry.TargetMissing || entry.Deferred)return;
            string target=AssocFix.TargetKey(entry);
            bool matched=entry.HasApp && AssocFix.Same(entry.Handler,target);
            bool sameTarget=old!=null && AssocFix.Same(old.Wanted,target);
            bool transition=sameTarget && !AssocFix.Same(old.Handler,entry.Handler);
            bool returnToRisk=transition && entry.Repeated && !old.Again;
            entry.WasChanged=transition;
            if(sameTarget && !transition && old.Met==matched && old.Again==entry.Repeated)return;
            var seen=new AssocSeen
            {
                Handler=entry.Handler,
                Wanted=target,
                Met=matched,
                Again=entry.Repeated,
                Returns=(old==null ? 0 : old.Returns)+(returnToRisk ? 1 : 0),
                Changed=transition ? DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture) :
                    old==null ? "" : old.Changed
            };
            entry.LastChange=seen.Changed;
            entry.Returns=seen.Returns;
            Seen[ext]=seen;
            Dirty=true;
        }
        internal void Choose(string ext,AssocGoal goal)
        {
            if(Failure.Length!=0)throw new InvalidOperationException(Failure);
            if(!AssocFix.IsExt(ext))throw new ArgumentException("无效的扩展名。");
            AssocSeen prior;
            Seen.TryGetValue(ext,out prior);
            if(goal==null)Choices.Remove(ext);else Choices[ext]=goal;
            if(prior!=null&&(goal==null||!AssocFix.Same(prior.Wanted,goal.Id)))Seen.Remove(ext);
            Dirty=true;
        }
        static bool SafeText(string value)
        {
            return value!=null && value.Length<=255 && value.IndexOfAny(new char[]{'\t','\n','\r','\0'})<0;
        }
        internal void Validate()
        {
            if(Version!=1 || Choices==null || Seen==null || Choices.Count>4096 || Seen.Count>8192)
                throw new InvalidDataException();
            foreach(var pair in Choices)
            {
                var x=pair.Value;
                if(!AssocFix.IsExt(pair.Key) || x==null || (x.Id!=AssocGoal.Later && !AssocFix.ValidId(x.Id))
                    || (x.Automatic && x.Id==AssocGoal.Later)
                    || (!string.IsNullOrEmpty(x.WhenDeferred) && !AssocFix.ValidId(x.WhenDeferred))
                    || !SafeText(x.Name) || !SafeText(x.Executable) || x.Executable.IndexOfAny(new char[]{'\\','/',':'})>=0)
                    throw new InvalidDataException();
            }
            foreach(var pair in Seen)
            {
                var x=pair.Value;
                if(!AssocFix.IsExt(pair.Key) || x==null || (x.Handler!=""&&!AssocFix.ValidId(x.Handler))
                    || (x.Wanted!=""&&!AssocFix.ValidId(x.Wanted)) || !SafeText(x.Changed) || x.Returns<0 || x.Returns>1000000)
                    throw new InvalidDataException();
            }
        }
        static string ReadFile(string path)
        {
            if(!File.Exists(path))return null;
            FileInfo meta=new FileInfo(path);
            if(meta.Length>1024*1024||meta.Length<2 || (meta.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException();
            return File.ReadAllText(path,new UTF8Encoding(false,true));
        }
        static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer { MaxJsonLength=1024*1024, RecursionLimit=16 };
        }
        internal static AssocProfile Load(string folder)
        {
            try
            {
                var text=ReadFile(Path.Combine(folder,Name));
                if(text==null)return new AssocProfile();
                var serializer=Json();
                var raw=serializer.DeserializeObject(text) as Dictionary<string,object>;
                if(raw==null || !raw.ContainsKey("Version") || !raw.ContainsKey("Watch") ||
                    !raw.ContainsKey("Choices") || !raw.ContainsKey("Seen") || !(raw["Watch"] is bool))
                    throw new InvalidDataException();
                var data=serializer.Deserialize<AssocProfile>(text);
                data.Validate();
                data.Choices=new Dictionary<string,AssocGoal>(data.Choices,AssocFix.IgnoreCase);
                data.Seen=new Dictionary<string,AssocSeen>(data.Seen,AssocFix.IgnoreCase);
                data.Original=text;
                return data;
            }
            catch(Exception)
            {
                return new AssocProfile {Watch=false,Failure="无法读取打开方式偏好。已保留原文件，暂停监测和保存。"};
            }
        }
        internal void Save(string folder)
        {
            if(Failure.Length!=0)throw new InvalidDataException(Failure);
            Validate();
            string path=Path.Combine(folder,Name);
            if(Directory.Exists(folder) && (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("设置目录为链接，请先检查。");
            if(!string.Equals(Original,ReadFile(path),StringComparison.Ordinal))
                throw new IOException("偏好文件已在别处更改。请重新扫描。");
            string text=Json().Serialize(this);
            if(Encoding.UTF8.GetByteCount(text)>1024*1024-3)throw new IOException("偏好文件超过容量限制。");
            FamilyWrite.Text(path,text,new UTF8Encoding(true));
            Original=text;Dirty=false;
        }

        internal static Dictionary<string,int> History(string folder, List<string> warnings)
        {
            var counts=new Dictionary<string,int>(AssocFix.IgnoreCase);
            if(!Directory.Exists(folder))return counts;
            try
            {
                var paths=Directory.GetFiles(folder,"修复-*.txt",SearchOption.TopDirectoryOnly);
                Array.Sort(paths,StringComparer.OrdinalIgnoreCase);
                for(int i=paths.Length-1;i>=0 && i>=paths.Length-128;i--)
                {
                    if(!Regex.IsMatch(Path.GetFileName(paths[i]),@"^修复-\d{8}-\d{6}\.txt$"))continue;
                    try
                    {
                        var info=new FileInfo(paths[i]);
                        if(info.Length>262144 || (info.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                        var seen=new HashSet<string>(AssocFix.IgnoreCase);
                        foreach(string line in File.ReadAllLines(paths[i],Encoding.UTF8))
                        {
                            var m=Regex.Match(line,@"^\s*清除 (\.[a-zA-Z0-9_+\-]+) 的默认登记（WPS[^）]*）\s*$");
                            if(!m.Success)continue;
                            string ext=m.Groups[1].Value.ToLowerInvariant();
                            if(!AssocFix.IsExt(ext)||!seen.Add(ext))continue;
                            int old;
                            counts.TryGetValue(ext,out old);
                            counts[ext]=old+1;
                        }
                    }
                    catch(Exception){if(warnings.Count==0)warnings.Add("部分旧修复记录不可读。");}
                }
            }
            catch(Exception){warnings.Add("无法读取历史修复记录。");}
            return counts;
        }
    }
}
