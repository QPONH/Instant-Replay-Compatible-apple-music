// WmfCapGuard - keeps NVIDIA Instant Replay alive while Apple Music runs.
//
// Root cause (see report): Apple Music's AMPLibraryAgent.exe launches
// WMFCapabilities.exe shortly after startup. That process initialises the
// protected-media capability path which makes DWM mark the whole desktop as
// protected content; NvFBC then refuses to grab frames and Instant Replay
// auto-disables. Terminating WMFCapabilities.exe within its first few
// milliseconds prevents that state, while Apple Music keeps working normally
// (library + playback verified on this machine).
//
// Usage:
//   WmfCapGuard.exe              run in foreground, log next to exe
//   WmfCapGuard.exe --once       run one pass (diagnostics)
//   WmfCapGuard.exe --log <file> custom log path
//   WmfCapGuard.exe --interval <ms> poll interval (default 5)
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static class WmfCapGuard
{
    private const string TargetExe = "WMFCapabilities.exe";
    private const uint TH32CS_SNAPPROCESS = 0x00000002;
    private const uint PROCESS_TERMINATE = 0x0001;

    private static readonly object LogLock = new object();
    private static string _logPath;
    private static long _killed;
    private static string _debugTail = "";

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
    private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("ntdll.dll")]
    private static extern int NtTerminateProcess(IntPtr process, int status);

    private static void Log(string msg)
    {
        string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg;
        lock (LogLock)
        {
            try { File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8); }
            catch { }
        }
        Console.WriteLine(line);
    }

    private static bool IsTarget(uint pid)
    {
        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return false;
        try
        {
            var e = new PROCESSENTRY32W();
            e.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
            if (!Process32FirstW(snap, ref e)) return false;
            do
            {
                if (e.th32ProcessID == pid &&
                    string.Equals(e.szExeFile, TargetExe, StringComparison.OrdinalIgnoreCase))
                    return true;
            } while (Process32NextW(snap, ref e));
            return false;
        }
        finally { CloseHandle(snap); }
    }

    private static int Scan()
    {
        int total = 0;
        _debugTail = "";
        IntPtr snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1))
        {
            Log("snapshot failed: " + Marshal.GetLastWin32Error());
            return -1;
        }
        try
        {
            var e = new PROCESSENTRY32W();
            e.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
            if (!Process32FirstW(snap, ref e))
            {
                Log("Process32First failed: " + Marshal.GetLastWin32Error());
                return -2;
            }
            do
            {
                total++;
                if (total <= 20) _debugTail += e.szExeFile + ";";
                if (!string.Equals(e.szExeFile, TargetExe, StringComparison.OrdinalIgnoreCase))
                    continue;
                uint pid = e.th32ProcessID;
                IntPtr h = OpenProcess(PROCESS_TERMINATE, false, pid);
                if (h == IntPtr.Zero)
                {
                    Log("open failed pid=" + pid + " err=" + Marshal.GetLastWin32Error());
                    continue;
                }
                try
                {
                    int st = NtTerminateProcess(h, 1);
                    _killed++;
                    Log("killed pid=" + pid + " ntstatus=0x" + ((uint)st).ToString("X8") +
                        " total=" + _killed);
                }
                finally { CloseHandle(h); }
            } while (Process32NextW(snap, ref e));
        }
        finally { CloseHandle(snap); }
        return total;
    }

    private static int Main(string[] args)
    {
        string exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        _logPath = Path.Combine(exeDir, "guard.log");
        bool once = false;
        int interval = 5;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--once") once = true;
            else if (args[i] == "--log" && i + 1 < args.Length) _logPath = args[++i];
            else if (args[i] == "--interval" && i + 1 < args.Length)
            {
                int v; if (int.TryParse(args[++i], out v) && v > 0) interval = v;
            }
        }

        bool createdNew;
        using (var mutex = new Mutex(true, "Local\\WmfCapGuard.Singleton", out createdNew))
        {
            if (!createdNew && !once)
            {
                Console.WriteLine("WmfCapGuard already running.");
                return 2;
            }

            Log("guard start  pid=" + System.Diagnostics.Process.GetCurrentProcess().Id +
                "  target=" + TargetExe + "  interval=" + interval + "ms" +
                "  ptr=" + IntPtr.Size + "  user=" + Environment.UserName);

            long loops = 0;
            while (true)
            {
                loops++;
                try
                {
                    int seen = Scan();
                    if (loops == 1)
                        Log("first pass: enum=" + seen + " struct=" +
                            Marshal.SizeOf(typeof(PROCESSENTRY32W)));
                }
                catch (Exception ex) { Log("scan error: " + ex.Message); }

                if (once) break;
                Thread.Sleep(interval);
            }

            Log("guard stop  killed=" + _killed + " loops=" + loops);
            return 0;
        }
    }
}
