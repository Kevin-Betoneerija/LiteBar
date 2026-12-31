using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;

namespace LiteBar
{
    internal static class XamlLoader
    {
        public static object Load(string name)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null) throw new FileNotFoundException(Lang.T("Missing resource: ", "Puudub ressurss: ", "Отсутствует ресурс: ") + name);
                using (StreamReader r = new StreamReader(s))
                    return XamlReader.Parse(Lang.Xaml(r.ReadToEnd()));
            }
        }
    }

    internal static class Program
    {
        public static void Log(Exception ex)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteBar");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"), DateTime.Now + "\r\n" + ex + "\r\n\r\n");
            }
            catch { }
        }

        static bool restart;

        static bool HasArg(string arg) { return Array.IndexOf(Environment.GetCommandLineArgs(), arg) >= 0; }

        /// <summary>Sulgeb LiteBari ja käivitab selle uuesti, seadete aken lahti (nt pärast keele vahetamist).</summary>
        public static void Restart()
        {
            restart = true;
            Application.Current.Shutdown();
        }

        /// <summary>Jätab meelde, mida käivitusel vaja läks, ja valmistab selle järgmisel korral teisel tuumal ette.</summary>
        static void FasterStartup()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LiteBar");
                Directory.CreateDirectory(dir);
                System.Runtime.ProfileOptimization.SetProfileRoot(dir);
                System.Runtime.ProfileOptimization.StartProfile("startup.profile");
            }
            catch (Exception ex) { Log(ex); }
        }

        [STAThread]
        public static void Main()
        {
            FasterStartup();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--restore") >= 0)
            {
                ShellHelper.RestoreFromStateFile();
                return;
            }

            // Pärast uuendust: oota, kuni eelmine versioon on mutexi vabastanud
            bool updated = Array.IndexOf(Environment.GetCommandLineArgs(), "--updated") >= 0;
            bool waitOld = updated || HasArg("--restart");
            bool created;
            Mutex mutex = new Mutex(!waitOld, "LiteBar_SingleInstance", out created);
            if (waitOld)
            {
                try { if (!mutex.WaitOne(10000)) return; }
                catch (AbandonedMutexException) { }
            }
            else if (!created) return;

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                Log(e.Exception);
                e.Handled = true;
            };
            AppDomain.CurrentDomain.ProcessExit += delegate { ShellHelper.RestoreSystemTaskbar(); };

            app.Startup += delegate
            {
                try
                {
                    app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlLoader.Load("Resources.xaml"));
                    ConfigStore.Load();
                    Lang.Set(ConfigStore.Current.Ui.Language);
                }
                catch (Exception ex)
                {
                    Log(ex);
                    if (!updated) MessageBox.Show(ex.ToString(), Lang.T("LiteBar error", "LiteBar viga", "Ошибка LiteBar"));
                    app.Shutdown();
                    return;
                }

                Action startShell = delegate
                {
                    try
                    {
                        Shell.Start();
                        Updater.Start();
                        if (HasArg("--settings"))
                        {
                            // Alles siis, kui riba ja dokk on ennast korra ära joonistanud
                            DispatcherTimer later = new DispatcherTimer();
                            later.Interval = TimeSpan.FromSeconds(1.5);
                            later.Tick += delegate { later.Stop(); Shell.OpenSettings(); };
                            later.Start();
                        }
                        if (updated)
                        {
                            // Teata "töötan" alles siis, kui programm on paar sekundit püsti püsinud
                            DispatcherTimer alive = new DispatcherTimer();
                            alive.Interval = TimeSpan.FromSeconds(4);
                            alive.Tick += delegate { alive.Stop(); Updater.ReportStarted(); };
                            alive.Start();
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(ex);
                        ShellHelper.RestoreSystemTaskbar();
                        if (!updated) MessageBox.Show(ex.ToString(), Lang.T("LiteBar error", "LiteBar viga", "Ошибка LiteBar"));
                        app.Shutdown();
                    }
                };

                if (Array.IndexOf(Environment.GetCommandLineArgs(), "--autostart") < 0)
                {
                    startShell();
                    return;
                }

                // Windowsiga kaasa käivitudes: alusta kohe, kui Windowsi enda riba on olemas
                int tries = 0;
                DispatcherTimer wait = new DispatcherTimer();
                wait.Interval = TimeSpan.FromMilliseconds(250);
                wait.Tick += delegate
                {
                    tries++;
                    if (ShellHelper.ExplorerTray() != IntPtr.Zero || tries >= 160)
                    {
                        wait.Stop();
                        startShell();
                        Shell.ReapplyAfterLogon();
                    }
                };
                wait.Start();
            };

            app.Run();
            Shell.Cleanup();
            if (Updater.InstallRequested) Updater.Install(mutex);
            else if (restart)
            {
                mutex.ReleaseMutex();
                try { System.Diagnostics.Process.Start(System.Reflection.Assembly.GetExecutingAssembly().Location, "--restart --settings"); }
                catch (Exception ex) { Log(ex); }
            }
            GC.KeepAlive(mutex);
        }
    }
}
