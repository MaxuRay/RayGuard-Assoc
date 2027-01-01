using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace GuardDesktop
{    internal class AppSettings
    {
        public bool AutoStart = false;
        public bool MinimizeToTray = false;
        public bool RememberBounds = true;
        public int RefreshSeconds = 60;
        public int BoundsX = int.MinValue;
        public int BoundsY = int.MinValue;
        public int BoundsW = 920;
        public int BoundsH = 760;
        public bool Maximized = false;

        public static AppSettings Load(string path)
        {
            AppSettings s = new AppSettings();
            try
            {
                if (!File.Exists(path)) return s;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "autoStart") s.AutoStart = v == "1";
                    else if (k == "minimizeToTray") s.MinimizeToTray = v == "1";
                    else if (k == "rememberBounds") s.RememberBounds = v == "1";
                    else if (k == "maximized") s.Maximized = v == "1";
                    else if (k == "refreshSeconds") { int n; if (int.TryParse(v, out n) && n >= 15 && n <= 3600) s.RefreshSeconds = n; }
                    else if (k == "boundsX") { int n; if (int.TryParse(v, out n)) s.BoundsX = n; }
                    else if (k == "boundsY") { int n; if (int.TryParse(v, out n)) s.BoundsY = n; }
                    else if (k == "boundsW") { int n; if (int.TryParse(v, out n) && n >= 600) s.BoundsW = n; }
                    else if (k == "boundsH") { int n; if (int.TryParse(v, out n) && n >= 400) s.BoundsH = n; }
                }
            }
            catch { }
            return s;
        }

        public AppSettings Copy(){return (AppSettings)MemberwiseClone();}
        public void Save(string path)
        {
            StringBuilder sb = new StringBuilder();
                sb.AppendLine("autoStart=" + (AutoStart ? "1" : "0"));
                sb.AppendLine("minimizeToTray=" + (MinimizeToTray ? "1" : "0"));
                sb.AppendLine("rememberBounds=" + (RememberBounds ? "1" : "0"));
                sb.AppendLine("maximized=" + (Maximized ? "1" : "0"));
                sb.AppendLine("refreshSeconds=" + RefreshSeconds);
                sb.AppendLine("boundsX=" + BoundsX);
                sb.AppendLine("boundsY=" + BoundsY);
                sb.AppendLine("boundsW=" + BoundsW);
                sb.AppendLine("boundsH=" + BoundsH);
                FamilyWrite.Text(path, sb.ToString(), Encoding.UTF8);
        }
    }

    internal static class AppIcon
    {
        private static Icon cached;

        public static Icon Get()
        {
            if (cached == null)
            {
                try { cached = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
                catch { }
            }
            return cached;
        }
    }

}
