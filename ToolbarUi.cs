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
        Button trayButton, clockButton, keyboardButton, statusButton, menuButton;
        TextBlock clockText, kbText, batteryText, netText, volumeText;

        public IntPtr Hwnd { get { return new WindowInteropHelper(Win).Handle; } }

        T Find<T>(string name) where T : class { return (T)Win.FindName(name); }

        public ToolbarUi()
        {
            Win = (Window)XamlLoader.Load("Toolbar.xaml");
            pill = Find<Border>("Pill");
            trayButton = Find<Button>("TrayButton");
            clockButton = Find<Button>("ClockButton");
            keyboardButton = Find<Button>("KeyboardButton");
            statusButton = Find<Button>("StatusButton");
            menuButton = Find<Button>("MenuButton");
            clockText = Find<TextBlock>("ClockText");
            kbText = Find<TextBlock>("KbText");
            batteryText = Find<TextBlock>("BatteryText");
            netText = Find<TextBlock>("StatusNet");
            volumeText = Find<TextBlock>("StatusVolume");

            trayButton.Click += delegate { TrayPopup.Toggle(trayButton); };
            clockButton.Click += delegate { ShellHelper.WinCombo(0x4E); };       // Win+N
            keyboardButton.Click += delegate { ShellHelper.WinCombo(0x20); };    // Win+Tühik
            statusButton.Click += delegate { ControlCenter.Toggle(statusButton); };
            menuButton.Click += delegate(object s, RoutedEventArgs e) { Shell.ShowMainMenu((FrameworkElement)s); };

            statusButton.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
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
            Find<TextBlock>("TrayGlyph").Text = ui.ToolbarPosition == "Top" ? "\uE70D" : "\uE70E";   // nool alla / üles
            clockButton.Visibility = Vis(ui.ShowClock);
            keyboardButton.Visibility = Vis(ui.ShowKeyboard);
            statusButton.Visibility = Vis(ui.ShowStatus);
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
                netText.Text = Glyphs.Network(Net.Kind(out adapter));
                double level;
                bool muted;
                bool ok = Volume.TryGet(out level, out muted);
                volumeText.Text = Glyphs.Volume(ok, level, muted);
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
