using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;
using Microsoft.Win32;

namespace LiteBar
{
    internal sealed class Toast
    {
        public long Id, Arrived;          // Arrived: Windowsi FILETIME
        public string AppId, Title, Body;
    }

    /// <summary>
    /// Windowsi teavituste andmebaas (sealt näitab neid ka Windows ise). LiteBar ainult loeb seda,
    /// midagi ei muudeta ega saadeta kuhugi.
    /// </summary>
    internal static class ToastStore
    {
        [DllImport("winsqlite3.dll")] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_close(IntPtr db);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_step(IntPtr statement);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_finalize(IntPtr statement);
        [DllImport("winsqlite3.dll")] static extern long sqlite3_column_int64(IntPtr statement, int column);
        [DllImport("winsqlite3.dll")] static extern IntPtr sqlite3_column_blob(IntPtr statement, int column);
        [DllImport("winsqlite3.dll")] static extern int sqlite3_column_bytes(IntPtr statement, int column);

        const string Query = "SELECT n.Id, h.PrimaryId, n.Payload, n.ArrivalTime, n.ExpiryTime FROM Notification n "
            + "JOIN NotificationHandler h ON h.RecordId = n.HandlerId WHERE n.Type = 'toast' ORDER BY n.ArrivalTime DESC LIMIT 100";

        static bool logged;

        static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }

        static string Text(IntPtr statement, int column)
        {
            IntPtr p = sqlite3_column_blob(statement, column);
            int length = sqlite3_column_bytes(statement, column);
            if (p == IntPtr.Zero || length <= 0) return "";
            byte[] bytes = new byte[length];
            Marshal.Copy(p, bytes, 0, length);
            return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        }

        /// <summary>Uuemad enne. null = andmebaasi ei saanud lugeda.</summary>
        public static List<Toast> Read(long after)
        {
            IntPtr db = IntPtr.Zero, statement = IntPtr.Zero;
            try
            {
                string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Microsoft\Windows\Notifications\wpndatabase.db");
                if (!File.Exists(file)) return null;
                int rc = sqlite3_open_v2(Utf8(file), out db, 1, IntPtr.Zero);   // 1 = ainult lugemine
                if (rc != 0) return Fail("open " + rc);
                sqlite3_busy_timeout(db, 200);
                rc = sqlite3_prepare_v2(db, Utf8(Query), -1, out statement, IntPtr.Zero);
                if (rc != 0) return Fail("prepare " + rc);

                List<Toast> list = new List<Toast>();
                long now = DateTime.UtcNow.ToFileTimeUtc();
                while ((rc = sqlite3_step(statement)) == 100)
                {
                    Toast t = new Toast();
                    t.Id = sqlite3_column_int64(statement, 0);
                    t.AppId = Text(statement, 1);
                    t.Arrived = sqlite3_column_int64(statement, 3);
                    long expires = sqlite3_column_int64(statement, 4);
                    if (t.Arrived <= after || (expires > 0 && expires < now)) continue;
                    if (Parse(Text(statement, 2), t)) list.Add(t);
                }
                if (rc != 101) return Fail("step " + rc);
                return list;
            }
            catch (Exception ex)
            {
                if (!logged) { logged = true; Program.Log(ex); }
                return null;
            }
            finally
            {
                if (statement != IntPtr.Zero) sqlite3_finalize(statement);
                if (db != IntPtr.Zero) sqlite3_close(db);
            }
        }

        static List<Toast> Fail(string what)
        {
            if (!logged) { logged = true; Program.Log(new Exception(Lang.T("Notification database: ", "Teavituste andmebaas: ", "База уведомлений: ") + what)); }
            return null;
        }

