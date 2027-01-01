using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GuardDesktop
{
    internal static class AppLog
    {
        private static readonly object Sync = new object();
        private static readonly HashSet<string> OnceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool sessionStarted;
        private static bool sessionEnded;
        private static string currentVersion = "";

        public static readonly string SessionId = Guid.NewGuid().ToString("N").Substring(0, 8);

        private const int MaxFileMB = 20;
        private const int KeepDays = 30;

        public static string LogDir
        {
            get
            {
                return Path.Combine(Standalone.Home, "logs");
            }
        }

        public static void Info(string module, string message) { Write("INFO", module, message); }
        public static void Warn(string module, string message) { Write("WARN", module, message); }

        public static void Error(string module, Exception ex)
        {
            Write("ERROR", module, ex == null ? "未知错误" : ex.GetType().Name + ": " + ex.Message);
        }

        public static void Error(string module, string message)
        {
            Write("ERROR", module, message);
        }

        public static void InfoOnce(string module, string key, string message)
        {
            lock (Sync)
            {
                if (!OnceKeys.Add(module + "|" + key)) return;
            }
            Write("INFO", module, message);
        }

        /// <summary>启动时调用：写会话开始、日志策略，并检测上次异常退出的孤儿会话。</summary>
        public static void BeginSession(string args, string version)
        {
            lock (Sync)
            {
                currentVersion = version ?? "";
                if (sessionStarted) return;
                sessionStarted = true;
            }
            CleanupOldLogs();
            WriteAction("INFO", "启动", "session_start", "success", "",
                "会话 " + SessionId + " 开始；版本 " + version +
                "；PID " + Process.GetCurrentProcess().Id +
                "；参数 " + (string.IsNullOrEmpty(args) ? "默认" : args) +
                "；日志策略：按天文件，单文件上限 " + MaxFileMB + "MB，保留 " + KeepDays + " 天");
            DetectOrphanSessions();
        }

        /// <summary>退出时调用：写会话结束及原因。</summary>
        public static void EndSession(string reason)
        {
            lock (Sync)
            {
                if (sessionEnded) return;
                sessionEnded = true;
            }
            WriteAction("INFO", "退出", "session_end", "success", "", "会话 " + SessionId + " 结束；原因 " + (reason ?? "未知"));
        }

        public static void Write(string level, string module, string message)
        {
            string act = "log";
            string res = string.Equals(level, "ERROR", StringComparison.OrdinalIgnoreCase) ? "fail"
                : (string.Equals(level, "WARN", StringComparison.OrdinalIgnoreCase) ? "warn" : "success");
            WriteAction(level, module, act, res, "", message);
        }

        public static void WriteAction(string level, string module, string action, string result, string code, string message)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(LogDir);
                    string path = Path.Combine(LogDir, "RayGuard-Assoc-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                    try
                    {
                        FileInfo fi = new FileInfo(path);
                        if (fi.Exists && fi.Length > (long)MaxFileMB * 1024 * 1024)
                        {
                            path = Path.Combine(LogDir, "RayGuard-Assoc-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                        }
                    }
                    catch { }
                    string line = FamilyLogFormat.FormatLine(level, "RayGuard-Assoc", currentVersion, module, action, result, code, SessionId, message);
                    File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }

        private static void CleanupOldLogs()
        {
            try
            {
                DateTime cutoff = DateTime.Today.AddDays(-KeepDays);
                int removed = 0;
                foreach (string f in Directory.GetFiles(LogDir, "RayGuard-Assoc-*.log"))
                {
                    try
                    {
                        if (File.GetLastWriteTime(f) < cutoff)
                        {
                            File.Delete(f);
                            removed++;
                        }
                    }
                    catch { }
                }
                if (removed > 0) Write("INFO", "日志", "按保留策略清理旧日志：" + removed + " 个文件");
            }
            catch { }
        }

        private static void DetectOrphanSessions()
        {
            try
            {
                DateTime cutoff = DateTime.Today.AddDays(-7);
                HashSet<string> started = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> ended = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                List<string> ordered = new List<string>();
                foreach (string f in Directory.GetFiles(LogDir, "RayGuard-Assoc-*.log"))
                {
                    try
                    {
                        if (File.GetLastWriteTime(f) < cutoff) continue;
                        foreach (string line in File.ReadLines(f, Encoding.UTF8))
                        {
                            Match ms = Regex.Match(line, "\\[INFO\\] \\[启动\\] 会话 ([0-9a-f]{8}) 开始");
                            if (ms.Success)
                            {
                                string id = ms.Groups[1].Value;
                                if (started.Add(id)) ordered.Add(id);
                                continue;
                            }
                            Match me = Regex.Match(line, "\\[INFO\\] \\[退出\\] 会话 ([0-9a-f]{8}) 结束");
                            if (me.Success) ended.Add(me.Groups[1].Value);
                        }
                    }
                    catch { }
                }
                List<string> orphans = new List<string>();
                foreach (string id in ordered)
                {
                    if (string.Equals(id, SessionId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!ended.Contains(id)) orphans.Add(id);
                }
                if (orphans.Count > 0)
                {
                    string stateFile = Path.Combine(Path.GetDirectoryName(LogDir), "orphans.txt");
                    HashSet<string> reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        if (File.Exists(stateFile))
                            foreach (string line in File.ReadAllLines(stateFile, Encoding.UTF8))
                                if (line.Trim().Length > 0) reported.Add(line.Trim());
                    }
                    catch { }
                    List<string> fresh = new List<string>();
                    foreach (string id in orphans) if (!reported.Contains(id)) fresh.Add(id);
                    if (fresh.Count > 0)
                    {
                        Write("WARN", "会话",
                            "补记异常结束会话 " + fresh.Count + " 个（有启动无退出，可能是强制结束/崩溃/关机）：" + string.Join(", ", fresh.ToArray()));
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(stateFile));
                            File.AppendAllLines(stateFile, fresh, Encoding.UTF8);
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }
    }
}
