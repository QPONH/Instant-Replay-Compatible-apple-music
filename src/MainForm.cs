using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace WmfCapGuardApp
{
    internal sealed class MainForm : Form
    {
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
        private readonly Label _lblState;
        private readonly Label _lblStats;
        private readonly TextBox _txtLog;
        private readonly System.Windows.Forms.Timer _uiTimer;
        private readonly Button _btnUpdate;
        private readonly TrayContext _tray;
        private bool _initializing = true;
        private bool _updating;
        private int _version = -1;


        private static CheckBox Option(string text, int top)
        {
            return new CheckBox { Text = text, Location = new Point(18, top), AutoSize = true };
        }

        private static NumericUpDown Interval(int x, int y)
        {
            return new NumericUpDown { Location = new Point(x, y), Width = 70, Minimum = 1, Maximum = 999 };
        }

        private static ComboBox UnitBox(int x, int y, int width, params string[] units)
        {
            var box = new ComboBox
            {
                Location = new Point(x, y), Width = width, DropDownStyle = ComboBoxStyle.DropDownList
            };
            box.Items.AddRange(units);
            return box;
        }

        public MainForm(TrayContext tray, Icon icon)
        {
            _tray = tray;
            Icon = icon;
            Text = "WmfCapGuard — 即时重放守护";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9f);
            AutoScroll = true;
            ClientSize = new Size(538, Math.Min(744, Screen.PrimaryScreen.WorkingArea.Height - 50));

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
            var lblVersion = new Label
            {
                Text = "v" + Updater.CurrentVersion,
                ForeColor = Color.Gray,
                Location = new Point(432, 22),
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
            _chkAutoStart = Option("开机自启动", 30);
            _chkStartHidden = Option("启动时不显示主窗口（仅托盘）", 66);
            _chkTrayOnClose = Option("关闭窗口时最小化到托盘（不退出）", 102);
            _chkEnabled = Option("启用守护功能（仅拦截 Apple Music 启动的实例）", 138);
            _chkAutoCheck = Option("自动保持即时重放开启", 178);
            _rbTimer = new RadioButton
            {
                Text = "定时检查",
                Location = new Point(38, 208),
                AutoSize = true
            };
            _numCheck = Interval(130, 204);
            _cmbUnit = UnitBox(208, 204, 86, "秒", "分", "时", "天", "周", "月");
            _rbEvent = new RadioButton
            {
                Text = "回放关闭时立即开启（事件触发，更省性能）",
                Location = new Point(38, 240),
                AutoSize = true
            };
            _chkDelayAm = Option("开机后延迟启动 Apple Music", 276);
            var lblDelay = new Label
            {
                Text = "延迟",
                Location = new Point(300, 278),
                AutoSize = true
            };
            _numDelay = Interval(338, 274);
            _cmbDelayUnit = UnitBox(416, 274, 60, "秒", "分");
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
            _btnUpdate = new Button
            {
                Text = "检查更新",
                Location = new Point(260, 694),
                Size = new Size(110, 30)
            };
            var btnExit = new Button
            {
                Text = "退出",
                Location = new Point(398, 694),
                Size = new Size(100, 30)
            };

            Controls.AddRange(new Control[] { lblTitle, lblSub, lblVersion, _lblState, _lblStats, grp, lblLog, _txtLog, btnOpenLog, btnHide, _btnUpdate, btnExit });

            _chkAutoStart.CheckedChanged += (s, e) => { if (_initializing) return; tray.SetStartup(_chkAutoStart.Checked); };
            _chkStartHidden.CheckedChanged += (s, e) => { if (_initializing) return; Config.StartHidden = _chkStartHidden.Checked; Config.Save(); };
            _chkTrayOnClose.CheckedChanged += (s, e) => { if (_initializing) return; Config.TrayOnClose = _chkTrayOnClose.Checked; Config.Save(); };
            _chkEnabled.CheckedChanged += (s, e) =>
            {
                if (_initializing) return;
                tray.SetGuard(_chkEnabled.Checked);
            };
            _chkAutoCheck.CheckedChanged += SaveReplaySettings;
            _rbTimer.CheckedChanged += SaveReplaySettings;
            _numCheck.ValueChanged += SaveReplaySettings;
            _cmbUnit.SelectedIndexChanged += SaveReplaySettings;
            _chkDelayAm.CheckedChanged += SaveDelaySettings;
            _numDelay.ValueChanged += SaveDelaySettings;
            _cmbDelayUnit.SelectedIndexChanged += SaveDelaySettings;

            btnOpenLog.Click += (s, e) =>
            {
                try { Process.Start("notepad.exe", "\"" + Config.LogPath + "\""); } catch { }
            };
            btnHide.Click += (s, e) => Hide();
            btnExit.Click += (s, e) => tray.ExitThread();
            _btnUpdate.Click += (s, e) => StartUpdateCheck();
            _uiTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _uiTimer.Tick += (s, e) => RefreshUi();
            VisibleChanged += (s, e) => { _uiTimer.Enabled = Visible; if (Visible) RefreshUi(); };
            FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing && Config.TrayOnClose)
                {
                    e.Cancel = true;
                    Hide();
                }
                else tray.ExitThread();
            };

            InitRuntime();
        }

        private void SaveReplaySettings(object sender, EventArgs e)
        {
            if (_initializing) return;
            Config.AutoCheck = _chkAutoCheck.Checked;
            Config.DetectMode = _rbTimer.Checked ? "timer" : "event";
            Config.CheckValue = (int)_numCheck.Value;
            Config.CheckUnit = UnitOfIndex(_cmbUnit.SelectedIndex);
            UpdateCheckControls();
            AutoEnable.Configure();
            Config.Save();
        }

        private void SaveDelaySettings(object sender, EventArgs e)
        {
            if (_initializing) return;
            Config.DelayAm = _chkDelayAm.Checked;
            Config.DelayValue = (int)_numDelay.Value;
            Config.DelayUnit = _cmbDelayUnit.SelectedIndex == 1 ? "minute" : "second";
            UpdateCheckControls();
            Config.Save();
            if (Config.DelayAm || sender == _chkDelayAm) AmDelayScript.Sync();
        }

        private void SetUpdateButton(string text, bool enabled)
        {
            if (_btnUpdate == null || _btnUpdate.IsDisposed) return;
            _btnUpdate.Text = text;
            _btnUpdate.Enabled = enabled;
        }

        internal void StartUpdateCheck()
        {
            if (_updating) return;
            _updating = true;
            SetUpdateButton("检查中…", false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                ReleaseInfo release = null;
                string error = null;
                try { release = Updater.Check(); }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    if (IsDisposed) return;
                    BeginInvoke(new Action(delegate { OnUpdateChecked(release, error); }));
                }
                catch { }
            });
        }

        private void OnUpdateChecked(ReleaseInfo release, string error)
        {
            if (error != null)
            {
                _updating = false;
                SetUpdateButton("检查更新", true);
                Guard.Log("update: check failed: " + error);
                MessageBox.Show(this, "检查更新失败：\n" + error, "WmfCapGuard",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (release == null || !Updater.IsNewer(release.Version, Updater.CurrentVersion))
            {
                _updating = false;
                SetUpdateButton("检查更新", true);
                string msg = "当前已是最新版本 v" + Updater.CurrentVersion + "。";
                if (release != null) msg += "\n（GitHub 最新版本：" + release.Tag + "）";
                Guard.Log("update: checked, latest=" + (release != null ? release.Tag : "?") +
                    " current=v" + Updater.CurrentVersion);
                MessageBox.Show(this, msg, "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Guard.Log("update: found " + release.Tag + " current=v" + Updater.CurrentVersion);
            var answer = MessageBox.Show(this,
                "发现新版本 " + release.Tag + "（当前 v" + Updater.CurrentVersion + "）。\n\n" +
                "是否立即下载并更新？\n更新完成后程序会自动重启。",
                "发现新版本", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
            {
                _updating = false;
                SetUpdateButton("检查更新", true);
                return;
            }
            SetUpdateButton("下载中…", false);
            ThreadPool.QueueUserWorkItem(delegate { DownloadAndApply(release); });
        }

        private void DownloadAndApply(ReleaseInfo release)
        {
            string error = null;
            try
            {
                string tmp = Path.Combine(Path.GetTempPath(), "WmfCapGuard-update.exe");
                Updater.Download(release.DownloadUrl, tmp);
                Updater.ApplyUpdate(tmp);
                Guard.Log("update: downloaded " + release.Tag + " from " + release.DownloadUrl);
            }
            catch (Exception ex) { error = ex.Message; }
            try
            {
                if (IsDisposed) return;
                BeginInvoke(new Action(delegate
                {
                    if (error != null)
                    {
                        _updating = false;
                        SetUpdateButton("检查更新", true);
                        Guard.Log("update failed: " + error);
                        MessageBox.Show(this, "更新失败：\n" + error, "WmfCapGuard",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    Guard.Log("update: restarting");
                    _tray.ExitThread();
                }));
            }
            catch { }
        }

        private void InitRuntime()
        {
            _initializing = true;
            _chkAutoStart.Checked = Config.AutoStart;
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
        }

        private static readonly string[] Units = { "second", "minute", "hour", "day", "week", "month" };
        private static string UnitOfIndex(int i) { return Units[Math.Max(0, i)]; }
        private static int IndexOfUnit(string u) { return Math.Max(0, Array.IndexOf(Units, u)); }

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

        internal void SyncChecks()
        {
            _initializing = true;
            _chkEnabled.Checked = Config.Enabled;
            _chkAutoStart.Checked = Config.AutoStart;
            _initializing = false;
            if (Visible) RefreshUi();
        }

        private void RefreshUi()
        {
            bool on = Config.Enabled;
            _lblState.Text = on ? "● 守护中（仅限 Apple Music）" : "○ 已暂停";
            _lblState.ForeColor = on ? Color.SeaGreen : Color.Firebrick;
            _lblStats.Text = Guard.Stats();
            int version = Volatile.Read(ref Guard.LogVersion);
            if (_version == version) return;
            try
            {
                if (File.Exists(Config.LogPath))
                {
                    using (var fs = new FileStream(Config.LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        fs.Position = Math.Max(0, fs.Length - 65536);
                        using (var reader = new StreamReader(fs, Encoding.UTF8))
                        {
                            if (fs.Position > 0) reader.ReadLine();
                            var lines = new System.Collections.Generic.Queue<string>(80);
                            string line;
                            while ((line = reader.ReadLine()) != null)
                            {
                                if (lines.Count == 80) lines.Dequeue();
                                lines.Enqueue(line);
                            }
                            _txtLog.Text = string.Join(Environment.NewLine, lines);
                            _txtLog.SelectionStart = _txtLog.TextLength;
                            _txtLog.ScrollToCaret();
                        }
                    }
                }
                _version = version;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _uiTimer != null) _uiTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
