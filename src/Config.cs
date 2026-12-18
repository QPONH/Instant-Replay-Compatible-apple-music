using System;
using System.IO;
using System.Text;

namespace WmfCapGuardApp
{
    internal static class Config
    {
        public static string Dir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WmfCapGuard");
        public static string FilePath = Path.Combine(Dir, "config.ini");
        public static string LogPath = Path.Combine(Dir, "guard.log");
        public static string StartupLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "WmfCapGuard.lnk"); } }

        public static bool AutoStart = true;
        public static bool StartHidden = false;
        public static bool TrayOnClose = true;
        public static volatile bool Enabled = true;
        public static volatile bool AutoCheck = false;
        public static string DetectMode = "timer";   // "timer" | "event"
        public static int CheckValue = 10;
        public static string CheckUnit = "second";   // second|minute|hour|day|week|month
        public static bool DelayAm = false;
        public static int DelayValue = 30;
        public static string DelayUnit = "second";   // second|minute
        public static string AmDisabledLink = "";    // 被延迟启动接管而临时禁用的 Apple Music 启动项

        public static long UnitFactor(string unit)
        {
            switch (unit)
            {
                case "minute": return 60;
                case "hour": return 3600;
                case "day": return 86400;
                case "week": return 604800;
                case "month": return 2592000;
                default: return 1;
            }
        }

        public static long CheckSeconds
        {
            get { return (long)CheckValue * UnitFactor(CheckUnit); }
        }

        public static void Load()
        {
            try
            {
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
                    if (k != "amdisabled") v = v.Split(';')[0].Trim().ToLowerInvariant();
                    bool b = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
                    if (k == "autostart") AutoStart = b;
                    else if (k == "starthidden") StartHidden = b;
                    else if (k == "trayonclose") TrayOnClose = b;
                    else if (k == "enabled") Enabled = b;
                    else if (k == "autocheck") AutoCheck = b;
                    else if (k == "detectmode")
                    {
                        if (v == "event" || v == "timer") DetectMode = v;
                    }
                    else if (k == "checkvalue")
                    {
                        int n;
                        if (int.TryParse(v, out n) && n >= 1 && n <= 999) CheckValue = n;
                    }
                    else if (k == "checkunit")
                    {
                        if (v == "second" || v == "minute" || v == "hour" ||
                            v == "day" || v == "week" || v == "month") CheckUnit = v;
                    }
                    else if (k == "delayam") DelayAm = b;
                    else if (k == "delayvalue")
                    {
                        int n;
                        if (int.TryParse(v, out n) && n >= 1 && n <= 999) DelayValue = n;
                    }
                    else if (k == "delayunit")
                    {
                        if (v == "second" || v == "minute") DelayUnit = v;
                    }
                    else if (k == "amdisabled") AmDisabledLink = v;
                    else if (k == "checkseconds")
                    {
                        // 旧版本配置兼容：秒数 -> 定时模式
                        int n;
                        if (int.TryParse(v, out n) && n >= 1 && n <= 86400 * 30)
                        {
                            CheckValue = Math.Min(999, n);
                            CheckUnit = "second";
                            foreach (string unit in new[] { "day", "hour", "minute" })
                                if (n % UnitFactor(unit) == 0 && n / UnitFactor(unit) <= 999)
                                { CheckValue = (int)(n / UnitFactor(unit)); CheckUnit = unit; break; }
                            DetectMode = "timer";
                        }
                    }
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) { Enabled = false; Guard.Log("config load failed, paused: " + ex.Message); }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var sb = new StringBuilder();
                sb.AppendLine("# WmfCapGuard settings");
                sb.AppendLine("autostart=" + (AutoStart ? "1" : "0"));
                sb.AppendLine("starthidden=" + (StartHidden ? "1" : "0"));
                sb.AppendLine("trayonclose=" + (TrayOnClose ? "1" : "0"));
                sb.AppendLine("enabled=" + (Enabled ? "1" : "0"));
                sb.AppendLine("autocheck=" + (AutoCheck ? "1" : "0"));
                sb.AppendLine("detectmode=" + DetectMode);
                sb.AppendLine("checkvalue=" + CheckValue);
                sb.AppendLine("checkunit=" + CheckUnit);
                sb.AppendLine("delayam=" + (DelayAm ? "1" : "0"));
                sb.AppendLine("delayvalue=" + DelayValue);
                sb.AppendLine("delayunit=" + DelayUnit);
                sb.AppendLine("amdisabled=" + AmDisabledLink);
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Guard.Log("save failed: " + ex.Message); }
        }

    }

    /// <summary>接管 Apple Music 自身的开机启动项：把它重命名为 .disabled 临时禁用，
    /// 由延迟脚本负责在登录后延迟启动；关闭延迟功能时恢复原名。</summary>
    internal static class AmAutoStart
    {
        public static string FindAmLink()
        {
            try
            {
                string dir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                foreach (string f in Directory.GetFiles(dir, "*.lnk"))
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    string target = ReadTarget(f);
                    if (string.Equals(name, "Apple Music", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(name, "AppleMusic", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(Path.GetFileName(target), "AppleMusic.exe", StringComparison.OrdinalIgnoreCase))
                        return f;
                }
            }
            catch { }
            return null;
        }

        private static string ReadTarget(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return "";
                dynamic shell = Activator.CreateInstance(t);
                dynamic sc = shell.CreateShortcut(lnk);
                return (string)sc.TargetPath;
            }
            catch { return ""; }
        }

        public static void Disable()
        {
            if (!string.IsNullOrEmpty(Config.AmDisabledLink) && File.Exists(Config.AmDisabledLink)) return;
            string link = FindAmLink();
            if (link == null)
            {
                Guard.Log("no Apple Music autostart link found (nothing to delay)");
                return;
            }
            string disabled = link + ".disabled";
            try
            {
                if (File.Exists(disabled)) throw new IOException("已有同名备份，保留原文件。");
                File.Move(link, disabled);
                Config.AmDisabledLink = disabled;
                Config.Save();
                Guard.Log("disabled Apple Music autostart: " + Path.GetFileName(link));
            }
            catch (Exception ex) { Guard.Log("disable AM autostart failed: " + ex.Message); }
        }

        public static void Enable()
        {
            string disabled = Config.AmDisabledLink;
            if (!string.IsNullOrEmpty(disabled) && File.Exists(disabled))
            {
                try
                {
                    if (!disabled.EndsWith(".lnk.disabled", StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(Path.GetDirectoryName(Path.GetFullPath(disabled)),
                            Environment.GetFolderPath(Environment.SpecialFolder.Startup), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("无效的启动项备份路径。");
                    string original = disabled.Substring(0, disabled.Length - ".disabled".Length);
                    File.Move(disabled, original);
                    Guard.Log("restored Apple Music autostart");
                }
                catch (Exception ex) { Guard.Log("restore AM autostart failed: " + ex.Message); return; }
            }
            if (string.IsNullOrEmpty(disabled)) return;
            Config.AmDisabledLink = "";
            Config.Save();
        }
    }

    /// <summary>用当前用户「启动」文件夹里的 VBS 脚本实现延迟启动 Apple Music：
    /// 脚本由 Windows 在登录时独立执行，不依赖 WmfCapGuard 进程，因此工具未打开也生效。</summary>
    internal static class AmDelayScript
    {
        public static string ScriptPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                    "WmfCapGuard-AM.vbs");
            }
        }

        public static void Sync()
        {
            try
            {
                if (!Config.DelayAm)
                {
                    if (File.Exists(ScriptPath))
                    {
                        File.Delete(ScriptPath);
                        Guard.Log("delay script removed");
                    }
                    AmAutoStart.Enable();
                    return;
                }
                long ms = (long)Config.DelayValue * Config.UnitFactor(Config.DelayUnit) * 1000;
                string content =
                    "' WmfCapGuard - delayed Apple Music launch (managed by WmfCapGuard)\r\n" +
                    "Set sh = CreateObject(\"WScript.Shell\")\r\n" +
                    "WScript.Sleep " + ms + "\r\n" +
                    "sh.Run \"explorer.exe \"\"shell:AppsFolder\\AppleInc.AppleMusicWin_nzyj5cx40ttqa!App\"\"\", 0, False\r\n";
                if (File.Exists(ScriptPath) && File.ReadAllText(ScriptPath) == content)
                {
                    AmAutoStart.Disable();
                    return;
                }
                File.WriteAllText(ScriptPath, content, Encoding.ASCII);
                AmAutoStart.Disable();
                Guard.Log("delay script written: " + ms + " ms -> " + ScriptPath);
            }
            catch (Exception ex)
            {
                Guard.Log("delay script error: " + ex.Message);
            }
        }
    }
}
