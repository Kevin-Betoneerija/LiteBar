using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LiteBar
{
    /// <summary>Üks rida menüü nimekirjas (rakendus, seade, tegevus või arvutustulemus).</summary>
    public class LaunchEntry
    {
        public string Name { get; set; }
        public string Sub { get; set; }
        public string Glyph { get; set; }
        public string IconPath;
        public string Path;                   // kui on rakendus (saab kinnitada)
        public Action Run;

        ImageSource icon;
        bool loaded;
        public LaunchEntry() { Name = ""; Sub = ""; Glyph = ""; }

        /// <summary>Ikoon laetakse alles siis, kui rida ekraanile ilmub.</summary>
        public ImageSource Icon
        {
            get
            {
                if (!loaded) { loaded = true; icon = IconCache.Get(IconPath); }
                return icon;
            }
        }
    }

    internal class LauncherUi
    {
        enum TabKind { Home, Apps, Settings, Actions }

        public Window Win;
        public DateTime HiddenAt = DateTime.MinValue;
        public IntPtr Hwnd { get { return hwnd; } }

        TabKind tab = TabKind.Home;
        bool ready;
        List<LaunchEntry> apps;
        bool indexStarted;
        List<LaunchEntry> settingsList = new List<LaunchEntry>();
        List<LaunchEntry> actionList = new List<LaunchEntry>();
        IntPtr hwnd;
        const int HotkeyId = 0x4C42;
        bool hotkeyOn;

        TextBox searchBox;
        TextBlock placeholder, avatarLetter, userNameText, emptyTitle, emptyHint;
        ListBox resultList;
        FrameworkElement emptyPanel, mediaPanel, browseBtn, folders;
        RadioButton tabHome, tabApps, tabSettings, tabActions;
        Button closeBtn;

        T Find<T>(string name) where T : class { return (T)Win.FindName(name); }

        public LauncherUi()
        {
            Win = (Window)XamlLoader.Load("Launcher.xaml");
            searchBox = Find<TextBox>("SearchBox");
            placeholder = Find<TextBlock>("Placeholder");
            avatarLetter = Find<TextBlock>("AvatarLetter");
            userNameText = Find<TextBlock>("UserNameText");
            emptyTitle = Find<TextBlock>("EmptyTitle");
            emptyHint = Find<TextBlock>("EmptyHint");
            resultList = Find<ListBox>("ResultList");
            emptyPanel = Find<FrameworkElement>("EmptyPanel");
            mediaPanel = Find<FrameworkElement>("MediaPanel");
            browseBtn = Find<FrameworkElement>("BrowseBtn");
            folders = Find<FrameworkElement>("Folders");
            tabHome = Find<RadioButton>("TabHome");
            tabApps = Find<RadioButton>("TabApps");
            tabSettings = Find<RadioButton>("TabSettings");
            tabActions = Find<RadioButton>("TabActions");
            closeBtn = Find<Button>("CloseBtn");

            BuildStaticLists();
            WireEvents();

            tabHome.IsChecked = true;
            ready = true;
        }

        // ---------- Elutsükkel ----------

        /// <summary>Loob akna käepideme nähtavale tulemata, et kiirklahv töötaks ka suletud menüüga.</summary>
        public void Prepare()
        {
            hwnd = new WindowInteropHelper(Win).EnsureHandle();
            Native.SetWindowLong(hwnd, -20, Native.GetWindowLong(hwnd, -20) | 0x80);   // TOOLWINDOW
            HwndSource.FromHwnd(hwnd).AddHook(new HwndSourceHook(WndProc));
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x0312 && wParam.ToInt32() == HotkeyId)   // WM_HOTKEY
            {
                Shell.ToggleLauncher();
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void RegisterHotkey()
        {
            if (hwnd == IntPtr.Zero) return;
            if (hotkeyOn) { Native.UnregisterHotKey(hwnd, HotkeyId); hotkeyOn = false; }
            uint mod = 0x4000;   // MOD_NOREPEAT
            switch (ConfigStore.Current.Ui.LauncherHotkey)
            {
                case "Alt+Space": mod |= 0x1; break;
                case "Ctrl+Alt+Space": mod |= 0x3; break;
                case "Ctrl+Space": mod |= 0x2; break;
                default: return;
            }
            hotkeyOn = Native.RegisterHotKey(hwnd, HotkeyId, mod, 0x20);   // VK_SPACE
        }

        static Visibility Vis(bool v) { return v ? Visibility.Visible : Visibility.Collapsed; }

        public void ApplyLayout()
        {
            UiSettings ui = ConfigStore.Current.Ui;
            Win.Width = ui.LauncherWidth;
            Win.Height = ui.LauncherHeight;
            userNameText.Text = ui.DisplayName;
            avatarLetter.Text = string.IsNullOrEmpty(ui.DisplayName) ? "?" : ui.DisplayName.Substring(0, 1).ToUpperInvariant();
            mediaPanel.Visibility = Vis(ui.ShowMedia);
            if (Win.IsVisible) { PlaceOnScreen(); Refresh(); }
        }

        void PlaceOnScreen()
        {
            UiSettings ui = ConfigStore.Current.Ui;
            Rect wa = SystemParameters.WorkArea;
            Win.Left = wa.Left + (wa.Width - Win.Width) / 2;
            if (ui.LauncherPlacement == "Top") Win.Top = wa.Top + 12;
            else if (ui.LauncherPlacement == "Center") Win.Top = wa.Top + (wa.Height - Win.Height) / 2;
            else Win.Top = wa.Bottom - Win.Height - 12;
        }

        public void ShowMenu()
        {
            ApplyLayout();
            PlaceOnScreen();
            searchBox.Text = "";
            tab = TabKind.Home;
            tabHome.IsChecked = true;
            Win.Show();
            Win.Activate();
            Native.SetForegroundWindow(hwnd);
            searchBox.Focus();
            EnsureIndex();
            Refresh();
        }

        public void HideMenu()
        {
            if (!Win.IsVisible) return;
            HiddenAt = DateTime.UtcNow;
            Win.Hide();
        }

        // ---------- Andmed ----------

        static void OpenUri(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
        }

        static void RunProcess(string file, string args)
        {
            try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); } catch { }
        }

        static bool Confirm(string text)
        {
            return MessageBox.Show(text, "LiteBar", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        void AddSetting(string name, string uri)
        {
            LaunchEntry e = new LaunchEntry();
            e.Name = name; e.Sub = "Windowsi seaded"; e.Glyph = "\uE713";
            e.Run = delegate { OpenUri(uri); };
            settingsList.Add(e);
        }

        void AddAction(string name, string sub, string glyph, Action run)
        {
            LaunchEntry e = new LaunchEntry();
            e.Name = name; e.Sub = sub; e.Glyph = glyph; e.Run = run;
            actionList.Add(e);
        }

        void BuildStaticLists()
        {
            AddSetting("WiFi", "ms-settings:network-wifi"); AddSetting("Bluetooth", "ms-settings:bluetooth");
            AddSetting("Ekraan", "ms-settings:display"); AddSetting("Heli", "ms-settings:sound");
            AddSetting("Rakendused ja funktsioonid", "ms-settings:appsfeatures"); AddSetting("Isikupärastamine", "ms-settings:personalization");
            AddSetting("Windows Update", "ms-settings:windowsupdate"); AddSetting("Võrk ja internet", "ms-settings:network");
            AddSetting("Teavitused", "ms-settings:notifications"); AddSetting("Aku", "ms-settings:batterysaver");
            AddSetting("Vaikerakendused", "ms-settings:defaultapps"); AddSetting("Privaatsus", "ms-settings:privacy");
            AddSetting("Kontod", "ms-settings:yourinfo"); AddSetting("Kuupäev ja kellaaeg", "ms-settings:dateandtime");
            AddSetting("Keel ja piirkond", "ms-settings:regionlanguage"); AddSetting("Salvestusruum", "ms-settings:storagesense");
            AddSetting("Toide ja uni", "ms-settings:powersleep"); AddSetting("Käivitusrakendused", "ms-settings:startupapps");
            AddSetting("Hiir", "ms-settings:mousetouchpad"); AddSetting("Mängurežiim", "ms-settings:gaming-gamemode");

            AddAction("Lukusta arvuti", "Tegevus", "\uE72E", delegate { RunProcess("rundll32.exe", "user32.dll,LockWorkStation"); });
            AddAction("Une", "Tegevus", "\uE708", delegate { RunProcess("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0"); });
            AddAction("Logi välja", "Tegevus", "\uE7E8", delegate { if (Confirm("Logi välja?")) RunProcess("shutdown", "/l"); });
            AddAction("Taaskäivita", "Tegevus", "\uE777", delegate { if (Confirm("Taaskäivita arvuti?")) RunProcess("shutdown", "/r /t 0"); });
            AddAction("Lülita arvuti välja", "Tegevus", "\uE7E8", delegate { if (Confirm("Lülita arvuti välja?")) RunProcess("shutdown", "/s /t 0"); });
            AddAction("Tegumihaldur", "Tegevus", "\uE9D9", delegate { RunProcess("taskmgr.exe", ""); });
            AddAction("LiteBar seaded", "LiteBar", "\uE713", delegate { Shell.OpenSettings(); });
            AddAction("Välju LiteBarist", "LiteBar", "\uE711", delegate { Shell.Exit(); });
        }

        static LaunchEntry MakeAppEntry(string path)
        {
            LaunchEntry e = new LaunchEntry();
            e.Name = System.IO.Path.GetFileNameWithoutExtension(path);
            e.IconPath = path;
            e.Path = path;
            e.Run = delegate { OpenUri(path); };
            return e;
        }

        static void ScanLnk(string dir, Dictionary<string, LaunchEntry> found, int depth)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.lnk"))
                {
                    string name = System.IO.Path.GetFileNameWithoutExtension(f);
                    if (name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    if (!found.ContainsKey(name)) found[name] = MakeAppEntry(f);
                }
                if (depth < 6)
                    foreach (string d in Directory.GetDirectories(dir)) ScanLnk(d, found, depth + 1);
            }
            catch { }
        }

        /// <summary>Skaneerib Start-menüü kaustad üks kord taustal.</summary>
        void EnsureIndex()
        {
            if (indexStarted) return;
            indexStarted = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Dictionary<string, LaunchEntry> found = new Dictionary<string, LaunchEntry>(StringComparer.OrdinalIgnoreCase);
                ScanLnk(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), found, 0);
                ScanLnk(Environment.GetFolderPath(Environment.SpecialFolder.Programs), found, 0);
                List<LaunchEntry> list = found.Values.OrderBy(delegate(LaunchEntry e) { return e.Name; }, StringComparer.CurrentCultureIgnoreCase).ToList();
                Win.Dispatcher.Invoke(new Action(delegate { apps = list; Refresh(); }));
            });
        }

        List<LaunchEntry> HomeEntries()
        {
            List<LaunchEntry> l = new List<LaunchEntry>();
            foreach (string p in ConfigStore.Current.HomePins) l.Add(MakeAppEntry(p));
            return l;
        }

        // ---------- Otsing ----------

        static readonly Regex CalcRx = new Regex(@"^[\d\s\.\,\+\-\*\/\(\)%]+$");

        static LaunchEntry TryCalc(string q)
        {
            if (!CalcRx.IsMatch(q)) return null;
            if (!q.Any(delegate(char c) { return char.IsDigit(c); })) return null;
            if (!q.Any(delegate(char c) { return "+-*/%".IndexOf(c) >= 0; })) return null;
            try
            {
                DataTable table = new DataTable();
                table.Locale = CultureInfo.InvariantCulture;
                object v = table.Compute(q.Replace(',', '.'), null);
                string text = Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString("0.######", CultureInfo.CurrentCulture);
                LaunchEntry e = new LaunchEntry();
                e.Name = "= " + text;
                e.Sub = "Enter kopeerib tulemuse";
                e.Glyph = "\uE8EF";
                e.Run = delegate { Clipboard.SetText(text); };
                return e;
            }
            catch { return null; }
        }

        static bool Has(string name, string q)
        {
            return name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        List<LaunchEntry> Search(string q)
        {
            List<LaunchEntry> res = new List<LaunchEntry>();
            LaunchEntry calc = TryCalc(q);
            if (calc != null) res.Add(calc);

            List<LaunchEntry> list = apps ?? new List<LaunchEntry>();
            foreach (LaunchEntry a in list)
                if (a.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)) res.Add(a);
            foreach (LaunchEntry a in list)
                if (!a.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) && Has(a.Name, q)) res.Add(a);
            foreach (LaunchEntry a in settingsList) if (Has(a.Name, q)) res.Add(a);
            foreach (LaunchEntry a in actionList) if (Has(a.Name, q)) res.Add(a);
            return res.Take(80).ToList();
        }

        void Refresh()
        {
            if (!ready) return;
            string q = searchBox.Text.Trim();
            List<LaunchEntry> list;
            if (q.Length > 0) list = Search(q);
            else if (tab == TabKind.Home) list = HomeEntries();
            else if (tab == TabKind.Apps) list = apps ?? new List<LaunchEntry>();
            else if (tab == TabKind.Settings) list = settingsList;
            else list = actionList;

            resultList.ItemsSource = list;
            if (list.Count > 0) resultList.SelectedIndex = 0;

            bool showEmpty = q.Length == 0 && list.Count == 0 && (tab == TabKind.Home || tab == TabKind.Apps);
            emptyPanel.Visibility = Vis(showEmpty);
            emptyTitle.Text = tab == TabKind.Apps ? "Laen rakendusi…" : "Su Home on tühi";
            emptyHint.Text = tab == TabKind.Apps ? "" : "Tee vahelehel „Kõik rakendused“ rakendusel parem klõps ja vali „Kinnita menüüsse“.";
            browseBtn.Visibility = Vis(tab == TabKind.Home);
            placeholder.Visibility = Vis(searchBox.Text.Length == 0);
        }

        // ---------- Sündmused ----------

        void SetTab(RadioButton rb)
        {
            if (!ready || rb.IsChecked != true) return;
            string t = rb.Tag as string;
            if (t == "Home") tab = TabKind.Home;
            else if (t == "Apps") tab = TabKind.Apps;
            else if (t == "Settings") tab = TabKind.Settings;
            else tab = TabKind.Actions;
            Refresh();
        }

        void WireEvents()
        {
            Win.Deactivated += delegate { if (Win.IsVisible) HideMenu(); };
            Win.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { HideMenu(); e.Handled = true; }
            };

            searchBox.TextChanged += delegate { Refresh(); };
            searchBox.PreviewKeyDown += OnSearchKey;

            tabHome.Checked += delegate { SetTab(tabHome); };
            tabApps.Checked += delegate { SetTab(tabApps); };
            tabSettings.Checked += delegate { SetTab(tabSettings); };
            tabActions.Checked += delegate { SetTab(tabActions); };

            browseBtn.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate { tabApps.IsChecked = true; }));
            closeBtn.Click += delegate { HideMenu(); };

            folders.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object s, RoutedEventArgs e)
            {
                Button b = e.OriginalSource as Button;
                if (b == null) return;
                string target = b.Tag as string;
                if (target == null) return;
                HideMenu();
                RunProcess("explorer.exe", target);
            }));

            resultList.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(OnRowClick));
            resultList.AddHandler(UIElement.PreviewMouseRightButtonUpEvent, new MouseButtonEventHandler(OnRowRightClick));

            // Alumine riba
            Btn(Win, "KbBtn").Click += delegate { HideMenu(); ShellHelper.WinCombo(0x20); };
            Btn(Win, "TaskViewBtn").Click += delegate { HideMenu(); ShellHelper.WinCombo(0x09); };
            Btn(Win, "DesktopBtn").Click += delegate { HideMenu(); ShellHelper.WinCombo(0x44); };

            Button vol = Btn(Win, "VolBtn");
            vol.Click += delegate { ShellHelper.MediaKey(0xAD); };   // vaigista
            vol.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                byte key = e.Delta > 0 ? (byte)0xAF : (byte)0xAE;
                int steps = Math.Max(1, Math.Abs(e.Delta) / 120) * 2;
                for (int i = 0; i < steps; i++) ShellHelper.MediaKey(key);
                e.Handled = true;
            };

            Button power = Btn(Win, "PowerBtn");
            power.Click += delegate
            {
                ContextMenu cm = new ContextMenu();
                for (int i = 0; i < 5 && i < actionList.Count; i++)
                {
                    LaunchEntry entry = actionList[i];
                    cm.Items.Add(Shell.MenuEntry(entry.Name, delegate { RunEntry(entry); }));
                }
                cm.PlacementTarget = power;
                cm.IsOpen = true;
            };

            Btn(Win, "PrevBtn").Click += delegate { ShellHelper.MediaKey(0xB1); };   // eelmine lugu
            Btn(Win, "PlayBtn").Click += delegate { ShellHelper.MediaKey(0xB3); };   // mängi / peata
            Btn(Win, "NextBtn").Click += delegate { ShellHelper.MediaKey(0xB0); };   // järgmine lugu
        }

        static Button Btn(Window w, string name)
        {
            return (Button)w.FindName(name);
        }

        void OnSearchKey(object sender, KeyEventArgs e)
        {
            int n = resultList.Items.Count;
            if (e.Key == Key.Down && n > 0)
            {
                resultList.SelectedIndex = Math.Min(n - 1, resultList.SelectedIndex + 1);
                resultList.ScrollIntoView(resultList.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Up && n > 0)
            {
                resultList.SelectedIndex = Math.Max(0, resultList.SelectedIndex - 1);
                resultList.ScrollIntoView(resultList.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                LaunchEntry en = resultList.SelectedItem as LaunchEntry;
                if (en != null) { RunEntry(en); e.Handled = true; }
            }
        }

        void RunEntry(LaunchEntry en)
        {
            HideMenu();
            try { if (en.Run != null) en.Run(); } catch { }
        }

        LaunchEntry EntryUnderMouse(MouseButtonEventArgs e)
        {
            DependencyObject src = e.OriginalSource as DependencyObject;
            if (src == null) return null;
            ListBoxItem li = ItemsControl.ContainerFromElement(resultList, src) as ListBoxItem;
            if (li == null) return null;
            return li.DataContext as LaunchEntry;
        }

        void OnRowClick(object sender, MouseButtonEventArgs e)
        {
            LaunchEntry en = EntryUnderMouse(e);
            if (en == null) return;
            RunEntry(en);
            e.Handled = true;
        }

        void OnRowRightClick(object sender, MouseButtonEventArgs e)
        {
            LaunchEntry en = EntryUnderMouse(e);
            if (en == null || en.Path == null) return;
            List<string> home = ConfigStore.Current.HomePins;
            bool pinned = home.Contains(en.Path, StringComparer.OrdinalIgnoreCase);

            ContextMenu cm = new ContextMenu();
            cm.Items.Add(Shell.MenuEntry(pinned ? "Eemalda menüüst" : "Kinnita menüüsse", delegate
            {
                if (pinned) home.RemoveAll(delegate(string p) { return string.Equals(p, en.Path, StringComparison.OrdinalIgnoreCase); });
                else home.Add(en.Path);
                ConfigStore.Save();
                Refresh();
            }));
            cm.Items.Add(Shell.MenuEntry("Kinnita dokki", delegate { Shell.PinToDock(en.Path); }));
            cm.PlacementTarget = resultList;
            cm.IsOpen = true;
            e.Handled = true;
        }
    }
}
