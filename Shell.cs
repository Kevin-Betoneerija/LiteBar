using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace LiteBar
{
    /// <summary>Hoiab dokki, tööriistariba, menüü ja seaded koos ning rakendab muudatused.</summary>
    internal static class Shell
    {
        public static DockUi Dock;
        public static ToolbarUi Toolbar;
        public static LauncherUi Launcher;
        static SettingsUi settings;

        static DispatcherTimer ticker;
        static DispatcherTimer hideTimer;
        static bool suppressed;
        static DispatcherTimer debounce;

        public static void Start()
        {
            ApplyTheme();
            ShellHelper.HideSystemTaskbar();

            Toolbar = new ToolbarUi();
            Dock = new DockUi();
            Launcher = new LauncherUi();
            Toolbar.Win.Show();
            Dock.Win.Show();
            Launcher.Prepare();
            WinKey.Tapped = ToggleLauncherByKey;

            TrayHost.Changed = TrayPopup.Refresh;
            TrayHost.Anchor = Toolbar.TrayButtonRect;
            ApplyAll();
            ShellHelper.EnsureHidden();

            ticker = new DispatcherTimer();
            ticker.Interval = TimeSpan.FromMilliseconds(500);
            ticker.Tick += delegate { if (!suppressed) { Dock.Tick(); Toolbar.Tick(); } };   // mängu ajal ei tee midagi
            ticker.Start();
            PreparePanels();

            // Peidab Windowsi enda riba pidevalt ja peidab dokki/riba täisekraanirakenduste ajaks
            hideTimer = new DispatcherTimer();
            hideTimer.Interval = TimeSpan.FromMilliseconds(200);
            hideTimer.Tick += delegate { ShellHelper.EnsureHidden(); RememberActiveApp(); UpdateFullscreen(); TrayPopup.CheckFocus(); ControlCenter.CheckFocus(); Notifications.CheckFocus(); };
            hideTimer.Start();

            debounce = new DispatcherTimer();
            debounce.Interval = TimeSpan.FromMilliseconds(150);
            debounce.Tick += delegate { debounce.Stop(); ApplyAll(); };
        }

        /// <summary>Loob paneelide aknad vabal hetkel ette, et need avaneksid juba esimesel klikil kiiresti.</summary>
        static void PreparePanels()
        {
            DispatcherTimer t = new DispatcherTimer(DispatcherPriority.ApplicationIdle);
            t.Interval = TimeSpan.FromSeconds(3);
            t.Tick += delegate
            {
                t.Stop();
                try
                {
                    ControlCenter.Prepare();
                    Notifications.Prepare();
                    TrayPopup.Prepare();
                }
                catch (Exception ex) { Program.Log(ex); }
            };
            t.Start();
        }

        public static void Cleanup()
        {
            if (ticker != null) ticker.Stop();
            if (hideTimer != null) hideTimer.Stop();
            if (Dock != null) Dock.AppBar.Remove();
            if (Toolbar != null) Toolbar.AppBar.Remove();
            ShellHelper.RestoreSystemTaskbar();
            TrayHost.Stop();   // ikoonid tagasi Windowsi ribale
        }

        public static void Exit() { Application.Current.Shutdown(); }

        /// <summary>Halb hetk uuendamiseks: täisekraan ees või menüü/seaded lahti.</summary>
        public static bool IsBusy
        {
            get
            {
                return suppressed || settings != null || (Launcher != null && Launcher.Win.IsVisible) || TrayPopup.IsOpen || ControlCenter.IsOpen || Notifications.IsOpen
                    || IsFullscreenForeground();
            }
        }

        /// <summary>Seadete aken kutsub seda sliderite liigutamisel: ootab hetke ja rakendab kõik korraga.</summary>
        public static void RequestApply()
        {
            if (debounce == null) return;
            debounce.Stop();
            debounce.Start();
        }

        public static void ApplyAll()
        {
            ApplyTheme();
            AutoStart.Apply(ConfigStore.Current.Ui.StartWithWindows);
            Dock.ApplyLayout();
            Toolbar.ApplyLayout();
            Launcher.ApplyLayout();
            ApplyPositions();
            TrayHost.SetEnabled(ConfigStore.Current.Ui.ToolbarEnabled && ConfigStore.Current.Ui.ShowTray);
            Launcher.RegisterHotkey();
            WinKey.SetEnabled(ConfigStore.Current.Ui.WinKeyOpensMenu);
            Dock.Tick();
            Toolbar.Tick();
        }

        // ---------- Teema ----------

        public static SolidColorBrush MakeBrush(string text, string fallback)
        {
            Color c;
            try { c = (Color)ColorConverter.ConvertFromString(text); }
            catch { c = (Color)ColorConverter.ConvertFromString(fallback); }
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        static int DockPillHeight(UiSettings ui) { return ui.DockIconSize + 14 + 2 * ui.DockPadding; }

        public static void ApplyTheme()
        {
            UiSettings ui = ConfigStore.Current.Ui;
            ResourceDictionary r = Application.Current.Resources;

            r["DockBg"] = MakeBrush(ui.DockColor, "#D9161B26");
            r["ToolbarBg"] = MakeBrush(ui.ToolbarColor, "#D9161B26");
            r["LauncherBg"] = MakeBrush(ui.LauncherColor, "#F2121722");
            r["Fg"] = MakeBrush(ui.TextColor, "#FFFFFFFF");
            r["Accent"] = MakeBrush(ui.AccentColor, "#FF4DD6B0");
            r["Line"] = MakeBrush(ui.BorderColor, "#22FFFFFF");

            r["DockIconSize"] = (double)ui.DockIconSize;
            r["DockRadius"] = new CornerRadius(ui.DockRadius);
            r["DockPadding"] = new Thickness(ui.DockPadding, 0, ui.DockPadding, 0);
            r["DockItemMargin"] = new Thickness(ui.DockSpacing / 2.0, 0, ui.DockSpacing / 2.0, 0);
            r["DockPillMargin"] = new Thickness(ui.DockMargin);
            r["DockPillHeight"] = (double)DockPillHeight(ui);

            r["ToolbarHeight"] = (double)ui.ToolbarHeight;
            r["ToolbarRadius"] = new CornerRadius(ui.ToolbarRadius);
            r["ToolbarMarginT"] = new Thickness(ui.ToolbarMargin);
            r["ToolbarFont"] = (double)ui.ToolbarFontSize;
            r["ToolbarIcon"] = (double)ui.ToolbarIconSize;

            r["LauncherRadius"] = new CornerRadius(ui.LauncherRadius);
            r["LauncherIconSize"] = (double)ui.LauncherIconSize;
        }

        // ---------- Asukohad ----------

        static int Px(Window w, double dip)
        {
            double scale = 1.0;
            PresentationSource src = PresentationSource.FromVisual(w);
            if (src != null && src.CompositionTarget != null) scale = src.CompositionTarget.TransformToDevice.M22;
            return (int)Math.Ceiling(dip * scale);
        }

        static void ApplyPositions()
        {
            UiSettings ui = ConfigStore.Current.Ui;
            // Eemalda mõlemad, et järjekord oleks alati sama (tööriistariba väljaspool, dokk sees)
            Dock.AppBar.Remove();
            Toolbar.AppBar.Remove();

            // Kui dokk ja riba on samal serval (riba pole kogu laiuses), reserveerib ruumi ainult üks neist,
            // muidu võib Windows need üksteise otsa lükata.
            bool sameEdge = ui.ToolbarEnabled && ui.DockEnabled && ui.ToolbarPosition == ui.DockPosition;
            bool shared = sameEdge && !ui.ToolbarFullWidth && ui.DockReserve;

            int tbPx = 0;
            if (ui.ToolbarEnabled)
            {
                if (!Toolbar.Win.IsVisible) Toolbar.Win.Show();
                tbPx = Px(Toolbar.Win, ui.ToolbarHeight + 2 * ui.ToolbarMargin);
                Toolbar.AppBar.Place(Toolbar.Hwnd, ui.ToolbarPosition == "Top", tbPx, !shared, 0);
            }
            else if (Toolbar.Win.IsVisible) Toolbar.Win.Hide();

            if (ui.DockEnabled)
            {
                if (!Dock.Win.IsVisible) Dock.Win.Show();
                int dpx = Px(Dock.Win, DockPillHeight(ui) + 2 * ui.DockMargin);
                if (shared) dpx = Math.Max(dpx, tbPx);
                int offset = sameEdge && ui.ToolbarFullWidth ? tbPx : 0;
                Dock.AppBar.Place(Dock.Hwnd, ui.DockPosition == "Top", dpx, ui.DockReserve, offset);
            }
            else if (Dock.Win.IsVisible) Dock.Win.Hide();
        }

        // ---------- Täisekraan ----------

        // Windowsi enda osad (töölaud, Start, otsing, teavitused): need ei tohi dokki ega riba kunagi peita
        static readonly string[] SystemExes = new string[] {
            "explorer.exe", "shellexperiencehost.exe", "startmenuexperiencehost.exe", "searchhost.exe",
            "searchapp.exe", "textinputhost.exe", "shellhost.exe", "lockapp.exe" };

        static readonly uint OwnPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        static bool IsOwnWindow(IntPtr h)
        {
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            return pid == OwnPid;
        }

        static IntPtr lastApp;

        /// <summary>Jätab meelde viimase aktiivse rakenduse akna. Klõps dokil viib fookuse dokile,
        /// seega ilma selleta ei saaks teada, kas rakendus oli ees ja tuleb alla viia.</summary>
        public static void RememberActiveApp()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return;
            if (IsOwnWindow(fg) && (settings == null || fg != new System.Windows.Interop.WindowInteropHelper(settings.Win).Handle)) return;
            lastApp = fg;
        }

        public static IntPtr ActiveApp
        {
            get { RememberActiveApp(); return lastApp; }
        }

        /// <summary>Tõene ainult siis, kui ees on päris täisekraanirakendus (mäng, video) või nimekirjas olev rakendus.</summary>
        static bool IsFullscreenForeground() { return IsFullscreen(Native.GetForegroundWindow()); }

        /// <summary>
        /// Kui taga on täisekraanis mäng, viib selle alla, et LiteBarist avatav aken ei jääks selle taha
        /// (muidu tundub, et ikoon ei tööta). Lubab ka avataval programmil end ette tuua.
        /// </summary>
        public static void LeaveGame(IntPtr opening)
        {
            Native.AllowSetForegroundWindow(-1);
            IntPtr game = ActiveApp;
            if (game != IntPtr.Zero && game != opening && IsFullscreen(game)) Native.ShowWindowAsync(game, 6);   // minimeeri
        }

        static bool IsFullscreen(IntPtr fg)
        {
            UiSettings ui = ConfigStore.Current.Ui;
            if (fg == IntPtr.Zero || !Native.IsWindowVisible(fg) || Native.IsIconic(fg)) return false;
            if (IsOwnWindow(fg)) return false;

            System.Text.StringBuilder cls = new System.Text.StringBuilder(64);
            Native.GetClassName(fg, cls, cls.Capacity);
            string cn = cls.ToString();
            if (cn == "Progman" || cn == "WorkerW" || cn == "Shell_TrayWnd" || cn == "Shell_SecondaryTrayWnd") return false;

            string exe = WindowTracker.ExeOfWindow(fg);
            string file = exe == null ? "" : System.IO.Path.GetFileName(exe);

            // 1) Kasutaja nimekirjas olev rakendus: peida alati, kui see on aktiivne
            if (!string.IsNullOrEmpty(ui.HideForApps))
            {
                foreach (string part in ui.HideForApps.Split(new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                    if (string.Equals(part.Trim(), file, StringComparison.OrdinalIgnoreCase)) return true;
            }

            // 2) Windowsi enda osad ei ole kunagi täisekraanirakendused
            foreach (string s in SystemExes)
                if (string.Equals(s, file, StringComparison.OrdinalIgnoreCase)) return false;

            // 3) Eksklusiivses täisekraanis mäng (Direct3D)
            int state;
            if (fg == Native.GetForegroundWindow() && Native.SHQueryUserNotificationState(out state) == 0 && state == 3) return true;

            // 4) Ääristeta täisekraan: aken katab kogu peamise ekraani ja tal pole tiitliriba.
            //    Nähtamatud ja läbiklõpsatavad kihid (overlay'd) ei loe.
            int ex = Native.GetWindowLong(fg, -20);
            if ((ex & (0x20 | 0x80 | 0x08000000)) != 0) return false;   // TRANSPARENT, TOOLWINDOW, NOACTIVATE
            int cloaked;
            if (Native.DwmGetWindowAttribute(fg, 14, out cloaked, 4) == 0 && cloaked != 0) return false;

            Native.RECT r;
            if (!Native.GetWindowRect(fg, out r)) return false;
            int sw = Native.GetSystemMetrics(0), sh = Native.GetSystemMetrics(1);
            if (!(r.Left <= 2 && r.Top <= 2 && r.Right >= sw - 2 && r.Bottom >= sh - 2)) return false;

            int style = Native.GetWindowLong(fg, -16);
            if ((style & 0x00C00000) == 0x00C00000) return false;                    // tiitliribaga tavaline aken
            if (Native.IsZoomed(fg) && (style & 0x00040000) != 0) return false;      // maksimeeritud tavaline aken
            return true;
        }

        static int fullscreenHits;
        static bool wasSuppressed;
        static IntPtr lastForeground;

        static void UpdateFullscreen()
        {
            if (Dock == null || Toolbar == null) return;
            UiSettings ui = ConfigStore.Current.Ui;
            bool raw = ui.HideInFullscreen && IsFullscreenForeground();
            // Peida alles siis, kui täisekraan on püsinud ~0,6 s (hetkelised aknavahetused ei loe)
            fullscreenHits = raw ? Math.Min(fullscreenHits + 1, 3) : 0;
            bool fs = fullscreenHits >= 3;

            if (fs != suppressed)
            {
                suppressed = fs;
                if (fs)
                {
                    wasSuppressed = true;
                    LogHide();
                    TrayPopup.Hide();
                    ControlCenter.Hide();
                    Notifications.Hide();
                    if (ui.ToolbarEnabled) Native.ShowWindow(Toolbar.Hwnd, 0);   // SW_HIDE
                    if (ui.DockEnabled) Native.ShowWindow(Dock.Hwnd, 0);
                }
            }

            IntPtr fg = Native.GetForegroundWindow();
            bool changed = fg != lastForeground;
            lastForeground = fg;
            if (suppressed) return;
            if (wasSuppressed) { wasSuppressed = false; Dock.Tick(); Toolbar.Tick(); }   // kohe värske kell ja ikoonid

            // Kui klõps või aknavahetus viis doki/riba teiste alla või peitu, too kohe tagasi
            bool raise = !raw && changed && fg != IntPtr.Zero && !IsOwnWindow(fg);
            if (ui.ToolbarEnabled) KeepVisible(Toolbar.Hwnd, raise);
            if (ui.DockEnabled) KeepVisible(Dock.Hwnd, raise);
        }

        static void KeepVisible(IntPtr h, bool raise)
        {
            bool lost = !Native.IsWindowVisible(h) || Native.IsIconic(h);
            if (lost) Native.ShowWindow(h, 4);   // SW_SHOWNOACTIVATE (taastab ka minimeeritud akna)
            // HWND_TOPMOST, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE
            if (lost || raise) Native.SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x13);
        }

        /// <summary>Kirjutab faili %AppData%\LiteBar\hide.log, mis akna pärast dokk ja riba peideti.</summary>
        static void LogHide()
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                System.Text.StringBuilder cls = new System.Text.StringBuilder(64);
                Native.GetClassName(fg, cls, cls.Capacity);
                int state;
                Native.SHQueryUserNotificationState(out state);
                Native.RECT r;
                Native.GetWindowRect(fg, out r);

                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteBar");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "hide.log");
                if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 65536) System.IO.File.Delete(path);
                System.IO.File.AppendAllText(path, DateTime.Now + " exe=" + WindowTracker.ExeOfWindow(fg) + " class=" + cls
                    + " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom
                    + " style=" + Native.GetWindowLong(fg, -16).ToString("X8") + " state=" + state + "\r\n");
            }
            catch { }
        }

        /// <summary>Sisselogimisel võib Explorer veel käivituda: paiguta dokk ja riba mõne aja pärast uuesti.</summary>
        public static void ReapplyAfterLogon()
        {
            foreach (int seconds in new int[] { 6, 20 })
            {
                DispatcherTimer t = new DispatcherTimer();
                t.Interval = TimeSpan.FromSeconds(seconds);
                DispatcherTimer self = t;
                t.Tick += delegate { self.Stop(); ApplyAll(); };
                t.Start();
            }
        }

        // ---------- Toimingud ----------

        public static void ToggleLauncher()
        {
            if (Launcher == null) return;
            if (Launcher.Win.IsVisible) { Launcher.HideMenu(); return; }
            // Kui menüü sulgus just klõpsu tõttu (kaotas fookuse), ära ava seda kohe uuesti
            if ((DateTime.UtcNow - Launcher.HiddenAt).TotalMilliseconds < 250) return;
            Launcher.ShowMenu();
        }

        /// <summary>Windowsi klahv: avab või sulgeb menüü ja annab sellele klaviatuuri.</summary>
        static void ToggleLauncherByKey()
        {
            if (Launcher == null) return;
            if (Launcher.Win.IsVisible) { Launcher.HideMenu(); return; }
            WinKey.Mask();   // viimane sisend tuli LiteBarilt, nii lubab Windows akna ette tuua
            Launcher.ShowMenu();
        }

        public static void OpenSettings()
        {
            LeaveGame(IntPtr.Zero);
            if (settings != null) { settings.Win.Activate(); return; }
            settings = new SettingsUi();
            settings.Win.Closed += delegate { settings = null; };
            settings.Win.Show();
        }

        public static void PinToDock(string path) { if (Dock != null) Dock.AddPinned(path); }

        public static ContextMenu ShowMainMenu(FrameworkElement target)
        {
            ContextMenu cm = new ContextMenu();
            cm.Items.Add(MenuEntry(Lang.T("Open menu", "Ava menüü", "Открыть меню"), ToggleLauncher));
            cm.Items.Add(MenuEntry(Lang.T("Settings", "Seaded", "Настройки"), OpenSettings));
            cm.Items.Add(MenuEntry(Lang.T("Windows settings", "Windowsi seaded", "Параметры Windows"), OpenWindowsSettings));
            cm.Items.Add(MenuEntry(Lang.T("Check for updates (", "Kontrolli uuendusi (", "Проверить обновления (") + Updater.CurrentVersion + ")", delegate { Updater.Check(true); }));
            cm.Items.Add(new Separator());
            cm.Items.Add(MenuEntry(Lang.T("Exit LiteBar", "Välju LiteBarist", "Выйти из LiteBar"), Exit));
            cm.PlacementTarget = target;
            cm.IsOpen = true;
            return cm;
        }

        static void OpenWindowsSettings()
        {
            ControlCenter.Hide();
            LeaveGame(IntPtr.Zero);
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:") { UseShellExecute = true }); } catch { }
        }

        public static MenuItem MenuEntry(string header, Action action)
        {
            MenuItem m = new MenuItem();
            m.Header = header;
            m.Click += delegate { action(); };
            return m;
        }
    }
}
