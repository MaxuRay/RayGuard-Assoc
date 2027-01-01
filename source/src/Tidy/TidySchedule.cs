using System;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml;
using System.Security.Principal;
using System.Windows.Forms;

namespace GuardDesktop
{
    // One principal and one fixed action per task. Never import or replay external XML.
    internal static class TidySchedule
    {
        internal const string DefaultDay="FRI", DefaultTime="20:00";
        internal static readonly string[] Days={"SUN","MON","TUE","WED","THU","FRI","SAT"};
        internal static readonly string[] Tags={"Sunday","Monday","Tuesday","Wednesday","Thursday","Friday","Saturday"};
        internal static string Sid {get{using(var i=WindowsIdentity.GetCurrent())return i.User.Value;}}
        internal static string TaskName {get{return Name(false);}}
        internal static string Name(bool high){return "RayGuard-Assoc-Weekly-"+(high?"System-":"User-")+Sid;}
        internal static string DayZh(string day){return "日一二三四五六".Substring(Array.IndexOf(Days,day),1);}
        internal static bool IsValidTime(string time)
        {
            DateTime parsed;
            return DateTime.TryParseExact(time,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out parsed);
        }
        internal static string NextRun(string day,string time,DateTime now)
        {
            int i=Array.IndexOf(Days,day);
            if(i<0 || !IsValidTime(time))throw new ArgumentException("请选择星期和有效的 24 小时时间。");
            var candidate=now.Date.AddDays((7+i-(int)now.DayOfWeek)%7).Add(TimeSpan.ParseExact(time,@"hh\:mm",CultureInfo.InvariantCulture));
            if(candidate<=now.AddMinutes(2))candidate=candidate.AddDays(7);
            return candidate.ToString("yyyy-MM-ddTHH:mm:ss",CultureInfo.InvariantCulture);
        }
        internal sealed class Plan
        {
            public string Id {get;set;}
            public string Start {get;set;}
            public string Day {get;set;}
            public bool High {get;set;}
            public bool Driver {get;set;}
            public bool Paused {get;set;}
            internal string Time {get{return Start.Substring(11,5);}}
            internal string Text {get{return (High?"系统计划":"普通计划")+" · 周"+DayZh(Day)+" "+Time+(Driver?" · 含驱动包":"")+(Paused?" · 已暂停":"");}}
            internal string Args {get{return "--weekly-clean "+(High?"system":"user")+" "+Id;}}
            internal string Mark {get{return "RayGuard-Assoc/v2/"+Sid+"/"+Id+"/"+Day+"/"+Time+"/"+(High?"system":"user")+(Driver?"/driver":"");}}
            internal void Validate()
            {
                Guid id; DateTime start;
                if(!Guid.TryParseExact(Id,"N",out id) || id==Guid.Empty || !DateTime.TryParseExact(Start,"yyyy-MM-ddTHH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out start)
                   || Days[(int)start.DayOfWeek]!=Day || start.Second!=0 || (!High && Driver))throw new InvalidDataException("计划记录不完整，停止操作。");
            }
            internal Plan Copy(){return (Plan)MemberwiseClone();}
            internal bool Same(Plan other){return other!=null && Mark==other.Mark && Start==other.Start && Paused==other.Paused;}
        }
        internal static Plan New(bool high,string day,string time,bool driver)
        {
            var p=new Plan{Id=Guid.NewGuid().ToString("N"),High=high,Day=day,Start=NextRun(day,time,DateTime.Now),Driver=driver};
            p.Validate();return p;
        }
        internal static string Xml(Plan p,string exe)
        {
            p.Validate();
            return "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"+
                "<RegistrationInfo><Description>"+p.Mark+"</Description></RegistrationInfo>"+
                "<Triggers><CalendarTrigger><StartBoundary>"+p.Start+"</StartBoundary><Enabled>true</Enabled>"+
                "<ScheduleByWeek><DaysOfWeek><"+Tags[Array.IndexOf(Days,p.Day)]+" /></DaysOfWeek><WeeksInterval>1</WeeksInterval></ScheduleByWeek></CalendarTrigger></Triggers>"+
                "<Principals><Principal id=\"Author\"><UserId>"+Sid+"</UserId><LogonType>InteractiveToken</LogonType><RunLevel>"+
                (p.High?"HighestAvailable":"LeastPrivilege")+"</RunLevel></Principal></Principals>"+
                "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"+
                "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable>"+
                "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>"+(p.Paused?"false":"true")+"</Enabled><Hidden>false</Hidden>"+
                "<ExecutionTimeLimit>PT1H</ExecutionTimeLimit></Settings><Actions Context=\"Author\"><Exec><Command>"+
                System.Security.SecurityElement.Escape(exe)+"</Command><Arguments>"+p.Args+"</Arguments></Exec></Actions></Task>";
        }
        internal sealed class Actual
        {
            internal string Xml, Owner;
            internal bool Enabled;
            internal int State,Result;
            internal DateTime Next,Last;
        }
        internal static XmlElement One(XmlElement node,string tag,bool optional=false)
        {
            var elements=node.ChildNodes.OfType<XmlElement>().Where(x=>x.LocalName==tag && x.NamespaceURI==node.NamespaceURI).ToArray();
            if(elements.Length==0&&optional)return null;
            if(elements.Length!=1)throw new InvalidDataException("任务字段缺失或重复 · "+tag);
            return elements[0];
        }
        internal static string Value(XmlElement n,string key,string fallback=null)
        {
            var x=One(n,key,fallback!=null);
            if(x!=null && x.ChildNodes.OfType<XmlElement>().Any())throw new InvalidDataException();
            return x==null?fallback:x.InnerText;
        }
        internal static bool Only(XmlElement n,params string[] names)
        {
            return n.ChildNodes.OfType<XmlElement>().All(x=>x.NamespaceURI==n.NamespaceURI && names.Contains(x.LocalName));
        }
        internal static bool Matches(Actual a,Plan p,string exe)
        {
            if(a==null || p==null)return a==null && p==null;
            try{
                p.Validate();
                if(a.Owner!=Sid && !(p.High && a.Owner=="S-1-5-32-544"))return false;
                var doc=new XmlDocument{XmlResolver=null};
                using(var reader=XmlReader.Create(new StringReader(a.Xml),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=131072}))doc.Load(reader);
                var root=doc.DocumentElement;
                if(root.LocalName!="Task" || root.NamespaceURI!="http://schemas.microsoft.com/windows/2004/02/mit/task" ||
                    !Only(root,"RegistrationInfo","Triggers","Principals","Settings","Actions","Data") ||
                    Value(One(root,"RegistrationInfo"),"Description")!=p.Mark)return false;
                var principals=One(root,"Principals");var principal=One(principals,"Principal");
                var actions=One(root,"Actions");var exec=One(actions,"Exec");
                if(!Only(principals,"Principal") || !Only(principal,"UserId","LogonType","RunLevel","DisplayName") ||
                    principal.GetAttribute("id")!="Author" || Value(principal,"UserId")!=Sid || Value(principal,"LogonType")!="InteractiveToken" ||
                    Value(principal,"RunLevel","LeastPrivilege")!=(p.High?"HighestAvailable":"LeastPrivilege") ||
                    actions.GetAttribute("Context")!="Author" || !Only(actions,"Exec") || !Only(exec,"Command","Arguments") ||
                    !String.Equals(Value(exec,"Command"),exe,StringComparison.OrdinalIgnoreCase) || Value(exec,"Arguments")!=p.Args)return false;
                var triggers=One(root,"Triggers");var trigger=One(triggers,"CalendarTrigger");
                var week=One(trigger,"ScheduleByWeek");var days=One(week,"DaysOfWeek");
                var day=Tags[Array.IndexOf(Days,p.Day)];
                if(!Only(triggers,"CalendarTrigger") || !Only(trigger,"StartBoundary","Enabled","ScheduleByWeek","ExecutionTimeLimit","RandomDelay") ||
                   Value(trigger,"Enabled","true")!="true" || Value(trigger,"StartBoundary")!=p.Start ||
                   Value(trigger,"RandomDelay","PT0S")!="PT0S" || !Only(week,"DaysOfWeek","WeeksInterval") ||
                   Value(week,"WeeksInterval","1")!="1" || !Only(days,day) || Value(days,day)!="")return false;
                var settings=One(root,"Settings");
                return Value(settings,"Enabled","true")==(!p.Paused?"true":"false") && a.Enabled==!p.Paused &&
                    Value(settings,"Hidden","false")=="false" && Value(settings,"MultipleInstancesPolicy","IgnoreNew")=="IgnoreNew" &&
                    Value(settings,"AllowStartOnDemand","true")=="true" && One(settings,"RestartOnFailure",true)==null &&
                    One(settings,"DeleteExpiredTaskAfter",true)==null && a.State>=1 && a.State<=4 && (a.State==1)==p.Paused;
            }catch(Exception){return false;}
        }
        internal static bool Authorize(Actual a,Plan p,string exe,string[] args,bool elevated)
        {
            return p!=null && a!=null && !p.Paused && p.High==elevated && a.State==4 && args.Length==3 &&
                args.SequenceEqual(p.Args.Split(' ')) && Matches(a,p,exe);
        }
        internal static string Status(){return new WeeklyManager(false).Status();}
        internal static bool Enable(string day,string time,out string message)
        {
            var m=new WeeklyManager(false);
            return m.Change("create",New(false,day,time,false),null,out message);
        }
        internal static bool Disable(out string message){var m=new WeeklyManager(false);return m.FromCli("delete",out message);}
        internal static bool RunNow(out string message){var m=new WeeklyManager(false);return m.FromCli("run",out message);}
    }
}