        /// <summary>Teavituse XML: esimene tekst on pealkiri, ülejäänud sisu.</summary>
        static bool Parse(string xml, Toast t)
        {
            try
            {
                XmlDocument doc = new XmlDocument();
                doc.XmlResolver = null;
                doc.LoadXml(xml);
                StringBuilder body = new StringBuilder();
                foreach (XmlNode node in doc.SelectNodes("/toast/visual/binding//text"))
                {
                    string value = node.InnerText.Trim();
                    if (value.Length == 0 || value.StartsWith("ms-resource:")) continue;
                    if (t.Title == null) t.Title = value;
                    else
                    {
                        if (body.Length > 0) body.Append('\n');
                        body.Append(value);
                    }
                }
                t.Body = body.ToString();
                return t.Title != null;
            }
            catch { return false; }
        }
    }

    /// <summary>Rakenduse nimi teavituse juures.</summary>
    internal static class AppNames
    {
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr result);
            [PreserveSig] int GetParent(out IShellItem parent);
            [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        static readonly Dictionary<string, string> names = new Dictionary<string, string>();

        public static string Get(string appId)
        {
            string name;
            if (names.TryGetValue(appId, out name)) return name;
            name = FromShell(appId) ?? FromRegistry(appId) ?? Guess(appId);
            names[appId] = name;
            return name;
        }

        static string FromShell(string appId)
        {
            try
            {
                Guid iid = typeof(IShellItem).GUID;
                IShellItem item;
                if (SHCreateItemFromParsingName("shell:AppsFolder\\" + appId, IntPtr.Zero, ref iid, out item) != 0 || item == null) return null;
                IntPtr p;
                if (item.GetDisplayName(0, out p) != 0 || p == IntPtr.Zero) return null;
                string name = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
                Marshal.ReleaseComObject(item);
                return string.IsNullOrEmpty(name) ? null : name;
            }
            catch { return null; }
        }

        static string FromRegistry(string appId)
        {
            foreach (RegistryKey root in new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try
                {
                    using (RegistryKey k = root.OpenSubKey(@"Software\Classes\AppUserModelId\" + appId))
                    {
                        string name = k == null ? null : k.GetValue("DisplayName") as string;
                        if (!string.IsNullOrEmpty(name) && !name.StartsWith("@")) return name;
                    }
                }
                catch { }
            }
            return null;
        }

        /// <summary>Näiteks „Windows.SystemToast.SecurityAndMaintenance“ → „SecurityAndMaintenance“.</summary>
        static string Guess(string appId)
        {
            string s = appId;
            int bang = s.IndexOf('!');
            if (bang > 0) s = s.Substring(0, bang);
            int under = s.IndexOf('_');
            if (under > 0) s = s.Substring(0, under);
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && dot < s.Length - 1) s = s.Substring(dot + 1);
            return s;
        }
    }

    /// <summary>Kellukese hüpikaken: ainult teavitused, ilma kalendrita.</summary>
    internal static class Notifications
    {
        static Window win;
        static FrameworkElement anchor;
        static bool hadFocus;
        static DispatcherTimer timer;
        static StackPanel items;
        static TextBlock emptyText;
        static Button clearButton, windowsButton;
        static string shown;
        static long newest;

        /// <summary>Kas hiir on kellukesel, mis selle akna avab ja sulgeb.</summary>
        public static Func<bool> OverOpener = delegate { return false; };

        public static bool IsOpen { get { return win != null && win.IsVisible; } }

        public static void Toggle(FrameworkElement bar)
        {
            if (IsOpen) { Hide(); return; }
            anchor = bar;
            if (win == null) Create();
            hadFocus = false;
            shown = null;
            Refresh();
            win.Left = -10000;
            win.Top = -10000;
            win.Show();
            Flyout.PlaceRight(win, anchor);
            win.Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(win).Handle);
            timer.Start();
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

        static void Create()
        {
            win = (Window)XamlLoader.Load("Notifications.xaml");
            items = (StackPanel)win.FindName("Items");
            emptyText = (TextBlock)win.FindName("EmptyText");
            clearButton = (Button)win.FindName("ClearButton");
            windowsButton = (Button)win.FindName("WindowsButton");

            win.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(win).Handle;
                Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x80);   // TOOLWINDOW
            };
            // Klõps kellukesel: akna sulgeb nupp ise (muidu avaneks see kohe uuesti)
            win.Deactivated += delegate { if (!OverOpener()) Hide(); };
            win.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            };
            // Kõrgus muutub teavituste arvuga: hoia aken riba küljes
            win.SizeChanged += delegate { if (win.IsVisible) Flyout.PlaceRight(win, anchor); };

            clearButton.Click += delegate
            {
                // Peidab senised teavitused LiteBaris; Windowsi andmeid ei muudeta
                ConfigStore.Current.NotificationsCleared = newest;
                ConfigStore.Save();
                shown = null;
                Refresh();
            };
            windowsButton.Click += delegate { Hide(); ShellHelper.WinCombo(0x4E); };

            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(2);
            timer.Tick += delegate { Refresh(); };
        }

        static void Refresh()
        {
            List<Toast> list = ToastStore.Read(ConfigStore.Current.NotificationsCleared);
            StringBuilder key = new StringBuilder(list == null ? "x" : DateTime.Today.DayOfYear.ToString());
            if (list != null) foreach (Toast t in list) key.Append(',').Append(t.Id).Append(':').Append(t.Arrived);
            if (key.ToString() == shown) return;   // muutusi pole: ära keri nimekirja tagasi
            shown = key.ToString();

            items.Children.Clear();
            bool any = list != null && list.Count > 0;
            if (any)
            {
                newest = list[0].Arrived;
                foreach (Toast t in list) items.Children.Add(Card(t));
            }
            clearButton.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            emptyText.Text = list == null ? Lang.T("Could not read notifications", "Teavitusi ei saanud lugeda", "Не удалось прочитать уведомления") : Lang.T("No notifications", "Teavitusi pole", "Нет уведомлений");
            emptyText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            windowsButton.Visibility = list == null ? Visibility.Visible : Visibility.Collapsed;
        }

        static TextBlock Line(string text, double size, double opacity)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontSize = size;
            t.Opacity = opacity;
            t.Foreground = Brushes.White;
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            return t;
        }

        static string When(long arrived)
        {
            try
            {
                DateTime time = DateTime.FromFileTime(arrived);
                if (time.Date == DateTime.Today) return time.ToString("HH:mm");
                if (time.Date == DateTime.Today.AddDays(-1)) return Lang.T("yesterday ", "eile ", "вчера ") + time.ToString("HH:mm");
                return time.ToString(Lang.T("MMM d, HH:mm", "dd.MM HH:mm", "d MMM, HH:mm"), Lang.Culture);
            }
            catch { return ""; }
        }

        static Button Card(Toast t)
        {
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            ImageSource icon = IconCache.Get("shell:AppsFolder\\" + t.AppId);
            if (icon != null)
            {
                Image image = new Image();
                image.Source = icon;
                image.Width = image.Height = 14;
                image.Margin = new Thickness(0, 0, 6, 0);
                head.Children.Add(image);
            }
            TextBlock app = Line(AppNames.Get(t.AppId), 11, 0.6);
            app.TextWrapping = TextWrapping.NoWrap;
            Grid.SetColumn(app, 1);
            head.Children.Add(app);
            TextBlock time = Line(When(t.Arrived), 11, 0.6);
            time.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(time, 2);
            head.Children.Add(time);

            StackPanel content = new StackPanel();
            content.Children.Add(head);
            TextBlock title = Line(t.Title, 12, 0.95);
            title.FontWeight = FontWeights.SemiBold;
            title.MaxHeight = 34;
            title.Margin = new Thickness(0, 4, 0, 0);
            content.Children.Add(title);
            if (t.Body.Length > 0)
            {
                TextBlock body = Line(t.Body, 12, 0.75);
                body.MaxHeight = 50;
                body.Margin = new Thickness(0, 2, 0, 0);
                content.Children.Add(body);
            }

            Button card = new Button();
            card.Style = (Style)win.FindResource("Card");
            card.Content = content;
            string appId = t.AppId;
            card.Click += delegate
            {
                Hide();
                Shell.LeaveGame(IntPtr.Zero);
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"shell:AppsFolder\\" + appId + "\"") { UseShellExecute = true }); } catch { }
            };
            return card;
        }
    }
}
