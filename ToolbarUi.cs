using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace LiteBar
{
    internal class ToolbarUi
    {
        public Window Win;
        public AppBarHelper AppBar = new AppBarHelper();

        Border pill;
        Button trayButton, clockButton, keyboardButton, netSoundButton, bellButton, menuButton;
        TextBlock clockText, kbText;
        System.Windows.Shapes.Path netIcon, volumeIcon;

        public IntPtr Hwnd { get { return new WindowInteropHelper(Win).Handle; } }

        T Find<T>(string name) where T : class { return (T)Win.FindName(name); }

        public ToolbarUi()
        {
            Win = (Window)XamlLoader.Load("Toolbar.xaml");
            pill = Find<Border>("Pill");
            trayButton = Find<Button>("TrayButton");
            clockButton = Find<Button>("ClockButton");
            keyboardButton = Find<Button>("KeyboardButton");
            netSoundButton = Find<Button>("NetSoundButton");
            bellButton = Find<Button>("BellButton");
            menuButton = Find<Button>("MenuButton");
            clockText = Find<TextBlock>("ClockText");
            kbText = Find<TextBlock>("KbText");
            netIcon = Find<System.Windows.Shapes.Path>("NetIcon");
            volumeIcon = Find<System.Windows.Shapes.Path>("VolumeIcon");

            trayButton.Click += delegate { TrayPopup.Toggle(trayButton); };
            clockButton.Click += delegate { ShellHelper.WinCombo(0x4E); };       // Win+N
            keyboardButton.Click += delegate { ShellHelper.WinCombo(0x20); };    // Win+Tühik
            netSoundButton.Click += delegate { ControlCenter.Toggle(pill); };
            // Viimane nupp avab sama menüü mis parem klõps ribal; teine klõps sulgeb selle
            ContextMenu barMenu = null;
            DateTime barMenuClosed = DateTime.MinValue;
            bool closeOnly = false;
            menuButton.PreviewMouseLeftButtonDown += delegate
            {
                // Avatud menüü sulgub juba hiire allavajutusel, siis ei tohi klõps seda uuesti avada
                closeOnly = (barMenu != null && barMenu.IsOpen) || (DateTime.UtcNow - barMenuClosed).TotalMilliseconds < 200;
            };
            menuButton.Click += delegate
            {
                if (closeOnly) { closeOnly = false; if (barMenu != null) barMenu.IsOpen = false; return; }
                ContextMenu shown = Shell.ShowMainMenu(menuButton);
                barMenu = shown;
                DependencyPropertyDescriptor isOpen = DependencyPropertyDescriptor.FromProperty(ContextMenu.IsOpenProperty, typeof(ContextMenu));
                EventHandler changed = null;
                changed = delegate
                {
                    if (shown.IsOpen) return;
                    barMenuClosed = DateTime.UtcNow;
                    isOpen.RemoveValueChanged(shown, changed);
                };
                isOpen.AddValueChanged(shown, changed);
            };
            ControlCenter.OverOpener = delegate
            {
                return netSoundButton.IsMouseOver;
            };
            bellButton.Click += delegate { Notifications.Toggle(pill); };
            Notifications.OverOpener = delegate { return bellButton.IsMouseOver; };

            netSoundButton.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                byte key = e.Delta > 0 ? (byte)0xAF : (byte)0xAE;   // helitugevus üles / alla
                int steps = Math.Max(1, Math.Abs(e.Delta) / 120) * 2;
                for (int i = 0; i < steps; i++) ShellHelper.MediaKey(key);
                e.Handled = true;
            };
            pill.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                Shell.ShowMainMenu((FrameworkElement)s);
                e.Handled = true;
            };

            Win.SourceInitialized += delegate
            {
                Native.SetWindowLong(Hwnd, -20, Native.GetWindowLong(Hwnd, -20) | 0x80);   // TOOLWINDOW
                HwndSource.FromHwnd(Hwnd).AddHook(new HwndSourceHook(WndProc));
            };
        }

        static readonly uint TaskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x007E) Shell.RequestApply();   // WM_DISPLAYCHANGE: ekraani seaded muutusid
            if (msg == 0x0021) Shell.RememberActiveApp();   // WM_MOUSEACTIVATE
            // Explorer käivitus uuesti (LiteBari enda teadet ei loe)
            if (msg == (int)TaskbarCreated && (DateTime.UtcNow - TrayHost.BroadcastAt).TotalSeconds > 3)
            {
                Shell.RequestApply();
                TrayHost.RebroadcastSoon();
            }
            return IntPtr.Zero;
        }

        /// <summary>Noolenupu koht ekraanil pikslites.</summary>
        public Native.RECT TrayButtonRect()
        {
            Native.RECT r = new Native.RECT();
            try
            {
                Point a = trayButton.PointToScreen(new Point(0, 0));
                Point b = trayButton.PointToScreen(new Point(trayButton.ActualWidth, trayButton.ActualHeight));
                r.Left = (int)a.X; r.Top = (int)a.Y; r.Right = (int)b.X; r.Bottom = (int)b.Y;
            }
            catch { }
            return r;
        }

        static Visibility Vis(bool v) { return v ? Visibility.Visible : Visibility.Collapsed; }

        public void ApplyLayout()
        {
            UiSettings ui = ConfigStore.Current.Ui;
            pill.VerticalAlignment = ui.ToolbarPosition == "Top" ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            HorizontalAlignment align = HorizontalAlignment.Right;
            if (ui.ToolbarAlign == "Left") align = HorizontalAlignment.Left;
            else if (ui.ToolbarAlign == "Center") align = HorizontalAlignment.Center;

            pill.HorizontalAlignment = ui.ToolbarFullWidth ? HorizontalAlignment.Stretch : align;
            trayButton.Visibility = Vis(ui.ShowTray);
            clockButton.Visibility = Vis(ui.ShowClock);
            keyboardButton.Visibility = Vis(ui.ShowKeyboard);
            netSoundButton.Visibility = bellButton.Visibility = Vis(ui.ShowStatus);
            menuButton.Visibility = Vis(ui.ShowMenuButton);
        }

        public void Tick()
        {
            if (!Win.IsVisible) return;
            UiSettings ui = ConfigStore.Current.Ui;
            if (ui.ShowClock)
            {
                try { clockText.Text = DateTime.Now.ToString(ui.ClockFormat, Lang.Culture); }
                catch { clockText.Text = DateTime.Now.ToString("HH:mm"); }
            }
            if (ui.ShowKeyboard) kbText.Text = KeyboardLayoutName();
            if (ui.ShowStatus)
            {
                string adapter;
                int kind = Net.Kind(out adapter);
                netIcon.Data = Icons.Get(kind == 2 ? "IcoBarWifi" : "IcoNetwork");
                netIcon.Opacity = kind == 0 ? 0.45 : 1;
                double level;
                bool muted;
                bool ok = AudioDevice.Speaker.TryGet(out level, out muted);
                volumeIcon.Data = Icons.Get(Icons.Speaker(ok, level, muted));
                string network = kind == 0 ? Lang.T("No network connection", "Võrguühendust pole", "Нет подключения к сети") : Lang.T("Connected: ", "Ühendatud: ", "Подключено: ") + adapter;
                string sound = !ok ? Lang.T("No audio device", "Heliseadet pole", "Нет аудиоустройства") : muted ? Lang.T("Sound muted", "Heli vaigistatud", "Звук выключен") : Lang.T("Volume ", "Heli ", "Громкость ") + Math.Round(level * 100) + "%";
                netSoundButton.ToolTip = network + "\n" + sound + Lang.T(" (scroll to change)", " (hiireratas muudab)", " (колесо мыши меняет)");
            }
        }

        static string KeyboardLayoutName()
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                uint pid;
                uint tid = Native.GetWindowThreadProcessId(fg, out pid);
                IntPtr hkl = Native.GetKeyboardLayout(tid);
                int lang = (int)((long)hkl & 0xFFFF);
                CultureInfo ci = new CultureInfo(lang);
                string name = ci.ThreeLetterISOLanguageName.ToUpperInvariant();
                try { name += "-" + new RegionInfo(ci.Name).TwoLetterISORegionName; } catch { }
                return name;
            }
            catch { return ""; }
        }
    }
}
