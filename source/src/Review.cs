using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace RayGuardAssoc
{
    internal sealed class AppChoice
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public override string ToString() { return Name == Id ? Id : Name + "  ·  " + Id; }
    }

    internal sealed class Record
    {
        public string Extension { get; set; }
        public AppChoice Preferred { get; set; }
        public string Last { get; set; }
        public string DeferredOn { get; set; }
        public int Returns { get; set; }
        public bool Again { get; set; }
        public string Changed { get; set; }

        internal Record Copy() { return (Record)MemberwiseClone(); }
        internal void Choose(AppChoice app)
        {
            if (!Review.Same(Preferred == null ? null : Preferred.Id, app == null ? null : app.Id))
            {
                Again = false;
                Returns = 0;
                Last = null;
                Changed = null;
            }
            Preferred = app;
            DeferredOn = null;
        }
    }

    internal sealed class Snapshot
    {
        internal string Id = "", Name = "", Error = "";
        internal bool Missing;
        internal readonly List<AppChoice> Options = new List<AppChoice>();
    }

    internal sealed class Row
    {
        internal Record Item;
        internal Snapshot Reading;
        public string Extension { get { return Item.Extension; } }
        public string Current { get { return Reading.Error.Length > 0 ? "无法核实" :
            Reading.Id == "" ? "未指定" : Reading.Name == "" ? Reading.Id : Reading.Name; } }
        public string Wanted { get { return Item.Preferred == null ? "未设首选" : Item.Preferred.Name; } }
        public string State { get; set; }
        public bool Pending { get; set; }
        public string Detail { get; set; }
    }

    internal static class Review
    {
        internal static bool Same(string a, string b) { return String.Equals(a,b,StringComparison.OrdinalIgnoreCase); }
        internal static bool ValidExt(string s)
        {
            return s != null && Regex.IsMatch(s, @"^\.[a-zA-Z0-9][a-zA-Z0-9_+-]{0,30}\z");
        }
        internal static bool ValidId(string s)
        {
            return !String.IsNullOrWhiteSpace(s) && s.Length <= 255 && !s.Contains("..") &&
                !Regex.IsMatch(s, @"[\p{C}/:*?""<>|]") &&
                (!s.Contains("\\") || Regex.IsMatch(s, @"^Applications\\[^\\]+\.exe\z", RegexOptions.IgnoreCase));
        }

        // Only successful observations advance the baseline. A pause is tied to one handler.
        internal static Row Observe(Record item, Snapshot s)
        {
            var r = new Row { Item=item, Reading=s };
            if (s.Error.Length != 0 || (s.Id != "" && !ValidId(s.Id)))
            {
                if (s.Error == "") s.Error = "系统未返回可识别的应用标识。";
                r.State="无法核实"; r.Pending=true; r.Detail=s.Error;
                return r;
            }

            bool changed = item.Last != null && !Same(item.Last,s.Id);
            if (changed) item.Changed = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            if (!Same(item.DeferredOn,s.Id)) item.DeferredOn=null;
            var target=item.Preferred;
            if (target != null && Same(target.Id,s.Id)) item.Again=false;
            else if (target != null && changed && Same(item.Last,target.Id))
            {
                item.Again=true;
                item.Returns++;
            }
            item.Last=s.Id;

            if (item.DeferredOn != null)
            {
                r.State="已暂缓"; r.Detail="默认应用变化后会自动恢复复核。";
            }
            else if (target == null)
            {
                r.State="未设首选"; r.Detail="选择你希望使用的应用，再保存为首选。";
            }
            else if (s.Missing)
            {
                r.State="首选失效"; r.Pending=true;
                r.Detail="未找到首选应用的有效登记或程序文件，请检查安装情况或重新选择。";
            }
            else if (Same(target.Id,s.Id))
            {
                r.State="符合首选"; r.Detail="Windows 当前使用你选择的应用。";
            }
            else
            {
                r.Pending=true;
                r.State=item.Again ? "再次改变" : s.Id=="" ? "待指定" : "与首选不同";
                r.Detail=(item.Again ? "上次符合首选，之后又发生变化。" : "") +
                    "在 Windows 设置中查看 " + item.Extension + " 的默认应用，完成后返回。";
            }
            return r;
        }
    }

    internal sealed class ReturnCheck
    {
        bool pending, left;
        internal void Open(Action launch)
        {
            pending=true; left=false;
            try { launch(); } catch { pending=false; throw; }
        }
        internal void Leave() { if (pending) left=true; }
        internal bool Back()
        {
            if (!pending || !left) return false;
            pending=false;
            return true;
        }
    }

    internal sealed class Store
    {
        readonly string path;
        internal Store(string folder) { path=Path.Combine(folder,"preferences.json"); }
        internal static List<Record> Defaults()
        {
            return ".pdf .docx .xlsx .pptx .txt .jpg .png .zip .mp4 .html".Split(' ')
                .Select(ext=>new Record { Extension=ext }).ToList();
        }
        static void Validate(List<Record> items)
        {
            var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (items==null || items.Count>100) throw new InvalidDataException();
            foreach (var item in items)
            {
                if (item==null || !Review.ValidExt(item.Extension) || !unique.Add(item.Extension) ||
                    (!String.IsNullOrEmpty(item.Last) && !Review.ValidId(item.Last)) ||
                    (item.DeferredOn!=null && !Review.Same(item.DeferredOn,item.Last)) ||
                    item.Returns<0 || item.Returns>10000000 ||
                    (item.Changed!=null && !Regex.IsMatch(item.Changed,@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\z")))
                    throw new InvalidDataException();
                var app=item.Preferred;
                if (app!=null && (!Review.ValidId(app.Id) || String.IsNullOrWhiteSpace(app.Name) ||
                    app.Name.Length>255 || app.Name.Any(Char.IsControl))) throw new InvalidDataException();
            }
        }
        internal List<Record> Load()
        {
            string json;
            try
            {
                var file=new FileInfo(path);
                if (file.Length>1048576 || (file.Attributes & FileAttributes.ReparsePoint)!=0) throw new InvalidDataException();
                json=File.ReadAllText(path);
            }
            catch (FileNotFoundException) { return Defaults(); }
            catch (DirectoryNotFoundException) { return Defaults(); }
            var items=new JavaScriptSerializer().Deserialize<List<Record>>(json);
            Validate(items);
            return items;
        }
        internal void Save(List<Record> items)
        {
            Validate(items);
            string json=new JavaScriptSerializer().Serialize(items);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllText(temp,json,new UTF8Encoding(false));
                if (!File.Exists(path)) File.Move(temp,path);
                else
                {
                    for (int attempt=0; ; attempt++)
                    {
                        try { File.Replace(temp,path,null); break; }
                        catch (IOException ex)
                        {
                            int code=ex.HResult & 0xffff;
                            // ReplaceFile can also return ERROR_UNABLE_TO_REMOVE_REPLACED
                            // when the old file cannot be detached. Retry only with both files intact.
                            if ((code!=32 && code!=33 && code!=1175) || attempt>=4 ||
                                !File.Exists(temp) || !File.Exists(path)) throw;
                            System.Threading.Thread.Sleep(20 << attempt);
                        }
                    }
                }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
