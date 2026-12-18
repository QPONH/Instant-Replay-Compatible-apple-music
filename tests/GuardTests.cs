using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using WmfCapGuardApp;

internal static class GuardTests
{
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("FAIL: " + label);
        Console.WriteLine("PASS: " + label);
    }

    private static Process Launch(string name, string args)
    {
        return Process.Start(new ProcessStartInfo(Path.GetFullPath(name), args)
            { UseShellExecute = false, CreateNoWindow = true });
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1)
            {
                if (args[0] == "child") { Thread.Sleep(5000); return 0; }
                using (var child = Launch(args[0], "child"))
                {
                    File.WriteAllText("pid", child.Id.ToString());
                    return child.WaitForExit(7000) ? child.ExitCode : 2;
                }
            }
            string name = Path.GetFileNameWithoutExtension(System.Windows.Forms.Application.ExecutablePath);
            string target = "W" + name + ".exe";
            string other = "Other" + name + ".exe";
            string parent = "Parent" + name + ".exe";
            Config.Dir = Environment.CurrentDirectory;
            Config.FilePath = Path.GetFullPath("config.ini");
            Config.LogPath = Path.GetFullPath("test.log");
            File.WriteAllText(Config.FilePath, "enabled=0\ncheckseconds=3600\ndetectmode=event ; comment\n");
            Config.Load();
            Check(!Config.Enabled && Config.CheckSeconds == 3600 && Config.DetectMode == "event", "configuration");
            Config.CheckValue = 999;
            Config.CheckUnit = "month";
            Config.Save();
            Config.CheckValue = 1;
            Config.Load();
            Check(Config.CheckSeconds == 2589408000L, "long intervals and save/load");
            Check(AutoEnable.ParseCount("0\r\n2\r\n") == 2 && AutoEnable.ParseCount("0\nN/A") < 0 &&
                AutoEnable.ParseCount("") < 0 && AutoEnable.ParseCount("0") == 0, "multiple GPUs and query errors");
            Check(Guard.AllowedParent("applemusic.exe") && Guard.AllowedParent("AMPLibraryAgent.exe")
                && !Guard.AllowedParent("OtherAppleMusic.exe"), "exact parent allowlist");

            using (var unrelated = Launch(target, "child"))
            using (var wrongName = Launch(parent, other))
            {
                WaitForPid();
                File.Delete("pid");
                using (var allowed = Launch(parent, target))
                {
                    WaitForPid();
                    Guard.Start();
                    try
                    {
                        Thread.Sleep(400);
                        Check(!allowed.HasExited && !File.Exists("test.log"), "paused startup does no work");
                        Guard.SetEnabled(true);
                        Check(allowed.WaitForExit(2500) && allowed.ExitCode == 1, "allowed child intercepted on resume");
                        Check(!unrelated.HasExited && !wrongName.HasExited, "unrelated parent and wrong child left alone");
                        File.Delete("pid");
                        using (var next = Launch(parent, target))
                            Check(next.WaitForExit(2500) && next.ExitCode == 1, "new child intercepted while active");
                        Thread.Sleep(150);
                        Check(Guard.Stats().Contains(" 2 "), "successful interceptions counted once");
                    }
                    finally { Guard.Stop(); }
                }
                Check(unrelated.WaitForExit(6500) && unrelated.ExitCode == 0 && wrongName.WaitForExit(6500)
                    && wrongName.ExitCode == 0, "unrelated children exit naturally");
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void WaitForPid()
    {
        for (int i = 0; i < 200 && !File.Exists("pid"); i++) Thread.Sleep(10);
        if (!File.Exists("pid")) throw new Exception("test helper failed");
    }
}
