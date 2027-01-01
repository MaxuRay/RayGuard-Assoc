using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GuardDesktop
{
    internal static partial class SystemInfoCollector
    {
        private static bool IsVirtualDisplay(string name)
        {
            string s = (name ?? "").ToLowerInvariant();
            string[] keys = new string[] {
                "virtual", "gameviewer", "zako", "parsec", "sunshine", "remote",
                "citrix", "vmware", "virtualbox", "hyper-v", "microsoft basic display",
                "displaylink", "spacedesk", "todesk", "rustdesk", "anydesk", "meta",
                "oculus"
            };
            foreach (string k in keys) if (s.Contains(k)) return true;
            return false;
        }

        private static string VramText(ManagementObject g)
        {
            string pnp = S(g, "PNPDeviceID");
            string name = S(g, "Name");
            ulong bytes = QueryVram(pnp, name);
            bool fromRegistry = bytes > 0;
            if (bytes == 0) bytes = U(g, "AdapterRAM");
            if (bytes == 0) return "未知";
            double gb = bytes / 1024.0 / 1024.0 / 1024.0;
            string text = gb >= 1.0 ? Math.Round(gb, 0).ToString("0") + " GB" : Size(bytes);
            if (!fromRegistry && bytes >= 4294967295UL)
                text += "（WMI 上限，实际可能更大）";
            return text;
        }

        private static ulong QueryVram(string pnp, string name)
        {
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (root == null) return 0;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        using (RegistryKey k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            object qw = k.GetValue("HardwareInformation.qwMemorySize");
                            if (qw == null) continue;
                            ulong bytes = 0;
                            try
                            {
                                if (qw is long) bytes = (ulong)(long)qw;
                                else if (qw is int) bytes = (ulong)(int)qw;
                                else bytes = Convert.ToUInt64(qw);
                            }
                            catch { continue; }
                            if (bytes == 0) continue;

                            string match = Convert.ToString(k.GetValue("MatchingDeviceId"));
                            string desc = Convert.ToString(k.GetValue("DriverDesc"));
                            bool hit = false;
                            if (!string.IsNullOrEmpty(pnp) && !string.IsNullOrEmpty(match))
                            {
                                string a = pnp.Replace(" ", "").ToUpperInvariant();
                                string b = match.Replace(" ", "").ToUpperInvariant();
                                if (a.StartsWith(b) || b.StartsWith(a) || a.Contains(b)) hit = true;
                            }
                            if (!hit && !string.IsNullOrEmpty(desc) && !string.IsNullOrEmpty(name))
                            {
                                if (desc.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                                    name.IndexOf(desc, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    desc.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) hit = true;
                            }
                            if (hit) return bytes;
                        }
                    }
                }
            }
            catch (Exception ex) { NoteFailure(ex); }
            return 0;
        }

        private static string DisplayModeText(ManagementObject g)
        {
            string desc = S(g, "VideoModeDescription");
            Match m = Regex.Match(desc, "(\\d+)\\s*[x×]\\s*(\\d+)\\s*[x×]\\s*(\\d+)");
            int rr = 0;
            int.TryParse(S(g, "CurrentRefreshRate"), out rr);
            if (m.Success)
            {
                long colors = 0;
                long.TryParse(m.Groups[3].Value, out colors);
                int bpp = 0;
                if (colors > 0) bpp = (int)Math.Round(Math.Log(colors, 2));
                string text = m.Groups[1].Value + " × " + m.Groups[2].Value;
                if (bpp > 0) text += " · " + bpp + " 位色";
                if (rr > 0) text += " · " + rr + " Hz";
                return text;
            }
            int w = 0, h = 0;
            int.TryParse(S(g, "CurrentHorizontalResolution"), out w);
            int.TryParse(S(g, "CurrentVerticalResolution"), out h);
            if (w > 0 && h > 0) return w + " × " + h + (rr > 0 ? " · " + rr + " Hz" : "");
            return "";
        }

        internal static SystemSnapshot ReadSystem()
        {
            var snap = new SystemSnapshot();
            ManagementObject os = First("Win32_OperatingSystem");
            ManagementObject cs = First("Win32_ComputerSystem");
            ManagementObject csp = First("Win32_ComputerSystemProduct");

            string manufacturer = cs == null ? "" : S(cs, "Manufacturer");
            string model = cs == null ? "" : S(cs, "Model");
            if (string.IsNullOrWhiteSpace(model) || model.Contains("System Product Name") || model.Contains("To Be Filled"))
                model = csp == null ? model : S(csp, "Name");
            string host = Environment.MachineName;
            string osName = os == null ? "" : S(os, "Caption");
            string osVersion = os == null ? "" : S(os, "Version");
            string osBuild = os == null ? "" : S(os, "BuildNumber");
            string osArch = os == null ? "" : S(os, "OSArchitecture");
            DateTime? boot = os == null ? null : Dt(os, "LastBootUpTime");
            TimeSpan uptime = boot.HasValue ? DateTime.Now - boot.Value : TimeSpan.Zero;
            ulong ramTotal = cs == null ? 0 : U(cs, "TotalPhysicalMemory");
            if (ramTotal == 0 && os != null) ramTotal = U(os, "TotalVisibleMemorySize") * 1024UL;
            snap.Manufacturer = manufacturer;
            snap.Model = model;
            snap.OsName = osName;
            snap.RamTotal = ramTotal;
            snap.Uptime = uptime;
            snap.Summary = manufacturer + " " + model + "  |  " + osName + "  |  已运行 " + Dur(uptime);
            if (snap.Summary.StartsWith(" ")) snap.Summary = snap.Summary.TrimStart();

            InfoSection sec = new InfoSection();
            sec.Name = "概览";
            sec.Lines.Add("电脑型号：" + manufacturer + " " + model);
            sec.Lines.Add("主机名：" + host);
            sec.Lines.Add("系统类型：" + (cs == null ? "未知" : S(cs, "SystemType")));
            sec.Lines.Add("当前用户：" + Environment.UserDomainName + "\\" + Environment.UserName);
            sec.Lines.Add("操作系统：" + osName + " " + osArch + "（" + osVersion + " / Build " + osBuild + "）");
            sec.Lines.Add("本次运行：" + Dur(uptime) + "（开机于 " + DateTimeText(boot) + "）");
            snap.Sections.Add(sec);
            sec = new InfoSection();
            sec.Name = "操作系统";
            if (os != null)
            {
                sec.Lines.Add("系统：" + osName);
                sec.Lines.Add("版本：" + osVersion + "  Build " + osBuild + "  " + osArch);
                sec.Lines.Add("安装日期：" + DateText(Dt(os, "InstallDate")));
                sec.Lines.Add("注册用户：" + S(os, "RegisteredUser"));
                sec.Lines.Add("系统目录：" + Environment.SystemDirectory);
            }
            else sec.Lines.Add("未读取到操作系统信息");
            snap.Sections.Add(sec);
            if (os != null)
            {
                ulong freeKb = U(os, "FreePhysicalMemory");
                ulong totalKb = U(os, "TotalVisibleMemorySize");
                snap.RamPercent = totalKb > 0 ? Math.Round((totalKb - freeKb) * 100.0 / totalKb, 1) : 0;
            }
            return snap;
        }

        internal static SystemSnapshot ReadStorage()
        {
            var snap = new SystemSnapshot();
            string sysDrive = Path.GetPathRoot(Environment.SystemDirectory);
            string sysFree = "未知";
            ulong diskTotal = 0, diskFree = 0;
            try
            {
                DriveInfo di = new DriveInfo(sysDrive);
                if (di.IsReady)
                {
                    diskTotal = (ulong)di.TotalSize;
                    diskFree = (ulong)di.AvailableFreeSpace;
                    sysFree = Math.Round(diskFree / 1024.0 / 1024.0 / 1024.0, 1) + " GB 可用 / " + Math.Round(diskTotal / 1024.0 / 1024.0 / 1024.0, 1) + " GB";
                }
            }
            catch (Exception ex) { NoteFailure(ex); }
            snap.DiskTotal = diskTotal;
            snap.DiskFree = diskFree;
            snap.DiskPercent = diskTotal == 0 ? 0 : Math.Round((diskTotal - diskFree) * 100.0 / diskTotal, 1);
            InfoSection sec = new InfoSection();
            sec.Lines.Add("系统盘：" + sysDrive + "  " + sysFree);
            sec.Name = "存储";
            List<ManagementObject> disks = All("Win32_DiskDrive");
            if (disks.Count == 0) sec.Lines.Add("未读取到物理磁盘");
            foreach (ManagementObject d in disks)
            {
                sec.Lines.Add("磁盘 " + S(d, "Index") + "：" + S(d, "Model"));
                sec.Lines.Add("  容量 " + Size(U(d, "Size")) + "，接口 " + S(d, "InterfaceType") +
                    "，介质 " + S(d, "MediaType") + "，分区 " + S(d, "Partitions"));
                sec.Lines.Add("  序列号 " + S(d, "SerialNumber") + "，状态 " + S(d, "Status"));
            }
            try
            {
                ManagementScope scope = new ManagementScope("\\\\.\\root\\Microsoft\\Windows\\Storage");
                scope.Connect();
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk")))
                {
                    foreach (ManagementObject d in se.Get())
                    {
                        int mt = 0;
                        try { mt = Convert.ToInt32(d["MediaType"]); } catch (Exception ex) { NoteFailure(ex); }
                        sec.Lines.Add("物理盘 " + S(d, "DeviceId") + "：" + S(d, "FriendlyName") +
                            "  " + MediaText(mt) + "  健康 " + S(d, "HealthStatus") +
                            "  状态 " + S(d, "OperationalStatus"));
                    }
                }
            }
            catch (Exception ex) { NoteFailure(ex); }
            sec.Lines.Add("");
            sec.Lines.Add("逻辑分区：");
            foreach (ManagementObject v in All("Win32_LogicalDisk"))
            {
                if (S(v, "DriveType") != "3") continue;
                ulong total = U(v, "Size");
                ulong free = U(v, "FreeSpace");
                sec.Lines.Add("  " + S(v, "DeviceID") + "  " + S(v, "VolumeName") + "  " + S(v, "FileSystem") +
                    "  " + Math.Round(free / 1024.0 / 1024.0 / 1024.0, 1) + " / " + Math.Round(total / 1024.0 / 1024.0 / 1024.0, 1) + " GB 可用");
            }
            snap.Sections.Add(sec);
            return snap;
        }

        internal static SystemSnapshot ReadCompute()
        {
            var snap = new SystemSnapshot();
            InfoSection sec = new InfoSection();
            sec.Name = "处理器";
            List<ManagementObject> cpus = All("Win32_Processor");
            if (cpus.Count == 0) sec.Lines.Add("未读取到处理器信息");
            foreach (ManagementObject cpu in cpus)
            {
                sec.Lines.Add("型号：" + S(cpu, "Name"));
                sec.Lines.Add("核心 / 线程：" + S(cpu, "NumberOfCores") + " / " + S(cpu, "NumberOfLogicalProcessors"));
                sec.Lines.Add("主频 / 最大：" + S(cpu, "CurrentClockSpeed") + " / " + S(cpu, "MaxClockSpeed") + " MHz");
                sec.Lines.Add("插槽：" + S(cpu, "SocketDesignation") + "    架构：" + S(cpu, "Architecture"));
                sec.Lines.Add("缓存：L2 " + S(cpu, "L2CacheSize") + " KB，L3 " + S(cpu, "L3CacheSize") + " KB");
                sec.Lines.Add("当前负载：" + S(cpu, "LoadPercentage") + "%");
                sec.Lines.Add("");
            }
            snap.Sections.Add(sec);
            int totalLoad = 0, totalLoadCount = 0;
            foreach (ManagementObject cpu in cpus)
            {
                int lv;
                if (int.TryParse(S(cpu, "LoadPercentage"), out lv)) { totalLoad += lv; totalLoadCount++; }
            }
            snap.CpuLoad = totalLoadCount > 0 ? totalLoad / totalLoadCount : 0;
            return snap;
        }

        internal static SystemSnapshot ReadMemory()
        {
            var snap = new SystemSnapshot();
            InfoSection sec = new InfoSection();
            sec.Name = "内存";
            List<ManagementObject> mems = All("Win32_PhysicalMemory");
            ulong ramTotal = 0; foreach (ManagementObject stick in mems) ramTotal += U(stick,"Capacity");
            sec.Lines.Add("物理内存：" + Size(ramTotal));
            int slots = mems.Count;
            sec.Lines.Add("已安装内存条：" + slots + " 条");
            foreach (ManagementObject m in mems)
            {
                ulong cap = U(m, "Capacity");
                sec.Lines.Add("[" + S(m, "DeviceLocator") + "] " + Size(cap) +
                    "，频率 " + S(m, "Speed") + " MHz，厂商 " + S(m, "Manufacturer") +
                    "，型号 " + S(m, "PartNumber"));
            }
            snap.Sections.Add(sec);
            return snap;
        }

        internal static SystemSnapshot ReadDisplay()
        {
            var snap = new SystemSnapshot();
            InfoSection sec = new InfoSection();
            sec.Name = "显卡";
            List<ManagementObject> gpus = All("Win32_VideoController");
            List<string> virtualGpus = new List<string>();
            int realGpus = 0;
            foreach (ManagementObject g in gpus)
            {
                string gpuName = S(g, "Name");
                if (string.IsNullOrEmpty(gpuName)) continue;
                if (IsVirtualDisplay(gpuName))
                {
                    virtualGpus.Add(gpuName);
                    continue;
                }
                realGpus++;
                sec.Lines.Add("显卡：" + gpuName);
                string vram = VramText(g);
                sec.Lines.Add("显存：" + vram + "    驱动：" + S(g, "DriverVersion"));
                string mode = DisplayModeText(g);
                string status = S(g, "Status");
                if (!string.IsNullOrEmpty(mode))
                    sec.Lines.Add("显示：" + mode + (string.IsNullOrEmpty(status) ? "" : "    状态：" + status));
                else if (!string.IsNullOrEmpty(status))
                    sec.Lines.Add("状态：" + status);
                sec.Lines.Add("");
            }
            if (realGpus == 0 && gpus.Count > 0)
            {
                foreach (ManagementObject g in gpus)
                {
                    string gpuName = S(g, "Name");
                    if (string.IsNullOrEmpty(gpuName)) continue;
                    sec.Lines.Add("显卡：" + gpuName + "（虚拟显示适配器）");
                    sec.Lines.Add("驱动：" + S(g, "DriverVersion"));
                    sec.Lines.Add("");
                }
            }
            if (virtualGpus.Count > 0)
                sec.Lines.Add("已隐藏 " + virtualGpus.Count + " 个虚拟显示适配器：" + string.Join("、", virtualGpus.ToArray()));
            if (gpus.Count == 0) sec.Lines.Add("未读取到显卡信息");
            snap.Sections.Add(sec);
            foreach (ManagementObject g in gpus)
            {
                int rr;
                if (int.TryParse(S(g, "CurrentRefreshRate"), out rr) && rr > 0)
                {
                    snap.RefreshRate = rr;
                    snap.Resolution = S(g, "CurrentHorizontalResolution") + " × " + S(g, "CurrentVerticalResolution");
                    break;
                }
            }
            return snap;
        }

        internal static SystemSnapshot ReadInterfaces()
        {
            var snap = new SystemSnapshot();
            ManagementObject csp = First("Win32_ComputerSystemProduct");
            InfoSection sec = new InfoSection();
            sec.Name = "主板与 BIOS";
            ManagementObject board = First("Win32_BaseBoard");
            ManagementObject bios = First("Win32_BIOS");
            if (board != null)
            {
                sec.Lines.Add("主板厂商：" + S(board, "Manufacturer"));
                sec.Lines.Add("主板型号：" + S(board, "Product"));
                sec.Lines.Add("主板版本：" + S(board, "Version"));
                sec.Lines.Add("主板序列号：" + S(board, "SerialNumber"));
            }
            if (bios != null)
            {
                sec.Lines.Add("BIOS 厂商：" + S(bios, "Manufacturer"));
                sec.Lines.Add("BIOS 版本：" + S(bios, "SMBIOSBIOSVersion") + " / " + S(bios, "Version"));
                sec.Lines.Add("BIOS 日期：" + DateText(Dt(bios, "ReleaseDate")));
                sec.Lines.Add("BIOS 序列号：" + S(bios, "SerialNumber"));
            }
            if (csp != null) sec.Lines.Add("系统 UUID：" + S(csp, "UUID"));
            snap.Sections.Add(sec);
            sec = new InfoSection();
            sec.Name = "出厂信息";
            string biosDate = bios == null ? "未知" : DateText(Dt(bios, "ReleaseDate"));
            sec.Lines.Add("BIOS 日期（出厂参考）：" + biosDate);
            sec.Lines.Add("说明：Windows 无法直接读取精确出厂日期；");
            sec.Lines.Add("以上 BIOS 日期是最接近的参考值，精确日期需按序列号向厂商查询。");
            if (bios != null) sec.Lines.Add("设备序列号：" + S(bios, "SerialNumber"));
            snap.Sections.Add(sec);
            return snap;
        }

        internal static SystemSnapshot ReadNetwork()
        {
            var snap = new SystemSnapshot();
            InfoSection sec = new InfoSection();
            sec.Name = "网络";
            List<ManagementObject> nics = All("Win32_NetworkAdapterConfiguration");
            bool anyNic = false;
            foreach (ManagementObject n in nics)
            {
                if (S(n, "IPEnabled") != "True") continue;
                anyNic = true;
                sec.Lines.Add("网卡：" + S(n, "Description"));
                sec.Lines.Add("  MAC：" + S(n, "MACAddress") + "    DHCP：" + S(n, "DHCPEnabled"));
                sec.Lines.Add("  IP：" + Arr(n, "IPAddress") + "    网关：" + Arr(n, "DefaultIPGateway"));
                sec.Lines.Add("  DNS：" + Arr(n, "DNSServerSearchOrder"));
                sec.Lines.Add("");
            }
            if (!anyNic) sec.Lines.Add("未读取到已启用的网络适配器");
            snap.Sections.Add(sec);
            string gateway = "";
            foreach (ManagementObject n in nics)
            {
                if (S(n, "IPEnabled") != "True") continue;
                try
                {
                    string[] gw = n["DefaultIPGateway"] as string[];
                    if (gw != null && gw.Length > 0) { gateway = gw[0]; break; }
                }
                catch (Exception ex) { NoteFailure(ex); }
            }
            bool latencyDone = false;
            try
            {
                Ping ping = new Ping();
                long sum = 0;
                int okCount = 0;
                for (int i = 0; i < 2; i++)
                {
                    PingReply reply = ping.Send("223.5.5.5", 1200);
                    if (reply != null && reply.Status == IPStatus.Success) { sum += reply.RoundtripTime; okCount++; }
                }
                if (okCount > 0)
                {
                    snap.NetworkLatency = "外网 223.5.5.5 · " + (sum / okCount) + " ms";
                    latencyDone = true;
                }
            }
            catch (Exception ex) { NoteFailure(ex); }
            if (!latencyDone && !string.IsNullOrEmpty(gateway))
            {
                try
                {
                    Ping ping = new Ping();
                    long sum = 0;
                    int okCount = 0;
                    for (int i = 0; i < 2; i++)
                    {
                        PingReply reply = ping.Send(gateway, 1200);
                        if (reply != null && reply.Status == IPStatus.Success) { sum += reply.RoundtripTime; okCount++; }
                    }
                    snap.NetworkLatency = okCount > 0
                        ? "网关 " + gateway + " · " + (sum / okCount) + " ms"
                        : "网关 " + gateway + " · 超时";
                }
                catch { snap.NetworkLatency = "网关 " + gateway + " · 不可用"; }
            }
            else if (!latencyDone) snap.NetworkLatency = "无网络";
            return snap;
        }

        internal static SystemSnapshot ReadAccount()
        {
            var snap = new SystemSnapshot();
            InfoSection sec = new InfoSection();
            sec.Name = "账号";
            sec.Lines.Add("Windows 用户：" + Environment.UserDomainName + "\\" + Environment.UserName);
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                sec.Lines.Add("SID：" + (id == null ? "未知" : id.User.Value));
            }
            catch (Exception ex) { NoteFailure(ex); }
            string msAccounts = "";
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    "Software\\Microsoft\\IdentityCRL\\UserExtendedProperties"))
                {
                    if (k != null)
                    {
                        List<string> names = new List<string>();
                        foreach (string name in k.GetSubKeyNames())
                            if (name.IndexOf('@') > 0) names.Add(name);
                        if (names.Count > 0) msAccounts = string.Join("、", names.ToArray());
                    }
                }
            }
            catch (Exception ex) { NoteFailure(ex); }
            if (string.IsNullOrEmpty(msAccounts))
                sec.Lines.Add("微软账号：未检测到（可能为本地账户）");
            else
                sec.Lines.Add("微软账号（已关联）：" + msAccounts);
            sec.Lines.Add("说明：同一台电脑可能关联多个微软账号，以上为当前用户注册表检测结果。");
            snap.Sections.Add(sec);
            return snap;
        }

        internal static SystemSnapshot ReadPower()
        {
            var snap = new SystemSnapshot();
            InfoSection sec = new InfoSection();
            sec.Name = "运行现状";
            try { sec.Lines.Add("当前进程数：" + Process.GetProcesses().Length); } catch (Exception ex) { NoteFailure(ex); }
            ManagementObject battery = First("Win32_Battery");
            if (battery != null)
            {
                int st = 0;
                try { st = Convert.ToInt32(battery["BatteryStatus"]); } catch (Exception ex) { NoteFailure(ex); }
                sec.Lines.Add("电池：" + S(battery, "EstimatedChargeRemaining") + "% " + BatteryText(st));
            }
            else sec.Lines.Add("电池：无（台式机或未检测到电池）");
            snap.Sections.Add(sec);
            try
            {
                ManagementObject th = FirstInNamespace("root\\WMI", "MSAcpi_ThermalZoneTemperature");
                if (th != null)
                {
                    double kelvin = U(th, "CurrentTemperature") / 10.0;
                    double c = kelvin - 273.15;
                    string state = c <= 35 ? "清凉" : c <= 45 ? "正常" : c <= 60 ? "偏热" : "过热";
                    snap.Thermal = c.ToString("0.0") + " °C · " + state;
                }
                else snap.Thermal = "不可用";
            }
            catch (Exception ex) { NoteFailure(ex); snap.Thermal = "不可用"; }

            if (battery != null)
            {
                int st = 0;
                try { st = Convert.ToInt32(battery["BatteryStatus"]); } catch (Exception ex) { NoteFailure(ex); }
                snap.Battery = S(battery, "EstimatedChargeRemaining") + "% · " + BatteryText(st);
                try
                {
                    ManagementObject full = FirstInNamespace("root\\WMI", "BatteryFullChargedCapacity");
                    if (full != null)
                    {
                        ulong cap = U(full, "FullChargedCapacity");
                        if (cap > 0) snap.BatteryCap = "容量 " + Math.Round(cap / 1000.0, 1) + " Wh";
                    }
                }
                catch (Exception ex) { NoteFailure(ex); }
            }
            else snap.Battery = "无电池（台式机）";
            return snap;
        }

        internal static SystemSnapshot ReadRuntime()
        {
            var snap = new SystemSnapshot();
            TimeSpan totalRuntime;
            if (DateTime.Now - runtimeCachedAt < TimeSpan.FromMinutes(5)) totalRuntime = runtimeCached;
            else
            {
                totalRuntime = TotalRuntimeFromEvents();
                runtimeCached = totalRuntime;
                runtimeCachedAt = DateTime.Now;
            }
            snap.TotalUptime = totalRuntime;
            InfoSection sec = new InfoSection { Name = "运行时长" };
            sec.Lines.Add(totalRuntime > TimeSpan.Zero ? "事件日志累计 " + Dur(totalRuntime) : "事件日志未提供可用记录");
            snap.Sections.Add(sec);
            return snap;
        }

    }
}
