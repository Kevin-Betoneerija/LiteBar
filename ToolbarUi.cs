using System;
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
        Button trayButton, clockButton, keyboardButton, btButton, netButton, volumeButton, powerButton, bellButton, menuButton;
        TextBlock clockText, kbText, batteryText;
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
            btButton = Find<Button>("BtButton");
            netButton = Find<Button>("NetButton");
            volumeButton = Find<Button>("VolumeButton");
            powerButton = Find<Button>("PowerButton");
            bellButton = Find<Button>("BellButton");
            menuButton = Find<Button>("MenuButton");
            clockText = Find<TextBlock>("ClockText");
            kbText = Find<TextBlock>("KbText");
            batteryText = Find<TextBlock>("BatteryText");
            netIcon = Find<System.Windows.Shapes.Path>("NetIcon");
            volumeIcon = Find<System.Windows.Shapes.Path>("VolumeIcon");

            trayButton.Click += delegate { TrayPopup.Toggle(trayButton); };
            clockButton.Click += delegate { ShellHelper.WinCombo(0x4E); };       // Win+N
            keyboardButton.Click += delegate { ShellHelper.WinCombo(0x20); };    // Win+Tühik
            btButton.Click += delegate { ControlCenter.Toggle(pill); };
            netButton.Click += delegate { ControlCenter.Toggle(pill); };
            volumeButton.Click += delegate { ControlCenter.Toggle(pill); };
            menuButton.Click += delegate { ControlCenter.Toggle(pill); };
            ControlCenter.OverOpener = delegate
            {
                return btButton.IsMouseOver || netButton.IsMouseOver || volumeButton.IsMouseOver || menuButton.IsMouseOver;
            };
            powerButton.Click += delegate
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:powersleep") { UseShellExecute = true }); } catch { }
            };
            bellButton.Click += delegate { ShellHelper.WinCombo(0x4E); };        // Win+N

            volumeButton.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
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
            btButton.Visibility = netButton.Visibility = volumeButton.Visibility = powerButton.Visibility
                = bellButton.Visibility = Vis(ui.ShowStatus);
            menuButton.Visibility = Vis(ui.ShowMenuButton);
        }

        public void Tick()
        {
            if (!Win.IsVisible) return;
            UiSettings ui = ConfigStore.Current.Ui;
            if (ui.ShowClock)
            {
                try { clockText.Text = DateTime.Now.ToString(ui.ClockFormat); }
                catch { clockText.Text = DateTime.Now.ToString("HH:mm"); }
            }
            if (ui.ShowKeyboard) kbText.Text = KeyboardLayoutName();
            if (ui.ShowStatus)
            {
                string adapter;
                int kind = Net.Kind(out adapter);
                netIcon.Data = Icons.Get(kind == 2 ? "IcoBarWifi" : "IcoNetwork");
                netIcon.Opacity = kind == 0 ? 0.45 : 1;
                netButton.ToolTip = kind == 0 ? "Võrguühendust pole" : "Ühendatud: " + adapter;
                double level;
                bool muted;
                bool ok = AudioDevice.Speaker.TryGet(out level, out muted);
                volumeIcon.Data = Icons.Get(Icons.Speaker(ok, level, muted));
                Native.SYSTEM_POWER_STATUS ps;
                if (Native.GetSystemPowerStatus(out ps) && ps.BatteryFlag != 128 && ps.BatteryLifePercent <= 100)
                    batteryText.Text = ps.BatteryLifePercent + "%" + (ps.ACLineStatus == 1 ? " \u26A1" : "");
                else batteryText.Text = "";
                batteryText.Visibility = Vis(batteryText.Text.Length > 0);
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
