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
                if (s == null) throw new FileNotFoundException("Puudub ressurss: " + name);
                return XamlReader.Load(s);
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

        [STAThread]
        public static void Main()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--restore") >= 0)
            {
                ShellHelper.RestoreFromStateFile();
                return;
            }

            // Pärast uuendust: oota, kuni eelmine versioon on mutexi vabastanud
            bool updated = Array.IndexOf(Environment.GetCommandLineArgs(), "--updated") >= 0;
            bool created;
            Mutex mutex = new Mutex(!updated, "LiteBar_SingleInstance", out created);
            if (updated)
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
                }
                catch (Exception ex)
                {
                    Log(ex);
                    if (!updated) MessageBox.Show(ex.ToString(), "LiteBar viga");
                    app.Shutdown();
                    return;
                }

                Action startShell = delegate
                {
                    try
                    {
                        Shell.Start();
                        Updater.Start();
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
                        if (!updated) MessageBox.Show(ex.ToString(), "LiteBar viga");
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
                    if (Native.FindWindow("Shell_TrayWnd", null) != IntPtr.Zero || tries >= 160)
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
            GC.KeepAlive(mutex);
        }
    }
}
