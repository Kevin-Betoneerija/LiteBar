using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LiteBar
{
    /// <summary>iPhone'i juhtimiskeskuse moodi hüpikaken: ühendused, muusika, heledus, helitugevus.</summary>
    internal static class ControlCenter
    {
        const double SliderHeight = 150;

        static Window win;
        static FrameworkElement anchor;
        static bool hadFocus, reading;
        static DispatcherTimer timer;
        static int ticks;
        static int wifi = -1, bluetooth = -1;
        static double brightness = -1;
        static DateTime radiosSetAt = DateTime.MinValue;

        static Button airButton, netButton, wifiButton, btButton;
        static TextBlock netIcon, trackText, artistText, playIcon, brightIcon, volumeIcon;
        static Grid brightSlider, volumeSlider;
        static Border brightFill, volumeFill, muteButton;

        static readonly Brush Off = Shell.MakeBrush("#33FFFFFF", "#33FFFFFF");
        static readonly Brush Orange = Shell.MakeBrush("#FFFF9F0A", "#FFFF9F0A");
        static readonly Brush Green = Shell.MakeBrush("#FF30D158", "#FF30D158");
        static readonly Brush Blue = Shell.MakeBrush("#FF0A84FF", "#FF0A84FF");
        static readonly Brush Dark = Shell.MakeBrush("#FF1C1C1E", "#FF1C1C1E");

        public static bool IsOpen { get { return win != null && win.IsVisible; } }

        public static void Toggle(FrameworkElement button)
        {
            if (IsOpen) { Hide(); return; }
            anchor = button;
            if (win == null) Create();
            hadFocus = false;
            ticks = 0;
            UpdateVolume();
            UpdateNetwork();
            win.Opacity = 0;
            win.Left = -10000;
            win.Top = -10000;
            win.Show();
            Flyout.Place(win, anchor);
            win.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(win).Handle);
            Animate();
            timer.Start();
            ReadSlow(true);
        }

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

        static void Animate()
        {
            Duration d = new Duration(TimeSpan.FromMilliseconds(170));
            DoubleAnimation fade = new DoubleAnimation(0, 1, d);
            win.BeginAnimation(UIElement.OpacityProperty, fade);
            TranslateTransform slide = ((FrameworkElement)win.Content).RenderTransform as TranslateTransform;
            if (slide == null || slide.IsFrozen) return;
            double from = ConfigStore.Current.Ui.ToolbarPosition == "Top" ? -14 : 14;
            DoubleAnimation move = new DoubleAnimation(from, 0, d);
            move.EasingFunction = new CubicEase();
            slide.BeginAnimation(TranslateTransform.YProperty, move);
        }

        static T Find<T>(string name) where T : class { return (T)win.FindName(name); }

        static void Open(string target)
        {
            Hide();
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
        }

        static void Keys(byte key, bool shift)
        {
            Hide();
            if (shift) Native.keybd_event(0x10, 0, 0, UIntPtr.Zero);
            ShellHelper.WinCombo(key);
            if (shift) Native.keybd_event(0x10, 0, 2, UIntPtr.Zero);
        }

        static void Click(string name, Action action)
        {
            Find<Button>(name).Click += delegate { action(); };
        }

        static void RightClick(UIElement element, Action action)
        {
            element.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; action(); };
        }

        static void Create()
        {
            win = (Window)XamlLoader.Load("ControlCenter.xaml");
            airButton = Find<Button>("AirButton");
            netButton = Find<Button>("NetButton");
            wifiButton = Find<Button>("WifiButton");
            btButton = Find<Button>("BtButton");
            netIcon = Find<TextBlock>("NetIcon");
            trackText = Find<TextBlock>("TrackText");
            artistText = Find<TextBlock>("ArtistText");
            playIcon = Find<TextBlock>("PlayIcon");
            brightIcon = Find<TextBlock>("BrightIcon");
            volumeIcon = Find<TextBlock>("VolumeIcon");
            brightSlider = Find<Grid>("BrightSlider");
            volumeSlider = Find<Grid>("VolumeSlider");
            brightFill = Find<Border>("BrightFill");
            volumeFill = Find<Border>("VolumeFill");
            muteButton = Find<Border>("MuteButton");

            win.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(win).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x80);   // TOOLWINDOW
            };
            // Klõps samal nupul: akna sulgeb nupp ise (muidu avaneks see kohe uuesti)
            win.Deactivated += delegate { if (!anchor.IsMouseOver) Hide(); };
            win.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            };

            Click("AirButton", ToggleAirplane);
            Click("NetButton", delegate { Open("ms-settings:network"); });
            Click("WifiButton", delegate
            {
                if (wifi < 0) Open("ms-settings:network-wifi");
                else SetRadios(wifi == 1 ? 0 : 1, bluetooth);
            });
            Click("BtButton", delegate
            {
                if (bluetooth < 0) Open("ms-settings:bluetooth");
                else SetRadios(wifi, bluetooth == 1 ? 0 : 1);
            });
            RightClick(wifiButton, delegate { Open("ms-availablenetworks:"); });
            RightClick(btButton, delegate { Open("ms-settings:bluetooth"); });
            RightClick(airButton, delegate { Open("ms-settings:network-airplanemode"); });

            Click("PrevButton", delegate { ShellHelper.MediaKey(0xB1); });
            Click("PlayButton", delegate { ShellHelper.MediaKey(0xB3); });
            Click("NextButton", delegate { ShellHelper.MediaKey(0xB0); });

            Click("NightButton", delegate { Open("ms-settings:nightlight"); });
            Click("FocusButton", delegate { Open("ms-settings:quiethours"); });
            Click("ProjectButton", delegate { Keys(0x50, false); });      // Win+P
            Click("HotspotButton", delegate { Open("ms-settings:network-mobilehotspot"); });
            Click("AccessButton", delegate { Open("ms-settings:easeofaccess"); });
            Click("ShotButton", delegate { Keys(0x53, true); });          // Win+Shift+S
            Click("SettingsButton", delegate { Open("ms-settings:"); });

            Slider(volumeSlider, delegate(double v) { Volume.Set(v); ShowSlider(volumeFill, volumeIcon, v); });
            Slider(brightSlider, delegate(double v)
            {
                if (brightness < 0) return;
                brightness = v;
                Brightness.Write((int)Math.Round(v * 100));
                ShowSlider(brightFill, brightIcon, v);
            });
            muteButton.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;   // ikoonil klõps vaigistab, mitte ei liiguta liugurit
                Volume.ToggleMute();
                UpdateVolume();
            };
            RightClick(volumeSlider, delegate { Open("sndvol.exe"); });
            RightClick(brightSlider, delegate { Open("ms-settings:display"); });

            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(500);
            timer.Tick += delegate
            {
                ticks++;
                UpdateVolume();
                UpdateNetwork();
                if (ticks % 3 == 0) ReadSlow(false);
            };
        }

        /// <summary>Püstine liugur: lohista või keera hiireratast.</summary>
        static void Slider(Grid slider, Action<double> set)
        {
            double current = 0;
            Action<MouseEventArgs> move = delegate(MouseEventArgs e)
            {
                current = Math.Max(0, Math.Min(1, 1 - e.GetPosition(slider).Y / SliderHeight));
                set(current);
            };
            slider.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { slider.CaptureMouse(); move(e); };
            slider.MouseMove += delegate(object s, MouseEventArgs e) { if (slider.IsMouseCaptured) move(e); };
            slider.MouseLeftButtonUp += delegate { slider.ReleaseMouseCapture(); };
            slider.MouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                double level = slider == volumeSlider ? volumeFill.Height / SliderHeight : brightFill.Height / SliderHeight;
                double real;
                bool muted;
                if (slider == volumeSlider && Volume.TryGet(out real, out muted)) level = real;
                set(Math.Max(0, Math.Min(1, level + (e.Delta > 0 ? 0.04 : -0.04))));
                e.Handled = true;
            };
        }

        static void ShowSlider(Border fill, TextBlock icon, double level)
        {
            fill.Height = Math.Max(0, Math.Min(1, level)) * SliderHeight;
            icon.Foreground = fill.Height > 36 ? Dark : Brushes.White;
        }

        static void UpdateVolume()
        {
            if (volumeSlider.IsMouseCaptured) return;
            double level;
            bool muted;
            bool ok = Volume.TryGet(out level, out muted);
            ShowSlider(volumeFill, volumeIcon, ok && !muted ? level : 0);
            volumeIcon.Text = Glyphs.Volume(ok, level, muted);
        }

        static void UpdateNetwork()
        {
            string adapter;
            int kind = Net.Kind(out adapter);
            netButton.Background = kind > 0 ? Green : Off;
            netIcon.Text = Glyphs.Network(kind);
            netButton.ToolTip = kind > 0 ? "Ühendatud: " + adapter : "Võrguühendust pole";
        }

        static void ShowRadios()
        {
            wifiButton.Background = wifi == 1 ? Blue : Off;
            btButton.Background = bluetooth == 1 ? Blue : Off;
            wifiButton.Opacity = wifi < 0 ? 0.45 : 1;
            btButton.Opacity = bluetooth < 0 ? 0.45 : 1;
            bool airplane = (wifi >= 0 || bluetooth >= 0) && wifi != 1 && bluetooth != 1;
            airButton.Background = airplane ? Orange : Off;
        }

        /// <summary>Aeglased lugemised (raadiod, muusika, heledus) taustalõimes.</summary>
        static void ReadSlow(bool first)
        {
            if (reading) return;
            reading = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string title, artist;
                    bool playing;
                    NowPlaying.Read(out title, out artist, out playing);
                    Ui(delegate
                    {
                        trackText.Text = title.Length > 0 ? title : "Midagi ei mängi";
                        artistText.Text = artist;
                        playIcon.Text = playing ? "\uE769" : "\uE768";
                    });

                    int w, b;
                    Radios.Read(out w, out b);
                    Ui(delegate
                    {
                        // Kohe pärast lülitamist on vana olek veel näha: ära löö nuppu tagasi
                        if ((DateTime.UtcNow - radiosSetAt).TotalSeconds < 3) return;
                        wifi = w; bluetooth = b; ShowRadios();
                    });

                    if (first)
                    {
                        int level = Brightness.Read();
                        Ui(delegate
                        {
                            brightness = level < 0 ? -1 : level / 100.0;
                            ShowSlider(brightFill, brightIcon, brightness);
                            brightSlider.Opacity = level < 0 ? 0.45 : 1;
                            brightSlider.ToolTip = level < 0 ? "See ekraan ei luba heledust muuta (monitori menüüs lülita DDC/CI sisse)" : null;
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

        static void SetRadios(int newWifi, int newBluetooth)
        {
            bool w = newWifi != wifi, b = newBluetooth != bluetooth;
            wifi = newWifi;
            bluetooth = newBluetooth;
            radiosSetAt = DateTime.UtcNow;
            ShowRadios();   // näita kohe, Windows lülitab taustal
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (w) Radios.Set(Radios.WiFi, newWifi == 1);
                if (b) Radios.Set(Radios.Bluetooth, newBluetooth == 1);
            });
        }

        static bool wifiBeforeAirplane = true, bluetoothBeforeAirplane = true;

        /// <summary>Lennurežiim lülitab Wi-Fi ja Bluetoothi korraga välja (ja tagasi).</summary>
        static void ToggleAirplane()
        {
            if (wifi < 0 && bluetooth < 0) { Open("ms-settings:network-airplanemode"); return; }
            if (wifi == 1 || bluetooth == 1)
            {
                wifiBeforeAirplane = wifi == 1;
                bluetoothBeforeAirplane = bluetooth == 1;
                SetRadios(wifi < 0 ? -1 : 0, bluetooth < 0 ? -1 : 0);
            }
            else SetRadios(wifi < 0 ? -1 : (wifiBeforeAirplane ? 1 : 0), bluetooth < 0 ? -1 : (bluetoothBeforeAirplane ? 1 : 0));
        }
    }

    /// <summary>Ikoonid tööriistariba ja juhtimiskeskuse jaoks.</summary>
    internal static class Glyphs
    {
        public static string Volume(bool ok, double level, bool muted)
        {
            if (!ok) return "\uE767";
            if (muted || level <= 0.001) return "\uE74F";
            if (level < 0.34) return "\uE993";
            if (level < 0.67) return "\uE994";
            return "\uE995";
        }

        public static string Network(int kind)
        {
            if (kind == 1) return "\uE839";   // kaabel
            if (kind == 2) return "\uE701";   // Wi-Fi
            return "\uEB55";                  // ühendust pole
        }
    }

    /// <summary>Ühine loogika tööriistariba hüpikakendele.</summary>
    internal static class Flyout
    {
        /// <summary>Paneb akna nupu kohale (või alla, kui riba on üleval).</summary>
        public static void Place(Window win, FrameworkElement anchor)
        {
            PresentationSource src = PresentationSource.FromVisual(anchor);
            if (src == null || src.CompositionTarget == null) return;
            Matrix m = src.CompositionTarget.TransformFromDevice;
            Point top = m.Transform(anchor.PointToScreen(new Point(0, 0)));
            win.UpdateLayout();
            double w = win.ActualWidth, h = win.ActualHeight;
            double left = top.X + anchor.ActualWidth / 2 - w / 2;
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
