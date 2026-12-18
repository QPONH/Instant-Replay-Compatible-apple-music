using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WmfCapGuardApp
{
    internal static class Guard
    {
        private const string Target = "WMFCapabilities.exe";
        private const uint Query = 0x1000, Terminate = 1;
        private static readonly ManualResetEvent Active = new ManualResetEvent(false);
        private static readonly object Gate = new object();
        private static readonly object LogLock = new object();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static volatile bool _stop;
        private static Thread _worker;
        private static uint _session;
        private static long _lastWarning = -30000;
        private static long _fastUntil;
        private static uint _musicPid, _agentPid;
        private static long _kills;
        private static string _last = "尚未拦截";
        internal static int LogVersion;

        // A fixed UTF-16 buffer avoids marshalling a managed string for every process.
        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct Entry
        {
            public uint Size, Usage, Pid;
            public IntPtr Heap;
            public uint Module, Threads, Parent;
            public int Priority;
            public uint Flags;
            public fixed ushort Name[260];
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern unsafe bool Process32FirstW(IntPtr snapshot, Entry* entry);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern unsafe bool Process32NextW(IntPtr snapshot, Entry* entry);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr handle, uint code);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr handle, uint flags, StringBuilder path, ref int length);
        [DllImport("kernel32.dll")]
        private static extern bool ProcessIdToSessionId(uint pid, out uint session);
        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")]
        private static extern bool GetProcessTimes(IntPtr h, out long created, out long exit, out long kernel, out long user);

        public static void Start()
        {
            if (!ProcessIdToSessionId(GetCurrentProcessId(), out _session))
                throw new InvalidOperationException("无法识别当前会话。");
            SetEnabled(Config.Enabled);
            _worker = new Thread(Loop) { IsBackground = true, Name = "WmfCapGuard" };
            _worker.Start();
        }

        public static void SetEnabled(bool on)
        {
            lock (Gate)
            {
                Config.Enabled = on;
                if (on)
                {
                    Interlocked.Exchange(ref _fastUntil, Clock.ElapsedMilliseconds + 60000);
                    Active.Set();
                }
                else Active.Reset();
            }
        }

        public static void Stop()
        {
            lock (Gate) _stop = true;
            Active.Set();
            if (_worker != null) _worker.Join(500);
        }

        private static void Loop()
        {
            bool first = true;
            while (true)
            {
                Active.WaitOne();
                if (_stop) return;
                try
                {
                    if (Scan() && first)
                    {
                        first = false;
                        long ms = Program.StartupClock.ElapsedMilliseconds;
                        ThreadPool.QueueUserWorkItem(delegate { Log("first scan complete: " + ms + " ms from Main"); });
                    }
                }
                catch (Exception ex) { Warn(ex.Message); }
                Thread.Sleep(Clock.ElapsedMilliseconds < Interlocked.Read(ref _fastUntil) ? 5 : 20);
            }
        }

        // Only ASCII filenames are compared here. No managed allocations in the normal scan.
        private static unsafe bool Matches(ushort* name, string expected)
        {
            for (int i = 0; i < expected.Length; i++)
                if ((name[i] | 32) != (expected[i] | 32)) return false;
            return name[expected.Length] == 0;
        }

        private static unsafe bool Scan()
        {
            long snapshotTime = DateTime.UtcNow.ToFileTimeUtc();
            IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == new IntPtr(-1) || snap == IntPtr.Zero)
            {
                Warn("snapshot error " + Marshal.GetLastWin32Error());
                return false;
            }
            try
            {
                Entry e = new Entry { Size = (uint)sizeof(Entry) };
                uint music = 0, agent = 0;
                if (!Process32FirstW(snap, &e)) throw new System.ComponentModel.Win32Exception();
                do
                {
                    if (_stop || !Config.Enabled) return false;
                    if (Matches(e.Name, Target)) CheckTarget(e.Pid, e.Parent, snapshotTime);
                    else if ((e.Name[0] | 32) == 'a')
                    {
                        if (Matches(e.Name, "AppleMusic.exe")) music = e.Pid;
                        else if (Matches(e.Name, "AMPLibraryAgent.exe")) agent = e.Pid;
                    }
                } while (Process32NextW(snap, &e));
                int error = Marshal.GetLastWin32Error();
                if (error != 18) throw new System.ComponentModel.Win32Exception(error);
                if ((music != 0 && music != _musicPid) || (agent != 0 && agent != _agentPid))
                    Interlocked.Exchange(ref _fastUntil, Clock.ElapsedMilliseconds + 60000);
                _musicPid = music;
                _agentPid = agent;
                return true;
            }
            finally { CloseHandle(snap); }
        }

        private static string ImageName(IntPtr handle)
        {
            int size = 1024;
            var path = new StringBuilder(size);
            return QueryFullProcessImageName(handle, 0, path, ref size) ? Path.GetFileName(path.ToString()) : "";
        }

        private static bool SameSession(uint pid)
        {
            uint session;
            return ProcessIdToSessionId(pid, out session) && session == _session;
        }

        internal static bool AllowedParent(string name)
        {
            return string.Equals(name, "AMPLibraryAgent.exe", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "AppleMusic.exe", StringComparison.OrdinalIgnoreCase);
        }

        private static void CheckTarget(uint pid, uint parentPid, long snapshotTime)
        {
            if (!SameSession(pid) || !SameSession(parentPid)) return;
            IntPtr parent = OpenProcess(Query, false, parentPid);
            if (parent == IntPtr.Zero) return;
            try
            {
                if (!AllowedParent(ImageName(parent))) return;
                IntPtr child = OpenProcess(Query | Terminate, false, pid);
                if (child == IntPtr.Zero) { Warn("open pid=" + pid + " error " + Marshal.GetLastWin32Error()); return; }
                try
                {
                    // Recheck the opened handles before acting. Reject recycled parent IDs.
                    long p, c, x, k, u;
                    if (!string.Equals(ImageName(child), Target, StringComparison.OrdinalIgnoreCase) ||
                        !GetProcessTimes(parent, out p, out x, out k, out u) ||
                        !GetProcessTimes(child, out c, out x, out k, out u) || p > c || c > snapshotTime) return;
                    lock (Gate)
                    {
                        if (_stop || !Config.Enabled) return;
                        if (!TerminateProcess(child, 1))
                        {
                            Warn("terminate pid=" + pid + " error " + Marshal.GetLastWin32Error());
                            return;
                        }
                        _kills++;
                        _last = DateTime.Now.ToString("HH:mm:ss") + "  pid=" + pid;
                    }
                    Log("killed " + Target + " pid=" + pid + " parent=" + parentPid + " (total " + _kills + ")");
                }
                finally { CloseHandle(child); }
            }
            finally { CloseHandle(parent); }
        }

        public static string Stats()
        {
            lock (Gate) return "累计拦截 " + _kills + " 次    最近：" + _last;
        }

        private static void Warn(string message)
        {
            long now = Clock.ElapsedMilliseconds;
            if (now - _lastWarning < 30000) return;
            _lastWarning = now;
            Log("guard: " + message);
        }

        public static void Log(string msg)
        {
            lock (LogLock)
            {
                try
                {
                    Directory.CreateDirectory(Config.Dir);
                    File.AppendAllText(Config.LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                        "  " + msg + Environment.NewLine, Encoding.UTF8);
                    Interlocked.Increment(ref LogVersion);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
