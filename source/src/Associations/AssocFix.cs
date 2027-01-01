using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GuardDesktop
{
    internal sealed class AssocApp
    {
        internal readonly string Id, Name, Registration, Executable;
        internal readonly bool IsMicrosoft;
        internal AssocApp(string id, string label, bool ms, string registration, string exe)
        {
            Id = id ?? "";
            Name = string.IsNullOrWhiteSpace(label) ? Id : label;
            IsMicrosoft = ms;
            Registration = registration ?? "";
            Executable = exe ?? "";
        }

        internal string SettingsUri
        {
            get
            {
                // Only use names discovered under machine RegisteredApplications, never a command from a ProgID.
                const string home = "ms-settings:defaultapps";
                if (!IsMicrosoft || !Regex.IsMatch(Registration,
                    @"^((Word|Excel|PowerPoint)\.Application\.\d+|Microsoft Edge)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    return home;
                return home + "?registeredAppMachine=" + Uri.EscapeDataString(Registration);
            }
        }
    }

    internal sealed class AssocEntry
    {
        internal readonly string Ext;
        internal string Handler = "", Friendly = "", Executable = "", Scope = "", Error = "";
        internal string Owner = "", State = "", Detail = "", Desired = "", LastChange = "";
        internal AssocApp Native, Target;
        internal bool NeedsAction, Repeated, Deferred, WasChanged, Custom, TargetMissing, Optional;
        internal int History, Returns;
        internal AssocEntry(string ext) { Ext = ext; }
        internal bool Known { get { return Error.Length == 0; } }
        internal bool HasApp { get { return Known && !string.IsNullOrEmpty(Handler); } }
        internal string HandlerText { get { return !Known ? "无法核实" : !HasApp ? "未指定" :
            string.IsNullOrWhiteSpace(Friendly) ? (Owner.Length > 0 ? Owner : Handler) : Friendly; } }
        internal string DesiredText { get { return Deferred ? "暂不指定" :
            Target != null ? Target.Name : TargetMissing ? Desired + "（不可用）" : NeedsAction || Optional ? "由你选择" : "—"; } }
        internal string FullDetail
        {
            get
            {
                var parts = new List<string>();
                parts.Add(Ext + "  " + HandlerText + " · " + Scope);
                if (Handler.Length > 0) parts.Add("标识 " + Handler);
                if (Target != null) parts.Add("首选 " + Target.Name + " · " + Target.Id);
                parts.Add(Detail);
                if (History > 0) parts.Add("旧版修复记录 " + History + " 次");
                if (LastChange.Length > 0) parts.Add("最近变化 " + LastChange);
                if (Returns > 0) parts.Add("监测到再次改变 " + Returns + " 次");
                return string.Join(Environment.NewLine, parts.ToArray());
            }
        }
    }

    internal sealed class AssocReport
    {
        internal readonly List<AssocEntry> Items = new List<AssocEntry>();
        internal readonly List<string> Warnings = new List<string>();
        internal int Pending, Unknown, History, Changed, Repeated, Defer, Restored, Optional;
        internal string Summary
        {
            get
            {
                string result = "共 " + Items.Count + " 项 · 待处理 " + Pending + " · 反复变化 " + Repeated;
                if (Unknown > 0) result += " · 无法核实 " + Unknown;
                if (Defer > 0) result += " · 暂缓 " + Defer;
                if (Optional > 0) result += " · 其他可选 " + Optional;
                if (Warnings.Count > 0) result += " · 部分信息不可用";
                return result;
            }
        }

        internal void Add(AssocEntry e)
        {
            Items.Add(e);
            if (e.NeedsAction) Pending++;
            if (!e.Known) Unknown++;
            if (e.History > 1) History++;
            if (e.Repeated) Repeated++;
            if (e.Deferred) Defer++;
            if (e.Optional) Optional++;
            if (e.WasChanged) Changed++;
            if (e.Target != null && e.HasApp && AssocFix.Same(e.Handler, e.Target.Id)) Restored++;
        }
    }

    internal static class AssocFix
    {
        internal static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
        internal static readonly string[] OfficeTypes =
            (".doc .docm .docx .dot .dotm .dotx .rtf .odt .csv .dif .ods .odp .iqy .xla .xlam .xls .xlsb .xlsm .xlsx .xlt .xltm .xltx " +
             ".pot .potm .potx .ppam .pps .ppsm .ppsx .ppt .pptm .pptx .sldm .sldx").Split(' ');
        internal static readonly string[] WpsSpecific = ".wps .wpt .dps .dpt .et .ett".Split(' ');
        internal static readonly string[] WatchedMedia =
            (".pdf .zip .txt .htm .html .svg .jpg .jpeg .png .webp .gif .bmp .heic .mp4 .mkv .avi .mov .mp3 .wav .flac").Split(' ');
        internal static string DataDir { get { return Path.Combine(
            Standalone.Home, "assoc"); } }
        internal static bool Same(string a, string b) { return IgnoreCase.Equals(a,b); }
        internal static bool IsExt(string value)
        {
            return value != null && Regex.IsMatch(value, @"^\.[\p{L}\p{Nd}_+\-!#$%~@][\p{L}\p{Nd}_.+\-!#$%~@]{0,78}\z")
                && !value.EndsWith(".", StringComparison.Ordinal);
        }
        internal static bool ValidId(string id)
        {
            if (IsShellClass(id))return true;
            return !string.IsNullOrWhiteSpace(id) && id.Length <= 255 &&
                !Regex.IsMatch(id, @"[\x00-\x1F/:*?""<>|]") && !id.Contains("..") &&
                (id.IndexOf('\\') < 0 || Regex.IsMatch(id, @"^Applications\\[^\\]+\.exe\z", RegexOptions.IgnoreCase));
        }
        internal static bool IsShellClass(string id)
        {
            Guid value;
            return id!=null && id.StartsWith(@"CLSID\",StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(id.Substring(6),"B",out value);
        }

        internal static string Vendor(string id, string exe)
        {
            if (!ValidId(id)) return "";
            if (id.StartsWith(@"Applications\", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(exe))
                exe = id.Substring(13);
            switch ((exe ?? "").ToLowerInvariant())
            {
                case "wps.exe": case "wpp.exe": case "et.exe": case "wpspdf.exe": case "wpsoffice.exe": return "WPS";
                case "360se.exe": case "360chrome.exe": return "360 浏览器";
                case "quark_cloud_drive.exe": case "quarkcloudrive.exe": return "夸克网盘";
                case "qyclient.exe": return "爱奇艺";
                case "workbuddy.exe": return "WorkBuddy";
                case "masterpdf.exe": case "masterpdfeditor.exe": return "MasterPDF";
                case "winrar.exe": return "WinRAR";
            }
            if (Regex.IsMatch(id, @"^(?:k?wps|k?wpp|k?et|wpspdf|kingsoftoffice)(?:[._-]|$)", RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)) return "WPS";
            string[] prefixes = {"QyClient_", "360seURL", "QuarkCloudDrive", "WorkBuddy.", "MasterPDF", "WinRAR"};
            string[] labels = {"爱奇艺", "360 浏览器", "夸克网盘", "WorkBuddy", "MasterPDF", "WinRAR"};
            for (int i=0; i<prefixes.Length; i++)
                if (id.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase)) return labels[i];
            return "";
        }

        internal static HashSet<string> WatchSet(AssocProfile profile, Dictionary<string,int> legacy)
        {
            HashSet<string> types = new HashSet<string>(OfficeTypes, IgnoreCase);
            types.UnionWith(WatchedMedia);
            types.Add(".wps"); types.Add(".wpt");
            types.UnionWith(profile.Choices.Keys);
            types.UnionWith(legacy.Keys);
            return types;
        }

        // A system class and a past user choice are evidence, never proof of the current default.
        internal static void Evaluate(AssocEntry e, AssocGoal goal, AssocApp chosen, AssocSeen seen)
        {
            e.Owner = e.HasApp ? Vendor(e.Handler,e.Executable) : "";
            bool later = goal != null && goal.Id == AssocGoal.Later;
            e.Deferred = later && Same(goal.WhenDeferred ?? "",e.Handler);
            e.Custom = goal != null && !later && !goal.Automatic;
            e.Target = e.Deferred ? null : e.Custom ? chosen : e.Native;
            e.TargetMissing = goal!=null && !later && e.Target==null;
            e.Desired = goal == null ? "" : goal.Name;
            if (seen != null) { e.LastChange = seen.Changed; e.Returns = seen.Returns; }
            if (!e.Known) { e.NeedsAction=true; e.State="无法核实"; e.Detail=e.Error; return; }
            if (IsShellClass(e.Handler))
            {
                e.State="系统对象"; e.Friendly="Windows 外壳"; e.Scope="系统级";
                e.Detail="系统外壳对象，由 Windows 管理。";return;
            }
            if (e.Deferred) {e.State="已暂缓"; e.Detail="保留系统现状。可以随时重新选择首选应用。"; return;}
            if (e.TargetMissing) {e.NeedsAction=true;e.State="首选失效";e.Detail="原首选程序已不可用，请重新选择。";return;}
            bool matched = e.HasApp && e.Target != null && Same(e.Handler,e.Target.Id);
            bool risk = e.Owner.Length != 0;
            if (matched)
            {
                e.State="符合首选"; e.Detail="Windows 当前默认程序与首选一致。"; return;
            }
            bool previouslySet = seen!=null && !string.IsNullOrEmpty(seen.Wanted);
            bool tracked = previouslySet || e.History>0 || e.Ext==".wps" || e.Ext==".wpt" ||
                Array.Exists(OfficeTypes,x=>Same(x,e.Ext)) || Array.Exists(WatchedMedia,x=>Same(x,e.Ext));
            if(!tracked && goal==null && e.Target!=null && !e.HasApp)
            {
                e.Optional=true; e.State="可指定";
                e.Detail="此类型未指定默认程序，没有发现反复变化记录。可按需选择 "+e.Target.Name+"。";
                return;
            }
            if(e.Target==null && e.History==0 && e.Ext!=".wps" && e.Ext!=".wpt" && !previouslySet && risk)
            {
                e.Optional=true;
                e.State="可另选";
                e.Detail="当前由 "+e.HandlerText+" 打开。未找到匹配的微软候选，无法据此判断是否为你自选。";
                return;
            }
            if (e.Target != null || previouslySet || e.History>0 || e.Ext==".wps" || e.Ext==".wpt")
            {
                e.NeedsAction=true;
                e.State = !e.HasApp ? "待指定" : e.Target == null ? "待选择" : "与首选不同";
                if (e.Target == null)
                    e.Detail="未找到支持此格式的微软应用。可选择本机候选、在 Windows 中另选或暂不指定。";
                else if (!e.HasApp) e.Detail="Windows 尚未指定默认应用。请在系统设置中选择 " + e.Target.Name + "，返回后复核。";
                else e.Detail="当前为 " + e.HandlerText + "，首选为 " + e.Target.Name + "。在系统设置中确认后再复核。";
                // Old logs identify a history, not a new change. Repeated requires a real reversion or a repeated WPS selection.
                bool previouslyGood = seen != null && seen.Met && Same(seen.Wanted,TargetKey(e));
                bool retained = seen != null && seen.Again && Same(seen.Wanted,TargetKey(e));
                e.Repeated = previouslyGood || retained || (e.History>=2 && e.Owner=="WPS");
                if (e.Repeated)
                {
                    e.State="再次改变";
                    e.Detail=(previouslyGood || retained ? "已偏离上次确认的首选。" : "旧记录中多次处理过此 WPS 关联。")+e.Detail;
                }
            }
            else
            {
                e.Optional=tracked || AssocWindows.Proprietary(e.Ext);
                e.State=e.HasApp ? "未设偏好" : "未指定";
                e.Detail=e.Optional ? "没有找到匹配的微软应用，可选择本机应用或暂缓。" : "没有明确的首选规则，可按需选择。";
            }
        }

        internal static string TargetKey(AssocEntry e)
        {
            return e.Deferred ? AssocGoal.Later : e.Target == null ? "" : e.Target.Id;
        }
        internal static AssocReport Scan(AssocProfile profile, Dictionary<string,int> legacy, bool full, bool observe)
        {
            AssocReport report=new AssocReport();
            HashSet<string> watch=WatchSet(profile,legacy);
            using (AssocWindows win=new AssocWindows(report.Warnings))
            {
                var extensions=new HashSet<string>(watch,IgnoreCase);
                if(full) win.Enumerate(extensions);
                foreach (string ext in extensions)
                {
                    AssocEntry e;
                    try
                    {
                        e=win.Read(ext);
                        legacy.TryGetValue(ext,out e.History);
                        AssocGoal goal; profile.Choices.TryGetValue(ext,out goal);
                        AssocSeen old; profile.Seen.TryGetValue(ext,out old);
                        AssocApp chosen=goal==null||goal.Automatic||goal.Id==AssocGoal.Later ? null : win.ResolveChoice(e,goal);
                        Evaluate(e,goal,chosen,old);
                        if(observe && watch.Contains(ext) && e.Known && !e.TargetMissing)
                        {
                            bool resumed = goal!=null && goal.Id==AssocGoal.Later && !e.Deferred;
                            if(resumed) profile.Choose(ext,null);
                            profile.Observe(e);
                            if(resumed)e.WasChanged=true;
                        }
                    }
                    catch(Exception ex)
                    {
                        e=new AssocEntry(ext);e.Error="读取失败，未更改设置。"+ex.GetType().Name;
                        Evaluate(e,null,null,null);
                    }
                    report.Add(e);
                }
            }
            report.Items.Sort(delegate(AssocEntry a,AssocEntry b){
                int x=Priority(a).CompareTo(Priority(b));return x!=0?x:IgnoreCase.Compare(a.Ext,b.Ext);});
            return report;
        }
        static int Priority(AssocEntry e)
        {
            if(e.Repeated)return 0;
            if(e.NeedsAction && e.Owner=="WPS" && e.Target!=null)return 1;
            if(e.NeedsAction && e.History>0)return 2;
            if(e.NeedsAction)return 3;
            if(e.Optional)return 4;
            if(e.History>0)return 5;
            return 6;
        }
        internal static string ToText(AssocReport report, IEnumerable<AssocEntry> visible)
        {
            StringBuilder text=new StringBuilder("打开方式 · "+report.Summary+Environment.NewLine);
            foreach (var warning in report.Warnings)text.AppendLine(warning);
            text.AppendLine("扩展名\t当前程序\t首选\t状态\t来源\t旧版修复次数\t监测复发次数");
            foreach(AssocEntry e in visible)
                text.AppendLine(e.Ext+"\t"+e.HandlerText+"\t"+e.DesiredText+"\t"+e.State+"\t"+e.Scope+"\t"+e.History+"\t"+e.Returns);
            return text.ToString();
        }
    }
}
