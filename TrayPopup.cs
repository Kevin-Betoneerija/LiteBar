using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LiteBar
{
    /// <summary>Kella kõrval oleva noole hüpikaken: taustal töötavate rakenduste ikoonid.</summary>
    internal static class TrayPopup
    {
        static Window win;
        static WrapPanel panel;
        static TextBlock empty;
        static FrameworkElement anchor;
        static DateTime hiddenAt = DateTime.MinValue;
        static List<StartupApp> startup = new List<StartupApp>();
        static bool doubleClick, hadFocus;

        public static bool IsOpen { get { return win != null && win.IsVisible; } }

        public static void Toggle(FrameworkElement button)
        {
            if (IsOpen) { Hide(); return; }
            // Klõps noolel sulges akna just ise (kaotas fookuse): ära ava kohe uuesti
            if ((DateTime.UtcNow - hiddenAt).TotalMilliseconds < 300) return;
            anchor = button;
            if (win == null) Create();
            startup = StartupApps.Running();
            Fill();
            win.Left = -10000;
            win.Top = -10000;
            hadFocus = false;
            win.Show();
            Place();
            win.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(win).Handle);
        }

        public static void Hide()
        {
            if (!IsOpen) return;
            hiddenAt = DateTime.UtcNow;
            win.Hide();
        }

        /// <summary>Varuvariant Deactivated sündmusele: sulge, kui fookus on läinud teisele programmile.</summary>
        public static void CheckFocus()
        {
            if (!IsOpen) return;
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            if (pid == (uint)Process.GetCurrentProcess().Id) hadFocus = true;
            else if (hadFocus) Hide();
        }

        /// <summary>Ikoonid muutusid: uuenda, kui aken on lahti.</summary>
        public static void Refresh()
        {
            if (!IsOpen) return;
            Fill();
            Place();
        }

        static void Create()
        {
            win = new Window();
            win.Title = "LiteBar taustaäpid";
            win.WindowStyle = WindowStyle.None;
            win.AllowsTransparency = true;
            win.Background = Brushes.Transparent;
            win.ShowInTaskbar = false;
            win.ResizeMode = ResizeMode.NoResize;
            win.Topmost = true;
            win.SizeToContent = SizeToContent.WidthAndHeight;

            Border border = new Border();
            border.SetResourceReference(Border.BackgroundProperty, "LauncherBg");
            border.SetResourceReference(Border.BorderBrushProperty, "Line");
            border.BorderThickness = new Thickness(1);
            border.CornerRadius = new CornerRadius(10);
            border.Padding = new Thickness(6);

            StackPanel content = new StackPanel();
            panel = new WrapPanel();
            panel.MaxWidth = 5 * 40;
            empty = new TextBlock();
            empty.Text = "Taustaäppe pole";
            empty.FontSize = 12;
            empty.Margin = new Thickness(8, 4, 8, 4);
            empty.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            content.Children.Add(panel);
            content.Children.Add(empty);
            border.Child = content;
            win.Content = border;

            border.MouseRightButtonUp += delegate
            {
                ContextMenu cm = new ContextMenu();
                cm.Items.Add(Shell.MenuEntry("Käivitusrakenduste seaded", OpenStartupSettings));
                cm.PlacementTarget = border;
                cm.IsOpen = true;
            };
            win.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(win).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x80);   // TOOLWINDOW
            };
            win.Deactivated += delegate { Hide(); };
            win.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            };
        }

        static void OpenStartupSettings()
        {
            Hide();
            try { Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true }); } catch { }
        }

        /// <summary>Paneb akna noole kohale (või alla, kui riba on üleval).</summary>
        static void Place()
        {
            PresentationSource src = PresentationSource.FromVisual(anchor);
            if (src == null || src.CompositionTarget == null) return;
            Matrix m = src.CompositionTarget.TransformFromDevice;
            Point top = m.Transform(anchor.PointToScreen(new Point(0, 0)));
            win.UpdateLayout();
            Rect wa = SystemParameters.WorkArea;
            double w = win.ActualWidth, h = win.ActualHeight;
            double left = top.X + anchor.ActualWidth / 2 - w / 2;
            left = Math.Max(4, Math.Min(left, SystemParameters.PrimaryScreenWidth - w - 4));
            bool barTop = ConfigStore.Current.Ui.ToolbarPosition == "Top";
            win.Left = left;
            win.Top = barTop ? top.Y + anchor.ActualHeight + 8 : top.Y - h - 8;
        }

        static List<TrayIcon> VisibleIcons()
        {
            List<TrayIcon> list = new List<TrayIcon>();
            foreach (TrayIcon i in TrayHost.Icons)
                if (!i.Hidden && (i.Callback != 0 || i.Image != null || i.Tip.Length > 0)) list.Add(i);
            return list;
        }

        static void Fill()
        {
            List<TrayIcon> icons = VisibleIcons();

            // Sama komplekt: uuenda ainult pilte (mõni rakendus vahetab ikooni tihti)
            int same = 0;
            foreach (UIElement el in panel.Children)
            {
                Button b = (Button)el;
                TrayIcon i = b.Tag as TrayIcon;
                if (i == null) continue;
                if (same >= icons.Count || icons[same] != i) { same = -1; break; }
                same++;
                SetImage(b, ImageOf(i), i.Tip);
            }
            if (win.IsVisible && same == icons.Count) return;

            panel.Children.Clear();
            foreach (TrayIcon i in icons) panel.Children.Add(IconButton(i));

            // Lubatud käivitusrakendused, millel oma salveikooni (veel) pole
            List<string> owners = new List<string>();
            foreach (TrayIcon i in icons)
            {
                string exe = WindowTracker.ExeOfWindow(i.Hwnd);
                if (exe != null) owners.Add(exe);
            }
            foreach (StartupApp a in startup)
                if (!HasIcon(a, owners)) panel.Children.Add(StartupButton(a));

            empty.Visibility = panel.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        static bool HasIcon(StartupApp a, List<string> owners)
        {
            foreach (string exe in owners)
                if (SameApp(a.RunningExe, exe)) return true;
            return false;
        }

        static bool SameApp(string a, string b)
        {
            if (a == null || b == null) return false;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || DockUi.BelongsTo(a, b) || DockUi.BelongsTo(b, a);
        }

        static Button NewButton()
        {
            Button b = new Button();
            b.Style = (Style)Application.Current.Resources["BarButton"];
            b.Width = 36;
            b.Height = 36;
            b.Padding = new Thickness(0);
            b.Margin = new Thickness(2);
            b.Focusable = false;
            return b;
        }

        /// <summary>Kui rakenduse saadetud ikooni ei saanud lugeda, näita programmi enda ikooni.</summary>
        static ImageSource ImageOf(TrayIcon i)
        {
            return i.Image ?? IconCache.Get(WindowTracker.ExeOfWindow(i.Hwnd));
        }

        static void SetImage(Button b, ImageSource image, string tip)
        {
            Image img = b.Content as Image;
            if (img == null)
            {
                img = new Image();
                img.Width = 20;
                img.Height = 20;
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                b.Content = img;
            }
            if (img.Source != image) img.Source = image;
            string text = string.IsNullOrEmpty(tip) ? null : tip;
            if (!object.Equals(b.ToolTip, text)) b.ToolTip = text;
        }

        static Button IconButton(TrayIcon icon)
        {
            Button b = NewButton();
            b.Tag = icon;
            SetImage(b, ImageOf(icon), icon.Tip);
            b.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { doubleClick = e.ClickCount == 2; };
            b.PreviewMouseLeftButtonUp += delegate
            {
                // Kui rakenduse aken on juba ees, viib klõps selle alla
                if (!doubleClick && MinimizeIfActive(WindowTracker.ExeOfWindow(icon.Hwnd))) { Hide(); return; }
                // Aken jääb lahti, kuni rakendus võtab fookuse (nii töötab ka topeltklõps)
                TrayHost.LeftClick(icon, doubleClick);
            };
            b.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                TrayHost.RightClick(icon);
            };
            return b;
        }

        static Button StartupButton(StartupApp app)
        {
            Button b = NewButton();
            SetImage(b, IconCache.Get(app.RunningExe), app.Name);
            b.Click += delegate
            {
                Hide();
                if (MinimizeIfActive(app.RunningExe)) return;
                foreach (WinInfo w in WindowTracker.Enumerate(IntPtr.Zero))
                {
                    if (!SameApp(app.RunningExe, w.Exe)) continue;
                    if (Native.IsIconic(w.Hwnd)) Native.ShowWindow(w.Hwnd, 9);
                    Native.SetForegroundWindow(w.Hwnd);
                    return;
                }
                try { Process.Start(new ProcessStartInfo(app.LaunchFile, app.LaunchArgs) { UseShellExecute = true }); } catch { }
            };
            b.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ContextMenu cm = new ContextMenu();
                cm.Items.Add(Shell.MenuEntry("Käivitusrakenduste seaded", OpenStartupSettings));
                cm.PlacementTarget = b;
                cm.IsOpen = true;
            };
            return b;
        }

        static bool MinimizeIfActive(string exe)
        {
            if (exe == null || exe.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase)) return false;
            IntPtr active = Shell.ActiveApp;
            if (active == IntPtr.Zero || !Native.IsWindowVisible(active) || Native.IsIconic(active)) return false;
            if (!SameApp(exe, WindowTracker.ExeOfWindow(active))) return false;
            Native.ShowWindow(active, 6);
            return true;
        }
    }
}
