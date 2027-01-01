using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;

namespace GuardDesktop
{
    public class DeviceRecord
    {
        public string Key;
        public string Interface;
        public string Type;
        public string Model;
        public string Manufacturer;
        public string DeviceId;
        public string Status;
        public DateTime FirstSeen;
        public DateTime LastSeen;
        public int SeenCount;
        public long TotalSeconds;
        public bool Present;

        public string StateText { get { return Present ? "已连接" : "历史"; } }
        public string FirstText { get { return FirstSeen == DateTime.MinValue ? "--" : FirstSeen.ToString("yyyy-MM-dd HH:mm"); } }
        public string LastText { get { return LastSeen == DateTime.MinValue ? "--" : LastSeen.ToString("yyyy-MM-dd HH:mm"); } }
        public string TotalText
        {
            get
            {
                long s = TotalSeconds;
                if (s < 60) return s + " 秒";
                if (s < 3600) return (s / 60) + " 分钟";
                if (s < 86400) return (s / 3600) + " 小时 " + ((s % 3600) / 60) + " 分";
                return (s / 86400) + " 天 " + ((s % 86400) / 3600) + " 小时";
            }
        }
    }

    public class DeviceScanResult
    {
        public List<DeviceRecord> Devices = new List<DeviceRecord>();
        public int CurrentCount;
        public int HistoryCount;
        public DateTime ScanTime;
    }

    internal static class DeviceCollector
    {
        public const int HistoryRetentionDays = 60;

        private static string HistoryPath
        {
            get
            {
                string dir = Standalone.Home;
                string path = Path.Combine(dir, "devices.tsv");
                return path;
            }
        }

        private static string S(ManagementObject o, string prop)
        {
            try
            {
                object v = o[prop];
                if (v == null) return "";
                if (v is string[]) return string.Join("，", (string[])v);
                return v.ToString().Trim();
            }
            catch { return ""; }
        }

