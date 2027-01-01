using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Threading;

namespace GuardDesktop
{
    internal static partial class SystemInfoCollector
    {
        [ThreadStatic] private static CancellationToken cancellation;
        internal static void CheckCancelled() { cancellation.ThrowIfCancellationRequested(); }
        internal static void NoteFailure(Exception ex)
        {
            CheckCancelled();
            if (ex is UnauthorizedAccessException || ex is System.Security.SecurityException ||
                ex.HResult == unchecked((int)0x80070005) ||
                (ex is ManagementException && ((ManagementException)ex).ErrorCode == ManagementStatus.AccessDenied))
                throw new UnauthorizedAccessException("权限不足", ex);
        }
        internal static SystemSnapshot Read(Func<SystemSnapshot> reader,CancellationToken token)
        {
            cancellation = token;
            try { CheckCancelled(); var result=reader(); CheckCancelled(); return result; }
            finally { cancellation=CancellationToken.None; }
        }
    }

    // One scheduler per window. Reads never call a Control. Even a non-cooperative
    // provider retains its slot until it actually exits, across refreshes.
    internal sealed class InfoSources : IDisposable
    {
        internal sealed class Source
        {
            internal readonly string Name;
            internal readonly Func<SystemSnapshot> Read;
            internal readonly Action<SystemSnapshot,SystemSnapshot> Copy;
            internal Job Active;
            internal SystemSnapshot Cached;
            internal string Status;
            internal bool Pending;
            internal Source(string name,Func<SystemSnapshot> read,Action<SystemSnapshot,SystemSnapshot> copy)
            { Name=name; Read=read; Copy=copy; }
        }
        internal sealed class Job
        {
            internal readonly CancellationTokenSource Stop=new CancellationTokenSource();
            internal readonly Stopwatch Clock=Stopwatch.StartNew();
            internal int Generation;
        }
        private readonly Source[] sources;
        private readonly object sync=new object();
        private readonly int timeout;
        private int generation, active;
        private bool disposed, dirty;
        private Stopwatch age;
        internal InfoSources(Source[] custom,int timeoutMs){sources=custom;timeout=timeoutMs;}
        internal InfoSources():this(new Source[]{
            new Source("系统",SystemInfoCollector.ReadSystem,delegate(SystemSnapshot s,SystemSnapshot p){
                s.OsName=p.OsName;s.Model=p.Model;s.Manufacturer=p.Manufacturer;s.Summary=p.Summary;
                s.RamTotal=p.RamTotal;s.RamPercent=p.RamPercent;s.Uptime=p.Uptime;s.MemoryTime=p.Collected;}),
            new Source("处理器",SystemInfoCollector.ReadCompute,delegate(SystemSnapshot s,SystemSnapshot p){s.CpuLoad=p.CpuLoad;s.CpuTime=p.Collected;}),
            new Source("存储",SystemInfoCollector.ReadStorage,delegate(SystemSnapshot s,SystemSnapshot p){
                s.DiskTotal=p.DiskTotal;s.DiskFree=p.DiskFree;s.DiskPercent=p.DiskPercent;s.DiskTime=p.Collected;}),
            new Source("内存",SystemInfoCollector.ReadMemory,null),
            new Source("显示",SystemInfoCollector.ReadDisplay,delegate(SystemSnapshot s,SystemSnapshot p){s.Resolution=p.Resolution;s.RefreshRate=p.RefreshRate;}),
            new Source("主板接口",SystemInfoCollector.ReadInterfaces,null),
            new Source("账户",SystemInfoCollector.ReadAccount,null),
            new Source("电源与温度",SystemInfoCollector.ReadPower,delegate(SystemSnapshot s,SystemSnapshot p){s.Thermal=p.Thermal;s.Battery=p.Battery;s.BatteryCap=p.BatteryCap;}),
            new Source("网络",SystemInfoCollector.ReadNetwork,delegate(SystemSnapshot s,SystemSnapshot p){s.NetworkLatency=p.NetworkLatency;}),
            new Source("事件日志",SystemInfoCollector.ReadRuntime,delegate(SystemSnapshot s,SystemSnapshot p){s.TotalUptime=p.TotalUptime;s.RuntimeTime=p.Collected;})
        },5500){}
        internal void Refresh()
        {
            lock(sync)
            {
                if(disposed)return;
                generation++;age=Stopwatch.StartNew();
                foreach(var s in sources){
                    if(s.Active!=null)s.Active.Stop.Cancel();
                    s.Pending=true;s.Status="等待";
                }
                dirty=true;Pump();
            }
        }
        private void Pump()
        {
            if(disposed)return;
            foreach(var s in sources){
                if(active>=3)break;
                if(!s.Pending||s.Active!=null)continue;
                var job=new Job{Generation=generation};
                s.Active=job;s.Status="采集中";active++;
                Start(s,job);
            }
        }
        private void Start(Source source,Job job)
        {
            ThreadPool.QueueUserWorkItem(delegate{
                SystemSnapshot value=null;
                string error=null;
                try {value=SystemInfoCollector.Read(source.Read,job.Stop.Token);}
                catch(UnauthorizedAccessException){error="权限不足";}
                catch(OperationCanceledException){error="已取消";}
                catch(Exception ex){error=ex is TimeoutException?"超时":"读取失败";}
                lock(sync){
                    active--;source.Active=null;
                    if(!disposed && generation==job.Generation && source.Pending){
                        if(job.Clock.ElapsedMilliseconds>=timeout){error="超时";value=null;}
                        if(value!=null){value.Collected=DateTime.Now;source.Cached=value;}
                        source.Status=(error??(value==null?"未返回":"可读取"))+" · "+job.Clock.ElapsedMilliseconds+" ms";
                        source.Pending=false;dirty=true;
                    }
                    job.Stop.Dispose();
                    Pump();
                }
            });
        }
        internal bool Poll(out SystemSnapshot value,out bool done)
        {
            lock(sync){
                value=null;done=true;
                if(disposed||age==null)return false;
                foreach(var s in sources){
                    if(!s.Pending)continue;
                    var j=s.Active;
                    if(j!=null&&j.Generation==generation){
                        if(j.Clock.ElapsedMilliseconds<timeout)continue;
                        j.Stop.Cancel();s.Status="超时 · "+j.Clock.ElapsedMilliseconds+" ms";
                    }else{
                        if(age.ElapsedMilliseconds<timeout*2)continue;
                        s.Status="等待超时 · "+age.ElapsedMilliseconds+" ms";
                    }
                    s.Pending=false;dirty=true;
                }
                int waiting=0,failed=0;
                foreach(var s in sources){if(s.Pending)waiting++;else if(!s.Status.StartsWith("可读取"))failed++;}
                done=waiting==0;
                if(!dirty)return false;
                dirty=false;
                value=new SystemSnapshot{Collected=DateTime.Now,Model=Environment.MachineName,OsName="系统待核对",Summary="分项采集"};
                var detail=new InfoSection{Name="采集状态与权限"};
                foreach(var s in sources){
                    var p=s.Cached;
                    string stamp=p==null?"":(s.Status.StartsWith("可读取")?" · ":" · 上次 ")+p.Collected.ToString("MM-dd HH:mm:ss");
                    var sample=new InfoSample(p==null?DateTime.MinValue:p.Collected,s.Status);
                    value.Samples[s.Name]=sample;
                    detail.Lines.Add(s.Name+" · "+sample.Description);
                    if(p==null)continue;
                    if(s.Copy!=null)s.Copy(value,p);
                    foreach(var part in p.Sections){
                        var card=new InfoSection{Name=part.Name,Lines=new List<string>(part.Lines)};
                        if(!s.Status.StartsWith("可读取"))card.Lines.Insert(0,s.Status+stamp);
                        value.Sections.Add(card);
                    }
                }
                value.Sections.Add(detail);
                value.Status=(done?"已结束":"待采集 "+waiting)+" · 异常 "+failed;
                return true;
            }
        }
        public void Dispose()
        {
            lock(sync){
                disposed=true;generation++;
                foreach(var s in sources)if(s.Active!=null)s.Active.Stop.Cancel();
            }
        }
    }
}
