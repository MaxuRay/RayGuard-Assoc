using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;

[assembly: AssemblyTitle("RayGuard Assoc")]

namespace RayGuardAssoc
{
    internal sealed class App
    {
        internal readonly Window View;
        readonly Store store;
        readonly Func<List<Record>,List<Row>> read;
        readonly Action<string> launch;
        readonly SettingsSearch search=new SettingsSearch();
        readonly ReturnCheck returning=new ReturnCheck();
        readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromMinutes(2) };
        readonly ListBox list;
        readonly ComboBox options;
        readonly TextBox input;
        List<Record> items;
        List<Row> rows=new List<Row>();
        bool busy, queued;
        Row Selected { get { return list.SelectedItem as Row; } }
        T Get<T>(string name) where T:class { return (T)View.FindName(name); }
        Button Btn(string name) { return Get<Button>(name); }
        TextBlock Label(string name) { return Get<TextBlock>(name); }
        void Status(string value) { Label("Status").Text=value; }

        [STAThread]
        internal static void RunQuick()
        {
            bool created;
            using (var mutex=new Mutex(true,@"Local\RayGuardAssoc.Standalone",out created))
            {
                if (!created) { MessageBox.Show("复核窗口已打开。","RayGuard Assoc"); return; }
                string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RayGuard-Assoc");
                try
                {
                    var application=new Application();
                    var app=new App(new Store(folder));
                    app.View.Loaded+=delegate { app.Scan("启动复核"); };
                    application.Run(app.View);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("启动或读取失败。请检查以下目录，保留原配置后重试。\n"+folder+"\n"+ex.Message,"RayGuard Assoc");
                }
            }
        }

