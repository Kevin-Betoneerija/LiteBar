using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace LiteBar
{
    internal class StartupApp
    {
        public string Name;
        public string RunningExe;     // töötava protsessi fail
        public uint Pid;
        public string LaunchFile;     // mida käivitada, kui akent pole
        public string LaunchArgs = "";
    }

    /// <summary>Windowsiga kaasa käivituma lubatud rakendused, mis praegu töötavad.
    /// (Seadetes „Käivitusrakendused“ sees.)</summary>
    internal static class StartupApps
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetApplicationUserModelId(IntPtr process, ref uint length, StringBuilder id);

        class Entry
        {
            public string Name, Exe, Args, Child;   // Child: Update.exe käivitatav päris programm
            public string Package;                  // poe rakenduse paketi nimi
        }

        public static List<StartupApp> Running()
        {
            List<StartupApp> result = new List<StartupApp>();
            try
            {
                List<Entry> entries = new List<Entry>();
                ReadRun(entries, Registry.CurrentUser, RunKey, "Run");
                ReadRun(entries, Registry.LocalMachine, RunKey, "Run");
                ReadRun(entries, Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32");
                ReadFolder(entries, Registry.CurrentUser, Environment.GetFolderPath(Environment.SpecialFolder.Startup));
                ReadFolder(entries, Registry.LocalMachine, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
                ReadPackaged(entries);
                Match(entries, result);
            }
            catch (Exception ex) { Program.Log(ex); }
            return result;
        }

        /// <summary>StartupApproved: paaritu esimene bait tähendab, et kasutaja on selle keelanud.</summary>
        static bool Enabled(RegistryKey root, string list, string name)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(Approved + list))
                {
                    if (k == null) return true;
                    byte[] data = k.GetValue(name) as byte[];
                    return data == null || data.Length == 0 || (data[0] & 1) == 0;
                }
            }
            catch { return true; }
        }

        static void ReadRun(List<Entry> list, RegistryKey root, string path, string approvedList)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(path))
                {
                    if (k == null) return;
                    foreach (string name in k.GetValueNames())
                    {
                        string cmd = k.GetValue(name) as string;
                        if (string.IsNullOrEmpty(cmd) || !Enabled(root, approvedList, name)) continue;
                        Entry e = Parse(Environment.ExpandEnvironmentVariables(cmd));
                        if (e == null) continue;
                        e.Name = name;
                        list.Add(e);
                    }
                }
            }
            catch { }
        }

        static void ReadFolder(List<Entry> list, RegistryKey root, string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir, "*.lnk"))
                {
                    if (!Enabled(root, "StartupFolder", Path.GetFileName(f))) continue;
                    string target = ShellHelper.ResolveTarget(f);
                    if (string.IsNullOrEmpty(target)) continue;
                    Entry e = new Entry();
                    e.Exe = target;
                    e.Name = Path.GetFileNameWithoutExtension(f);
                    list.Add(e);
                }
            }
            catch { }
        }

        static Entry Parse(string cmd)
        {
            cmd = cmd.Trim();
            string exe, args;
            if (cmd.StartsWith("\""))
            {
                int q = cmd.IndexOf('"', 1);
                if (q < 0) return null;
                exe = cmd.Substring(1, q - 1);
                args = cmd.Substring(q + 1).Trim();
            }
            else
            {
                int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (i < 0) return null;
                exe = cmd.Substring(0, i + 4);
                args = cmd.Substring(i + 4).Trim();
            }
            Entry e = new Entry();
            e.Exe = exe;
            e.Args = args;
            int p = args.IndexOf("--processStart", StringComparison.OrdinalIgnoreCase);
            if (p >= 0)
            {
                string rest = args.Substring(p + 14).TrimStart(' ', '=', '"');
                int end = rest.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (end >= 0) e.Child = rest.Substring(0, end + 4);
            }
            return e;
        }

        /// <summary>Poe rakenduste (nt Spotify, WhatsApp) käivitusülesanded: State 2 või 4 = lubatud.</summary>
        static void ReadPackaged(List<Entry> list)
        {
            const string root = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(root))
                {
                    if (k == null) return;
                    foreach (string family in k.GetSubKeyNames())
                    {
                        using (RegistryKey app = k.OpenSubKey(family))
                        {
                            if (app == null) continue;
                            foreach (string task in app.GetSubKeyNames())
                            {
                                using (RegistryKey t = app.OpenSubKey(task))
                                {
                                    object state = t == null ? null : t.GetValue("State");
                                    int cut = family.LastIndexOf('_');
                                    if (!(state is int) || ((int)state != 2 && (int)state != 4) || cut <= 0) continue;
                                    Entry e = new Entry();
                                    e.Package = family.Substring(0, cut);
                                    e.Name = e.Package;
                                    list.Add(e);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        static bool Matches(Entry e, string path)
        {
            if (e.Package != null)
                return path.IndexOf("\\WindowsApps\\" + e.Package + "_", StringComparison.OrdinalIgnoreCase) >= 0;
            if (string.Equals(e.Exe, path, StringComparison.OrdinalIgnoreCase)) return true;
            if (e.Child != null)
            {
                string dir = Path.GetDirectoryName(e.Exe);
                return !string.IsNullOrEmpty(dir) && path.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(Path.GetFileName(path), e.Child, StringComparison.OrdinalIgnoreCase);
            }
            return DockUi.BelongsTo(e.Exe, path);
        }

        static void Match(List<Entry> entries, List<StartupApp> result)
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
            string own = System.Reflection.Assembly.GetExecutingAssembly().Location;
            Dictionary<string, uint> running = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (Process p in Process.GetProcesses())
            {
                string path = WindowTracker.ExePath((uint)p.Id);
                if (path != null && !running.ContainsKey(path)) running[path] = (uint)p.Id;
                p.Dispose();
            }

            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Entry e in entries)
            {
                foreach (KeyValuePair<string, uint> r in running)
                {
                    bool match = false;
                    try { match = Matches(e, r.Key); }
                    catch { }
                    if (!match) continue;
                    // Windowsi enda teenused ja LiteBar ise ei kuulu nimekirja
                    if (r.Key.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(r.Key, own, StringComparison.OrdinalIgnoreCase) || !used.Add(r.Key)) break;

                    StartupApp a = new StartupApp();
                    a.RunningExe = r.Key;
                    a.Pid = r.Value;
                    a.Name = Describe(r.Key, e.Name);
                    string aumid = e.Package != null ? Aumid(r.Value) : null;
                    if (aumid != null) { a.LaunchFile = "explorer.exe"; a.LaunchArgs = "shell:AppsFolder\\" + aumid; }
                    else if (e.Child != null) { a.LaunchFile = e.Exe; a.LaunchArgs = "--processStart " + e.Child; }
                    else a.LaunchFile = r.Key;
                    result.Add(a);
                    break;
                }
            }
        }

        static string Describe(string path, string fallback)
        {
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                if (!string.IsNullOrEmpty(v.FileDescription) && v.FileDescription.Trim().Length > 0) return v.FileDescription.Trim();
                if (!string.IsNullOrEmpty(v.ProductName) && v.ProductName.Trim().Length > 0) return v.ProductName.Trim();
            }
            catch { }
            return fallback;
        }

        static string Aumid(uint pid)
        {
            try
            {
                IntPtr h = Native.OpenProcess(0x1000, false, pid);
                if (h == IntPtr.Zero) return null;
                try
                {
                    uint length = 512;
                    StringBuilder sb = new StringBuilder(512);
                    return GetApplicationUserModelId(h, ref length, sb) == 0 ? sb.ToString() : null;
                }
                finally { Native.CloseHandle(h); }
            }
            catch { return null; }
        }
    }
}
