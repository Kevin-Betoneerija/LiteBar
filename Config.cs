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
        [Setting("Üldine", "Käivita Windowsiga kaasa")] public bool StartWithWindows { get; set; }
        [Setting("Üldine", "Uuenda automaatselt")] public bool AutoUpdate { get; set; }
        [Setting("Üldine", "Peida dokk ja riba täisekraanirakendustes (mängud, video)")] public bool HideInFullscreen { get; set; }
        [Setting("Üldine", "Peida dokk ja riba alati nende rakenduste ajal (nt cs2.exe, fortniteclient-win64-shipping.exe)")] public string HideForApps { get; set; }

        // ---------------- Dokk ----------------
        [Setting("Dokk", "Dokk sees")] public bool DockEnabled { get; set; }
        [Setting("Dokk", "Asukoht", Options = new string[] { "Bottom", "Top" }, Labels = new string[] { "All", "Üleval" })]
        public string DockPosition { get; set; }
        [Setting("Dokk", "Reserveeri ruum (aknad ei lähe dokki alla)")] public bool DockReserve { get; set; }
        [Setting("Dokk", "Ikooni suurus", Min = 16, Max = 96)] public int DockIconSize { get; set; }
        [Setting("Dokk", "Sisemine vahe (serv)", Min = 0, Max = 30)] public int DockPadding { get; set; }
        [Setting("Dokk", "Ikoonide vahe", Min = 0, Max = 30)] public int DockSpacing { get; set; }
        [Setting("Dokk", "Kaugus ekraani servast", Min = 0, Max = 80)] public int DockMargin { get; set; }
        [Setting("Dokk", "Nurkade ümardus", Min = 0, Max = 60)] public int DockRadius { get; set; }
        [Setting("Dokk", "Menüünupp dokis")] public bool DockShowLauncher { get; set; }
        [Setting("Dokk", "Menüünupu ikoon (PNG/ICO)", File = true)] public string LauncherIconPath { get; set; }

        // ---------------- Tööriistariba ----------------
        [Setting("Tööriistariba", "Tööriistariba sees")] public bool ToolbarEnabled { get; set; }
        [Setting("Tööriistariba", "Asukoht", Options = new string[] { "Bottom", "Top" }, Labels = new string[] { "All", "Üleval" })]
        public string ToolbarPosition { get; set; }
        [Setting("Tööriistariba", "Joondus", Options = new string[] { "Right", "Left", "Center" }, Labels = new string[] { "Paremal", "Vasakul", "Keskel" })]
        public string ToolbarAlign { get; set; }
        [Setting("Tööriistariba", "Kogu ekraani laiune")] public bool ToolbarFullWidth { get; set; }
        [Setting("Tööriistariba", "Kõrgus", Min = 20, Max = 72)] public int ToolbarHeight { get; set; }
        [Setting("Tööriistariba", "Kaugus ekraani servast", Min = 0, Max = 40)] public int ToolbarMargin { get; set; }
        [Setting("Tööriistariba", "Nurkade ümardus", Min = 0, Max = 36)] public int ToolbarRadius { get; set; }
        [Setting("Tööriistariba", "Teksti suurus", Min = 9, Max = 24)] public int ToolbarFontSize { get; set; }
        [Setting("Tööriistariba", "Ikoonide suurus", Min = 10, Max = 32)] public int ToolbarIconSize { get; set; }
        [Setting("Tööriistariba", "Näita noolt taustaäppidega")] public bool ShowTray { get; set; }
        [Setting("Tööriistariba", "Näita kella")] public bool ShowClock { get; set; }
        [Setting("Tööriistariba", "Kellaaja formaat")] public string ClockFormat { get; set; }
        [Setting("Tööriistariba", "Näita klaviatuuri keelt")] public bool ShowKeyboard { get; set; }
        [Setting("Tööriistariba", "Näita võrgu, heli, toite ja teavituste ikoone")] public bool ShowStatus { get; set; }
        [Setting("Tööriistariba", "Näita kiirseadete nuppu")] public bool ShowMenuButton { get; set; }

        // ---------------- Menüü ----------------
        [Setting("Menüü", "Laius", Min = 480, Max = 1600)] public int LauncherWidth { get; set; }
        [Setting("Menüü", "Kõrgus", Min = 360, Max = 1200)] public int LauncherHeight { get; set; }
        [Setting("Menüü", "Nurkade ümardus", Min = 0, Max = 60)] public int LauncherRadius { get; set; }
        [Setting("Menüü", "Ikoonide suurus nimekirjas", Min = 20, Max = 72)] public int LauncherIconSize { get; set; }
        [Setting("Menüü", "Asukoht ekraanil", Options = new string[] { "Bottom", "Center", "Top" }, Labels = new string[] { "All", "Keskel", "Üleval" })]
        public string LauncherPlacement { get; set; }
        [Setting("Menüü", "Kiirklahv", Options = new string[] { "Alt+Space", "Ctrl+Alt+Space", "Ctrl+Space", "None" }, Labels = new string[] { "Alt + Tühik", "Ctrl + Alt + Tühik", "Ctrl + Tühik", "Puudub" })]
        public string LauncherHotkey { get; set; }
        [Setting("Menüü", "Windowsi klahv avab selle menüü")] public bool WinKeyOpensMenu { get; set; }
        [Setting("Menüü", "Näita meedianuppe")] public bool ShowMedia { get; set; }
        [Setting("Menüü", "Nimi menüü päises")] public string DisplayName { get; set; }


        // ---------------- Värvid (#AARRGGBB või #RRGGBB) ----------------
        [Setting("Värvid", "Doki taust", Color = true)] public string DockColor { get; set; }
        [Setting("Värvid", "Tööriistariba taust", Color = true)] public string ToolbarColor { get; set; }
        [Setting("Värvid", "Menüü taust", Color = true)] public string LauncherColor { get; set; }
        [Setting("Värvid", "Tekst", Color = true)] public string TextColor { get; set; }
        [Setting("Värvid", "Rõhuvärv", Color = true)] public string AccentColor { get; set; }
        [Setting("Värvid", "Äärejoon", Color = true)] public string BorderColor { get; set; }

        public UiSettings()
        {
            StartWithWindows = true; AutoUpdate = true; HideInFullscreen = true; HideForApps = "";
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

        public static void ResetUi() { Current.Ui = new UiSettings(); }
    }
}
