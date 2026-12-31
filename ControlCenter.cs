using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LiteBar
{
    /// <summary>Kiirseadete hüpikaken: lülitid, heledus, helitugevus, mikrofon, seaded ja toide.</summary>
    internal static class ControlCenter
    {
        const double SliderWidth = 208;

        static Window win;
        static FrameworkElement anchor;
        static bool hadFocus, reading;
        static DispatcherTimer timer;
        static int ticks;
        static DateTime changedAt = DateTime.MinValue;

        // Lülitite olek: -1 = siin arvutis ei saa, 0 = väljas, 1 = sees
        static int wifi = -1, bluetooth = -1, hotspot = -1, hdr = -1, night = -1;
        static double brightness = -1;

        static Button btTile, wifiTile, hotspotTile, hdrTile, darkTile, eyeTile;
        static TextBlock monitorText, volumeValue, micValue;
        static Path volumeIcon, micIcon;
        static Grid brightSlider, volumeSlider, micSlider;
        static Border brightFill, volumeFill, micFill;

        static readonly Brush TileBack = Shell.MakeBrush("#FF1F1F1F", "#FF1F1F1F");
        static readonly Brush TileFront = Shell.MakeBrush("#FFEDEDED", "#FFEDEDED");
        static readonly Brush OnBack = Shell.MakeBrush("#FF4C4C4C", "#FF4C4C4C");
        static readonly Brush OnFront = Shell.MakeBrush("#FF1C1C1C", "#FF1C1C1C");

        /// <summary>Kas hiir on mõne nupu peal, mis selle akna avab ja sulgeb.</summary>
        public static Func<bool> OverOpener = delegate { return false; };

        public static bool IsOpen { get { return win != null && win.IsVisible; } }

        public static void Toggle(FrameworkElement bar)
        {
            if (IsOpen) { Hide(); return; }
            anchor = bar;
            if (win == null) Create();
            hadFocus = false;
            ticks = 0;
            changedAt = DateTime.MinValue;
            monitorText.Text = Displays.PrimaryName();
            UpdateAudio();
            ReadFast();
            win.Left = -10000;
            win.Top = -10000;
            win.Show();
            Flyout.PlaceRight(win, anchor);
            win.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(win).Handle);
            timer.Start();
            ReadSlow(true);
        }

        public static void Prepare() { if (win == null) Create(); }

        public static void Hide()
        {
            if (!IsOpen) return;
            timer.Stop();
            win.Hide();
        }

        public static void CheckFocus()
        {
            if (IsOpen && Flyout.LostFocus(ref hadFocus)) Hide();
        }

        static T Find<T>(string name) where T : class { return (T)win.FindName(name); }

        static void Open(string target)
        {
            Hide();
            Shell.LeaveGame(IntPtr.Zero);
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }

        static Button Tile(string name, Action click, string settings)
        {
            Button b = Find<Button>(name);
            b.Click += delegate { click(); };
            b.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Open(settings); };
            b.ToolTip = Lang.T("Right-click: settings", "Paremklõps: seaded", "Правый щелчок: параметры");
            return b;
        }

        static void Create()
        {
            win = (Window)XamlLoader.Load("ControlCenter.xaml");
            monitorText = Find<TextBlock>("MonitorText");
            volumeValue = Find<TextBlock>("VolumeValue");
            micValue = Find<TextBlock>("MicValue");
            volumeIcon = Find<Path>("VolumeIcon");
            micIcon = Find<Path>("MicIcon");
            brightSlider = Find<Grid>("BrightSlider");
            volumeSlider = Find<Grid>("VolumeSlider");
            micSlider = Find<Grid>("MicSlider");
            brightFill = Find<Border>("BrightFill");
            volumeFill = Find<Border>("VolumeFill");
            micFill = Find<Border>("MicFill");

            win.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(win).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x80);   // TOOLWINDOW
            };
            // Klõps avaval nupul: akna sulgeb nupp ise (muidu avaneks see kohe uuesti)
            win.Deactivated += delegate { if (!OverOpener()) Hide(); };
            win.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            };

            btTile = Tile("BtTile", delegate
            {
                if (bluetooth < 0) { Open("ms-settings:bluetooth"); return; }
                bluetooth = 1 - bluetooth;
                SetInBackground(Radios.Bluetooth, bluetooth == 1);
            }, "ms-settings:bluetooth");

            wifiTile = Tile("WifiTile", delegate
            {
                if (wifi < 0) { Open("ms-settings:network-wifi"); return; }
                wifi = 1 - wifi;
                SetInBackground(Radios.WiFi, wifi == 1);
            }, "ms-availablenetworks:");

            hotspotTile = Tile("HotspotTile", delegate
            {
                if (hotspot < 0) { Open("ms-settings:network-mobilehotspot"); return; }
                hotspot = 1 - hotspot;
                bool on = hotspot == 1;
                changedAt = DateTime.UtcNow;
                ShowTiles();
                ThreadPool.QueueUserWorkItem(delegate
                {
                    if (!Hotspot.Set(on)) Ui(delegate { Open("ms-settings:network-mobilehotspot"); });
                });
            }, "ms-settings:network-mobilehotspot");

            hdrTile = Tile("HdrTile", delegate
            {
                if (hdr < 0) { Open("ms-settings:display"); return; }
                hdr = 1 - hdr;
                changedAt = DateTime.UtcNow;
                Displays.SetHdr(hdr == 1);
                ShowTiles();
            }, "ms-settings:display");

            darkTile = Tile("DarkTile", delegate
            {
                DarkMode.Set(!DarkMode.IsOn());
                ShowTiles();
            }, "ms-settings:colors");

            eyeTile = Tile("EyeTile", delegate
            {
                if (!NightLight.Toggle()) { Open("ms-settings:nightlight"); return; }
                night = NightLight.Read();
                ShowTiles();
            }, "ms-settings:nightlight");

            Button gear = Find<Button>("GearButton");
            gear.Click += delegate { Shell.ShowMainMenu(gear); };
            Button power = Find<Button>("PowerButton");
            power.Click += delegate { ShowPowerMenu(power); };

            Find<Button>("VolumeMute").Click += delegate { AudioDevice.Speaker.ToggleMute(); UpdateAudio(); };
            Find<Button>("MicMute").Click += delegate { AudioDevice.Microphone.ToggleMute(); UpdateAudio(); };

            Slider(volumeSlider, delegate { return Level(AudioDevice.Speaker); }, delegate(double v)
            {
                AudioDevice.Speaker.Set(v);
                Show(volumeFill, volumeValue, v);
            });
            Slider(micSlider, delegate { return Level(AudioDevice.Microphone); }, delegate(double v)
            {
                AudioDevice.Microphone.Set(v);
                Show(micFill, micValue, v);
            });
            Slider(brightSlider, delegate { return brightness; }, delegate(double v)
            {
                if (brightness < 0) return;
                brightness = v;
                Brightness.Write((int)Math.Round(v * 100));
                Show(brightFill, null, v);
            });
            volumeSlider.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Open("sndvol.exe"); };
            micSlider.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Open("ms-settings:sound"); };
            brightSlider.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; Open("ms-settings:display"); };

            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(500);
            timer.Tick += delegate
            {
                ticks++;
                UpdateAudio();
                if (ticks % 4 == 0) { ReadFast(); ReadSlow(false); }
            };
        }

        static void ShowPowerMenu(Button target)
        {
            ContextMenu cm = new ContextMenu();
            cm.Items.Add(PowerEntry(Lang.T("Lock", "Lukusta", "Заблокировать"), null, "rundll32.exe", "user32.dll,LockWorkStation"));
            cm.Items.Add(PowerEntry(Lang.T("Sleep", "Unerežiim", "Спящий режим"), null, "rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0"));
            cm.Items.Add(PowerEntry(Lang.T("Sign out", "Logi välja", "Выйти из системы"), Lang.T("Sign out?", "Logi välja?", "Выйти из системы?"), "shutdown", "/l"));
            cm.Items.Add(PowerEntry(Lang.T("Restart", "Taaskäivita", "Перезагрузить"), Lang.T("Restart the computer?", "Taaskäivita arvuti?", "Перезагрузить компьютер?"), "shutdown", "/r /t 0"));
            cm.Items.Add(PowerEntry(Lang.T("Shut down", "Lülita arvuti välja", "Выключить компьютер"), Lang.T("Shut down the computer?", "Lülita arvuti välja?", "Выключить компьютер?"), "shutdown", "/s /t 0"));
            cm.PlacementTarget = target;
            cm.IsOpen = true;
        }

        static MenuItem PowerEntry(string name, string question, string file, string args)
        {
            return Shell.MenuEntry(name, delegate
            {
                Hide();
                if (question == null || LauncherUi.Confirm(question)) LauncherUi.RunProcess(file, args);
            });
        }

        static double Level(AudioDevice device)
        {
            double level;
            bool muted;
            return device.TryGet(out level, out muted) ? level : 0;
        }

        /// <summary>Vasakult paremale liugur: lohista või keera hiireratast.</summary>
        static void Slider(Grid slider, Func<double> get, Action<double> set)
        {
            Action<MouseEventArgs> move = delegate(MouseEventArgs e)
            {
                set(Math.Max(0, Math.Min(1, e.GetPosition(slider).X / SliderWidth)));
            };
            slider.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { slider.CaptureMouse(); move(e); };
            slider.MouseMove += delegate(object s, MouseEventArgs e) { if (slider.IsMouseCaptured) move(e); };
            slider.MouseLeftButtonUp += delegate { slider.ReleaseMouseCapture(); };
            slider.MouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                double level = get();
                if (level >= 0) set(Math.Max(0, Math.Min(1, level + (e.Delta > 0 ? 0.04 : -0.04))));
                e.Handled = true;
            };
        }

        static void Show(Border fill, TextBlock value, double level)
        {
            level = Math.Max(0, Math.Min(1, level));
            fill.Width = level * SliderWidth;
            if (value != null) value.Text = (int)Math.Round(level * 100) + "%";
        }

        static void UpdateAudio()
        {
            double level;
            bool muted;
            if (!volumeSlider.IsMouseCaptured)
            {
                bool ok = AudioDevice.Speaker.TryGet(out level, out muted);
                Show(volumeFill, volumeValue, level);
                volumeFill.Opacity = muted ? 0.4 : 1;
                volumeIcon.Data = Icons.Get(Icons.Speaker(ok, level, muted));
            }
            if (!micSlider.IsMouseCaptured)
            {
                bool ok = AudioDevice.Microphone.TryGet(out level, out muted);
                Show(micFill, micValue, level);
                if (!ok) micValue.Text = "";
                micFill.Opacity = muted ? 0.4 : 1;
                micIcon.Data = Icons.Get(muted || !ok ? "IcoMicOff" : "IcoMic");
            }
        }

        static void SetTile(Button tile, int state)
        {
            tile.Background = state == 1 ? OnBack : TileBack;
            tile.Foreground = state == 1 ? OnFront : TileFront;
            tile.Opacity = state < 0 ? 0.45 : 1;
        }

        static void ShowTiles()
        {
            SetTile(btTile, bluetooth);
            SetTile(wifiTile, wifi);
            SetTile(hotspotTile, hotspot);
            SetTile(hdrTile, hdr);
            SetTile(darkTile, DarkMode.IsOn() ? 1 : 0);
            SetTile(eyeTile, night);
            // Tundmatu öövalguse kuju puhul avab klõps Windowsi seade: nuppu ei tuhmista
            eyeTile.Opacity = 1;
        }

        /// <summary>Kiired lugemised otse kasutajaliidese lõimes.</summary>
        static void ReadFast()
        {
            night = NightLight.Read();
            if ((DateTime.UtcNow - changedAt).TotalSeconds > 3) hdr = Displays.ReadHdr();
            ShowTiles();
        }

        /// <summary>Aeglased lugemised (raadiod, leviala, heledus) taustalõimes.</summary>
        static void ReadSlow(bool first)
        {
            if (reading) return;
            reading = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    DateTime started = DateTime.UtcNow;
                    int w, b;
                    Radios.Read(out w, out b);
                    Ui(delegate
                    {
                        // Kohe pärast lülitamist on vana olek veel näha: ära löö nuppu tagasi
                        if ((started - changedAt).TotalSeconds < 3) return;
                        wifi = w; bluetooth = b; ShowTiles();
                    });

                    int spot = Hotspot.Read();
                    Ui(delegate
                    {
                        if ((started - changedAt).TotalSeconds < 3) return;
                        hotspot = spot; ShowTiles();
                    });

                    if (first)
                    {
                        int level = Brightness.Read();
                        Ui(delegate
                        {
                            brightness = level < 0 ? -1 : level / 100.0;
                            Show(brightFill, null, brightness);
                            brightSlider.Opacity = level < 0 ? 0.45 : 1;
                            brightSlider.ToolTip = level < 0 ? Lang.T("This screen doesn't allow changing brightness (turn on DDC/CI in the monitor's menu)", "See ekraan ei luba heledust muuta (monitori menüüs lülita DDC/CI sisse)", "Этот экран не позволяет менять яркость (включите DDC/CI в меню монитора)") : null;
                        });
                    }
                }
                catch (Exception ex) { Program.Log(ex); }
                finally { reading = false; }
            });
        }

        static void Ui(Action action)
        {
            win.Dispatcher.BeginInvoke(action);
        }

        static void SetInBackground(int radio, bool on)
        {
            changedAt = DateTime.UtcNow;
            ShowTiles();   // näita kohe, Windows lülitab taustal
            ThreadPool.QueueUserWorkItem(delegate { Radios.Set(radio, on); });
        }
    }

    /// <summary>Vektorikoonid failist Resources.xaml.</summary>
    internal static class Icons
    {
        public static Geometry Get(string key)
        {
            return Application.Current.Resources[key] as Geometry;
        }

        public static string Speaker(bool ok, double level, bool muted)
        {
            if (!ok) return "IcoSpeaker";
            if (muted) return "IcoSpeakerMute";
            if (level <= 0.001) return "IcoSpeakerOff";
            if (level < 0.5) return "IcoSpeakerLow";
            return "IcoSpeaker";
        }
    }

    /// <summary>Ühine loogika tööriistariba hüpikakendele.</summary>
    internal static class Flyout
    {
        /// <summary>Paneb akna nupu kohale (või alla, kui riba on üleval).</summary>
        public static void Place(Window win, FrameworkElement anchor)
        {
            Move(win, anchor, false);
        }

        /// <summary>Sama, aga parem serv kohakuti riba parema servaga.</summary>
        public static void PlaceRight(Window win, FrameworkElement anchor)
        {
            Move(win, anchor, true);
        }

        static void Move(Window win, FrameworkElement anchor, bool alignRight)
        {
            PresentationSource src = PresentationSource.FromVisual(anchor);
            if (src == null || src.CompositionTarget == null) return;
            Matrix m = src.CompositionTarget.TransformFromDevice;
            Point top = m.Transform(anchor.PointToScreen(new Point(0, 0)));
            win.UpdateLayout();
            double w = win.ActualWidth, h = win.ActualHeight;
            double left = alignRight ? top.X + anchor.ActualWidth - w : top.X + anchor.ActualWidth / 2 - w / 2;
            left = Math.Max(4, Math.Min(left, SystemParameters.PrimaryScreenWidth - w - 4));
            bool barTop = ConfigStore.Current.Ui.ToolbarPosition == "Top";
            win.Left = left;
            win.Top = barTop ? top.Y + anchor.ActualHeight + 8 : top.Y - h - 8;
        }

        /// <summary>Varuvariant Deactivated sündmusele: tõene, kui fookus on läinud teisele programmile.</summary>
        public static bool LostFocus(ref bool hadFocus)
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            if (pid == (uint)Process.GetCurrentProcess().Id) { hadFocus = true; return false; }
            return hadFocus;
        }
    }
}
