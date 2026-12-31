using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace LiteBar
{
    /// <summary>Märgib seade, mis ilmub seadete aknas automaatselt.</summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class SettingAttribute : Attribute
    {
        public string Group;
        public string Label;
        public double Min;
        public double Max;
        public string[] Options;
        public string[] Labels;
        public bool Color;
        public bool File;
        public SettingAttribute(string group, string label) { Group = group; Label = label; }
    }

    public class UiSettings
    {
        // ---------------- Üldine ----------------
        [Setting("General|Üldine|Общие", "Language / Keel / Язык", Options = new string[] { "en", "et", "ru" }, Labels = new string[] { "English", "Eesti", "Русский" })] public string Language { get; set; }
        [Setting("General|Üldine|Общие", "Start with Windows|Käivita Windowsiga kaasa|Запускать вместе с Windows")] public bool StartWithWindows { get; set; }
        [Setting("General|Üldine|Общие", "Update automatically|Uuenda automaatselt|Обновлять автоматически")] public bool AutoUpdate { get; set; }
        [Setting("General|Üldine|Общие", "Hide dock and bar in fullscreen apps (games, video)|Peida dokk ja riba täisekraanirakendustes (mängud, video)|Скрывать док и панель в полноэкранных приложениях (игры, видео)")] public bool HideInFullscreen { get; set; }
        [Setting("General|Üldine|Общие", "Always hide dock and bar while these apps run (e.g. cs2.exe, fortniteclient-win64-shipping.exe)|Peida dokk ja riba alati nende rakenduste ajal (nt cs2.exe, fortniteclient-win64-shipping.exe)|Всегда скрывать док и панель, пока работают эти приложения (напр. cs2.exe, fortniteclient-win64-shipping.exe)")] public string HideForApps { get; set; }

        // ---------------- Dokk ----------------
        [Setting("Dock|Dokk|Док", "Dock enabled|Dokk sees|Док включён")] public bool DockEnabled { get; set; }
        [Setting("Dock|Dokk|Док", "Position|Asukoht|Положение", Options = new string[] { "Bottom", "Top" }, Labels = new string[] { "Bottom|All|Снизу", "Top|Üleval|Сверху" })]
        public string DockPosition { get; set; }
        [Setting("Dock|Dokk|Док", "Reserve space (windows stay above the dock)|Reserveeri ruum (aknad ei lähe dokki alla)|Резервировать место (окна не заходят под док)")] public bool DockReserve { get; set; }
        [Setting("Dock|Dokk|Док", "Icon size|Ikooni suurus|Размер значков", Min = 16, Max = 96)] public int DockIconSize { get; set; }
        [Setting("Dock|Dokk|Док", "Inner padding (edge)|Sisemine vahe (serv)|Внутренний отступ (край)", Min = 0, Max = 30)] public int DockPadding { get; set; }
        [Setting("Dock|Dokk|Док", "Icon spacing|Ikoonide vahe|Расстояние между значками", Min = 0, Max = 30)] public int DockSpacing { get; set; }
        [Setting("Dock|Dokk|Док", "Distance from screen edge|Kaugus ekraani servast|Отступ от края экрана", Min = 0, Max = 80)] public int DockMargin { get; set; }
        [Setting("Dock|Dokk|Док", "Corner radius|Nurkade ümardus|Скругление углов", Min = 0, Max = 60)] public int DockRadius { get; set; }
        [Setting("Dock|Dokk|Док", "Menu button in dock|Menüünupp dokis|Кнопка меню в доке")] public bool DockShowLauncher { get; set; }
        [Setting("Dock|Dokk|Док", "Menu button icon (PNG/ICO)|Menüünupu ikoon (PNG/ICO)|Значок кнопки меню (PNG/ICO)", File = true)] public string LauncherIconPath { get; set; }

        // ---------------- Tööriistariba ----------------
        [Setting("Toolbar|Tööriistariba|Панель", "Toolbar enabled|Tööriistariba sees|Панель включена")] public bool ToolbarEnabled { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Position|Asukoht|Положение", Options = new string[] { "Bottom", "Top" }, Labels = new string[] { "Bottom|All|Снизу", "Top|Üleval|Сверху" })]
        public string ToolbarPosition { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Alignment|Joondus|Выравнивание", Options = new string[] { "Right", "Left", "Center" }, Labels = new string[] { "Right|Paremal|Справа", "Left|Vasakul|Слева", "Center|Keskel|По центру" })]
        public string ToolbarAlign { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Full screen width|Kogu ekraani laiune|На всю ширину экрана")] public bool ToolbarFullWidth { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Height|Kõrgus|Высота", Min = 20, Max = 72)] public int ToolbarHeight { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Distance from screen edge|Kaugus ekraani servast|Отступ от края экрана", Min = 0, Max = 40)] public int ToolbarMargin { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Corner radius|Nurkade ümardus|Скругление углов", Min = 0, Max = 36)] public int ToolbarRadius { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Text size|Teksti suurus|Размер текста", Min = 9, Max = 24)] public int ToolbarFontSize { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Icon size|Ikoonide suurus|Размер значков", Min = 10, Max = 32)] public int ToolbarIconSize { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Show background apps arrow|Näita noolt taustaäppidega|Показывать стрелку фоновых приложений")] public bool ShowTray { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Show clock|Näita kella|Показывать часы")] public bool ShowClock { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Clock format|Kellaaja formaat|Формат времени")] public string ClockFormat { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Show keyboard language|Näita klaviatuuri keelt|Показывать язык клавиатуры")] public bool ShowKeyboard { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Show network, sound and notification icons|Näita võrgu, heli ja teavituste ikoone|Показывать значки сети, звука и уведомлений")] public bool ShowStatus { get; set; }
        [Setting("Toolbar|Tööriistariba|Панель", "Show menu button (last icon)|Näita menüünuppu (viimane ikoon)|Показывать кнопку меню (последний значок)")] public bool ShowMenuButton { get; set; }

        // ---------------- Menüü ----------------
        [Setting("Menu|Menüü|Меню", "Width|Laius|Ширина", Min = 480, Max = 1600)] public int LauncherWidth { get; set; }
        [Setting("Menu|Menüü|Меню", "Height|Kõrgus|Высота", Min = 360, Max = 1200)] public int LauncherHeight { get; set; }
        [Setting("Menu|Menüü|Меню", "Corner radius|Nurkade ümardus|Скругление углов", Min = 0, Max = 60)] public int LauncherRadius { get; set; }
        [Setting("Menu|Menüü|Меню", "Icon size in the list|Ikoonide suurus nimekirjas|Размер значков в списке", Min = 20, Max = 72)] public int LauncherIconSize { get; set; }
        [Setting("Menu|Menüü|Меню", "Position on screen|Asukoht ekraanil|Положение на экране", Options = new string[] { "Bottom", "Center", "Top" }, Labels = new string[] { "Bottom|All|Снизу", "Center|Keskel|По центру", "Top|Üleval|Сверху" })]
        public string LauncherPlacement { get; set; }
        [Setting("Menu|Menüü|Меню", "Hotkey|Kiirklahv|Горячая клавиша", Options = new string[] { "Alt+Space", "Ctrl+Alt+Space", "Ctrl+Space", "None" }, Labels = new string[] { "Alt + Space|Alt + Tühik|Alt + Пробел", "Ctrl + Alt + Space|Ctrl + Alt + Tühik|Ctrl + Alt + Пробел", "Ctrl + Space|Ctrl + Tühik|Ctrl + Пробел", "None|Puudub|Нет" })]
        public string LauncherHotkey { get; set; }
        [Setting("Menu|Menüü|Меню", "Windows key opens this menu|Windowsi klahv avab selle menüü|Клавиша Windows открывает это меню")] public bool WinKeyOpensMenu { get; set; }
        [Setting("Menu|Menüü|Меню", "Show media buttons|Näita meedianuppe|Показывать кнопки мультимедиа")] public bool ShowMedia { get; set; }
        [Setting("Menu|Menüü|Меню", "Name in the menu header|Nimi menüü päises|Имя в заголовке меню")] public string DisplayName { get; set; }


        // ---------------- Värvid (#AARRGGBB või #RRGGBB) ----------------
        [Setting("Colors|Värvid|Цвета", "Dock background|Doki taust|Фон дока", Color = true)] public string DockColor { get; set; }
        [Setting("Colors|Värvid|Цвета", "Toolbar background|Tööriistariba taust|Фон панели", Color = true)] public string ToolbarColor { get; set; }
        [Setting("Colors|Värvid|Цвета", "Menu background|Menüü taust|Фон меню", Color = true)] public string LauncherColor { get; set; }
        [Setting("Colors|Värvid|Цвета", "Text|Tekst|Текст", Color = true)] public string TextColor { get; set; }
        [Setting("Colors|Värvid|Цвета", "Accent color|Rõhuvärv|Акцентный цвет", Color = true)] public string AccentColor { get; set; }
        [Setting("Colors|Värvid|Цвета", "Border|Äärejoon|Обводка", Color = true)] public string BorderColor { get; set; }

        public UiSettings()
        {
            Language = "en"; StartWithWindows = true; AutoUpdate = true; HideInFullscreen = true; HideForApps = "";
            DockEnabled = true; DockPosition = "Bottom"; DockReserve = true;
            DockIconSize = 28; DockPadding = 8; DockSpacing = 6; DockMargin = 10; DockRadius = 18;
            DockShowLauncher = true; LauncherIconPath = "";

            ToolbarEnabled = true; ToolbarPosition = "Bottom"; ToolbarAlign = "Right"; ToolbarFullWidth = false;
            ToolbarHeight = 32; ToolbarMargin = 4; ToolbarRadius = 10; ToolbarFontSize = 12; ToolbarIconSize = 15;
            ShowClock = true; ClockFormat = "ddd d MMM, HH:mm"; ShowKeyboard = true; ShowStatus = true;
            ShowMenuButton = true; ShowTray = true;

            LauncherWidth = 820; LauncherHeight = 600; LauncherRadius = 22; LauncherIconSize = 32;
            LauncherPlacement = "Bottom"; LauncherHotkey = "Alt+Space"; WinKeyOpensMenu = true; ShowMedia = true; DisplayName = Environment.UserName;


            DockColor = "#D9161B26"; ToolbarColor = "#D9161B26"; LauncherColor = "#F2121722";
            TextColor = "#FFFFFFFF"; AccentColor = "#FF4DD6B0"; BorderColor = "#22FFFFFF";
        }
    }

    public class Config
    {
        public UiSettings Ui { get; set; }
        public List<string> Pinned { get; set; }      // dokki kinnitatud
        public List<string> HomePins { get; set; }    // menüü Home vahelehele kinnitatud
        public Dictionary<string, int> Launches { get; set; }   // mitu korda menüüst avatud
        public long NotificationsCleared { get; set; }   // LiteBaris tühjendatud kuni selle ajani
        public Config() { Ui = new UiSettings(); Pinned = new List<string>(); HomePins = new List<string>(); Launches = new Dictionary<string, int>(); }
    }

    public static class ConfigStore
    {
        public static Config Current = new Config();

        static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteBar"); }
        }
        static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        public static void Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    Config c = new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(FilePath));
                    if (c != null)
                    {
                        if (c.Ui == null) c.Ui = new UiSettings();
                        if (c.Pinned == null) c.Pinned = new List<string>();
                        if (c.HomePins == null) c.HomePins = new List<string>();
                        Current = c;
                    }
                }
            }
            catch { Current = new Config(); }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(Current));
            }
            catch { }
        }

        public static void ResetUi()
        {
            string language = Current.Ui.Language;
            Current.Ui = new UiSettings();
            Current.Ui.Language = language;
        }
    }
}
