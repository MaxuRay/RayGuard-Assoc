using System;
// A status is scoped to one task. Configuration, execution and proof never imply each other.
internal static class FamilyTask
{
    public static string Setting(bool saved,bool applied,bool deferred)
    {
        if(!saved)return "未保存 · 请检查设置";
        if(!applied)return "已保存 · 生效待确认，请核对系统设置";
        return deferred?"已保存 · 下次任务生效":"已保存 · 当前生效";
    }
    public static string State(bool active,int failures,int skipped,bool pending,bool verified)
    {
        if(active)return "执行中 · 查看进度";
        if(failures>0)return "执行失败"+(pending?"，部分待核验":"")+" · 查看日志";
        if(pending)return "待核验 · 请核对结果";
        if(skipped>0)return "有跳过项 · 请查看明细";
        if(verified)return "已核验 · 查看结果";
        return "未确认 · 查看详情";
    }
    public static string Risk(string target,string impact)
    {
        return "操作对象　"+target+"\r\n影响　"+impact+"\r\n取消后不执行本次操作。";
    }
    public static string Navigation(string target)
    {
        return "仅打开"+target+" · 未执行操作，请在目标窗口核对并确认";
    }
}
