using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace GuardDesktop
{
    /// <summary>一条待处理项：垃圾目录或待归档文件。</summary>
    internal class TidyItem
    {
        public string Category = "";
        public string Path = "";
        public string Note = "";
        public string Verdict = "";
        public string Target = "";
        public long Bytes;
        public int Files;
        public bool IsDir;

        internal TidyItem Copy() { return (TidyItem)MemberwiseClone(); }
    }

    /// <summary>一次扫描的结果。</summary>
    internal class TidyScan
    {
        public bool IsClean;
        internal bool Protected,Weekly;
        internal readonly List<ScopeRow> Scope=new List<ScopeRow>();
        // Only a newly confirmed interactive batch carries an explicit choice.
        internal readonly TidyArchiveIntent ArchiveIntent;
        public TidyScan() { }
        internal TidyScan(TidyArchiveIntent intent) { ArchiveIntent = intent; }
        public readonly List<TidyPlannedFile> Plan = new List<TidyPlannedFile>();
        public readonly List<string> Problems = new List<string>();
        public void Problem(string path, Exception e) { Problems.Add(path + " · " + CleanupAccess.Reason(e)); }
        public string Warnings()
        {
            return Problems.Count==0 ? "" : "\r\n有 " + Problems.Count + " 项无法安全扫描，已排除。\r\n" + Problems[0];
        }
        public List<TidyItem> Items = new List<TidyItem>();
        public long TotalBytes;
        public int TotalFiles;

        public void Add(TidyItem it)
        {
            Items.Add(it);
            TotalBytes += it.Bytes;
            TotalFiles += it.Files;
        }
    }

    internal sealed class TidyArchiveIntent
    {
        internal readonly bool RequireTrack, RequireBackup;
        internal TidyArchiveIntent(bool track, bool backup)
        {
            RequireTrack = track;
            RequireBackup = backup;
        }
    }

    // The dialog owns its selection. A cancelled review never alters a cached scan.
    internal sealed class TidyReviewPlan
    {
        private readonly TidyPlannedFile[] files;
        private readonly TidyItem[] groups;
        private readonly bool[] excluded;
        internal readonly string[] Problems;
        internal readonly bool IsClean;
        readonly bool elevated;
        readonly ScopeRow[] scope;
        internal readonly long OriginalBytes;
        internal int OriginalCount { get { return files.Length; } }
        internal int Count { get; private set; }
        internal long Bytes { get; private set; }
        internal int NewArchives { get; private set; }
        internal int Trackable { get; private set; }

        internal TidyReviewPlan(TidyScan scan)
        {
            IsClean = scan.IsClean;
            elevated=scan.Protected;
            scope=scan.Scope.ToArray();
            files = scan.Plan.ToArray();
            groups = scan.Items.ConvertAll(item => item.Copy()).ToArray();
            Problems = scan.Problems.ToArray();
            excluded = new bool[files.Length];
            foreach (var file in files) Include(file, 1);
            OriginalBytes = Bytes;
            if (scan.TotalFiles != Count || scan.TotalBytes != Bytes)
                throw new InvalidOperationException("扫描清单无效，请重新预览");
        }

        private void Include(TidyPlannedFile file, int delta)
        {
            Count += delta;
            Bytes += delta * file.Length;
            if (IsClean || file.IsRetry) return;
            NewArchives += delta;
            if (PhotoJourney.SupportsTracking(file.Target)) Trackable += delta;
        }

        internal TidyPlannedFile this[int index] { get { return files[index]; } }
        internal bool IsExcluded(int index) { return excluded[index]; }
        internal void Toggle(int index)
        {
            excluded[index] = !excluded[index];
            Include(files[index], excluded[index] ? -1 : 1);
        }

        internal TidyScan Confirm(bool track, bool backup)
        {
            if (Count == 0) return null;
            var batch = new TidyScan(IsClean ? null : new TidyArchiveIntent(track, backup)) { IsClean = IsClean };
            batch.Protected=elevated;batch.Scope.AddRange(scope);
            batch.Problems.AddRange(Problems);
            // ScanCache appends a contiguous run per summary row. Archives have one row per file.
            int index = 0;
            foreach (var group in groups)
            {
                if (group.Files < 1 || group.Files > files.Length - index)
                    throw new InvalidOperationException("扫描分组无效，请重新预览");
                var kept = group.Copy();
                kept.Bytes = 0;
                kept.Files = 0;
                for (int i = 0; i < group.Files; i++, index++)
                {
                    if (excluded[index]) continue;
                    var file = files[index];
                    batch.Plan.Add(file); // Retain the original identity, slot, ticket and destination.
                    kept.Bytes += file.Length;
                    kept.Files++;
                }
                if (kept.Files > 0) batch.Add(kept);
            }
            if (index != files.Length || batch.TotalFiles != Count || batch.TotalBytes != Bytes)
                throw new InvalidOperationException("执行清单与预览不符，请重新预览");
            return batch;
        }
    }

    /// <summary>执行结果。</summary>
    internal class TidyOutcome
    {
        public int Ok;
        internal readonly Dictionary<string,CategoryStats> Totals=new Dictionary<string,CategoryStats>();
        internal CategoryStats Track(string category)
        {
            CategoryStats row;
            if(!Totals.TryGetValue(category,out row))Totals[category]=row=new CategoryStats();
            return row;
        }
        internal string Breakdown()
        {
            var sb=new StringBuilder();
            foreach(var item in Totals){
                var v=item.Value;
                sb.AppendLine().Append(item.Key+" · 成功 "+v.Ok+" / "+TidyUtil.FormatSize(v.Bytes)+" · 跳过 "+v.Skipped+" · 失败 "+v.Failed);
                if(v.Reason!="")sb.Append(" · "+v.Reason);
            }
            return sb.ToString();
        }
        public int Failed, Skipped, ScanErrors;
        public bool LedgerFault;
        public bool Complete { get { return Failed==0 && Skipped==0 && ScanErrors==0 && !LedgerFault; } }
        public string Summary(string action)
        {
            return action+" "+Ok+" 个文件 · "+TidyUtil.FormatSize(Bytes)+"　跳过 "+Skipped+"　失败 "+Failed+
                "　扫描异常 "+ScanErrors+(LedgerFault?"　台账异常，已暂停":"")+Breakdown();
        }
        public long Bytes;
        public string LedgerPath = "";
        public List<string> Failures = new List<string>();
    }

    /// <summary>整理设置，落在用户数据目录 tidy.ini。</summary>
    internal class TidySettings
    {
        public string ArchiveRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"RayGuard 归档");
        public bool CleanDriverPackages = false;
        public bool CleanRecycleBin = false; // Deprecated. Never acted upon, even if set by a caller.
        public string ExtraSources = "";

        public static string FilePath
        {
            get { return Path.Combine(Standalone.Home, "tidy.ini"); }
        }

        public static TidySettings Load()
        {
            TidySettings s = new TidySettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    if (k == "archiveRoot" && v.Length > 0) s.ArchiveRoot = v;
                    else if (k == "cleanDriverPackages") s.CleanDriverPackages = v == "1";
                    else if (k == "cleanRecycleBin") s.CleanRecycleBin = false;
                    else if (k == "extraSources") s.ExtraSources = v;
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            StringBuilder sb = new StringBuilder();
                sb.AppendLine("archiveRoot=" + ArchiveRoot);
                sb.AppendLine("cleanDriverPackages=" + (CleanDriverPackages ? "1" : "0"));
                sb.AppendLine("cleanRecycleBin=0");
                sb.AppendLine("extraSources=" + ExtraSources);
                FamilyWrite.Text(FilePath, sb.ToString(), new UTF8Encoding(false));
        }
    }

    internal static class TidyUtil
    {
        public static string DataDir
        {
            get
            {
                string d = Path.Combine(Standalone.Home, "tidy");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        public static string DownloadsFolder()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                {
                    if (k != null)
                    {
                        object o = k.GetValue("{374DE290-123F-4565-9164-39C4925E467B}");
                        if (o != null)
                        {
                            string p = Environment.ExpandEnvironmentVariables(o.ToString());
                            if (Directory.Exists(p)) return p;
                        }
                    }
                }
            }
            catch { }
            string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            return fallback;
        }

        public static string FormatSize(long bytes)
        {
            if (bytes >= 1073741824L) return (bytes / 1073741824.0).ToString("0.00") + " GB";
            if (bytes >= 1048576L) return (bytes / 1048576.0).ToString("0.0") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0") + " KB";
            return bytes + " B";
        }

        public static string LastRunText()
        {
            try
            {
                string p = Path.Combine(DataDir, "last.txt");
                if (!File.Exists(p)) return "尚未整理过";
                return File.ReadAllText(p, Encoding.UTF8).Trim();
            }
            catch { return "尚未整理过"; }
        }

        public static void StampLastRun(string text)
        {
            FamilyWrite.Text(Path.Combine(DataDir, "last.txt"), text, new UTF8Encoding(false));
        }

        public static bool IsExcludedName(string name)
        {
            string n = name.ToLowerInvariant();
            if (n == "desktop.ini" || n == "thumbs.db" || n == ".ds_store" || n == "ehthumbs.db") return true;
            string ext = Path.GetExtension(n);
            if (ext == ".lnk" || ext == ".url" || ext == ".tmp" || ext == ".part" || ext == ".crdownload") return true;
            return false;
        }

    }

    /// <summary>垃圾规则：路径 + 类别 + 说明 + 开关分组。</summary>
    internal class TidyRule
    {
        public string Path;
        public string Category;
        public string Note;
        public string Group; // core / driver
    }

    internal static class TidyEngine
    {
        private static readonly string[] Categories =
        {
            "压缩包", "图片", "视频", "音频", "文档", "安装包", "代码", "工程数据"
        };

        private static readonly Dictionary<string, string> ExtMap = BuildExtMap();

        private static Dictionary<string, string> BuildExtMap()
        {
            Dictionary<string, string> m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Add(m, "压缩包", ".zip .rar .7z .tar .gz .tgz .iso .cab .001");
            Add(m, "图片", ".jpg .jpeg .png .gif .bmp .webp .heic .heif .tif .tiff .cr3 .cr2 .nef .arw .dng .psd .ai .svg");
            Add(m, "视频", ".mp4 .mov .avi .mkv .wmv .flv .m4v .webm .mts .3gp .rmvb");
            Add(m, "音频", ".mp3 .wav .flac .aac .m4a .ogg .wma");
            Add(m, "文档", ".doc .docx .pdf .txt .md .rtf .odt .pptx .ppt .xlsx .xls .csv .epub .pages .numbers");
            Add(m, "安装包", ".exe .msi .msix .appx .dmg .pkg");
            Add(m, "代码", ".py .js .ts .c .h .cpp .java .json .xml .html .css .ps1 .bat .sql .cs .ino .ipynb");
            Add(m, "工程数据", ".stl .step .stp .igs .dwg .dxf .sldprt .sldasm .obj .fbx .blend .uasset .umap .mat .sav");
            return m;
        }

        private static void Add(Dictionary<string, string> m, string cat, string exts)
        {
            foreach (string e in exts.Split(' '))
                if (e.Length > 0) m[e] = cat;
        }

        public static string Categorize(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return "其他";
            string c;
            return ExtMap.TryGetValue(ext, out c) ? c : "其他";
        }

        internal static List<TidyRule> BuildRules()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            List<TidyRule> list = new List<TidyRule>();
            list.Add(new TidyRule { Path = Path.Combine(local, "Temp"), Category = "临时文件", Note = "用户临时目录", Group = "core" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"Temp"), Category = "临时文件", Note = "系统临时目录", Group = "system" });
            list.Add(new TidyRule { Path = Path.Combine(local, "NVIDIA", "DXCache"), Category = "显卡缓存", Note = "着色器缓存，驱动自动重建", Group = "core" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization"), Category = "更新缓存", Note = "Windows 更新分发缓存", Group = "system" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"SoftwareDistribution\Download"), Category = "更新缓存", Note = "已安装更新的安装包", Group = "system" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"LiveKernelReports"), Category = "内核日志", Note = "看门狗转储", Group = "system" });
            list.Add(new TidyRule { Path = Path.Combine(local, "CrashDumps"), Category = "崩溃转储", Note = "应用崩溃 dump", Group = "core" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"WER\ReportQueue"), Category = "错误报告", Note = "WER 队列", Group = "system" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"WER\ReportArchive"), Category = "错误报告", Note = "WER 归档", Group = "system" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"Prefetch"), Category = "预读文件", Note = "自动重建", Group = "system" });
            list.Add(new TidyRule { Path = Path.Combine(local, "pip", "Cache"), Category = "包管理器缓存", Note = "pip 下载缓存", Group = "core" });
            list.Add(new TidyRule { Path = Path.Combine(local, "npm-cache"), Category = "包管理器缓存", Note = "npm 缓存", Group = "core" });
            list.Add(new TidyRule { Path = Path.Combine(local, "pnpm-store"), Category = "包管理器缓存", Note = "pnpm 仓库", Group = "core" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gradle", "caches"), Category = "包管理器缓存", Note = "Gradle 缓存", Group = "core" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"), Category = "包管理器缓存", Note = "NuGet 包", Group = "core" });
            list.Add(new TidyRule { Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),@"NVIDIA Corporation\NVIDIA App\UpdateFramework\ota-artifacts"), Category = "驱动安装包", Note = "已安装的显卡驱动包", Group = "driver" });
            return list;
        }

        /// <summary>扫描垃圾。</summary>
        public static TidyScan ScanJunk(TidySettings s, Action<string> progress)
        {
            return CleanupAccess.Scan(BuildRules(),false,s.CleanDriverPackages,progress);
        }

        /// <summary>扫描零散文件。</summary>
        public static TidyScan ScanLoose(TidySettings s, Action<string> progress)
        {
            TidyScan scan = new TidyScan();
            scan.IsClean = false;
            List<string> sources = new List<string>();
            sources.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            sources.Add(TidyUtil.DownloadsFolder());
            sources.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            if (!string.IsNullOrEmpty(s.ExtraSources))
            {
                foreach (string x in s.ExtraSources.Split(';'))
                {
                    string t = x.Trim();
                    if (t.Length > 0) sources.Add(t);
                }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string src in sources)
            {
                if (String.IsNullOrWhiteSpace(src) || !seen.Add(src)) continue;
                if (progress != null) progress("扫描 " + src);
                try
                {
                    TidyNative.CheckPath(src,false);
                    foreach (string f in Directory.EnumerateFiles(src))
                    {
                        if (String.Equals(f,System.Windows.Forms.Application.ExecutablePath,StringComparison.OrdinalIgnoreCase) || !seen.Add(f) || TidyUtil.IsExcludedName(Path.GetFileName(f))) continue;
                        try
                        {
                            FileInfo fi = new FileInfo(f);
                            if ((fi.Attributes & FileAttributes.ReparsePoint)!=0) throw new IOException("跳过链接");
                            if ((fi.Attributes & (FileAttributes.Hidden|FileAttributes.System))!=0 || fi.Length==0) continue;
                            string cat = Categorize(fi.Extension);
                            string month = fi.LastWriteTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);
                            TidySafety.PlanArchive(scan,new TidyItem
                            {
                                Category = cat, Path = f,
                                Note = "来自 " + Path.GetFileName(src.TrimEnd('\\')) + " · " + month,
                                Verdict = "归档", Target = Path.Combine(s.ArchiveRoot, cat, month, fi.Name),
                                Bytes = fi.Length, Files = 1
                            },reserved);
                        }
                        catch(Exception e) { scan.Problem(f,e); }
                    }
                }
                catch(Exception e) { scan.Problem(src,e); }
            }
            return scan;
        }

        public static TidyOutcome Clean(TidyScan scan, Action<string> progress)
        {
            return TidySafety.Run(scan,true,progress);
        }
        public static TidyOutcome Organize(TidyScan scan,TidySettings s, Action<string> progress)
        {
            return TidySafety.Run(scan,false,progress);
        }

        /// <summary>给 AI 的文本摘要。</summary>
        public static string BuildDigest(TidyScan scan, TidySettings s, string machine)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(scan.IsClean ? "清理预览" : "归档预览");
            sb.AppendLine("共 "+scan.Items.Count+" 项，"+scan.TotalFiles+" 个文件，"+TidyUtil.FormatSize(scan.TotalBytes));
            int id=0;
            foreach (TidyItem it in scan.Items)
            {
                string kind;
                switch(it.Category){
                    case "临时文件": case "缓存": case "浏览器缓存": case "更新缓存":
                    case "错误报告": case "预读文件": case "包管理器缓存": case "驱动安装包":
                    case "图片": case "照片": case "文档": case "视频": case "音频": case "压缩包":
                    case "安装包": case "设计": case "其他": kind=it.Category;break;
                    default:kind=it.IsDir?"目录":"文件";break;
                }
                string risk=it.Verdict=="归档"?"归档":it.Verdict=="可清理"?"常规清理":it.Verdict=="慎删"?"慎删":"需人工核对";
                sb.AppendLine("编号 "+(++id).ToString("D3")+" | "+kind+" | "+risk+" | "+TidyUtil.FormatSize(it.Bytes)+" | "+it.Files+" 个文件");
            }
            return sb.ToString();
        }
    }
}
