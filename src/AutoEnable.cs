using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WmfCapGuardApp
{
    internal static class AutoEnable
    {
        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        private const byte VK_MENU = 0x12;
        private const byte VK_SHIFT = 0x10;
        private const byte VK_F10 = 0x79;

        private static readonly string CaptureLogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"NVIDIA Corporation\ShadowPlay\CaptureCore.log");

        private static readonly object Gate = new object();
        private static System.Threading.Timer _timer;
        private static int _generation;
        private static bool _busy, _startup, _retry;
        private static long _pos = -1, _next, _cooldown;
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static string _carry = "";

        public static void Configure()
        {
            lock (Gate)
            {
                Stop();
                if (!Config.AutoCheck || !Config.Enabled) return;
                _startup = true;
                _retry = false;
                _pos = -1;
                _carry = "";
                _next = Clock.ElapsedMilliseconds + (Config.DetectMode == "event" ? 4000L : Math.Min(4000L, Config.CheckSeconds * 1000));
                _timer = new System.Threading.Timer(Tick, _generation, 1000, 1000);
            }
        }

        public static void Stop()
        {
            lock (Gate)
            {
                _generation++;
                if (_timer != null) _timer.Dispose();
                _timer = null;
            }
        }

        private static bool Current(int id)
        {
            lock (Gate) return id == _generation && Config.Enabled && Config.AutoCheck;
        }

        private static void Tick(object state)
        {
            int id = (int)state;
            bool events, startup;
            long position;
            string carry;
            lock (Gate)
            {
                if (_busy || !Current(id)) return;
                _busy = true;
                events = Config.DetectMode == "event";
                startup = _startup;
                position = _pos;
                carry = _carry;
            }
            try
            {
                bool closed = events && ReadIncrement(ref position, ref carry);
                long now = Clock.ElapsedMilliseconds;
                lock (Gate)
                {
                    if (!Current(id)) return;
                    _pos = position;
                    _carry = carry;
                    if (!closed && ((!startup && events && !_retry) || now < _next)) return;
                    if (now < _cooldown) return;
                    _startup = false;
                    _retry = false;
                    _next = now + Config.CheckSeconds * 1000;
                }
                int count = QuerySessionCount();
                if (count < 0) { Guard.Log("nvidia-smi query failed"); return; }
                if (count > 0) return;
                lock (Gate)
                {
                    if (!Current(id)) return;
                    _cooldown = Clock.ElapsedMilliseconds + 10000;
                    Hotkey();
                }
                Guard.Log("auto-check(" + (closed ? "event" : startup ? "startup" : "timer") + "): sent Alt+Shift+F10");
                Thread.Sleep(2500);
                if (!Current(id)) return;
                int after = QuerySessionCount();
                Guard.Log("encoder sessions after hotkey: " + after);
                // At logon the overlay can still be loading. Re-query before one delayed retry.
                lock (Gate)
                {
                    if (events && (startup || closed) && after == 0 && Current(id))
                    {
                        _retry = true;
                        _next = _cooldown;
                    }
                }
            }
            catch (Exception ex) { Guard.Log("auto-check error: " + ex.Message); }
            finally { lock (Gate) _busy = false; }
        }

        private static bool ReadIncrement(ref long pos, ref string carry)
        {
            try
            {
                var file = new FileInfo(CaptureLogPath);
                if (!file.Exists) { pos = 0; carry = ""; return false; }
                if (pos < 0) { pos = file.Length; return false; }
                if (file.Length == pos) return false;
                using (var fs = new FileStream(CaptureLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length < pos) { pos = 0; carry = ""; }
                    fs.Position = pos;
                    var buf = new byte[(int)Math.Min(fs.Length - pos, 1048576)];
                    int n = fs.Read(buf, 0, buf.Length);
                    pos += n;
                    string chunk = carry + Encoding.UTF8.GetString(buf, 0, n);
                    bool closed = LooksClosed(chunk);
                    carry = closed ? "" : chunk.Substring(Math.Max(0, chunk.Length - 32));
                    return closed;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static int ParseCount(string output)
        {
            int count = -1;
            foreach (string row in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int n;
                if (!int.TryParse(row.Trim(), out n) || n < 0) return -1;
                count = Math.Max(n, count);
            }
            return count;
        }

        private static int QuerySessionCount()
        {
            try
            {
                var psi = new ProcessStartInfo("nvidia-smi.exe",
                    "--query-gpu=encoder.stats.sessionCount --format=csv,noheader,nounits")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    var output = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(4000)) { p.Kill(); return -1; }
                    if (p.ExitCode != 0 || !output.Wait(500)) return -1;
                    return ParseCount(output.Result);
                }
            }
            catch { return -1; }
        }

        private static bool LooksClosed(string text)
        {
            return text.IndexOf("DVR Active = false", StringComparison.Ordinal) >= 0
                || text.IndexOf("Auto-Disable IR Session", StringComparison.Ordinal) >= 0
                || text.IndexOf("IsDVRDisableRequired YES", StringComparison.Ordinal) >= 0;
        }

        private static void Hotkey()
        {
            keybd_event(VK_MENU, 0, 0, UIntPtr.Zero);
            keybd_event(VK_SHIFT, 0, 0, UIntPtr.Zero);
            keybd_event(VK_F10, 0, 0, UIntPtr.Zero);
            keybd_event(VK_F10, 0, 2, UIntPtr.Zero);
            keybd_event(VK_SHIFT, 0, 2, UIntPtr.Zero);
            keybd_event(VK_MENU, 0, 2, UIntPtr.Zero);
        }
    }
}
