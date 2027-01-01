using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RayGuardAssoc
{
    static class Regression
    {
        static int total;
        const string Word="Demo.Word", Other="Demo.Editor";
        static AppChoice Choice(string id) { return new AppChoice { Id=id, Name=id.Replace("Demo.","") }; }
        static Record Goal(string ext=".docx") { return new Record { Extension=ext, Preferred=Choice(Word) }; }
        static Snapshot Read(string id)
        {
            var s=new Snapshot { Id=id, Name=Choice(id).Name };
            if (id!="") s.Options.Add(Choice(id));
            return s;
        }
        static void Check(bool ok,string title)
        {
            if (!ok) throw new Exception("FAIL "+title);
            Console.WriteLine("PASS "+(++total)+" "+title);
        }
        static void State(Record item,Snapshot s,string expected,bool pending)
        {
            var r=Review.Observe(item,s);
            Check(r.State==expected && r.Pending==pending,expected+" / "+r.State);
        }
        sealed class Fake : ISource
        {
            internal string Current=Other;
            public Snapshot Read(Record item)
            {
                if (item.Extension==".txt") throw new UnauthorizedAccessException();
                if (item.Extension==".docx")
                {
                    var sample=Regression.Read(Current);
                    if (Current!=Word) sample.Options.Add(Choice(Word));
                    return sample;
                }
                if (item.Extension==".pptx") return new Snapshot {Missing=true};
                if (item.Extension==".jpg") return Regression.Read("Demo.Photos");
                if (item.Extension==".xlsx") return Regression.Read("Demo.Sheets");
                if (item.Extension==".pdf") return Regression.Read("Demo.Reader");
                if (item.Extension==".zip") return Regression.Read("Demo.Archive");
                return new Snapshot();
            }
        }
        static void Search()
        {
            Check(SettingsSearch.Delay(0)==0,"check foreground immediately");
            Check(SettingsSearch.Settle(80)<150 && SettingsSearch.Settle(450)>150,"short wait for fast launches, allow slow navigation to settle");
            Check(Enumerable.Range(1,8).All(i=>SettingsSearch.Delay(i)>0 && SettingsSearch.Delay(i)<=75),"fast initial retries");
            Check(Enumerable.Range(9,60).All(i=>SettingsSearch.Delay(i)>=125 && SettingsSearch.Delay(i)<=220),"bounded retry backoff");
            var pending=new SettingsSearch();
            Check(pending.IsCurrent(0),"initial generation");
            pending.Cancel();
            Check(!pending.IsCurrent(0) && pending.IsCurrent(1),"stale results discarded on return");
            Check(SettingsSearch.FileSearch("SystemSettings_DefaultApps_SetAnyDefault",""),"file-type setting ID");
            Check(SettingsSearch.FileSearch("TextBox","输入文件类型或链接类型"),"Chinese search label");
            Check(SettingsSearch.FileSearch("TextBox","Enter a file type or link type"),"English search label");
            Check(!SettingsSearch.FileSearch("TextBox","查找设置") &&
                  !SettingsSearch.FileSearch("SystemSettings_DefaultApps_DefaultAppsList","搜索应用") &&
                  !SettingsSearch.FileSearch("SearchBox","Search apps"),"skip unrelated fields");
            int writes=0;
            string text="";
            Action<string> put=s=>{writes++;text=s;};
            Check(SettingsSearch.Fill(".pdf",()=>true,()=>text,put) && writes==1 && text==".pdf","fill search once");
            Check(SettingsSearch.Fill(".PDF",()=>true,()=>text,put) && writes==1,"no duplicate writes");
            Check(!SettingsSearch.Fill(".txt",()=>true,()=>text,put) && writes==1 && text==".pdf","preserve existing text");
            text="";
            int reads=0;
            Check(!SettingsSearch.Fill(".txt",()=>true,()=>++reads==1?"":".jpeg",put) && writes==1,"protect concurrent typing");
            int checks=0;
            Check(!SettingsSearch.Fill(".txt",()=>++checks<3,()=>text,put) && writes==1,"cancel before write");
            Check(!SettingsSearch.Fill(".txt",()=>false,()=>text,put) && writes==1,"inactive or unverified target");
            Check(!SettingsSearch.Fill(".txt\n",()=>true,()=>text,put) && writes==1,"invalid extension blocked");
            Check(!SettingsSearch.Fill(".txt",()=>true,()=>text,s=>writes++) && writes==2,"failed readback stops");
            int calls=0;
            try { SettingsSearch.Fill(".png",()=>true,()=>"",s=>{calls++; throw new InvalidOperationException();}); }
            catch (InvalidOperationException) {}
            Check(calls==1,"no repeated writes after provider exception");
            // Use an isolated WPF text provider to exercise SetValue without opening Settings.
            var box=new TextBox();
            var peer=new System.Windows.Automation.Peers.TextBoxAutomationPeer(box);
            var provider=(System.Windows.Automation.Provider.IValueProvider)peer.GetPattern(
                System.Windows.Automation.Peers.PatternInterface.Value);
            Check(SettingsSearch.Fill(".7z",()=>!provider.IsReadOnly,()=>provider.Value,provider.SetValue)
                && box.Text==".7z","WPF value provider accepts extension");
            box.Text=".jpeg";
            Check(!SettingsSearch.Fill(".png",()=>true,()=>provider.Value,provider.SetValue)
                && box.Text==".jpeg","WPF existing text preserved");
            box.Text="";
            box.IsReadOnly=true;
            Check(!SettingsSearch.Fill(".docx",()=>!provider.IsReadOnly,()=>provider.Value,provider.SetValue)
                && box.Text=="","WPF read-only input preserved");
        }
        static void Logic()
        {
            Search();
            State(Goal(),Read("demo.word"),"符合首选",false);
            State(Goal(),Read(Other),"与首选不同",true);
            State(Goal(),Read(""),"待指定",true);
            State(Goal(),new Snapshot { Error="offline" },"无法核实",true);
            State(Goal(),new Snapshot { Id=Other,Missing=true },"首选失效",true);
            var paused=Goal();
            paused.DeferredOn=Other;
            State(paused,Read(Other),"已暂缓",false);
            var goal=Goal();
            Review.Observe(goal,Read(Word));
            State(goal,Read(Other),"再次改变",true);
            Review.Observe(goal,Read(Other));
            Check(goal.Returns==1,"stable mismatch counted once");
            Review.Observe(goal,Read(Word));
            Review.Observe(goal,new Snapshot { Error="offline" });
            State(goal,Read(""),"再次改变",true);
            Check(goal.Returns==2,"query error preserves matching baseline");
            State(paused,Read(Word),"符合首选",false);
            State(paused,Read(Other),"再次改变",true);
            paused.Choose(Choice("Demo.New"));
            State(paused,Read(Other),"与首选不同",true);
            Check(paused.Returns==0,"new preference resets count");
            paused.Choose(null);
            State(paused,Read(Other),"未设首选",false);
            State(Goal(),WindowsSource.Interpret(unchecked((int)0x80070483),null),"待指定",true);
            State(Goal(),WindowsSource.Interpret(unchecked((int)0x80070005),Word),"无法核实",true);
            Check(!Review.ValidExt(@"..\x") && !Review.ValidExt(".a\n") && Review.ValidExt(".7z"),"extension validation");
            Check(!Review.ValidId(@"..\path") && Review.ValidId(@"Applications\editor.exe"),"ProgID validation");
            Check(WindowsSource.LocalExe("\"C:\\Program Files\\Demo App\\word.exe\" \"%1\"")==@"C:\Program Files\Demo App\word.exe","quoted executable");
            Check(WindowsSource.LocalExe(@"\\host\app.exe")==null && WindowsSource.LocalExe(@"C:\x.exe.cmd")==null,"reject UNC and suffix");
            var back=new ReturnCheck();
            int opened=0;
            back.Open(()=>opened++);
            Check(opened==1 && !back.Back(),"no premature refresh");
            back.Leave();
            Check(back.Back() && !back.Back(),"one refresh on return");
            try { back.Open(delegate { throw new IOException(); }); } catch (IOException) { }
            back.Leave();
            Check(!back.Back(),"failed launch not armed");
        }
        static void Click(Window w,string name)
        {
            var button=(Button)w.FindName(name);
            if (!button.IsEnabled) throw new Exception(name+" disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        static void FinishRead(Window w)
        {
            var stop=DateTime.UtcNow.AddSeconds(5);
            while (!((Grid)w.FindName("Page")).IsEnabled)
            {
                if (DateTime.UtcNow>stop) throw new TimeoutException();
                w.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Background,new Action(delegate {}));
                System.Threading.Thread.Sleep(10);
            }
            string status=((TextBlock)w.FindName("Status")).Text;
            if (!status.Contains("完成")) throw new Exception("Unexpected operation result: "+status);
        }
        static void Integration(string preview)
        {
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Simulated User "+Guid.NewGuid().ToString("N"));
            var store=new Store(folder);
            var items=store.Load();
            Check(!Directory.Exists(folder) && items.All(r=>r.Preferred==null),"clean initial state");
            foreach (Record i in items)
            {
                switch(i.Extension)
                {
                    case ".docx": i.Choose(Choice(Word)); i.Last=Word; break;
                    case ".pdf": i.Choose(Choice("Demo.Reader")); break;
                    case ".xlsx": i.Choose(Choice("Demo.Sheets")); break;
                    case ".pptx": i.Choose(Choice("Demo.Slides")); break;
                    case ".jpg": i.Choose(Choice("Demo.Studio")); i.DeferredOn=i.Last="Demo.Photos"; break;
                    case ".mp4": i.Choose(Choice("Demo.Player")); break;
                }
            }
            store.Save(items);
            var rows=App.ReadAll(new Fake(),store.Load());
            store.Save(rows.Select(r=>r.Item).ToList());
            Check(rows.Single(r=>r.Extension==".txt").State=="无法核实" && rows.Count==10,"isolated read failure");
            Check(App.ReadAll(new Fake(),store.Load()).Single(r=>r.Extension==".docx").Item.Returns==1,"restart preserves count");
            var fake=new Fake();
            int launches=0,reads=0;
            string requested=null;
            var app=new App(store,entries=>{reads++; return App.ReadAll(fake,entries);},ext=>{launches++;requested=ext;});
            app.Present(rows,".docx");
            var w=app.View;
            var releases=ReleaseLog.Read();
            Check(releases[0].version==System.Diagnostics.FileVersionInfo.GetVersionInfo(
                typeof(App).Assembly.Location).ProductVersion,"embedded version matches executable");
            Check(releases[0].channel=="stable" && releases[0].state=="release-ready" && !releases[0].approved &&
                  releases[1].channel=="rc" && releases[1].state=="testing","standalone build and preserved history");
            Check(releases[0].version.Split('-')[0]==String.Join(".",releases[0].family.Split('.').Take(3)),"public version tracks family base");
            Check(w.Title.Contains(releases[0].version) && w.FindName("Releases") is Button,"release label and command");
            var notes=ReleaseLog.Create();
            var sections=((StackPanel)((ScrollViewer)notes.Content).Content).Children.OfType<Expander>().ToArray();
            Check(sections.Length>=2 && sections[0].IsExpanded && !sections.Last().IsExpanded,"grouped version history");
            Check(releases.Any(r=>r.version=="2.1.0.0") && releases.Any(r=>r.version=="2.1.1.0"),"legacy records retained");
            notes.Close();
            Check(((CheckBox)w.FindName("Watch")).IsChecked==false,"monitor off");
            Check(((TextBlock)w.FindName("Selected")).Text==".docx","row selection");
            var filter=(CheckBox)w.FindName("Pending");
            filter.IsChecked=true;
            filter.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(((ListBox)w.FindName("Rows")).Items.Count==4,"pending filter");
            filter.IsChecked=false;
            app.Present(rows,".docx");
            if (preview!=null)
            {
                ((TextBlock)w.FindName("Status")).Text="模拟数据  ·  离屏界面预览";
                var root=(Grid)w.Content;
                var size=new Size(1064,665);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                var image=new RenderTargetBitmap(1064,665,96,96,PixelFormats.Pbgra32);
                var visual=new DrawingVisual();
                using(var context=visual.RenderOpen())
                {
                    context.DrawRectangle(w.Background,null,new Rect(size));
                    context.DrawRectangle(new VisualBrush(root),null,new Rect(26,22,root.ActualWidth,root.ActualHeight));
                }
                image.Render(visual);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using(var output=File.Create(preview)) png.Save(output);
            }
            Click(w,"Settings");
            Check(requested==".docx","selected extension forwarded to settings");
            app.Leave();
            fake.Current=Word;
            app.Back();
            app.Back();
            FinishRead(w);
            var list=(ListBox)w.FindName("Rows");
            Check(launches==1 && reads==1 && ((Row)list.SelectedItem).State=="符合首选","settings return refresh and selection");
            fake.Current=Other;
            Click(w,"Refresh");
            FinishRead(w);
            Check(((Row)list.SelectedItem).State=="再次改变" && store.Load().Single(i=>i.Extension==".docx").Returns==2,"manual refresh persists reversion");
            Click(w,"Pause");
            FinishRead(w);
            Check(((Row)list.SelectedItem).State=="已暂缓","pause click");
            Click(w,"Pause");
            FinishRead(w);
            Check(((Row)list.SelectedItem).State=="再次改变","resume click");
            ((ComboBox)w.FindName("Options")).SelectedIndex=0;
            Click(w,"Save");
            FinishRead(w);
            Check(((Row)list.SelectedItem).State=="符合首选" && launches==1,"save local preference only");
            Click(w,"Clear");
            FinishRead(w);
            Check(((Row)list.SelectedItem).State=="未设首选","clear preference");
            ((TextBox)w.FindName("Input")).Text="WEBP";
            Click(w,"Add");
            FinishRead(w);
            Check(((Row)list.SelectedItem).Extension==".webp" && list.Items.Count==11,"add custom extension");
            Check(((TextBlock)w.FindName("SettingsLabel")).Text.EndsWith(".webp"),"custom extension in label");
            Click(w,"Settings");
            Check(requested==".webp" && launches==2,"second jump uses current selection");
            app.Leave();
            app.Back();
            FinishRead(w);
            Check(((Row)list.SelectedItem).Extension==".webp","preserve custom selection after return");
            w.Close();
            string path=Path.Combine(folder,"preferences.json");
            var before=File.ReadAllText(path);
            using(var held=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                bool blocked=false;
                try { store.Save(Store.Defaults()); } catch (IOException) { blocked=true; }
                Check(blocked && File.ReadAllText(path)==before,"locked profile stays intact");
            }
            using(var held=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                var release=new System.Threading.Thread(new System.Threading.ThreadStart(delegate {
                    System.Threading.Thread.Sleep(45);
                    held.Dispose();
                }));
                release.Start();
                store.Save(Store.Defaults());
                release.Join();
                Check(store.Load().Count==10,"temporary sharing violation recovers");
            }
            File.WriteAllText(path,"[broken");
            bool rejected=false;
            try { store.Load(); } catch (Exception) { rejected=true; }
            Check(rejected && File.ReadAllText(path)=="[broken","invalid profile preserved");
            File.Delete(path);
            Directory.Delete(folder);
        }
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                if(args.Length>0 && args[0]=="--nav-sender")return DesktopTests.SendPage(args);
                if(args.Length==2 && args[0]=="--desktop-preview"){DesktopTests.Preview(args[1]);return 0;}
                if(args.Length==1 && args[0]=="--desktop-read-only"){DesktopTests.Probe(Check);return 0;}
                if (args.Length==1 && args[0]=="--read-only")
                {
                    using (var source=new WindowsSource())
                    {
                        foreach (string ext in new[]{".txt",".png",".pdf"})
                        {
                            var item=new Record { Extension=ext };
                            var sample=source.Read(item);
                            Check(sample.Error=="" && (sample.Id=="" || Review.ValidId(sample.Id)),
                                ext+" effective query "+sample.Error);
                            if (sample.Id!="")
                            {
                                item.Choose(sample.Options[0]);
                                var row=Review.Observe(item,source.Read(item));
                                Check(row.State=="符合首选",ext+" in-memory preference / "+row.State);
                            }
                        }
                    }
                    return 0;
                }
                DesktopTests.Run(Check);
                Logic();
                Integration(args.Length==0 ? null : args[0]);
                Console.WriteLine("PASS total="+total);
                return 0;
            }
            catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