        static List<Row> ReadWindows(List<Record> entries)
        {
            using (var source=new WindowsSource()) return ReadAll(source,entries);
        }
        void OpenSettings(string extension)
        {
            var elapsed=Stopwatch.StartNew();
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps"){ UseShellExecute=true });
            search.Begin(extension, elapsed, (token,message)=>View.Dispatcher.BeginInvoke(new Action(delegate {
                if (search.IsCurrent(token)) Status(message);
            })));
        }
        internal App(Store storage, Func<List<Record>,List<Row>> reader=null, Action<string> open=null)
        {
            read=reader ?? ReadWindows;
            launch=open ?? OpenSettings;
            store=storage;
            items=store.Load();
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                View=(Window)XamlReader.Load(stream);
            View.Title+="  ·  v"+ReleaseLog.Version;
            Btn("Releases").Click+=delegate { var log=ReleaseLog.Create();log.Owner=View;log.ShowDialog(); };
            list=Get<ListBox>("Rows");
            options=Get<ComboBox>("Options");
            input=Get<TextBox>("Input");
            list.SelectionChanged+=delegate { Details(); };
            options.SelectionChanged+=delegate { Btn("Save").IsEnabled=options.SelectedItem!=null; };
            Get<CheckBox>("Pending").Click+=delegate { Display(null); };
            Btn("Refresh").Click+=delegate { Scan("手动复核"); };
            Btn("Add").Click+=delegate { Add(); };
            input.KeyDown+=(sender,e)=>{ if (e.Key==System.Windows.Input.Key.Enter) Add(); };
            Btn("Save").Click+=delegate {
                var chosen=options.SelectedItem as AppChoice;
                if (chosen!=null) Edit(item=>item.Choose(chosen),"已保存首选");
            };
            Btn("Clear").Click+=delegate { Edit(item=>item.Choose(null),"已清除首选"); };
            Btn("Pause").Click+=delegate {
                bool pause=Selected.Item.DeferredOn==null;
                Edit(item=>item.DeferredOn=pause ? item.Last : null,pause ? "已暂缓" : "已恢复");
            };
            Btn("Remove").Click+=delegate {
                string ext=Selected.Extension;
                if (MessageBox.Show(View,"从列表移除 "+ext+" 并清除该格式的本地记录？","移除格式",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                var next=CopyItems();
                next.RemoveAll(item=>item.Extension==ext);
                Scan("已移除 "+ext,next,null);
            };
            Btn("Settings").Click+=delegate {
                if (Selected==null) return;
                search.Cancel();
                string extension=Selected.Extension;
                Status("正在定位 "+extension+"，返回后将重新复核。");
                try
                {
                    returning.Open(()=>launch(extension));
                }
                catch { Status("无法打开设置。请手动打开 Windows 设置 → 应用 → 默认应用，再点击立即复核。"); }
            };
            View.Deactivated+=delegate { Leave(); };
            View.Activated+=delegate { Back(); };
            Get<CheckBox>("Watch").Click+=delegate { timer.IsEnabled=Get<CheckBox>("Watch").IsChecked==true; };
            timer.Tick+=delegate { if (!busy && !options.IsDropDownOpen) Scan("定时复核"); };
            View.Closed+=delegate { search.Cancel(); timer.Stop(); };
            Details();
        }
        internal void Leave() { returning.Leave(); }
        internal void Back() { search.Cancel(); if (returning.Back()) Scan("返回复核"); }
        List<Record> CopyItems() { return items.Select(item=>item.Copy()).ToList(); }
        void Edit(Action<Record> change,string message)
        {
            var next=CopyItems();
            change(next.Single(item=>item.Extension==Selected.Extension));
            Scan(message,next,Selected.Extension);
        }
        void Add()
        {
            string ext=input.Text.Trim().ToLowerInvariant();
            if (!ext.StartsWith(".")) ext="."+ext;
            if (!Review.ValidExt(ext)) { Status("请输入有效扩展名，例如 .webp。"); return; }
            Get<CheckBox>("Pending").IsChecked=false;
            if (items.Any(item=>Review.Same(item.Extension,ext))) { Display(ext); Status(ext+" 已在列表中。"); return; }
            if (items.Count>=100) { Status("最多复核 100 种格式。"); return; }
            var next=CopyItems();
            next.Add(new Record {Extension=ext});
            Scan("已添加 "+ext,next,ext);
        }

        internal static List<Row> ReadAll(ISource source,List<Record> next)
        {
            var result=new List<Row>();
            foreach (Record item in next)
            {
                Snapshot reading;
                try { reading=source.Read(item); }
                catch (Exception) { reading=new Snapshot {Error="无法读取有效关联，请稍后重试。"}; }
                result.Add(Review.Observe(item,reading));
            }
            return result;
        }
        void Scan(string reason,List<Record> next=null,string ext=null)
        {
            if (busy) { queued=true; return; }
            search.Cancel();
            if (next==null) next=CopyItems();
            if (ext==null && Selected!=null) ext=Selected.Extension;
            busy=true;
            Get<Grid>("Page").IsEnabled=false;
            Status("正在读取 Windows 默认应用…");
            var thread=new Thread(new ThreadStart(delegate {
                List<Row> result=null;
                string problem=null;
                try
                {
                    result=read(next);
                }
                catch (Exception ex) { problem=ex.Message; }
                View.Dispatcher.BeginInvoke(new Action(delegate {
                    busy=false;
                    Get<Grid>("Page").IsEnabled=true;
                    if (problem==null)
                    {
                        try { store.Save(next); }
                        catch (Exception ex) { problem=ex.Message; }
                    }
                    if (problem==null)
                    {
                        if (reason.StartsWith("已添加")) input.Clear();
                        Present(result,ext);
                        Status(reason+"完成  ·  "+DateTime.Now.ToString("HH:mm:ss")+"  ·  只读检查 Windows 关联");
                    }
                    else Status("复核或保存失败，保留原记录。"+problem);
                    if (queued) { queued=false; Scan("返回复核"); }
                }));
            }));
            thread.IsBackground=true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        internal void Present(List<Row> result,string ext)
        {
            rows=result;
            items=rows.Select(r=>r.Item).ToList();
            Label("Summary").Text=rows.Count+" 种格式     ·     "+rows.Count(r=>r.Pending)+" 项待处理     ·     "+
                rows.Count(r=>r.State=="再次改变")+" 项再次改变     ·     "+rows.Count(r=>r.State=="已暂缓")+" 项已暂缓";
            Display(ext);
        }
        void Display(string ext)
        {
            if (ext==null && Selected!=null) ext=Selected.Extension;
            bool filter=Get<CheckBox>("Pending").IsChecked==true;
            var shown=rows.Where(r=>!filter || r.Pending).OrderByDescending(r=>r.Pending).ToList();
            list.ItemsSource=shown;
            list.SelectedItem=shown.FirstOrDefault(r=>Review.Same(r.Extension,ext)) ?? shown.FirstOrDefault();
            if (Selected!=null) list.ScrollIntoView(Selected);
            Label("Empty").Text=shown.Count>0 ? "" : filter ? "没有待处理的格式" : "输入扩展名，添加要复核的格式";
            Details();
        }
        void Details()
        {
            Row row=Selected;
            Get<StackPanel>("Panel").Visibility=row==null ? Visibility.Collapsed : Visibility.Visible;
            if (row==null) return;
            var item=row.Item;
            Label("Selected").Text=row.Extension;
            Label("SettingsLabel").Text="在 Windows 设置中定位 "+row.Extension;
            Btn("Settings").ToolTip="尝试填入 "+row.Extension+"，不会选择或更改默认应用。";
            Label("Selected").ToolTip=row.Extension;
            Label("Detail").Text=row.Detail;
            Label("History").Text="偏离首选 "+item.Returns+" 次"+(item.Changed==null ? "" : "\n最近变化  "+item.Changed);
            options.ItemsSource=row.Reading.Options;
            options.SelectedItem=row.Reading.Options.FirstOrDefault(a=>item.Preferred!=null && Review.Same(a.Id,item.Preferred.Id))
                ?? row.Reading.Options.FirstOrDefault();
            options.IsEnabled=row.Reading.Error=="" && options.SelectedItem!=null;
            Btn("Save").IsEnabled=options.IsEnabled;
            Label("Identifier").Text=(!options.IsEnabled ? "可先在系统设置中选择应用，再返回保存首选。" :
                "当前标识  "+(row.Reading.Id=="" ? "未指定" : row.Reading.Id))+
                (item.Preferred==null ? "" : "\n首选标识  "+item.Preferred.Id);
            Btn("Pause").Content=item.DeferredOn==null ? "暂缓" : "恢复复核";
            Btn("Pause").IsEnabled=row.Reading.Error=="" && (row.Pending || item.DeferredOn!=null);
            Btn("Clear").IsEnabled=item.Preferred!=null;
        }
    }
}
