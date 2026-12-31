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
using System.Windows.Controls.Primitives;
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
        public string Path;                   // rakenduse fail (saab kinnitada dokki)
        public string PinId;                  // menüüsse kinnitamise tunnus
        public string Category;               // avalehe kategooria (null = ei näidata)
        public Action Run;
        public bool CopyOnly;                 // ainult kopeerib (mängu pole vaja alla panna)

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
        bool indexing;
        DateTime indexedAt = DateTime.MinValue;
        ScrollViewer homeView;
        StackPanel homePanel;
        string homeKey;
        List<LaunchEntry> homeApps;
        string openCategory;                  // avalehel lahti tehtud kategooria (null = plokid)
        List<LaunchEntry> settingsList = new List<LaunchEntry>();
        List<LaunchEntry> actionList = new List<LaunchEntry>();
        IntPtr hwnd;
        const int HotkeyId = 0x4C42;
        const double BlockSize = 148, CellWidth = 176;   // kategooriaploki külg ja veeru laius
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
            homeView = Find<ScrollViewer>("HomeView");
            homePanel = Find<StackPanel>("HomePanel");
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

            // Otsi rakendused mõni sekund pärast käivitumist, et menüü avaneks kohe täidetuna
            System.Windows.Threading.DispatcherTimer warm = new System.Windows.Threading.DispatcherTimer();
            warm.Interval = TimeSpan.FromSeconds(5);
            warm.Tick += delegate { warm.Stop(); EnsureIndex(); };
            warm.Start();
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
            openCategory = null;
            homeView.ScrollToTop();
            Win.Show();
            Win.Activate();
            Native.SetForegroundWindow(hwnd);
            searchBox.Focus();
            EnsureFocus();
            EnsureIndex();
            Refresh();
        }

        /// <summary>Kui mäng ei anna menüüle hiirt ja klaviatuuri ära, viib mängu alla ja proovib uuesti.</summary>
        void EnsureFocus()
        {
            System.Windows.Threading.DispatcherTimer t = new System.Windows.Threading.DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(200);
            t.Tick += delegate
            {
                t.Stop();
                if (!Win.IsVisible || Native.GetForegroundWindow() == hwnd) return;
                Shell.LeaveGame(hwnd);
                Native.SetForegroundWindow(hwnd);
                searchBox.Focus();
            };
            t.Start();
        }

        public void HideMenu()
        {
            if (!Win.IsVisible) return;
            HiddenAt = DateTime.UtcNow;
            Win.Hide();
            Win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(Prebuild));
        }

        /// <summary>Ehitab avalehe valmis, kuni menüü on kinni: siis avaneb see kohe.</summary>
        void Prebuild()
        {
            if (Win.IsVisible || !ready || apps == null) return;
            try
            {
                ApplyLayout();
                searchBox.Text = "";
                tab = TabKind.Home;
                tabHome.IsChecked = true;
                openCategory = null;
                Refresh();
                FrameworkElement root = (FrameworkElement)Win.Content;
                Size size = new Size(Win.Width, Win.Height);
                root.Measure(size);
                root.Arrange(new Rect(size));
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        static bool SameApps(List<LaunchEntry> a, List<LaunchEntry> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].PinId != b[i].PinId || a[i].Name != b[i].Name || a[i].Category != b[i].Category || a[i].IconPath != b[i].IconPath) return false;
            return true;
        }

        // ---------- Andmed ----------

        static void OpenUri(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
        }

        internal static void RunProcess(string file, string args)
        {
            try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); } catch { }
        }

        internal static bool Confirm(string text)
        {
            return MessageBox.Show(text, "LiteBar", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        void AddSetting(string name, string uri)
        {
            LaunchEntry e = new LaunchEntry();
            e.Name = name; e.Sub = Lang.T("Windows settings", "Windowsi seaded", "Параметры Windows"); e.Glyph = "\uE713";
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
            AddSetting(Lang.T("Display", "Ekraan", "Экран"), "ms-settings:display"); AddSetting(Lang.T("Sound", "Heli", "Звук"), "ms-settings:sound");
            AddSetting(Lang.T("Apps & features", "Rakendused ja funktsioonid", "Приложения и возможности"), "ms-settings:appsfeatures"); AddSetting(Lang.T("Personalization", "Isikupärastamine", "Персонализация"), "ms-settings:personalization");
            AddSetting(Lang.T("Windows Update", "Windows Update", "Центр обновления Windows"), "ms-settings:windowsupdate"); AddSetting(Lang.T("Network & internet", "Võrk ja internet", "Сеть и Интернет"), "ms-settings:network");
            AddSetting(Lang.T("Notifications", "Teavitused", "Уведомления"), "ms-settings:notifications"); AddSetting(Lang.T("Battery", "Aku", "Батарея"), "ms-settings:batterysaver");
            AddSetting(Lang.T("Default apps", "Vaikerakendused", "Приложения по умолчанию"), "ms-settings:defaultapps"); AddSetting(Lang.T("Privacy", "Privaatsus", "Конфиденциальность"), "ms-settings:privacy");
            AddSetting(Lang.T("Accounts", "Kontod", "Учётные записи"), "ms-settings:yourinfo"); AddSetting(Lang.T("Date & time", "Kuupäev ja kellaaeg", "Дата и время"), "ms-settings:dateandtime");
            AddSetting(Lang.T("Language & region", "Keel ja piirkond", "Язык и регион"), "ms-settings:regionlanguage"); AddSetting(Lang.T("Storage", "Salvestusruum", "Память"), "ms-settings:storagesense");
            AddSetting(Lang.T("Power & sleep", "Toide ja uni", "Питание и сон"), "ms-settings:powersleep"); AddSetting(Lang.T("Startup apps", "Käivitusrakendused", "Автозагрузка"), "ms-settings:startupapps");
            AddSetting(Lang.T("Mouse", "Hiir", "Мышь"), "ms-settings:mousetouchpad"); AddSetting(Lang.T("Game mode", "Mängurežiim", "Игровой режим"), "ms-settings:gaming-gamemode");

            string action = Lang.T("Action", "Tegevus", "Действие");

            AddAction(Lang.T("Lock computer", "Lukusta arvuti", "Заблокировать компьютер"), action, "\uE72E", delegate { RunProcess("rundll32.exe", "user32.dll,LockWorkStation"); });
            AddAction(Lang.T("Sleep", "Une", "Спящий режим"), action, "\uE708", delegate { RunProcess("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0"); });
            AddAction(Lang.T("Sign out", "Logi välja", "Выйти из системы"), action, "\uE7E8", delegate { if (Confirm(Lang.T("Sign out?", "Logi välja?", "Выйти из системы?"))) RunProcess("shutdown", "/l"); });
            AddAction(Lang.T("Restart", "Taaskäivita", "Перезагрузить"), action, "\uE777", delegate { if (Confirm(Lang.T("Restart the computer?", "Taaskäivita arvuti?", "Перезагрузить компьютер?"))) RunProcess("shutdown", "/r /t 0"); });
            AddAction(Lang.T("Shut down", "Lülita arvuti välja", "Выключить компьютер"), action, "\uE7E8", delegate { if (Confirm(Lang.T("Shut down the computer?", "Lülita arvuti välja?", "Выключить компьютер?"))) RunProcess("shutdown", "/s /t 0"); });
            AddAction(Lang.T("Task Manager", "Tegumihaldur", "Диспетчер задач"), action, "\uE9D9", delegate { RunProcess("taskmgr.exe", ""); });
            AddAction(Lang.T("LiteBar settings", "LiteBar seaded", "Настройки LiteBar"), "LiteBar", "\uE713", delegate { Shell.OpenSettings(); });
            AddAction(Lang.T("Exit LiteBar", "Välju LiteBarist", "Выйти из LiteBar"), "LiteBar", "\uE711", delegate { Shell.Exit(); });
        }

        /// <summary>Otsib rakendused taustal; uuesti, kui eelmine otsing on üle 5 minuti vana.</summary>
        void EnsureIndex()
        {
            if (indexing || (DateTime.UtcNow - indexedAt).TotalMinutes < 5) return;
            indexing = true;
            Thread t = new Thread(delegate()
            {
                List<LaunchEntry> list = null;
                try { list = AppIndex.Build(); }
                catch (Exception ex) { Program.Log(ex); }
                Win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    indexing = false;
                    indexedAt = DateTime.UtcNow;
                    if (list != null && !SameApps(apps, list)) apps = list;
                    if (Win.IsVisible) Refresh();
                    else Prebuild();
                }));
            });
            t.SetApartmentState(ApartmentState.STA);   // Windowsi Shell-objektid nõuavad seda
            t.IsBackground = true;
            t.Start();
        }

        // ---------- Avaleht kategooriatega ----------

        List<LaunchEntry> PinnedEntries()
        {
            List<LaunchEntry> l = new List<LaunchEntry>();
            foreach (string p in ConfigStore.Current.HomePins)
            {
                LaunchEntry found = null;
                if (apps != null)
                    foreach (LaunchEntry a in apps)
                        if (string.Equals(a.PinId, p, StringComparison.OrdinalIgnoreCase)) { found = a; break; }
                l.Add(found ?? AppIndex.MakeEntry(p, null));
            }
            return l;
        }

        /// <returns>Mitu plokki avalehel on.</returns>
        int BuildHome()
        {
            int columns = Math.Max(2, Math.Min(4, (int)((Win.Width - 60) / CellWidth)));
            string key = string.Join("|", ConfigStore.Current.HomePins.ToArray()) + "|" + string.Join("|", ConfigStore.Current.Pinned.ToArray())
                + "|" + ConfigStore.Current.Ui.LauncherIconSize + "|" + columns + "|" + openCategory
                + "|" + ConfigStore.Current.Launches.Values.Sum();   // järjekord sõltub avamiste arvust
            if (key == homeKey && apps == homeApps) return homePanel.Children.Count;
            homeKey = key;
            homeApps = apps;
            homePanel.Children.Clear();

            List<LaunchEntry> pins = PinnedEntries();
            if (openCategory != null)
            {
                List<LaunchEntry> open = Group(openCategory, pins);
                if (open.Count > 0)
                {
                    AddCategoryPage(openCategory, open);
                    return homePanel.Children.Count;
                }
                openCategory = null;
            }

            AddGroup(Lang.T("Pinned", "Kinnitatud", "Закреплённые"), pins);
            if (apps == null) return homePanel.Children.Count;

            UniformGrid grid = new UniformGrid();
            grid.Columns = columns;
            grid.Width = columns * CellWidth;
            grid.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (string category in AppIndex.Categories)
            {
                List<LaunchEntry> group = Group(category, pins);
                if (group.Count > 0) grid.Children.Add(CategoryBlock(category, MostUsedFirst(group)));
            }
            if (grid.Children.Count > 0) homePanel.Children.Add(grid);
            return homePanel.Children.Count;
        }

        List<LaunchEntry> Group(string category, List<LaunchEntry> pins)
        {
            List<LaunchEntry> group = new List<LaunchEntry>();
            if (apps == null) return group;
            foreach (LaunchEntry a in apps)
                if (a.Category == category && !pins.Contains(a)) group.Add(a);
            // Mängude seas käivitajad (Steam jt) ette
            if (category == AppIndex.Games)
                group = group.OrderByDescending(delegate(LaunchEntry a) { return a.Path != null && a.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase); }).ToList();
            return group;
        }

        /// <summary>Plokis on suurelt ees need, mida menüüst kõige rohkem avatakse, siis dokki kinnitatud.</summary>
        static List<LaunchEntry> MostUsedFirst(List<LaunchEntry> group)
        {
            return group.OrderByDescending(delegate(LaunchEntry a)
                {
                    int n;
                    return a.PinId != null && ConfigStore.Current.Launches.TryGetValue(a.PinId, out n) ? n : 0;
                })
                .ThenByDescending(delegate(LaunchEntry a)
                {
                    return a.Path != null && ConfigStore.Current.Pinned.Contains(a.Path, StringComparer.OrdinalIgnoreCase);
                }).ToList();
        }

        void OpenCategory(string category)
        {
            openCategory = category;
            homeView.ScrollToTop();
            Refresh();
        }

        /// <summary>Ruudukujuline plokk nagu Windowsi Start-menüüs: 3 suurt ikooni ja neljandas kohas ülejäänud väikselt.</summary>
        FrameworkElement CategoryBlock(string category, List<LaunchEntry> group)
        {
            double big = Math.Max(24, Math.Min(44, ConfigStore.Current.Ui.LauncherIconSize));

            UniformGrid cells = new UniformGrid();
            cells.Rows = 2;
            cells.Columns = 2;
            int large = group.Count > 4 ? 3 : group.Count;
            for (int i = 0; i < large; i++)
            {
                LaunchEntry en = group[i];
                Button b = CellButton(Picture(en, big), en.Name);
                b.Click += delegate { RunEntry(en); };
                b.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    ShowEntryMenu(en, b);
                    e.Handled = true;
                };
                cells.Children.Add(b);
            }
            if (group.Count > 4)
            {
                UniformGrid mini = new UniformGrid();
                mini.Rows = 2;
                mini.Columns = 2;
                mini.Width = mini.Height = big + 4;
                for (int i = 3; i < group.Count && i < 7; i++)
                {
                    FrameworkElement small = Picture(group[i], big / 2);
                    mini.Children.Add(small);
                }
                Button more = CellButton(mini, AppIndex.Title(category) + Lang.T(": all ", ": kõik ", ": все ") + group.Count);
                more.Click += delegate { OpenCategory(category); };
                cells.Children.Add(more);
            }

            Brush normal = new SolidColorBrush(Color.FromArgb(0x12, 255, 255, 255));
            Brush hover = new SolidColorBrush(Color.FromArgb(0x1E, 255, 255, 255));
            Border box = new Border();
            box.Width = box.Height = BlockSize;
            box.CornerRadius = new CornerRadius(10);
            box.BorderThickness = new Thickness(1);
            box.SetResourceReference(Border.BorderBrushProperty, "Line");
            box.Background = normal;
            box.Padding = new Thickness(9);
            box.Cursor = Cursors.Hand;
            box.Child = cells;
            box.MouseEnter += delegate { box.Background = hover; };
            box.MouseLeave += delegate { box.Background = normal; };
            box.MouseLeftButtonUp += delegate { OpenCategory(category); };

            TextBlock label = new TextBlock();
            label.Text = AppIndex.Title(category);
            label.FontSize = 12;
            label.TextAlignment = TextAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.MaxWidth = BlockSize;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.Margin = new Thickness(0, 8, 0, 0);
            label.Cursor = Cursors.Hand;
            label.Background = Brushes.Transparent;
            label.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            label.MouseLeftButtonUp += delegate { OpenCategory(category); };

            StackPanel block = new StackPanel();
            block.Width = BlockSize;
            block.Margin = new Thickness(0, 6, 0, 8);
            block.Children.Add(box);
            block.Children.Add(label);
            return block;
        }

        static Button CellButton(FrameworkElement content, string tip)
        {
            Button b = new Button();
            b.Style = (Style)Application.Current.Resources["BarButton"];
            b.Padding = new Thickness(0);
            b.Margin = new Thickness(2);
            b.Content = content;
            b.ToolTip = tip;
            b.Focusable = false;
            return b;
        }

        static FrameworkElement Picture(LaunchEntry en, double size)
        {
            Grid picture = new Grid();
            picture.Width = size;
            picture.Height = size;
            if (en.Icon != null)
            {
                Image img = new Image();
                img.Source = en.Icon;
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                picture.Children.Add(img);
            }
            else
            {
                TextBlock glyph = new TextBlock();
                glyph.Style = (Style)Application.Current.Resources["GlyphText"];
                glyph.FontSize = size * 0.7;
                glyph.Text = en.Glyph.Length > 0 ? en.Glyph : "\uE71D";
                picture.Children.Add(glyph);
            }
            return picture;
        }

        /// <summary>Lahti tehtud kategooria: tagasinupp ja kõik selle rakendused.</summary>
        void AddCategoryPage(string category, List<LaunchEntry> group)
        {
            StackPanel head = new StackPanel();
            head.Orientation = Orientation.Horizontal;
            head.Margin = new Thickness(2, 4, 0, 4);

            System.Windows.Shapes.Path arrow = new System.Windows.Shapes.Path();
            arrow.Data = Geometry.Parse("M 7,1 L 2,6 L 7,11");
            arrow.Width = 9;
            arrow.Height = 12;
            arrow.StrokeThickness = 1.6;
            arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Fg");
            Button back = CellButton(arrow, Lang.T("Back (Esc)", "Tagasi (Esc)", "Назад (Esc)"));
            back.Padding = new Thickness(8, 6, 8, 6);
            back.Click += delegate { OpenCategory(null); };
            head.Children.Add(back);

            TextBlock title = new TextBlock();
            title.Text = AppIndex.Title(category);
            title.FontSize = 14;
            title.FontWeight = FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            title.Margin = new Thickness(6, 0, 0, 0);
            title.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            head.Children.Add(title);
            homePanel.Children.Add(head);

            WrapPanel wrap = new WrapPanel();
            foreach (LaunchEntry en in group) wrap.Children.Add(Tile(en));
            homePanel.Children.Add(wrap);
        }

        void AddGroup(string title, List<LaunchEntry> entries)
        {
            if (entries.Count == 0) return;
            TextBlock header = new TextBlock();
            header.Text = title;
            header.FontSize = 12;
            header.FontWeight = FontWeights.SemiBold;
            header.Opacity = 0.65;
            header.Margin = new Thickness(8, 8, 0, 4);
            header.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            homePanel.Children.Add(header);

            WrapPanel wrap = new WrapPanel();
            foreach (LaunchEntry en in entries) wrap.Children.Add(Tile(en));
            homePanel.Children.Add(wrap);
        }

        Button Tile(LaunchEntry en)
        {
            double size = Math.Max(24, ConfigStore.Current.Ui.LauncherIconSize);

            FrameworkElement picture = Picture(en, size);

            TextBlock name = new TextBlock();
            name.Text = en.Name;
            name.FontSize = 11;
            name.TextAlignment = TextAlignment.Center;
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.MaxWidth = 86;
            name.TextWrapping = TextWrapping.Wrap;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.LineHeight = 14;
            name.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            name.Height = 28;
            name.Margin = new Thickness(0, 6, 0, 0);
            name.SetResourceReference(TextBlock.ForegroundProperty, "Fg");

            StackPanel content = new StackPanel();
            content.Width = 86;
            content.Children.Add(picture);
            content.Children.Add(name);

            Button b = new Button();
            b.Style = (Style)Application.Current.Resources["BarButton"];
            b.Padding = new Thickness(4, 8, 4, 4);
            b.Margin = new Thickness(2);
            b.Content = content;
            b.ToolTip = en.Name;
            b.Focusable = false;
            b.Click += delegate { RunEntry(en); };
            b.PreviewMouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                ShowEntryMenu(en, b);
                e.Handled = true;
            };
            return b;
        }

        void ShowEntryMenu(LaunchEntry en, UIElement target)
        {
            if (en.PinId == null) return;
            List<string> home = ConfigStore.Current.HomePins;
            bool pinned = home.Contains(en.PinId, StringComparer.OrdinalIgnoreCase);

            ContextMenu cm = new ContextMenu();
            cm.Items.Add(Shell.MenuEntry(pinned ? Lang.T("Unpin from menu", "Eemalda menüüst", "Открепить из меню") : Lang.T("Pin to menu", "Kinnita menüüsse", "Закрепить в меню"), delegate
            {
                if (pinned) home.RemoveAll(delegate(string p) { return string.Equals(p, en.PinId, StringComparison.OrdinalIgnoreCase); });
                else home.Add(en.PinId);
                ConfigStore.Save();
                Refresh();
            }));
            if (en.Path != null) cm.Items.Add(Shell.MenuEntry(Lang.T("Pin to dock", "Kinnita dokki", "Закрепить в доке"), delegate { Shell.PinToDock(en.Path); }));
            cm.PlacementTarget = target;
            cm.IsOpen = true;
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
                e.Sub = Lang.T("Enter copies the result", "Enter kopeerib tulemuse", "Enter копирует результат");
                e.Glyph = "\uE8EF";
                e.Run = delegate { Clipboard.SetText(text); };
                e.CopyOnly = true;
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
            bool home = q.Length == 0 && tab == TabKind.Home;
            List<LaunchEntry> list;
            if (q.Length > 0) list = Search(q);
            else if (home) list = new List<LaunchEntry>();
            else if (tab == TabKind.Apps) list = apps ?? new List<LaunchEntry>();
            else if (tab == TabKind.Settings) list = settingsList;
            else list = actionList;

            resultList.ItemsSource = list;
            if (list.Count > 0) resultList.SelectedIndex = 0;
            resultList.Visibility = Vis(!home);

            int homeCount = home ? BuildHome() : 0;
            homeView.Visibility = Vis(home && homeCount > 0);

            bool loading = apps == null && (home || tab == TabKind.Apps);
            bool showEmpty = q.Length == 0 && (home ? homeCount == 0 : list.Count == 0 && tab == TabKind.Apps);
            emptyPanel.Visibility = Vis(showEmpty);
            emptyTitle.Text = loading ? Lang.T("Loading apps…", "Laen rakendusi…", "Загрузка приложений…") : Lang.T("No apps found", "Rakendusi ei leitud", "Приложения не найдены");
            emptyHint.Text = "";
            browseBtn.Visibility = Visibility.Collapsed;
            placeholder.Visibility = Vis(searchBox.Text.Length == 0);
        }

        // ---------- Sündmused ----------

        void SetTab(RadioButton rb)
        {
            if (!ready || rb.IsChecked != true) return;
            openCategory = null;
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
                if (e.Key != Key.Escape) return;
                // Lahti tehtud kategooriast viib Esc enne tagasi plokkide juurde
                if (openCategory != null && tab == TabKind.Home && searchBox.Text.Length == 0) OpenCategory(null);
                else HideMenu();
                e.Handled = true;
            };

            searchBox.TextChanged += delegate { Refresh(); };
            searchBox.PreviewKeyDown += OnSearchKey;

            tabHome.Click += delegate { if (openCategory != null) OpenCategory(null); };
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
                Shell.LeaveGame(IntPtr.Zero);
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
            if (!en.CopyOnly) Shell.LeaveGame(IntPtr.Zero);
            HideMenu();
            if (en.PinId != null)
            {
                int n;
                ConfigStore.Current.Launches.TryGetValue(en.PinId, out n);
                ConfigStore.Current.Launches[en.PinId] = n + 1;
                ConfigStore.Save();
                homeKey = null;
            }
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
            if (en == null || en.PinId == null) return;
            ShowEntryMenu(en, resultList);
            e.Handled = true;
        }
    }
}
