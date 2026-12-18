using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace WmfCapGuardApp
{
    internal static class Program
    {
        internal static readonly Stopwatch StartupClock = Stopwatch.StartNew();
        internal static string RestartAfterExit;
        private const string SingletonName = "Local\\WmfCapGuard.Gui.Singleton";

        [STAThread]
        private static int Main(string[] args)
        {
            StartupClock.Restart();
            try
            {
                string mode = args.Length == 1 ? args[0] : "";
                if (mode == "--install-startup" || mode == "--remove-startup")
                    return Startup.Set(mode == "--install-startup") ? 0 : 1;

                try
                {
                    string exe = Process.GetCurrentProcess().MainModule.FileName;
                    string old = exe + ".old";
                    if (File.Exists(old)) File.Delete(old);
                }
                catch { }

                Mutex instance = AcquireInstance(mode == "--startup");
                if (instance == null)
                {
                    if (mode != "--startup") AlreadyRunning();
                    return 0;
                }
                try
                {
                    Config.Load();
                    Guard.Start();
                    try { RunTray(); }
                    finally { AutoEnable.Stop(); Guard.Stop(); }
                }
                finally { instance.Dispose(); }

                string restart = RestartAfterExit;
                if (!string.IsNullOrEmpty(restart))
                {
                    try { Process.Start(restart); }
                    catch (Exception ex) { DumpCrash(ex); }
                }
                return 0;
            }
            catch (Exception ex) { DumpCrash(ex); return 1; }
        }

        // 如果有旧实例（例如已被替换/删除的旧版本，或残留的计划任务实例）仍占着
        // 单实例互斥体，就结束它并接管，避免升级后弹出“已在运行”。
        private static Mutex AcquireInstance(bool startupMode)
        {
            bool first;
            Mutex m = new Mutex(false, SingletonName, out first);
            if (first) return m;
            m.Dispose();
            if (startupMode) return null;

            for (int attempt = 0; attempt < 40; attempt++)
            {
                if (attempt % 4 == 0) StopOtherInstances();
                Thread.Sleep(125);
                m = new Mutex(false, SingletonName, out first);
                if (first) return m;
                m.Dispose();
            }
            return null;
        }

        private static void StopOtherInstances()
        {
            int self = Process.GetCurrentProcess().Id;
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return; }
            foreach (Process p in all)
            {
                try
                {
                    if (p.Id == self) continue;
                    if (p.ProcessName.IndexOf("WmfCapGuard", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Guard.Log("single-instance: stopping old instance pid=" + p.Id);
                    p.Kill();
                    p.WaitForExit(1500);
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        // Keep WinForms initialization out of the first scan's path.
        private static void RunTray()
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => DumpCrash(e.ExceptionObject as Exception);
            Application.ThreadException += (s, e) => DumpCrash(e.Exception);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            AutoEnable.Configure();
            using (var tray = new TrayContext()) Application.Run(tray);
        }

        private static void AlreadyRunning()
        {
            MessageBox.Show("WmfCapGuard 已在运行，请查看系统托盘。", "WmfCapGuard");
        }

        private static void DumpCrash(Exception ex)
        {
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "wmfcapguard-crash.txt"), DateTime.Now + "\n" + ex); }
            catch { }
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private readonly NotifyIcon _tray;
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem _enabled = new ToolStripMenuItem("启用守护功能");
        private readonly ToolStripMenuItem _startup = new ToolStripMenuItem("开机自启动");
        private readonly Icon _icon;
        private MainForm _window;
        private bool _startupKnown;

        public TrayContext()
        {
            try { _icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            _menu.Items.Add("显示主窗口", null, (s, e) => ShowWindow());
            _menu.Items.Add("检查更新", null, (s, e) => CheckUpdate());
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_enabled);
            _menu.Items.Add(_startup);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("退出", null, (s, e) => ExitThread());
            _menu.Opening += (s, e) => LoadStartup();
            _enabled.Click += (s, e) => SetGuard(!Config.Enabled);
            _startup.Click += (s, e) => SetStartup(!Config.AutoStart);
            _tray = new NotifyIcon { Icon = _icon ?? SystemIcons.Application, ContextMenuStrip = _menu };
            _tray.DoubleClick += (s, e) => ShowWindow();
            RefreshState();
            _tray.Visible = true;
            Application.Idle += OnReady;
            if (!Config.StartHidden) ShowWindow();
        }

        private void OnReady(object sender, EventArgs e)
        {
            Application.Idle -= OnReady;
            if (_window != null) LoadStartup();
            if (Config.DelayAm || !string.IsNullOrEmpty(Config.AmDisabledLink) || File.Exists(AmDelayScript.ScriptPath))
                AmDelayScript.Sync();
        }

        private void LoadStartup()
        {
            if (_startupKnown) return;
            Config.AutoStart = Startup.Installed();
            _startupKnown = true;
            RefreshState();
        }

        internal void SetStartup(bool on)
        {
            bool ok = Startup.Set(on);
            Config.AutoStart = ok ? on : Startup.Installed();
            _startupKnown = true;
            RefreshState();
            Config.Save();
            if (!ok) MessageBox.Show("自启动设置失败，请查看运行日志。", "WmfCapGuard");
        }

        internal void SetGuard(bool on)
        {
            Guard.SetEnabled(on);
            AutoEnable.Configure();
            RefreshState();
            Config.Save();
        }

        private void RefreshState()
        {
            _enabled.Checked = Config.Enabled;
            _startup.Checked = Config.AutoStart;
            _tray.Text = Config.Enabled ? "WmfCapGuard — 守护中" : "WmfCapGuard — 已暂停";
            if (_window != null) _window.SyncChecks();
        }

        private void ShowWindow()
        {
            if (_window == null) _window = new MainForm(this, _tray.Icon);
            _window.Show();
            _window.WindowState = FormWindowState.Normal;
            _window.Activate();
            if (!_startupKnown) _window.BeginInvoke(new Action(LoadStartup));
        }

        private void CheckUpdate()
        {
            ShowWindow();
            if (_window != null) _window.StartUpdateCheck();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Application.Idle -= OnReady;
                _tray.Dispose();
                _menu.Dispose();
                if (_window != null) _window.Dispose();
                if (_icon != null) _icon.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
