// WmfCapGuard (GUI) - keeps NVIDIA Instant Replay alive while Apple Music runs.
//
// Root cause: Apple Music's AMPLibraryAgent.exe launches WMFCapabilities.exe
// shortly after startup; that process initialises the protected-media path and
// makes DWM mark the whole desktop as protected content. NvFBC then refuses to
// grab frames and Instant Replay auto-disables. Terminating WMFCapabilities.exe
// immediately keeps Apple Music fully usable while Instant Replay keeps
// recording (verified on this machine).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace WmfCapGuardApp
{
    internal static class Config
    {
        public static string Dir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WmfCapGuard");
        public static string FilePath = Path.Combine(Dir, "config.ini");
        public static string LogPath = Path.Combine(Dir, "guard.log");
        public static string StartupLnk = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Startup), "WmfCapGuard.lnk");

        public static bool AutoStart = true;
        public static bool StartHidden = false;
        public static bool TrayOnClose = true;
        public static bool Enabled = true;
        public static bool AutoCheck = false;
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
                if (!File.Exists(FilePath)) return;
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = line.Substring(eq + 1).Trim();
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
                            CheckValue = n;
                            CheckUnit = "second";
                            DetectMode = "timer";
                        }
                    }
                }
            }
            catch { }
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
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public static bool IsAutoStartInstalled()
        {
            return File.Exists(StartupLnk);
        }

        public static void SetAutoStart(bool on)
        {
            try
            {
                if (on)
                {
                    if (!File.Exists(StartupLnk))
                    {
                        string exe = Application.ExecutablePath;
                        Type t = Type.GetTypeFromProgID("WScript.Shell");
                        if (t != null)
                        {
                            dynamic shell = Activator.CreateInstance(t);
                            dynamic sc = shell.CreateShortcut(StartupLnk);
                            sc.TargetPath = exe;
                            sc.WorkingDirectory = Path.GetDirectoryName(exe);
                            sc.WindowStyle = 7;
                            sc.Description = "WmfCapGuard - Instant Replay guard";
                            sc.Save();
                        }
                    }
                }
                else
                {
                    if (File.Exists(StartupLnk)) File.Delete(StartupLnk);
                }
            }
            catch { }
            AutoStart = on;
            Save();
        }
    }

    internal static class Guard
    {
        private const string TargetExe = "WMFCapabilities.exe";
        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private const uint PROCESS_TERMINATE = 0x0001;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W e);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W e);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);
        [DllImport("ntdll.dll")]
        private static extern int NtTerminateProcess(IntPtr h, int status);

        public static volatile bool Enabled = true;
        public static long Kills;
        public static DateTime LastKill = DateTime.MinValue;
        public static string LastTarget = "";
        public static Action<string> LogSink;
        private static Thread _thread;
        private static volatile bool _stop;
        private static readonly object _logLock = new object();
        private static readonly object _scanLock = new object();
        private static readonly Dictionary<int, DateTime> _killedPids = new Dictionary<int, DateTime>();

        public static void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "WmfCapGuard";
            _thread.Start();
            Log("guard thread started");
            KillExisting();
        }

        /// <summary>立即清理已经存在的 WMFCapabilities.exe（例如工具启动前
        /// Apple Music 已经运行过留下的实例）。</summary>
        public static void KillExisting()
        {
            try { Scan(); }
            catch (Exception ex) { Log("kill-existing error: " + ex.Message); }
        }

        public static void Stop()
        {
            _stop = true;
        }

        private static void Loop()
        {
            while (!_stop)
            {
                if (Enabled)
                {
                    try { Scan(); }
                    catch (Exception ex) { Log("scan error: " + ex.Message); }
                }
                Thread.Sleep(5);
            }
        }

        private static void Scan()
        {
            lock (_scanLock)
            {
                IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
                if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return;
                try
                {
                    var e = new PROCESSENTRY32W();
                    e.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                    if (!Process32FirstW(snap, ref e)) return;
                    do
                    {
                        if (!string.Equals(e.szExeFile, TargetExe, StringComparison.OrdinalIgnoreCase))
                            continue;
                        uint pid = e.th32ProcessID;
                        DateTime seen;
                        if (_killedPids.TryGetValue((int)pid, out seen) &&
                            (DateTime.Now - seen).TotalSeconds < 30)
                            continue;
                        IntPtr h = OpenProcess(PROCESS_TERMINATE, false, pid);
                        if (h == IntPtr.Zero) continue;
                        try
                        {
                            NtTerminateProcess(h, 1);
                            _killedPids[(int)pid] = DateTime.Now;
                            Kills++;
                            LastKill = DateTime.Now;
                            LastTarget = "pid=" + pid;
                            Log("killed " + TargetExe + " pid=" + pid + " (total " + Kills + ")");
                        }
                        finally { CloseHandle(h); }
                    } while (Process32NextW(snap, ref e));
                }
                finally
                {
                    CloseHandle(snap);
                    if (_killedPids.Count > 64)
                    {
                        var stale = new List<int>();
                        foreach (var kv in _killedPids)
                        {
                            if ((DateTime.Now - kv.Value).TotalSeconds > 300) stale.Add(kv.Key);
                        }
                        foreach (var k in stale) _killedPids.Remove(k);
                    }
                }
            }
        }

        public static void Log(string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg;
            lock (_logLock)
            {
                try
                {
                    Directory.CreateDirectory(Config.Dir);
                    File.AppendAllText(Config.LogPath, line + Environment.NewLine, Encoding.UTF8);
                }
                catch { }
            }
            if (LogSink != null) { try { LogSink(line); } catch { } }
        }
    }

    internal static class AutoEnable
    {
        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        private const byte VK_MENU = 0x12;
        private const byte VK_SHIFT = 0x10;
        private const byte VK_F10 = 0x79;

        private const string CaptureLogPath =
            @"C:\ProgramData\NVIDIA Corporation\ShadowPlay\CaptureCore.log";

        private static Thread _thread;
        private static Thread _eventThread;
        private static volatile bool _stop;
        private static int _seconds;
        private static DateTime _lastTrigger = DateTime.MinValue;
        private static readonly object _eventLock = new object();
        private static readonly object _ensureLock = new object();

        public static void Start()
        {
            _stop = false;
            if (_thread == null)
            {
                _thread = new Thread(Loop);
                _thread.IsBackground = true;
                _thread.Name = "AutoEnableTimer";
                _thread.Start();
            }
            if (_eventThread == null)
            {
                _eventThread = new Thread(EventLoop);
                _eventThread.IsBackground = true;
                _eventThread.Name = "AutoEnableEvent";
                _eventThread.Start();
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(4000);
                if (!_stop && Config.AutoCheck && Guard.Enabled)
                {
                    try { EnsureRunning("startup"); }
                    catch { }
                }
            });
        }

        public static void Stop()
        {
            _stop = true;
        }

        private static void Loop()
        {
            while (!_stop)
            {
                Thread.Sleep(1000);
                if (!Config.AutoCheck || !Guard.Enabled || Config.DetectMode != "timer")
                {
                    _seconds = 0;
                    continue;
                }
                _seconds++;
                if (_seconds < Config.CheckSeconds) continue;
                _seconds = 0;
                try { EnsureRunning("timer"); }
                catch (Exception ex) { Guard.Log("auto-check error: " + ex.Message); }
            }
        }

        private static void EventLoop()
        {
            long pos = -1;
            DateTime lastWrite = DateTime.MinValue;
            while (!_stop)
            {
                Thread.Sleep(1000);
                if (!Config.AutoCheck || !Guard.Enabled || Config.DetectMode != "event") continue;
                try
                {
                    var fi = new FileInfo(CaptureLogPath);
                    if (!fi.Exists) continue;
                    if (fi.LastWriteTimeUtc == lastWrite && fi.Length == pos) continue;
                    lastWrite = fi.LastWriteTimeUtc;
                    string chunk = ReadIncrement(ref pos, fi.Length);
                    if (chunk == null || !LooksClosed(chunk)) continue;
                    if ((DateTime.Now - _lastTrigger).TotalSeconds < 10) continue;
                    _lastTrigger = DateTime.Now;
                    Guard.Log("event: Instant Replay closed (capture log), opening ...");
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try { EnsureRunning("event"); }
                        catch { }
                    });
                }
                catch { }
            }
        }

        private static string ReadIncrement(ref long pos, long length)
        {
            lock (_eventLock)
            {
                try
                {
                    using (var fs = new FileStream(CaptureLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        if (pos < 0 || pos > fs.Length) pos = fs.Length;
                        if (fs.Length <= pos) return null;
                        fs.Seek(pos, SeekOrigin.Begin);
                        int len = (int)Math.Min(fs.Length - pos, 1048576);
                        var buf = new byte[len];
                        int n = fs.Read(buf, 0, len);
                        pos += n;
                        return Encoding.UTF8.GetString(buf, 0, n);
                    }
                }
                catch { return null; }
            }
        }

        private static bool LooksClosed(string text)
        {
            return text.IndexOf("DVR Active = false", StringComparison.Ordinal) >= 0
                || text.IndexOf("Auto-Disable IR Session", StringComparison.Ordinal) >= 0
                || text.IndexOf("IsDVRDisableRequired YES", StringComparison.Ordinal) >= 0;
        }

        private static void EnsureRunning(string reason)
        {
            lock (_ensureLock)
            {
                int n = QuerySessionCount();
                if (n < 0)
                {
                    Guard.Log("auto-check(" + reason + "): nvidia-smi query failed");
                    return;
                }
                if (n >= 1) return;

                Guard.Log("auto-check(" + reason + "): Instant Replay looks OFF, sending Alt+Shift+F10");
                Hotkey();
                Thread.Sleep(2500);
                n = QuerySessionCount();
                if (n >= 1)
                {
                    Guard.Log("auto-check(" + reason + "): Instant Replay enabled (sessions=" + n + ")");
                    return;
                }

                Guard.Log("auto-check(" + reason + "): still off, sending Alt+Shift+F10 once more");
                Hotkey();
                Thread.Sleep(2500);
                n = QuerySessionCount();
                Guard.Log(n >= 1
                    ? "auto-check(" + reason + "): Instant Replay enabled (sessions=" + n + ")"
                    : "auto-check(" + reason + "): failed to enable Instant Replay");
            }
        }

        private static int QuerySessionCount()
        {
            try
            {
                var psi = new ProcessStartInfo("nvidia-smi",
                    "--query-gpu=encoder.stats.sessionCount --format=csv,noheader")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(4000);
                    string[] lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    string first = lines.Length > 0 ? lines[0].Trim() : "";
                    int v;
                    if (int.TryParse(first, out v)) return v;
                    return -1;
                }
            }
            catch { return -1; }
        }

        private static void Hotkey()
        {
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_SHIFT, 0, 0, UIntPtr.Zero);
            Thread.Sleep(50);
            keybd_event(VK_F10, 0, 0, UIntPtr.Zero);
            Thread.Sleep(60);
            keybd_event(VK_F10, 0, 2, UIntPtr.Zero);
            Thread.Sleep(30);
            keybd_event(VK_SHIFT, 0, 2, UIntPtr.Zero);
            keybd_event(VK_MENU, 0, 2, UIntPtr.Zero);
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
                    if (name.IndexOf("Apple", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        target.IndexOf("AppleMusic", StringComparison.OrdinalIgnoreCase) >= 0)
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
                if (!File.Exists(disabled)) File.Move(link, disabled);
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
                string original = disabled.Substring(0, disabled.Length - ".disabled".Length);
                try
                {
                    if (!File.Exists(original)) File.Move(disabled, original);
                    Guard.Log("restored Apple Music autostart");
                }
                catch (Exception ex) { Guard.Log("restore AM autostart failed: " + ex.Message); }
            }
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
                AmAutoStart.Disable();
                long ms = (long)Config.DelayValue * Config.UnitFactor(Config.DelayUnit) * 1000;
                string content =
                    "' WmfCapGuard - delayed Apple Music launch (managed by WmfCapGuard)\r\n" +
                    "Set sh = CreateObject(\"WScript.Shell\")\r\n" +
                    "WScript.Sleep " + ms + "\r\n" +
                    "sh.Run \"explorer.exe \"\"shell:AppsFolder\\AppleInc.AppleMusicWin_nzyj5cx40ttqa!App\"\"\", 0, False\r\n";
                File.WriteAllText(ScriptPath, content, Encoding.ASCII);
                Guard.Log("delay script written: " + ms + " ms -> " + ScriptPath);
            }
            catch (Exception ex)
            {
                Guard.Log("delay script error: " + ex.Message);
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly NotifyIcon _tray;
        private readonly ContextMenuStrip _menu;
        private readonly CheckBox _chkAutoStart;
        private readonly CheckBox _chkStartHidden;
        private readonly CheckBox _chkTrayOnClose;
        private readonly CheckBox _chkEnabled;
        private readonly CheckBox _chkAutoCheck;
        private readonly RadioButton _rbTimer;
        private readonly RadioButton _rbEvent;
        private readonly NumericUpDown _numCheck;
        private readonly ComboBox _cmbUnit;
        private readonly CheckBox _chkDelayAm;
        private readonly NumericUpDown _numDelay;
        private readonly ComboBox _cmbDelayUnit;
        private readonly Icon _appIcon;
        private readonly Label _lblState;
        private readonly Label _lblStats;
        private readonly TextBox _txtLog;
        private readonly System.Windows.Forms.Timer _uiTimer;
        private bool _exiting;
        private bool _initializing = true;
        private bool _startHiddenPending;

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        public MainForm()
        {
            Config.Load();
            _startHiddenPending = Config.StartHidden;
            Text = "WmfCapGuard — 即时重放守护";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = new Size(520, 762);
            Font = new Font("Microsoft YaHei UI", 9f);
            try
            {
                _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (_appIcon != null) Icon = _appIcon;
            }
            catch { }

            var lblTitle = new Label
            {
                Text = "WmfCapGuard",
                Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Bold),
                Location = new Point(20, 14),
                AutoSize = true
            };
            var lblSub = new Label
            {
                Text = "Apple Music 运行时保持 NVIDIA 即时重放可用",
                ForeColor = Color.Gray,
                Location = new Point(22, 52),
                AutoSize = true
            };
            _lblState = new Label
            {
                Location = new Point(22, 84),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold)
            };
            _lblStats = new Label
            {
                Location = new Point(22, 112),
                AutoSize = true,
                ForeColor = Color.DimGray
            };

            var grp = new GroupBox
            {
                Text = "设置",
                Location = new Point(20, 148),
                Size = new Size(478, 340)
            };
            _chkAutoStart = new CheckBox
            {
                Text = "开机自启动",
                Location = new Point(18, 30),
                AutoSize = true
            };
            _chkStartHidden = new CheckBox
            {
                Text = "启动时不显示主窗口（仅托盘）",
                Location = new Point(18, 66),
                AutoSize = true
            };
            _chkTrayOnClose = new CheckBox
            {
                Text = "关闭窗口时最小化到托盘（不退出）",
                Location = new Point(18, 102),
                AutoSize = true
            };
            _chkEnabled = new CheckBox
            {
                Text = "启用守护功能（拦截 WMFCapabilities.exe）",
                Location = new Point(18, 138),
                AutoSize = true
            };
            _chkAutoCheck = new CheckBox
            {
                Text = "自动保持即时重放开启",
                Location = new Point(18, 178),
                AutoSize = true
            };
            _rbTimer = new RadioButton
            {
                Text = "定时检查",
                Location = new Point(38, 208),
                AutoSize = true
            };
            _numCheck = new NumericUpDown
            {
                Location = new Point(130, 204),
                Size = new Size(70, 24),
                Minimum = 1,
                Maximum = 999,
                Value = 10
            };
            _cmbUnit = new ComboBox
            {
                Location = new Point(208, 204),
                Size = new Size(86, 24),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbUnit.Items.AddRange(new object[] { "秒", "分", "时", "天", "周", "月" });
            _cmbUnit.SelectedIndex = 0;
            _rbEvent = new RadioButton
            {
                Text = "回放关闭时立即开启（事件触发，更省性能）",
                Location = new Point(38, 240),
                AutoSize = true
            };
            _chkDelayAm = new CheckBox
            {
                Text = "开机后延迟启动 Apple Music",
                Location = new Point(18, 276),
                AutoSize = true
            };
            var lblDelay = new Label
            {
                Text = "延迟",
                Location = new Point(300, 278),
                AutoSize = true
            };
            _numDelay = new NumericUpDown
            {
                Location = new Point(338, 274),
                Size = new Size(70, 24),
                Minimum = 1,
                Maximum = 999,
                Value = 30
            };
            _cmbDelayUnit = new ComboBox
            {
                Location = new Point(416, 274),
                Size = new Size(60, 24),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _cmbDelayUnit.Items.AddRange(new object[] { "秒", "分" });
            _cmbDelayUnit.SelectedIndex = 0;
            grp.Controls.AddRange(new Control[] { _chkAutoStart, _chkStartHidden, _chkTrayOnClose, _chkEnabled, _chkAutoCheck, _rbTimer, _numCheck, _cmbUnit, _rbEvent, _chkDelayAm, lblDelay, _numDelay, _cmbDelayUnit });

            var lblLog = new Label
            {
                Text = "运行日志",
                Location = new Point(22, 504),
                AutoSize = true
            };
            _txtLog = new TextBox
            {
                Location = new Point(20, 526),
                Size = new Size(478, 150),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.White,
                Font = new Font("Consolas", 8.5f)
            };
            var btnOpenLog = new Button
            {
                Text = "打开日志",
                Location = new Point(20, 694),
                Size = new Size(100, 30)
            };
            var btnHide = new Button
            {
                Text = "隐藏到托盘",
                Location = new Point(130, 694),
                Size = new Size(110, 30)
            };
            var btnExit = new Button
            {
                Text = "退出",
                Location = new Point(398, 694),
                Size = new Size(100, 30)
            };

            Controls.AddRange(new Control[] { lblTitle, lblSub, _lblState, _lblStats, grp, lblLog, _txtLog, btnOpenLog, btnHide, btnExit });

            _chkAutoStart.CheckedChanged += (s, e) => { if (_initializing) return; Config.SetAutoStart(_chkAutoStart.Checked); RefreshTrayMenu(); };
            _chkStartHidden.CheckedChanged += (s, e) => { if (_initializing) return; Config.StartHidden = _chkStartHidden.Checked; Config.Save(); };
            _chkTrayOnClose.CheckedChanged += (s, e) => { if (_initializing) return; Config.TrayOnClose = _chkTrayOnClose.Checked; Config.Save(); };
            _chkEnabled.CheckedChanged += (s, e) =>
            {
                if (_initializing) return;
                Config.Enabled = _chkEnabled.Checked;
                Guard.Enabled = Config.Enabled;
                Config.Save();
                if (Guard.Enabled) Guard.KillExisting();
                RefreshTrayMenu();
            };
            _chkAutoCheck.CheckedChanged += (s, e) =>
            {
                if (_initializing) return;
                Config.AutoCheck = _chkAutoCheck.Checked;
                Config.Save();
                UpdateCheckControls();
            };
            _rbTimer.CheckedChanged += (s, e) =>
            {
                if (_initializing) return;
                if (_rbTimer.Checked) { Config.DetectMode = "timer"; Config.Save(); UpdateCheckControls(); }
            };
            _rbEvent.CheckedChanged += (s, e) =>
            {
                if (_initializing) return;
                if (_rbEvent.Checked) { Config.DetectMode = "event"; Config.Save(); UpdateCheckControls(); }
            };
            _numCheck.ValueChanged += (s, e) =>
            {
                if (_initializing) return;
                Config.CheckValue = (int)_numCheck.Value;
                Config.Save();
            };
            _cmbUnit.SelectedIndexChanged += (s, e) =>
            {
                if (_initializing) return;
                Config.CheckUnit = UnitOfIndex(_cmbUnit.SelectedIndex);
                Config.Save();
            };
            _chkDelayAm.CheckedChanged += (s, e) =>
            {
                if (_initializing) return;
                Config.DelayAm = _chkDelayAm.Checked;
                Config.Save();
                UpdateCheckControls();
                AmDelayScript.Sync();
            };
            _numDelay.ValueChanged += (s, e) =>
            {
                if (_initializing) return;
                Config.DelayValue = (int)_numDelay.Value;
                Config.Save();
                if (Config.DelayAm) AmDelayScript.Sync();
            };
            _cmbDelayUnit.SelectedIndexChanged += (s, e) =>
            {
                if (_initializing) return;
                Config.DelayUnit = _cmbDelayUnit.SelectedIndex == 1 ? "minute" : "second";
                Config.Save();
                if (Config.DelayAm) AmDelayScript.Sync();
            };

            btnOpenLog.Click += (s, e) =>
            {
                try { Process.Start("notepad.exe", Config.LogPath); } catch { }
            };
            btnHide.Click += (s, e) => HideToTray();
            btnExit.Click += (s, e) => { _exiting = true; Close(); };

            _menu = new ContextMenuStrip();
            _menu.Items.Add("显示主窗口", null, (s, e) => ShowFromTray());
            _menu.Items.Add(new ToolStripSeparator());
            var miEnabled = new ToolStripMenuItem("启用守护功能");
            miEnabled.CheckOnClick = true;
            miEnabled.Click += (s, e) =>
            {
                _chkEnabled.Checked = miEnabled.Checked;
            };
            _menu.Items.Add(miEnabled);
            var miAuto = new ToolStripMenuItem("开机自启动");
            miAuto.CheckOnClick = true;
            miAuto.Click += (s, e) => { _chkAutoStart.Checked = miAuto.Checked; };
            _menu.Items.Add(miAuto);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("退出", null, (s, e) => { _exiting = true; Close(); });
            _menu.Tag = new object[] { miEnabled, miAuto };

            _tray = new NotifyIcon
            {
                Text = "WmfCapGuard",
                Visible = true,
                ContextMenuStrip = _menu,
                Icon = _appIcon != null ? _appIcon : SystemIcons.Application
            };
            _tray.DoubleClick += (s, e) => ShowFromTray();

            _uiTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _uiTimer.Tick += (s, e) => RefreshUi();
            _uiTimer.Start();

            FormClosing += (s, e) =>
            {
                if (!_exiting && Config.TrayOnClose)
                {
                    e.Cancel = true;
                    HideToTray();
                }
            };

            InitRuntime();
        }

        private void InitRuntime()
        {
            _initializing = true;
            _chkAutoStart.Checked = Config.AutoStart && Config.IsAutoStartInstalled();
            _chkStartHidden.Checked = Config.StartHidden;
            _chkTrayOnClose.Checked = Config.TrayOnClose;
            _chkEnabled.Checked = Config.Enabled;
            _chkAutoCheck.Checked = Config.AutoCheck;
            _rbTimer.Checked = Config.DetectMode != "event";
            _rbEvent.Checked = Config.DetectMode == "event";
            _numCheck.Value = Math.Min(999, Math.Max(1, Config.CheckValue));
            _cmbUnit.SelectedIndex = IndexOfUnit(Config.CheckUnit);
            _chkDelayAm.Checked = Config.DelayAm;
            _numDelay.Value = Math.Min(999, Math.Max(1, Config.DelayValue));
            _cmbDelayUnit.SelectedIndex = Config.DelayUnit == "minute" ? 1 : 0;
            _initializing = false;
            UpdateCheckControls();

            Guard.Enabled = Config.Enabled;
            Guard.LogSink = line => { };
            Guard.Start();
            AutoEnable.Start();
            AmDelayScript.Sync();
            RefreshTrayMenu();
            RefreshUi();
        }

        private static string UnitOfIndex(int i)
        {
            switch (i)
            {
                case 1: return "minute";
                case 2: return "hour";
                case 3: return "day";
                case 4: return "week";
                case 5: return "month";
                default: return "second";
            }
        }

        private static int IndexOfUnit(string u)
        {
            switch (u)
            {
                case "minute": return 1;
                case "hour": return 2;
                case "day": return 3;
                case "week": return 4;
                case "month": return 5;
                default: return 0;
            }
        }

        private void UpdateCheckControls()
        {
            bool on = _chkAutoCheck.Checked;
            _rbTimer.Enabled = on;
            _rbEvent.Enabled = on;
            bool timerOn = on && _rbTimer.Checked;
            _numCheck.Enabled = timerOn;
            _cmbUnit.Enabled = timerOn;
            bool delayOn = _chkDelayAm.Checked;
            _numDelay.Enabled = delayOn;
            _cmbDelayUnit.Enabled = delayOn;
        }

        private void RefreshUi()
        {
            bool on = Config.Enabled && Guard.Enabled;
            _lblState.Text = on ? "● 守护中（拦截 WMFCapabilities.exe）" : "○ 已暂停";
            _lblState.ForeColor = on ? Color.SeaGreen : Color.Firebrick;
            string last = Guard.LastKill == DateTime.MinValue ? "尚未拦截" : Guard.LastKill.ToString("HH:mm:ss") + "  " + Guard.LastTarget;
            _lblStats.Text = "累计拦截 " + Guard.Kills + " 次    最近：" + last;

            try
            {
                if (File.Exists(Config.LogPath))
                {
                    string[] lines = File.ReadAllLines(Config.LogPath, Encoding.UTF8);
                    int take = Math.Min(80, lines.Length);
                    var sb = new StringBuilder();
                    for (int i = lines.Length - take; i < lines.Length; i++) sb.AppendLine(lines[i]);
                    string text = sb.ToString();
                    if (_txtLog.Text != text)
                    {
                        _txtLog.Text = text;
                        _txtLog.SelectionStart = _txtLog.Text.Length;
                        _txtLog.ScrollToCaret();
                    }
                }
            }
            catch { }

            _tray.Text = on ? "WmfCapGuard — 守护中" : "WmfCapGuard — 已暂停";
        }

        private void RefreshTrayMenu()
        {
            var arr = _menu.Tag as object[];
            if (arr == null) return;
            ((ToolStripMenuItem)arr[0]).Checked = _chkEnabled.Checked;
            ((ToolStripMenuItem)arr[1]).Checked = _chkAutoStart.Checked;
        }

        protected override void SetVisibleCore(bool value)
        {
            if (value && _startHiddenPending)
            {
                _startHiddenPending = false;
                base.SetVisibleCore(false);
                return;
            }
            base.SetVisibleCore(value);
        }

        private void HideToTray()
        {
            ShowInTaskbar = false;
            try
            {
                int ex = GetWindowLong(Handle, GWL_EXSTYLE);
                SetWindowLong(Handle, GWL_EXSTYLE, (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW);
            }
            catch { }
            Hide();
        }

        private void ShowFromTray()
        {
            _startHiddenPending = false;
            ShowInTaskbar = true;
            try
            {
                int ex = GetWindowLong(Handle, GWL_EXSTYLE);
                SetWindowLong(Handle, GWL_EXSTYLE, (ex & ~WS_EX_TOOLWINDOW) | WS_EX_APPWINDOW);
            }
            catch { }
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { AutoEnable.Stop(); } catch { }
                try { _tray.Visible = false; _tray.Dispose(); } catch { }
                try { _uiTimer.Stop(); _uiTimer.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => DumpCrash(e.ExceptionObject as Exception);
            Application.ThreadException += (s, e) => DumpCrash(e.Exception);
            try
            {
                bool createdNew;
                using (var mutex = new Mutex(true, "Local\\WmfCapGuard.Gui.Singleton", out createdNew))
                {
                    if (!createdNew)
                    {
                        MessageBox.Show("WmfCapGuard 已在运行，请查看系统托盘。", "WmfCapGuard",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new MainForm());
                }
            }
            catch (Exception ex)
            {
                DumpCrash(ex);
                throw;
            }
        }

        private static void DumpCrash(Exception ex)
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "wmfcapguard-crash.txt");
                File.WriteAllText(path, DateTime.Now + "\n" + (ex == null ? "null" : ex.ToString()), Encoding.UTF8);
            }
            catch { }
        }
    }
}
