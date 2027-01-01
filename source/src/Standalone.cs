using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using RayGuardAssoc;

internal static class Standalone
{
#if DESKTOP_TEST
    internal static readonly string Home=Path.Combine(Path.GetTempPath(),"RayGuard test "+Guid.NewGuid().ToString("N"));
#else
    internal static readonly string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RayGuard-Assoc");
#endif
    internal static void CompareLedger(Form owner)
    {
        using(var picker=new OpenFileDialog { Title="选择独立版版本登记文件进行离线比较", Filter="版本登记|releases.json", CheckFileExists=true })
        {
            if(picker.ShowDialog(owner)!=DialogResult.OK)return;
            try
            {
                if(new FileInfo(picker.FileName).Length>1048576)throw new InvalidDataException();
                var data=new JavaScriptSerializer().Deserialize<Ledger>(File.ReadAllText(picker.FileName));
                if(data.product!="RayGuard-Assoc" || data.records==null)throw new InvalidDataException();
                var entry=data.records.Last(e=>e.approved && (e.channel=="stable"&&e.state=="published" || e.channel=="rc" && (e.state=="testing"||e.state=="passed")));
                Version number=new Version(entry.fileVersion);
                if(!System.Text.RegularExpressions.Regex.IsMatch(entry.version??"",@"^\d+\.\d+\.\d+(-rc\.\d+)?\z"))throw new InvalidDataException();
                bool newer=number>typeof(Standalone).Assembly.GetName().Version;
                MessageBox.Show(owner,"当前版本  "+ReleaseLog.Version+"\r\n所选文件中最新的已审核版本  "+entry.version+
                    "\r\n"+(newer?"所选文件包含更新版本。":"所选文件没有更新版本。")+"\r\n只比较本地登记，不下载或安装。","检查更新");
            }
            catch(Exception){ MessageBox.Show(owner,"文件无效或没有可比较的已审核记录。","离线检查"); }
        }
    }
    public sealed class Ledger { public string product{get;set;} public Row[] records{get;set;} }
    public sealed class Row {
        public string version{get;set;} public string fileVersion{get;set;} public bool approved{get;set;}
        public string channel{get;set;} public string state{get;set;}
    }
}
namespace GuardDesktop
{
    public partial class MainForm
    {
        void ShowPermissions()
        {
            MessageBox.Show(this,"以当前账户运行。遇到无权访问的文件会跳过或报告失败。在空间整理页查看权限与范围。系统缓存检查和系统周计划需要单独同意 Windows 授权。\r\n\r\n开机启动、每周清理和外部核验需单独选择。AI 密钥只保留在当前进程内，每次发送都要单独确认。","权限说明");
        }
        void ShowHelper()
        {
            string state;
            try {
                using(var service=new System.ServiceProcess.ServiceController("RayFamilyElevate"))
                    state=service.Status==System.ServiceProcess.ServiceControllerStatus.Running ? "正在运行" : service.Status.ToString();
            }catch(Exception){state="未安装或无法查询";}
            if(MessageBox.Show(this,"可选管理员助手  ·  "+state+"\r\n独立版运行不依赖助手。安装或修复会更改本机的共享服务，需自行准备可信的 RayElevate.exe 并通过 Windows 授权。\r\n\r\n要选择自己的安装程序吗？",
                   "管理员助手状态",MessageBoxButtons.YesNo,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            using(var p=new OpenFileDialog{Title="选择可信的管理员助手安装包",Filter="管理员助手|RayElevate.exe",CheckFileExists=true}) {
                if(p.ShowDialog(this)!=DialogResult.OK)return;
                try{
                    TidyNative.CheckPath(p.FileName,false);
                    if(!String.Equals(Path.GetFileName(p.FileName),"RayElevate.exe",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("文件名不匹配。");
                    if(MessageBox.Show(this,"将以管理员身份运行所选文件并请求安装或修复共享服务。\r\n"+p.FileName+
                        "\r\n请核实文件来源和发布者。确认继续？","请求 Windows 授权",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                    using(var child=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p.FileName,"install"){
                        UseShellExecute=true,Verb="runas",WorkingDirectory=Path.GetDirectoryName(p.FileName)})) {}
                    SetStatus("已提交安装请求，完成后请重新查看状态。");
                }catch(Exception ex){MessageBox.Show(this,ex.Message,"管理员助手未启动");}
            }
        }
        void ChooseArchive()
        {
            if(tidyBusy){SetStatus("请等待整理任务完成。");return;}
            using(var picker=new FolderBrowserDialog{Description="选择本机归档目录。移动文件前还会列出清单。",SelectedPath=tidySettings.ArchiveRoot})
            {
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                var old=tidySettings.ArchiveRoot;
                try{
                    TidyNative.CheckPath(picker.SelectedPath,false);
                    tidySettings.ArchiveRoot=picker.SelectedPath;
                    tidySettings.Save();
                }catch(Exception ex){tidySettings.ArchiveRoot=old;MessageBox.Show(this,ex.Message,"未更改归档目录");return;}
                tidyCleanPreview=tidyArchivePreview=tidyScan=null;
                tidyList.Rows.Clear();
                tidyHint.Text=TidyHintText();
                tidySummary.Text="归档目录已更改，请重新预览。";
                tabs.SelectedIndex=5;
            }
        }
    }
    internal static class AiAccess
    {
        internal static FamilyAiConfig Current {get;private set;}
        static AiAccess(){Current=new FamilyAiConfig();}
        internal static FamilyAiConfig Create(string address,string model,string key,bool thinking)
        {
            string endpoint=TidyAi.Endpoint(address);
            if(String.IsNullOrWhiteSpace(model)||model.Length>180||model.Any(char.IsControl)||
               String.IsNullOrWhiteSpace(key)||key.Any(c=>c<33||c>126))
                throw new ArgumentException("请填写服务商提供的模型名称和有效密钥。");
            return new FamilyAiConfig{Enabled=true,BaseUrl=endpoint,Model=model.Trim(),ApiKey=key,
                Provider=new Uri(endpoint).Host=="api.deepseek.com"?"deepseek":"compatible",Thinking=thinking};
        }
        internal static bool Edit(Form owner)
        {
            using(var dialog=new Form {Text="AI 复核 · 使用自己的服务", StartPosition=FormStartPosition.CenterParent,
                Font=owner.Font, MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ShowInTaskbar=false})
            {
                var grid=new TableLayoutPanel{AutoSize=true,ColumnCount=1,Padding=new Padding(18)};
                dialog.Controls.Add(grid);
                var address=new TextBox{Text=Current.BaseUrl,Width=UiMetrics.S(420)};
                var model=new TextBox{Text=Current.Model,Dock=DockStyle.Fill};
                var key=new TextBox{UseSystemPasswordChar=true,Dock=DockStyle.Fill};
                var think=new CheckBox{Text="DeepSeek 思考模式",AutoSize=true,Checked=Current.Thinking};
                var buttons=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
                var save=new Button{Text="本次启用",AutoSize=true};
                var clear=new Button{Text="停用并忘记",AutoSize=true};
                var cancel=new Button{Text="取消",AutoSize=true,DialogResult=DialogResult.Cancel};
                Action<string> label=text=>grid.Controls.Add(new Label{Text=text,AutoSize=true,Margin=new Padding(3,9,3,4)});
                label("HTTPS 服务地址 · 支持兼容 Chat Completions 的接口");grid.Controls.Add(address);
                label("模型名称");grid.Controls.Add(model);
                label("API Key · 每次修改配置时需重新输入");grid.Controls.Add(key);grid.Controls.Add(think);
                label("密钥仅在本次运行使用。请核对服务商地址和费用。\r\n发送前可检查完整请求正文，取消后不会联网。");
                buttons.Controls.AddRange(new Control[]{save,clear,cancel});grid.Controls.Add(buttons);
                clear.Click+=delegate{Current=new FamilyAiConfig();dialog.DialogResult=DialogResult.OK;};
                save.Click+=delegate{
                    try{Current=Create(address.Text,model.Text,key.Text.Trim(),think.Checked);dialog.DialogResult=DialogResult.OK;}
                    catch(ArgumentException ex){MessageBox.Show(dialog,ex.Message,"请检查配置");}
                };
                dialog.AcceptButton=save;dialog.CancelButton=cancel;
                ThemeManager.Apply(dialog);
                return dialog.ShowDialog(owner)==DialogResult.OK && Current.Ready;
            }
        }
    }
}
