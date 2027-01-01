using System;
using System.Windows.Forms;

namespace GuardDesktop
{
    internal static class LegacyDialog
    {
        internal static string Summary(Migration receipt,bool undo)
        {
            var plan=receipt.Target;
            return "普通权限 · 当前账户 "+TidySchedule.Sid+
                "\r\n旧任务 "+LegacyWeekly.Name+" · 迁移前"+(plan.Paused?"暂停":"启用")+
                "\r\n"+receipt.Path+" --weekly-clean"+
                "\r\n\r\n新任务 "+plan.Text+"\r\n"+Application.ExecutablePath+" "+plan.Args+
                "\r\n\r\n"+(undo?"将撤销匹配的新计划，恢复旧计划原启停状态。旧版清理范围以原程序为准，恢复后可能补跑。":
                "将保留并暂停旧任务。新计划沿用原启停状态，每周五仅清理当前用户缓存，登录后可补跑。不迁移系统权限、路径或个人规则。")+
                "\r\n计划运行会直接删除符合规则的缓存。回退只恢复计划，不恢复文件。"+
                "\r\n\r\n"+(undo?"确认回退？":"确认迁移？");
        }
        internal static void Open(Form owner)
        {
            try{
                var service=new LegacyWeekly(new TaskStore(false));
                bool undo;var receipt=service.Preview(out undo);
                if(MessageBox.Show(owner,Summary(receipt,undo),undo?"回退预览":"旧计划迁移预览",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                string detail;bool ok=service.Confirm(receipt,undo,out detail);
                MessageBox.Show(owner,detail,ok?"周计划":"操作未完成");
            }catch(Exception e){MessageBox.Show(owner,e.Message,"旧计划迁移");}
        }
    }
}
