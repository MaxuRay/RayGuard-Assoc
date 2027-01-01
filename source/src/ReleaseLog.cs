using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RayGuardAssoc {
    internal static class ReleaseLog {
        public sealed class Book { public List<Entry> records {get;set;} }
        public sealed class Entry {
            public string version {get;set;}
            public string family {get;set;}
            public string time {get;set;}
            public string channel {get;set;}
            public string state {get;set;}
            public string summary {get;set;}
            public bool approved {get;set;}
        }
        internal static List<Entry> Read() {
            using(var input=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("releases.json")))
                return new JavaScriptSerializer().Deserialize<Book>(input.ReadToEnd()).records
                    .Where(r=>r.channel=="legacy" || r.channel=="rc" ||
                        (r.channel=="stable" && (r.state=="release-ready" || r.state=="published")))
                    .Reverse().ToList();
        }
        internal static string Version { get { return Read().First().version; } }
        static string Caption(Entry e) {
            switch(e.state){
                case "withdrawn":return "已撤回";
                case "failed":return "未通过";
                case "passed":return "验收通过";
                case "superseded":return "已替代";
                case "published":return "正式发布";
                case "archived":return "历史预览";
                case "release-ready":return "独立版";
                default:return "历史候选";
            }
        }
        internal static Window Create() {
            var root=new StackPanel{Margin=new Thickness(24)};
            var list=Read();
            root.Children.Add(new TextBlock{Text="升级日志",FontSize=24,FontWeight=FontWeights.Bold});
            root.Children.Add(new TextBlock{Text="RayGuard Assoc   v"+Version+"   ·   "+Caption(list[0]),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,14)});
            foreach(var group in list.GroupBy(r=>r.channel=="legacy"?"历史预览":r.version.Split('-')[0])){
                var box=new StackPanel{Margin=new Thickness(21,0,5,8)};
                foreach(var e in group){
                    var mark=e.channel=="legacy"?"◇":e.channel=="rc"?"○":"◆";
                    box.Children.Add(new TextBlock{Text=mark+"  v"+e.version+"    "+Caption(e)+"    "+e.time.Substring(0,10),
                        FontWeight=FontWeights.SemiBold,Foreground=Brushes.Teal,Margin=new Thickness(0,12,0,4)});
                    box.Children.Add(new TextBlock{Text=e.summary,TextWrapping=TextWrapping.Wrap});
                }
                root.Children.Add(new Expander{Header=group.Key+"    ·    "+group.Count()+" 条",Content=box,IsExpanded=group.Key!="历史预览",Margin=new Thickness(0,8,0,5)});
            }
            return new Window{Title="RayGuard Assoc · 升级日志",Width=570,Height=500,MinWidth=440,MinHeight=340,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14,
                Content=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        }
    }
}
