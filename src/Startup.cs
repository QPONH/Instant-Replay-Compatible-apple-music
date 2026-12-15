using System;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;

namespace WmfCapGuardApp
{
    internal static class Startup
    {
        private static string TaskName
        {
            get { using (var id = WindowsIdentity.GetCurrent()) return "WmfCapGuard-" + id.User.Value; }
        }

        private static dynamic Root()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            service.Connect();
            return service;
        }

        private static void Register()
        {
            dynamic service = Root();
            dynamic task = service.NewTask(0);
            string user;
            using (var id = WindowsIdentity.GetCurrent()) user = id.User.Value;
            task.RegistrationInfo.Description = "WmfCapGuard - Instant Replay guard";
            task.Principal.UserId = user;
            task.Principal.LogonType = 3; // TASK_LOGON_INTERACTIVE_TOKEN
            task.Principal.RunLevel = 0;
            task.Settings.DisallowStartIfOnBatteries = false;
            task.Settings.StopIfGoingOnBatteries = false;
            task.Settings.ExecutionTimeLimit = "PT0S";
            task.Settings.Priority = 5; // normal process priority
            task.Settings.MultipleInstances = 2;
            dynamic trigger = task.Triggers.Create(9); // TASK_TRIGGER_LOGON
            trigger.UserId = user;
            dynamic action = task.Actions.Create(0);
            action.Path = Application.ExecutablePath;
            action.Arguments = "--startup";
            action.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
            service.GetFolder("\\").RegisterTaskDefinition(TaskName, task, 6, user, null, 3);
        }

        private static void Shortcut()
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            dynamic link = shell.CreateShortcut(Config.StartupLnk);
            link.TargetPath = Application.ExecutablePath;
            link.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
            link.Arguments = "--startup";
            link.WindowStyle = 1;
            link.Description = "WmfCapGuard - Instant Replay guard";
            link.Save();
            if (!File.Exists(Config.StartupLnk)) throw new IOException("未能创建启动快捷方式。");
        }

        public static bool Installed()
        {
            if (File.Exists(Config.StartupLnk)) return true;
            try { return (bool)Root().GetFolder("\\").GetTask(TaskName).Enabled; }
            catch { return false; }
        }

        public static bool Set(bool on)
        {
            try
            {
                if (on)
                {
                    try
                    {
                        Register();
                    }
                    catch (Exception ex)
                    {
                        Shortcut();
                        Guard.Log("startup: shortcut fallback (" + ex.Message + ")");
                        return true;
                    }
                    File.Delete(Config.StartupLnk);
                    Guard.Log("startup: logon task");
                }
                else
                {
                    File.Delete(Config.StartupLnk);
                    try { Root().GetFolder("\\").DeleteTask(TaskName, 0); }
                    catch (Exception ex)
                    {
                        if (ex.HResult != unchecked((int)0x80070002) && ex.HResult != unchecked((int)0x80070003)) throw;
                    }
                }
                return true;
            }
            catch (Exception ex) { Guard.Log("startup change failed: " + ex.Message); return false; }
        }
    }
}
