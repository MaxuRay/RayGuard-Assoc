using System;
using System.Windows.Forms;

// Page index zero is reserved for activation without changing the current page.
internal static class PublicNavigation
{
    static readonly string[] Pages={"","devices","history","settings","about","tidy","assoc","changelog"};
    internal static string Resolve(string arg)
    {
        if(arg=="")return "";
        if(string.Equals(arg,"--tidy-schedule",StringComparison.OrdinalIgnoreCase))return "tidy";
        for(int i=1;i<Pages.Length;i++)
            if(string.Equals(arg,"--"+Pages[i],StringComparison.OrdinalIgnoreCase))return Pages[i];
        return null;
    }
    internal static bool Parse(string[] args,out string page)
    {
        page=args.Length==0?Resolve(""):args.Length==1 && args[0]!=""?Resolve(args[0]):null;
        return page!=null;
    }
    internal static int Code(string page){return Array.IndexOf(Pages,page);}
    internal static string Decode(long code){return code>=0&&code<Pages.Length?Pages[code]:null;}
    internal static void Select(TabControl tabs,string page,Action showLog)
    {
        int code=Code(page);
        if(page=="changelog")showLog();
        else if(code>0 && code<tabs.TabCount)tabs.SelectedIndex=code;
    }
}