        private static string ArrayText(ManagementObject o, string prop)
        {
            try
            {
                object v = o[prop];
                if (v == null) return "";
                ushort[] u = v as ushort[];
                if (u != null)
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (ushort x in u) if (x > 0) sb.Append((char)x);
                    return sb.ToString().Trim();
                }
                byte[] b = v as byte[];
                if (b != null)
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (byte x in b) if (x > 0) sb.Append((char)x);
                    return sb.ToString().Trim();
                }
                string[] a = v as string[];
                if (a != null) return string.Join("，", a).Trim();
                return v.ToString().Trim();
            }
            catch { return ""; }
        }

        private static bool IsStorage(string id, string cls, string service, string name)
        {
            string all = (id + " " + cls + " " + service + " " + name).ToUpperInvariant();
            if (cls == "DiskDrive" || cls == "Volume" || cls == "StorageVolume" ||
                cls == "SCSIAdapter" || cls == "HDC" || cls == "WPD")
                return true;
            if (id.StartsWith("USBSTOR\\", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("STORAGE\\", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("WPD\\", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("SWD\\WPDBUSENUM", StringComparison.OrdinalIgnoreCase))
                return true;
            string svc = service.ToLowerInvariant();
            if (svc == "disk" || svc == "usbstor" || svc == "storport" || svc == "stornvme" ||
                svc == "nvme" || svc == "volmgr" || svc == "partmgr" || svc == "wpdfs" || svc == "spaceport")
                return true;
            if (all.Contains("MASS STORAGE") || all.Contains("DISK DRIVE") ||
                all.Contains("STORAGE DEVICE") || all.Contains("磁盘驱动器") ||
                all.Contains("存储设备") || all.Contains("虚拟磁盘"))
                return true;
            return false;
        }

        private static string Classify(string id, string cls, string name)
        {
            string uid = id.ToUpperInvariant();
            string cn = cls.ToUpperInvariant();
            string nm = name.ToUpperInvariant();

            if (uid.StartsWith("USB\\"))
            {
                if (cn == "USB" || nm.Contains("ROOT HUB") || nm.Contains("HOST CONTROLLER") ||
                    nm.Contains("GENERIC USB HUB"))
                    return null;
                return "USB";
            }
            if (uid.StartsWith("BTHENUM\\") || uid.StartsWith("BTH\\") || cn == "BLUETOOTH")
                return "蓝牙";
            if (uid.StartsWith("HID\\") || cn == "HIDCLASS" || cn == "KEYBOARD" || cn == "MOUSE")
                return "HID / 输入";
            if (uid.StartsWith("DISPLAY\\") || cn == "MONITOR" || cn == "DISPLAY")
                return "显示";
            if (uid.StartsWith("HDAUDIO\\") || cn == "AUDIOENDPOINT" || cn == "MEDIA")
                return "音频";
            if (uid.StartsWith("PCI\\"))
            {
                if (cn == "NET") return "网络";
                if (cn == "DISPLAY") return "显示";
                if (cn == "MEDIA" || cn == "AUDIOENDPOINT") return "音频";
                if (cn == "CAMERA" || cn == "IMAGE") return "摄像头";
                if (cn == "BLUETOOTH") return "蓝牙";
                return null;
            }
            if (cn == "NET") return "网络";
            if (cn == "CAMERA" || cn == "IMAGE") return "摄像头";
            if (cn == "PRINTER") return "打印/扫描";
            if (cn == "PORTS") return "串口/并口";
            if (cn == "SMARTCARDREADER") return "读卡器";
            if (cn == "BIOMETRIC") return "生物识别";
            if (cn == "XBOXCOMPOSITE") return "游戏手柄";
            return null;
        }

        private static bool IsNoise(string iface, string id, string cls, string name)
        {
            string n = name.ToUpperInvariant();
            string i = id.ToUpperInvariant();
            if (iface == "蓝牙")
            {
                if (i.Contains("{") || i.StartsWith("BTH\\MS_")) return true;
                string[] bad = { "服务", "SERVICE", "枚举器", "ENUMERATOR", "AVRCP", "HANDS-FREE",
                    "A2DP", "SNK", "RFCOMM", "传输", "电话簿", "对象推送", "通用访问", "通用属性",
                    "扫描参数", "设备信息", "外围设备", "HEADSET GATEWAY", "SMS", "GAIA", "AIROHA",
                    "BRMANAGER", "BTFASTPAIR", "NEARBT", "LEGACYCTRL", "BTNOTIFY" };
                foreach (string b in bad) if (n.Contains(b)) return true;
                return false;
            }
            if (iface == "HID / 输入")
            {
                string[] bad = { "HID-COMPLIANT", "符合 HID 标准", "I2C HID", "MICROSOFT INPUT",
                    "USB 输入设备", "USB INPUT DEVICE", "虚拟 HID", "VHF", "VKMHID", "ZAKO",
                    "FIRMWARE", "HID KEYBOARD DEVICE", "HID 设备" };
                foreach (string b in bad) if (n.Contains(b)) return true;
                return false;
            }
            if (iface == "音频")
            {
                if (cls != "AudioEndpoint") return true;
                return n.Contains("STEAM") || n.Contains("TODESK") || n.Contains("VIRTUAL") || n.Contains("虚拟");
            }
            if (iface == "显示")
            {
                if (cls != "Monitor") return true;
                return n.Contains("VIRTUAL") || n.Contains("GAMEVIEWER") || n.Contains("ZAKO");
            }
            if (iface == "网络")
            {
                return n.Contains("KERNEL DEBUG") || n.Contains("VIRTUAL") || n.Contains("LOOPBACK") ||
                    n.Contains("BLUETOOTH DEVICE (PERSONAL AREA NETWORK)") || n.Contains("TAP");
            }
            if (iface == "USB")
            {
                return n.Contains("USB 输入设备") || n.Contains("USB INPUT DEVICE") || n.Contains("COMPOSITE") ||
                    n.Contains("ROOT HUB") || n.Contains("HOST CONTROLLER") || n.Contains("GENERIC USB HUB") ||
                    n.Contains("DFU") || n.Contains("FIRMWARE");
            }
            if (iface == "生物识别") return true;
            return false;
        }
        private static string TypeName(string cls, string interfaceName)
        {
            switch (cls.ToUpperInvariant())
            {
                case "HIDCLASS": return "HID 设备";
                case "KEYBOARD": return "键盘";
                case "MOUSE": return "鼠标";
                case "NET": return "网络适配器";
                case "BLUETOOTH": return "蓝牙设备";
                case "MONITOR":
                case "DISPLAY": return "显示器";
                case "AUDIOENDPOINT": return "音频端点";
                case "MEDIA": return "音频/媒体";
                case "CAMERA": return "摄像头";
                case "IMAGE": return "图像设备";
                case "PRINTER": return "打印机/扫描仪";
                case "PORTS": return "串口/并口";
                case "SMARTCARDREADER": return "读卡器";
                case "BIOMETRIC": return "生物识别";
                case "XBOXCOMPOSITE": return "游戏手柄";
                case "USB": return "USB 设备";
                default: return string.IsNullOrEmpty(cls) ? interfaceName + " 设备" : cls;
            }
        }

        private static Dictionary<string, string[]> LoadMonitors()
        {
            Dictionary<string, string[]> map = new Dictionary<string, string[]>();
            try
            {
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(
                    "root\\WMI", "SELECT InstanceName, ManufacturerName, UserFriendlyName, SerialNumberID FROM WmiMonitorID"))
                {
                    foreach (ManagementObject o in se.Get())
                    {
                        string inst = S(o, "InstanceName");
                        if (string.IsNullOrEmpty(inst)) continue;
                        string man = ArrayText(o, "ManufacturerName");
                        string model = ArrayText(o, "UserFriendlyName");
                        map[inst.ToUpperInvariant()] = new string[] { man, model };
                    }
                }
            }
            catch { }
            return map;
        }

        private static string FindMonitor(Dictionary<string, string[]> map, string id, out string man)
        {
            man = "";
            if (map.Count == 0 || string.IsNullOrEmpty(id)) return "";
            string uid = id.ToUpperInvariant();
            foreach (KeyValuePair<string, string[]> kv in map)
            {
                if (uid == kv.Key || uid.StartsWith(kv.Key) || kv.Key.StartsWith(uid))
                {
                    man = kv.Value[0];
                    return kv.Value[1];
                }
            }
            return "";
        }

        private static List<DeviceRecord> ReadCurrent()
        {
            List<DeviceRecord> list = new List<DeviceRecord>();
            Dictionary<string, string[]> monitors = LoadMonitors();
            Dictionary<string, DeviceRecord> unique = new Dictionary<string, DeviceRecord>();

            try
            {
                using (ManagementObjectSearcher se = new ManagementObjectSearcher(
                    "root\\CIMV2", "SELECT Name, Manufacturer, PNPClass, PNPDeviceID, Service, Status FROM Win32_PnPEntity"))
                {
                    foreach (ManagementObject o in se.Get())
                    {
                        string id = S(o, "PNPDeviceID");
                        string cls = S(o, "PNPClass");
                        string service = S(o, "Service");
                        string name = S(o, "Name");
                        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) continue;
                        if (IsStorage(id, cls, service, name)) continue;
                        string iface = Classify(id, cls, name);
                        if (iface == null) continue;
                        if (IsNoise(iface, id, cls, name)) continue;

                        string manufacturer = S(o, "Manufacturer");
                        if (iface == "显示")
                        {
                            string monMan;
                            string monModel = FindMonitor(monitors, id, out monMan);
                            if (!string.IsNullOrEmpty(monModel)) name = monModel;
                            if (!string.IsNullOrEmpty(monMan)) manufacturer = monMan;
                        }
                        if (string.IsNullOrEmpty(manufacturer)) manufacturer = "未知";

                        DeviceRecord rec = new DeviceRecord();
                        rec.Interface = iface;
                        rec.Type = iface == "蓝牙" ? "蓝牙设备" : TypeName(cls, iface);
                        rec.Model = name;
                        rec.Manufacturer = manufacturer;
                        rec.DeviceId = id;
                        rec.Status = S(o, "Status");
                        rec.Key = iface == "蓝牙" ? ("蓝牙|蓝牙设备|" + name) : (iface + "|" + rec.Type + "|" + manufacturer + "|" + name);
                        if (!unique.ContainsKey(rec.Key)) unique[rec.Key] = rec;
                    }
                }
            }
            catch { }

            foreach (DeviceRecord rec in unique.Values) list.Add(rec);
            list.Sort(delegate(DeviceRecord a, DeviceRecord b)
            {
                int c = string.Compare(a.Interface, b.Interface, StringComparison.Ordinal);
                if (c != 0) return c;
                c = string.Compare(a.Type, b.Type, StringComparison.Ordinal);
                if (c != 0) return c;
                return string.Compare(a.Model, b.Model, StringComparison.Ordinal);
            });
            return list;
        }

        private static Dictionary<string, DeviceRecord> LoadHistory()
        {
            Dictionary<string, DeviceRecord> map = new Dictionary<string, DeviceRecord>();
            try
            {
                string path = HistoryPath;
                if (!File.Exists(path)) return map;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    if (string.IsNullOrEmpty(line)) continue;
                    string[] p = line.Split(new char[] { '|' }, 9);
                    if (p.Length < 8) continue;
                    DeviceRecord rec = new DeviceRecord();
                    rec.Interface = p[0];
                    rec.Type = p[1];
                    rec.Model = p[2];
                    rec.Manufacturer = p[3];
                    rec.DeviceId = p[4];
                    DateTime first, last;
                    DateTime.TryParseExact(p[5], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out first);
                    DateTime.TryParseExact(p[6], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out last);
                    rec.FirstSeen = first;
                    rec.LastSeen = last;
                    int count;
                    int.TryParse(p[7], out count);
                    rec.SeenCount = count;
                    long total;
                    if (p.Length >= 9) long.TryParse(p[8], out total); else total = 0;
                    rec.TotalSeconds = total;
                    rec.Present = false;
                    rec.Key = rec.Interface == "蓝牙" ? ("蓝牙|蓝牙设备|" + rec.Model) : (rec.Interface + "|" + rec.Type + "|" + rec.Manufacturer + "|" + rec.Model);
                    map[rec.Key] = rec;
                }
            }
            catch { }
            return map;
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("|", "/").Replace("\r", " ").Replace("\n", " ");
        }

        private static void SaveHistory(Dictionary<string, DeviceRecord> map)
        {
            try
            {
                string path = HistoryPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                List<DeviceRecord> list = new List<DeviceRecord>(map.Values);
                list.Sort(delegate(DeviceRecord a, DeviceRecord b) { return b.LastSeen.CompareTo(a.LastSeen); });
                StringBuilder sb = new StringBuilder();
                int n = 0;
                foreach (DeviceRecord r in list)
                {
                    if (n++ >= 300) break;
                    sb.Append(Esc(r.Interface)).Append("|")
                      .Append(Esc(r.Type)).Append("|")
                      .Append(Esc(r.Model)).Append("|")
                      .Append(Esc(r.Manufacturer)).Append("|")
                      .Append(Esc(r.DeviceId)).Append("|")
                      .Append(r.FirstSeen.ToString("yyyy-MM-dd HH:mm:ss")).Append("|")
                      .Append(r.LastSeen.ToString("yyyy-MM-dd HH:mm:ss")).Append("|")
                      .Append(r.SeenCount).Append("|").Append(r.TotalSeconds).AppendLine();
                }
                FamilyWrite.Text(path,sb.ToString(),Encoding.UTF8);
            }
            catch { }
        }

        public static int RemoveHistory(System.Collections.Generic.IEnumerable<string> keys)
        {
            try
            {
                System.Collections.Generic.HashSet<string> set =
                    new System.Collections.Generic.HashSet<string>(keys);
                Dictionary<string, DeviceRecord> map = LoadHistory();
                int n = 0;
                foreach (string k in set)
                {
                    if (map.Remove(k)) n++;
                }
                if (n > 0) SaveHistory(map);
                return n;
            }
            catch { return 0; }
        }

        private static readonly HashSet<string> lastPresent = new HashSet<string>();
        private static DateTime lastScan = DateTime.MinValue;

        public static DeviceScanResult Scan()
        {
            return Merge(ReadCurrent(),DateTime.Now);
        }
        internal static DeviceScanResult Merge(List<DeviceRecord> current,DateTime now)
        {
            Dictionary<string, DeviceRecord> history = LoadHistory();
            foreach (DeviceRecord c in current)
            {
                DeviceRecord old;
                if (history.TryGetValue(c.Key, out old))
                {
                    old.Interface = c.Interface;
                    old.Type = c.Type;
                    old.Model = c.Model;
                    old.Manufacturer = c.Manufacturer;
                    old.DeviceId = c.DeviceId;
                    old.Status = c.Status;
                    if (lastScan != DateTime.MinValue && lastPresent.Contains(c.Key))
                        old.TotalSeconds += Math.Max(0, (long)(now - lastScan).TotalSeconds);
                    old.Present = true;
                    if (lastScan==DateTime.MinValue ? now-old.LastSeen>TimeSpan.FromMinutes(10) : !lastPresent.Contains(c.Key)) old.SeenCount++;
                    old.LastSeen = now;
                    if (old.FirstSeen == DateTime.MinValue) old.FirstSeen = now;
                }
                else
                {
                    c.FirstSeen = now;
                    c.LastSeen = now;
                    c.SeenCount = 1;
                    c.Present = true;
                    history[c.Key] = c;
                }
            }
            lastPresent.Clear();
            foreach (DeviceRecord c in current) lastPresent.Add(c.Key);
            lastScan = now;
            foreach (DeviceRecord r in history.Values)
                if (r.LastSeen.Date < now.Date.AddDays(-1)) r.Present = false;

            DateTime cutoff = now.AddDays(-HistoryRetentionDays);
            List<string> expired = new List<string>();
            foreach (DeviceRecord r in history.Values)
                if (!r.Present && r.LastSeen < cutoff) expired.Add(r.Key);
            foreach (string k in expired) history.Remove(k);

            SaveHistory(history);

            DeviceScanResult result = new DeviceScanResult();
            result.ScanTime = now;
            foreach (DeviceRecord r in history.Values) result.Devices.Add(r);
            result.Devices.Sort(delegate(DeviceRecord a, DeviceRecord b)
            {
                int c = a.Present == b.Present ? 0 : (a.Present ? -1 : 1);
                if (c != 0) return c;
                c = string.Compare(a.Interface, b.Interface, StringComparison.Ordinal);
                if (c != 0) return c;
                return string.Compare(a.Model, b.Model, StringComparison.Ordinal);
            });
            result.CurrentCount = 0;
            foreach (DeviceRecord r in result.Devices) if (r.Present) result.CurrentCount++;
            result.HistoryCount = result.Devices.Count;
            return result;
        }
    }
}
