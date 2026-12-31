using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace LiteBar
{
    internal class DockUi
    {
        public Window Win;
        public AppBarHelper AppBar = new AppBarHelper();
        public ObservableCollection<BarItem> Items = new ObservableCollection<BarItem>();

        Border pill;
        Button launcherButton;
        Image launcherImage;
        FrameworkElement launcherDefault;
        ItemsControl itemList;

        public IntPtr Hwnd { get { return new WindowInteropHelper(Win).Handle; } }

        public DockUi()
        {
            Win = (Window)XamlLoader.Load("Dock.xaml");
            pill = (Border)Win.FindName("Pill");
            launcherButton = (Button)Win.FindName("LauncherButton");
            launcherImage = (Image)Win.FindName("LauncherImage");
            launcherDefault = (FrameworkElement)Win.FindName("LauncherDefault");
            itemList = (ItemsControl)Win.FindName("ItemList");
            itemList.ItemsSource = Items;

            itemList.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnItemClick));
            itemList.AddHandler(UIElement.PreviewMouseRightButtonUpEvent, new MouseButtonEventHandler(OnItemRightClick));
            launcherButton.Click += delegate { Shell.ToggleLauncher(); };
            launcherButton.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                Shell.ShowMainMenu((FrameworkElement)s);
                e.Handled = true;
            };

            Win.SourceInitialized += delegate
            {
                Native.SetWindowLong(Hwnd, -20, Native.GetWindowLong(Hwnd, -20) | 0x80);   // TOOLWINDOW
                HwndSource.FromHwnd(Hwnd).AddHook(new HwndSourceHook(WndProc));
                SyncPinned();
            };
        }

        static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // WM_MOUSEACTIVATE: klõps pole veel fookust dokile viinud, jäta meelde, mis aken oli ees
            if (msg == 0x0021) Shell.RememberActiveApp();
            return IntPtr.Zero;
        }

        public void ApplyLayout()
        {
            UiSettings ui = ConfigStore.Current.Ui;
            pill.VerticalAlignment = ui.DockPosition == "Top" ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            launcherButton.Visibility = ui.DockShowLauncher ? Visibility.Visible : Visibility.Collapsed;

            launcherImage.Source = null;
            launcherDefault.Visibility = Visibility.Visible;
            if (!string.IsNullOrEmpty(ui.LauncherIconPath) && File.Exists(ui.LauncherIconPath))
            {
                try
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.UriSource = new Uri(ui.LauncherIconPath);
                    bi.EndInit();
                    bi.Freeze();
                    launcherImage.Source = bi;
                    launcherDefault.Visibility = Visibility.Collapsed;
                }
                catch { }
            }
        }

        // ---------- Kinnitatud rakendused ----------

        void SyncPinned()
        {
            Items.Clear();
            foreach (string p in ConfigStore.Current.Pinned)
            {
                string exe = ShellHelper.ResolveTarget(p);
                BarItem it = new BarItem();
                it.Pinned = true;
                it.FilePath = p;
                it.ExePath = exe;
                it.Key = exe ?? p;
                it.Title = Path.GetFileNameWithoutExtension(p);
                it.Icon = IconCache.Get(p);
                Items.Add(it);
            }
            if (Hwnd != IntPtr.Zero) Tick();
        }

        public void AddPinned(string path)
        {
            foreach (string p in ConfigStore.Current.Pinned)
                if (string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) return;
            ConfigStore.Current.Pinned.Add(path);
            ConfigStore.Save();
            SyncPinned();
        }

        void RemovePinned(BarItem item)
        {
            ConfigStore.Current.Pinned.RemoveAll(delegate(string p) { return string.Equals(p, item.FilePath, StringComparison.OrdinalIgnoreCase); });
            ConfigStore.Save();
            SyncPinned();
        }

        // ---------- Perioodiline uuendus ----------

        static bool IsUwpHost(string exe)
        {
            return exe != null && exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Mõne rakenduse otsetee viib käivitajale, aga aken kuulub teisele failile (Steam, Discord jt).</summary>
        internal static bool BelongsTo(string pinnedExe, string runningExe)
        {
            if (string.IsNullOrEmpty(pinnedExe) || string.IsNullOrEmpty(runningExe)) return false;
            try
            {
                string dir = Path.GetDirectoryName(pinnedExe);
                if (string.IsNullOrEmpty(dir) || !runningExe.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) return false;
                string p = Path.GetFileName(pinnedExe).ToLowerInvariant();
                string r = Path.GetFileName(runningExe).ToLowerInvariant();
                if (p == "update.exe") return r != "update.exe";                 // Discord, Slack jms
                if (p == "steam.exe") return r == "steamwebhelper.exe";
                if (p == "launcher.exe" || p == "launcherpatcher.exe") return r == "launcher.exe" || r == "opera.exe";
            }
            catch { }
            return false;
        }

        public void Tick()
        {
            if (!Win.IsVisible) return;
            List<WinInfo> infos = WindowTracker.Enumerate(Hwnd);
            IntPtr fg = Native.GetForegroundWindow();

            Dictionary<string, List<WinInfo>> groups = new Dictionary<string, List<WinInfo>>(StringComparer.OrdinalIgnoreCase);
            foreach (WinInfo i in infos)
            {
                string key = (i.Exe == null || IsUwpHost(i.Exe)) ? "hwnd:" + i.Hwnd : i.Exe;
                List<WinInfo> g;
                if (!groups.TryGetValue(key, out g)) { g = new List<WinInfo>(); groups[key] = g; }
                g.Add(i);
            }

            foreach (BarItem item in Items)
            {
                if (!item.Pinned || groups.ContainsKey(item.Key)) continue;
                foreach (string key in new List<string>(groups.Keys))
                {
                    if (!BelongsTo(item.ExePath, key)) continue;
                    List<WinInfo> g;
                    if (!groups.TryGetValue(item.Key, out g)) { g = new List<WinInfo>(); groups[item.Key] = g; }
                    g.AddRange(groups[key]);
                    groups.Remove(key);
                }
            }

            for (int idx = Items.Count - 1; idx >= 0; idx--)
            {
                BarItem item = Items[idx];
                List<WinInfo> g;
                if (groups.TryGetValue(item.Key, out g)) UpdateItem(item, g, fg);
                else if (item.Pinned) ClearItem(item);
                else Items.RemoveAt(idx);
            }

            foreach (KeyValuePair<string, List<WinInfo>> kv in groups)
            {
                bool exists = false;
                foreach (BarItem x in Items)
                    if (string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                if (exists) continue;
                WinInfo first = kv.Value[0];
                BarItem it = new BarItem();
                it.Key = kv.Key;
                it.FilePath = first.Exe;
                it.ExePath = first.Exe;
                it.Icon = IconCache.Get(first.Exe);
                Items.Add(it);
                UpdateItem(it, kv.Value, fg);
            }
        }

        static void UpdateItem(BarItem item, List<WinInfo> wins, IntPtr fg)
        {
            item.Hwnds = new List<IntPtr>();
            bool active = false;
            foreach (WinInfo w in wins)
            {
                item.Hwnds.Add(w.Hwnd);
                if (w.Hwnd == fg) active = true;
            }
            item.IsRunning = true;
            item.IsActive = active;
            item.Title = wins.Count == 1
                ? wins[0].Title
                : Path.GetFileNameWithoutExtension(item.ExePath ?? "") + " (" + wins.Count + Lang.T(" windows)", " akent)", " окн.)");
        }

        static void ClearItem(BarItem item)
        {
            item.Hwnds = new List<IntPtr>();
            item.IsRunning = false;
            item.IsActive = false;
            item.Title = Path.GetFileNameWithoutExtension(item.FilePath ?? "");
        }

        // ---------- Klõpsud ----------

        static void Raise(IntPtr h)
        {
            Shell.LeaveGame(h);
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);   // taasta
            Native.SetForegroundWindow(h);
        }

                static void Launch(BarItem item)
        {
            if (string.IsNullOrEmpty(item.FilePath)) return;
            Shell.LeaveGame(IntPtr.Zero);
            try { Process.Start(new ProcessStartInfo(item.FilePath) { UseShellExecute = true }); } catch { }
        }

        void OnItemClick(object sender, RoutedEventArgs e)
        {
            FrameworkElement fe = e.OriginalSource as FrameworkElement;
            if (fe == null) return;
            BarItem item = fe.DataContext as BarItem;
            if (item == null) return;

            if (item.Hwnds.Count == 0) { Launch(item); return; }

            // Kui selle rakenduse aken oli ees, vii alla; muidu too esiplaanile
            IntPtr active = Shell.ActiveApp;
            IntPtr owner = active == IntPtr.Zero ? IntPtr.Zero : Native.GetAncestor(active, 3);   // GA_ROOTOWNER
            foreach (IntPtr h in item.Hwnds)
            {
                if ((h == active || h == owner) && !Native.IsIconic(h))
                {
                    Native.ShowWindow(h, 6);   // minimeeri
                    return;
                }
            }

            // Mitme akna puhul viimati kasutatud (kõige pealmine) nähtav aken
            IntPtr target = item.Hwnds[0];
            foreach (WinInfo wi in WindowTracker.Enumerate(Hwnd))
            {
                if (item.Hwnds.Contains(wi.Hwnd) && !Native.IsIconic(wi.Hwnd)) { target = wi.Hwnd; break; }
            }
            Raise(target);
        }

        void OnItemRightClick(object sender, MouseButtonEventArgs e)
        {
            FrameworkElement fe = e.OriginalSource as FrameworkElement;
            if (fe == null) return;
            BarItem item = fe.DataContext as BarItem;
            if (item == null) return;

            ContextMenu cm = new ContextMenu();
            if (item.Hwnds.Count > 1)
            {
                List<WinInfo> infos = WindowTracker.Enumerate(Hwnd);
                foreach (IntPtr h in item.Hwnds)
                {
                    IntPtr hh = h;
                    string title = Lang.T("(window)", "(aken)", "(окно)");
                    foreach (WinInfo wi in infos) if (wi.Hwnd == hh) title = wi.Title;
                    if (title.Length > 60) title = title.Substring(0, 60) + "\u2026";
                    cm.Items.Add(Shell.MenuEntry(title, delegate { Raise(hh); }));
                }
                cm.Items.Add(new Separator());
            }
            if (!string.IsNullOrEmpty(item.FilePath))
                cm.Items.Add(Shell.MenuEntry(item.Hwnds.Count > 0 ? Lang.T("New window", "Uus aken", "Новое окно") : Lang.T("Start", "Käivita", "Запустить"), delegate { Launch(item); }));

            if (item.Pinned) cm.Items.Add(Shell.MenuEntry(Lang.T("Remove from dock", "Eemalda dokist", "Убрать из дока"), delegate { RemovePinned(item); }));
            else if (!string.IsNullOrEmpty(item.ExePath)) cm.Items.Add(Shell.MenuEntry(Lang.T("Pin to dock", "Kinnita dokki", "Закрепить в доке"), delegate { AddPinned(item.ExePath); }));

            if (item.Hwnds.Count > 0)
            {
                List<IntPtr> hs = new List<IntPtr>(item.Hwnds);
                cm.Items.Add(Shell.MenuEntry(hs.Count > 1 ? Lang.T("Close all windows", "Sulge kõik aknad", "Закрыть все окна") : Lang.T("Close window", "Sulge aken", "Закрыть окно"), delegate
                {
                    foreach (IntPtr h in hs) Native.PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE
                }));
            }
            cm.PlacementTarget = fe;
            cm.IsOpen = true;
            e.Handled = true;
        }
    }
}
