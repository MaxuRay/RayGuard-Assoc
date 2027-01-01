using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Text;

namespace GuardDesktop
{
    internal static class OptionalTools
    {
        internal static int MergePreferences(string file,string folder,bool save)
        {
            if(!String.Equals(Path.GetFileName(file),AssocProfile.Name,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("仅支持 preferences-v1.json");
            TidyNative.CheckPath(file,false);
            var imported=AssocProfile.Load(Path.GetDirectoryName(file));
            var local=AssocProfile.Load(folder);
            if(imported.Failure!=""||local.Failure!="")throw new InvalidDataException("首选文件无效，未导入。");
            int added=0;
            foreach(var pair in imported.Choices){
                if(local.Choices.ContainsKey(pair.Key)||local.Seen.ContainsKey(pair.Key))continue;
                local.Choose(pair.Key,pair.Value);added++;
            }
            if(save&&added>0)local.Save(folder);
            return added;
        }
        static string Key(string line)
        {
            string[] a=line.Split('|');
            DateTime start,last;int hits;long duration;
            if(a.Length!=9||a.Take(5).Any(x=>x.Length>1024||x.Any(char.IsControl)) || a[0]=="" || a[2]=="" ||
                !DateTime.TryParseExact(a[5],"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out start)||
                !DateTime.TryParseExact(a[6],"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out last)||
                last<start||last>DateTime.Now.AddMinutes(5)||!Int32.TryParse(a[7],out hits)||hits<1||hits>=Int32.MaxValue ||
                !Int64.TryParse(a[8],out duration)||duration<0||duration>TimeSpan.MaxValue.TotalSeconds-86400)
                throw new InvalidDataException("设备历史格式或时间无效，未写入。");
            return a[0]=="蓝牙"?"蓝牙|蓝牙设备|"+a[2]:a[0]+"|"+a[1]+"|"+a[3]+"|"+a[2];
        }
        internal static int MergeDevices(string file,string folder,bool save)
        {
            var path=Path.Combine(folder,"devices.tsv");
            var rows=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            TidyNative.CheckPath(path,true);
            TidyNative.CheckPath(file,false);
            if(new FileInfo(file).Length>2097152)throw new InvalidDataException("设备历史过大。");
            var encoding=new UTF8Encoding(false,true);
            var before=File.Exists(path)?File.ReadAllText(path,encoding):null;
            if(before!=null)foreach(var line in before.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries))rows.Add(Key(line),line);
            int count=rows.Count;
            foreach(var line in File.ReadLines(file,encoding)){
                if(line.Length==0)continue;
                var id=Key(line);
                if(DateTime.ParseExact(line.Split('|')[6],"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture)<DateTime.Now.AddDays(-DeviceCollector.HistoryRetentionDays))continue;
                if(!rows.ContainsKey(id)&&rows.Count<300)rows.Add(id,line);
            }
            if(save&&rows.Count>count){
                if(before!=(File.Exists(path)?File.ReadAllText(path,encoding):null))throw new IOException("设备历史已刷新，请重试。");
                FamilyWrite.Text(path,String.Join(Environment.NewLine,rows.Values)+Environment.NewLine,new UTF8Encoding(true));
            }
            return rows.Count-count;
        }
        internal static bool OwnLink(string target,string args)
        {
            return String.Equals(target,Application.ExecutablePath,StringComparison.OrdinalIgnoreCase) && (args==""||args=="--quick");
        }
        static object Get(object o,string name){return o.GetType().InvokeMember(name,BindingFlags.GetProperty,null,o,null);}
        static void Set(object o,string name,string value){o.GetType().InvokeMember(name,BindingFlags.SetProperty,null,o,new object[]{value});}
        internal static void SaveShortcut(Form owner)
        {
            using(var box=new SaveFileDialog{Title="创建独立版快捷方式或修复本版本的图标",Filter="快捷方式|*.lnk",FileName="RayGuard Assoc.lnk",DereferenceLinks=false,OverwritePrompt=true}){
                if(box.ShowDialog(owner)!=DialogResult.OK)return;
                object wsh=null,link=null;
                try{
                    string path=box.FileName;
                    TidyNative.CheckPath(path,true);
                    if(!String.Equals(Path.GetExtension(path),".lnk",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("请使用 .lnk 文件。");
                    wsh=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
                    link=wsh.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,wsh,new object[]{path});
                    if(File.Exists(path)){
                        if(!OwnLink((string)Get(link,"TargetPath"),(string)Get(link,"Arguments")))throw new InvalidDataException("该快捷方式不属于当前独立版，未改动。");
                    }else{
                        Set(link,"TargetPath",Application.ExecutablePath);
                        Set(link,"WorkingDirectory",AppDomain.CurrentDomain.BaseDirectory);
                    }
                    Set(link,"IconLocation",Application.ExecutablePath+",0");
                    link.GetType().InvokeMember("Save",BindingFlags.InvokeMethod,null,link,null);
                    MessageBox.Show(owner,"已保存当前独立版快捷方式。");
                }catch(Exception e){MessageBox.Show(owner,e.GetBaseException().Message,"快捷方式未确认");}
                finally{if(link!=null)Marshal.ReleaseComObject(link);if(wsh!=null)Marshal.ReleaseComObject(wsh);}
            }
        }
    }
    public partial class MainForm
    {
        void SelectHistory(bool devices)
        {
            using(var dlg=new OpenFileDialog{Title=devices?"选择自己的设备记录":"选择自己的打开方式首选",Filter=devices?"设备记录|devices.tsv":"首选记录|preferences-v1.json"}){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    Func<bool,int> merge=save=>devices?OptionalTools.MergeDevices(dlg.FileName,Standalone.Home,save):OptionalTools.MergePreferences(dlg.FileName,AssocFix.DataDir,save);
                    var count=merge(false);
                    if(count==0){MessageBox.Show(this,"没有可新增的记录。");return;}
                    if(MessageBox.Show(this,"可新增 "+count+" 条。已有记录优先，保留本机监测设置，不改系统关联。"+(devices?"仅导入最近 60 天设备信息和标识。":"只导入首选，须在本机再次核实。")+"\r\n"+dlg.FileName,
                        "确认导入到独立版",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    if(devices?deviceLoading:assocBusy||assocDialog)throw new IOException("正在刷新，请稍后重试。");
                    int n=merge(true);
                    if(devices)StartDeviceScan();else AssocScanUi();
                    SetStatus("已新增 "+n+" 条本地记录。");
                }catch(Exception ex){MessageBox.Show(this,ex.Message,"导入未完成");}
            }
        }
    }
}
