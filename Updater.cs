using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace LiteBar
{
    /// <summary>
    /// Uuendab LiteBari GitHubi hoidlast: laeb uue lähtekoodi, ehitab selle Windowsi kompilaatoriga ja taaskäivitub.
    /// Kui ehitus või käivitus ebaõnnestub, jääb vana versioon tööle.
    /// </summary>
    internal static class Updater
    {
        const string VersionUrl = "https://raw.githubusercontent.com/Kevin-Betoneerija/LiteBar/main/VERSION.txt";
        const string ZipUrl = "https://github.com/Kevin-Betoneerija/LiteBar/archive/refs/heads/main.zip";
        const string OkEventName = "LiteBar_UpdateOk";
        const int FirstCheckSeconds = 30;
        const int CheckMinutes = 5;

        static bool ready;                 // uus exe on ehitatud ja ootab paigaldamist
        static string readyVersion;
        static int busy;
        static DateTime nextCheck;
        static DispatcherTimer timer;

        /// <summary>Tõene, kui programm suletakse uuenduse paigaldamiseks.</summary>
        public static bool InstallRequested;

        static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }
        static string AppDir { get { return Path.GetDirectoryName(ExePath); } }

        static string DataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteBar"); }
        }
        static string WorkDir { get { return Path.Combine(DataDir, "update"); } }
        static string BadFile { get { return Path.Combine(DataDir, "bad-version.txt"); } }

        /// <summary>Versioon, millest see exe ehitati.</summary>
        public static string CurrentVersion
        {
            get
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("VERSION.txt"))
                {
                    if (s == null) return "";
                    using (StreamReader r = new StreamReader(s)) return r.ReadToEnd().Trim();
                }
            }
        }

        public static void Start()
        {
            nextCheck = DateTime.UtcNow.AddSeconds(FirstCheckSeconds);
            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(5);
            timer.Tick += delegate
            {
                if (ready) { TryInstall(); return; }
                if (!ConfigStore.Current.Ui.AutoUpdate || DateTime.UtcNow < nextCheck || Shell.IsBusy) return;
                nextCheck = DateTime.UtcNow.AddMinutes(CheckMinutes);
                Check(false);
            };
            timer.Start();
        }

        /// <summary>Kontrollib taustal. manual = kasutaja vajutas menüüs, siis öeldakse tulemus.</summary>
        public static void Check(bool manual)
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            Dispatcher ui = Application.Current.Dispatcher;
            Thread t = new Thread(delegate()
            {
                string message = null;
                try { message = Fetch(manual); }
                catch (Exception ex)
                {
                    if (manual) Program.Log(ex);
                    message = Lang.T("Could not check for updates: ", "Uuenduste kontroll ei õnnestunud: ", "Не удалось проверить обновления: ") + ex.Message;
                }
                finally { Interlocked.Exchange(ref busy, 0); }
                ui.BeginInvoke(new Action(delegate
                {
                    if (manual && message != null) MessageBox.Show(message, "LiteBar");
                    TryInstall();
                }));
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        static void TryInstall()
        {
            if (!ready || InstallRequested || Shell.IsBusy) return;   // mängu või avatud seadete ajal ei taaskäivita
            InstallRequested = true;
            Shell.Exit();
        }

        // ---------- Allalaadimine ja ehitamine (taustalõimes) ----------

        static byte[] Download(string url)
        {
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | (SecurityProtocolType)3072;   // TLS 1.2
            using (WebClient w = new WebClient())
            {
                w.Headers.Add("User-Agent", "LiteBar");
                return w.DownloadData(url);
            }
        }

        static string Fetch(bool manual)
        {
            if (ready) return Lang.T("A new version is ready, LiteBar will restart.", "Uus versioon on valmis, LiteBar taaskäivitub.", "Новая версия готова, LiteBar перезапустится.");
            string remote = System.Text.Encoding.UTF8.GetString(Download(VersionUrl + "?t=" + DateTime.UtcNow.Ticks)).Trim();
            if (!Regex.IsMatch(remote, @"^\d{4}-\d{2}-\d{2}-[a-z]$")) throw new InvalidDataException(Lang.T("bad version number", "vigane versiooninumber", "неверный номер версии"));
            if (string.CompareOrdinal(remote, CurrentVersion) <= 0) return Lang.T("You have the latest version (", "Sul on uusim versioon (", "У вас последняя версия (") + CurrentVersion + ").";
            if (!manual && File.Exists(BadFile) && File.ReadAllText(BadFile).Trim() == remote) return null;

            byte[] zip = Download(ZipUrl);
            if (Directory.Exists(WorkDir)) Directory.Delete(WorkDir, true);
            Directory.CreateDirectory(WorkDir);
            Unpack(zip, WorkDir);

            if (File.ReadAllText(Path.Combine(WorkDir, "VERSION.txt")).Trim() != remote)
                return Lang.T("The new version is not fully available yet, will try again later.", "Uus versioon pole veel täielikult kohal, proovin hiljem uuesti.", "Новая версия ещё не полностью доступна, повторю позже.");

            if (!Build())
            {
                MarkBad(remote);
                return Lang.T("Could not build the new version, the old one keeps running.\nLog: ", "Uut versiooni ei õnnestunud ehitada, vana töötab edasi.\nLogi: ", "Не удалось собрать новую версию, старая продолжает работать.\nЖурнал: ") + Path.Combine(DataDir, "update-build.log");
            }
            readyVersion = remote;
            ready = true;
            return Lang.T("Found version ", "Leidsin versiooni ", "Найдена версия ") + remote + Lang.T(", LiteBar will restart.", ", LiteBar taaskäivitub.", ", LiteBar перезапустится.");
        }

        /// <summary>GitHubi zipis on kõik failid ühe kausta sees (LiteBar-main/...).</summary>
        static void Unpack(byte[] zip, string target)
        {
            using (MemoryStream ms = new MemoryStream(zip))
            using (ZipArchive archive = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string[] parts = entry.FullName.Split('/');
                    if (parts.Length != 2 || parts[1].Length == 0 || parts[1] != Path.GetFileName(parts[1])) continue;
                    using (Stream src = entry.Open())
                    using (FileStream dst = File.Create(Path.Combine(target, parts[1])))
                        src.CopyTo(dst);
                }
            }
        }

        static bool Build()
        {
            string fw = RuntimeEnvironment.GetRuntimeDirectory();
            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(fw, "csc.exe"),
                "/nologo /lib:\"" + Path.Combine(fw, "WPF") + "\" @build.rsp");
            psi.WorkingDirectory = WorkDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            using (Process p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                bool ok = p.ExitCode == 0 && File.Exists(Path.Combine(WorkDir, "LiteBar.exe"));
                if (!ok) File.WriteAllText(Path.Combine(DataDir, "update-build.log"), output);
                return ok;
            }
        }

        static void MarkBad(string version)
        {
            try { File.WriteAllText(BadFile, version); }
            catch (Exception ex) { Program.Log(ex); }
        }

        // ---------- Paigaldamine (pealõimes, pärast akende sulgemist) ----------

        public static void Install(Mutex mutex)
        {
            string exe = ExePath;
            string old = exe + ".old";
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);   // töötavat exe-faili saab ümber nimetada
                File.Copy(Path.Combine(WorkDir, "LiteBar.exe"), exe);
            }
            catch (Exception ex)
            {
                Program.Log(ex);
                MarkBad(readyVersion);
                if (!File.Exists(exe) && File.Exists(old)) File.Move(old, exe);
                mutex.ReleaseMutex();
                Launch(exe);
                return;
            }

            mutex.ReleaseMutex();
            bool ownEvent;
            using (EventWaitHandle ok = new EventWaitHandle(false, EventResetMode.ManualReset, OkEventName, out ownEvent))
            {
                ok.Reset();
                Process started = Launch(exe);
                DateTime until = DateTime.UtcNow.AddSeconds(45);
                while (started != null && DateTime.UtcNow < until)
                {
                    if (ok.WaitOne(250)) { CopyFiles(); return; }
                    if (started.HasExited) break;
                }

                // Uus versioon ei läinud käima: vana tagasi
                MarkBad(readyVersion);
                try { if (started != null && !started.HasExited) { started.Kill(); started.WaitForExit(5000); } }
                catch (Exception ex) { Program.Log(ex); }
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    try
                    {
                        File.Delete(exe);
                        File.Move(old, exe);
                        break;
                    }
                    catch (Exception ex)
                    {
                        if (attempt == 19) Program.Log(ex);
                        Thread.Sleep(250);
                    }
                }
                Launch(exe);
            }
        }

        static Process Launch(string exe)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, "--updated");
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                return Process.Start(psi);
            }
            catch (Exception ex) { Program.Log(ex); return null; }
        }

        /// <summary>Uus versioon töötab: kopeeri ka lähtefailid, et Kaivita.bat ehitaks sama asja.</summary>
        static void CopyFiles()
        {
            try
            {
                foreach (string file in Directory.GetFiles(WorkDir))
                {
                    string name = Path.GetFileName(file);
                    if (string.Equals(name, "LiteBar.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    File.Copy(file, Path.Combine(AppDir, name), true);
                }
                File.Copy(Path.Combine(AppDir, "VERSION.txt"), Path.Combine(AppDir, "installed.txt"), true);
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        /// <summary>Uus versioon teatab, et käivitus õnnestus.</summary>
        public static void ReportStarted()
        {
            try
            {
                using (EventWaitHandle ok = EventWaitHandle.OpenExisting(OkEventName)) ok.Set();
            }
            catch (WaitHandleCannotBeOpenedException) { }
            catch (Exception ex) { Program.Log(ex); }
        }
    }
}
