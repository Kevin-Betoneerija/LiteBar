using System;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace LiteBar
{
    /// <summary>
    /// Käivitab LiteBari Windowsiga kaasa, administraatori õigusi ei vaja.
    /// 1) Ajastatud ülesanne "sisselogimisel": käivitub kohe, ilma Windowsi käivitusrakenduste viiteta.
    /// 2) Registri Run-võti varuks, kui ülesannet ei lubata luua. Topeltkäivitust takistab mutex.
    /// </summary>
    internal static class AutoStart
    {
        const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "LiteBar";
        static bool? applied;
        static readonly object gate = new object();

        static string TaskName { get { return "LiteBar " + Environment.UserName; } }

        public static void Apply(bool enable)
        {
            if (applied.HasValue && applied.Value == enable) return;
            applied = enable;
            string exe = Assembly.GetExecutingAssembly().Location;
            SetRunKey(enable, exe);
            // Taustal, et käivitus ei jääks selle taha ootama
            ThreadPool.QueueUserWorkItem(delegate { lock (gate) SetTask(applied.Value, exe); });
        }

        static void SetRunKey(bool enable, string exe)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath, true))
                {
                    if (k == null) return;
                    if (enable)
                    {
                        string want = "\"" + exe + "\" --autostart";
                        string cur = k.GetValue(ValueName) as string;
                        if (cur != want) k.SetValue(ValueName, want);
                    }
                    else if (k.GetValue(ValueName) != null)
                    {
                        k.DeleteValue(ValueName, false);
                    }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        static void SetTask(bool enable, string exe)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service");
                if (t == null) return;
                dynamic service = Activator.CreateInstance(t);
                service.Connect();
                dynamic folder = service.GetFolder("\\");
                if (!enable)
                {
                    try { folder.DeleteTask(TaskName, 0); } catch { }
                    return;
                }
                // 6 = loo või uuenda, 3 = sisseloginud kasutaja
                folder.RegisterTask(TaskName, TaskXml(exe), 6, null, null, 3, null);
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        static string TaskXml(string exe)
        {
            string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>"
                + "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                + "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + user + "</UserId></LogonTrigger></Triggers>"
                + "<Principals><Principal id=\"Author\"><UserId>" + user + "</UserId>"
                + "<LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"
                + "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>"
                + "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>"
                + "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>"
                + "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>5</Priority></Settings>"
                + "<Actions Context=\"Author\"><Exec>"
                + "<Command>" + SecurityElement.Escape(exe) + "</Command><Arguments>--autostart</Arguments>"
                + "<WorkingDirectory>" + SecurityElement.Escape(Path.GetDirectoryName(exe)) + "</WorkingDirectory>"
                + "</Exec></Actions></Task>";
        }
    }
}
