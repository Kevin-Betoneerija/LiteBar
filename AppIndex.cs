using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LiteBar
{
    /// <summary>Kogub arvuti rakendused (Start-menüü, töölaud, Steam, Microsoft Store) ja jagab need kategooriatesse.</summary>
    internal static class AppIndex
    {
        public const string Internet = "internet";
        public const string Games = "games";
        public const string Media = "media";
        public const string Code = "code";
        public const string Work = "work";
        public const string Tools = "tools";
        public const string Other = "other";

        public static string Title(string category)
        {
            switch (category)
            {
                case Internet: return Lang.T("Internet & chat", "Internet ja suhtlus", "Интернет и общение");
                case Games: return Lang.T("Games", "Mängud", "Игры");
                case Media: return Lang.T("Music, video & photos", "Muusika, video ja pilt", "Музыка, видео и фото");
                case Code: return Lang.T("Coding & AI", "Programmeerimine ja AI", "Разработка и ИИ");
                case Work: return Lang.T("Work & school", "Töö ja kool", "Работа и учёба");
                case Tools: return Lang.T("Tools", "Tööriistad", "Инструменты");
                default: return Lang.T("Other", "Muud", "Прочее");
            }
        }

        public static readonly string[] Categories = new string[] { Internet, Games, Media, Code, Work, Tools, Other };

        static Regex Words(string alternatives)
        {
            return new Regex(@"(?<![\p{L}\p{Nd}])(" + alternatives + @")(?![\p{L}\p{Nd}])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // Eemaldajad, abifailid jms ei ole „kasulikud äpid“
        static readonly Regex Junk = new Regex(
            @"uninstall|unins\d|read ?me|\bhelp\b|\bmanual|\bdocs?\b|documentation|web ?site|licen[cs]e|release notes|what'?s new|what is new|\bfaq|\bsupport\b|\breset |\brepair|\bupdater?\b|\bsample|skinned|\babout\b|\bvisit\b|home ?page|on the web|troubleshoot|safe mode|command prompt|\bguide\b|tutorial|change ?log|powershell ise",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Nimes on „uninstall“, aga see on kasulik tööriist, mitte eemaldaja
        static bool IsUninstallTool(string name)
        {
            return name.IndexOf("revo uninstaller", StringComparison.OrdinalIgnoreCase) >= 0 && !Regex.IsMatch(name, "help|uninstall revo", RegexOptions.IgnoreCase);
        }

        static readonly Regex CodeRx = Words(@"visual studio( code)?|vs code|vscodium|github desktop|git bash|git gui|pycharm|intellij( idea)?|webstorm|rider|clion|android studio|unity( hub)?|unreal( engine)?|godot( engine)?|idle|notepad\+\+|sublime text|docker( desktop)?|postman|claude|chatgpt|codex|copilot|cursor|windsurf|ollama|lm studio|dbeaver|putty|arduino( ide)?");
        static readonly Regex MediaRx = Words(@"spotify|vlc( media player)?|media player|fl studio( 20\d\d| \d+)?|fl cloud plugins|audacity|obs( studio)?|photos|fotod|paint( 3d|\.net)?|photoshop|illustrator|premiere|after effects|lightroom|davinci resolve|capcut|gimp|krita|blender|inkscape|camera|kaamera|clipchamp|netflix|youtube( music)?|itunes|apple music|foobar2000|winamp|handbrake|sharex|figma|canva|ableton|reaper|cakewalk|kdenlive|shotcut|sound recorder|twitch( studio)?|plex|kodi|stremio|medal|outplayed|elgato|voicemeeter|equalizer apo");
        static readonly Regex InternetRx = Words(@"google chrome|chrome|microsoft edge|edge|firefox|opera( gx)?|opera gx browser|brave|vivaldi|tor browser|arc|discord|telegram( desktop)?|whatsapp|signal|skype|teams|microsoft teams|zoom( workplace)?|messenger|slack|viber|teamspeak( \d)?|mumble|guilded|instagram|facebook|tiktok|gmail|thunderbird|mail|phone link");
        static readonly Regex GameRx = Words(@"steam|epic games launcher|rockstar games launcher|battle\.net|ubisoft connect|ea app|ea desktop|gog galaxy|riot client|xbox|minecraft( launcher)?|roblox( player)?|overwolf|curseforge|google play games|geforce now|playnite|valorant|league of legends|fortnite|solitaire|prism launcher|lunar client|badlion client|game bar");
        static readonly Regex WorkRx = Words(@"word|excel|powerpoint|onenote|outlook|access|publisher|office|microsoft 365|libreoffice|onlyoffice|writer|calc|impress|notion|obsidian|acrobat( reader)?|adobe reader|pdf|foxit|sumatrapdf|evernote|todoist|calendar|kalender|onedrive|dropbox|google drive|wordpad");
        static readonly Regex ToolsRx = Words(@"calculator|kalkulaator|notepad|märkmik|file explorer|snipping tool|task manager|terminal|settings|control panel|7-zip( file manager)?|winrar|nvidia( app| control panel)?|geforce experience|amd software|msi afterburner|rivatuner|gigabyte( control center)?|armoury crate|aorus|icue|logitech|g hub|razer|steelseries|hyperx|cpu-z|gpu-z|hwinfo(64)?|hwmonitor|crystaldisk(info|mark)|qbittorrent|utorrent|bittorrent|malwarebytes|revo uninstaller|ccleaner|everything|powertoys|anydesk|teamviewer|parsec|nordvpn|expressvpn|proton ?vpn|wireguard|clock|weather|sticky notes|microsoft store|magnifier|quick assist|rufus|balenaetcher|ventoy|rainmeter|wallpaper engine|winscp|filezilla");

        static readonly string[] GameFolders = new string[] {
            "\\steamapps\\common\\", "\\xboxgames\\", "\\riot games\\", "\\epic games\\", "\\gog galaxy\\games\\",
            "\\gog games\\", "\\ea games\\", "\\ubisoft game launcher\\games\\" };

        static readonly string[] SystemFolders = new string[] {
            "\\administrative tools\\", "\\windows tools\\", "\\windows administrative tools\\", "\\accessibility\\",
            "\\system tools\\", "\\maintenance\\", "\\windows kits\\" };

        /// <summary>Kategooria nime ja sihtfaili järgi; null = ei näidata avalehel.</summary>
        static string Categorize(string name, string target, string source, bool game, bool packaged)
        {
            string t = (target ?? "").ToLowerInvariant();
            if (game) return ToolsRx.IsMatch(name) ? Tools : Games;
            if (Junk.IsMatch(name) && !IsUninstallTool(name)) return null;
            if (CodeRx.IsMatch(name)) return Code;
            if (MediaRx.IsMatch(name)) return Media;
            if (InternetRx.IsMatch(name)) return Internet;
            if (GameRx.IsMatch(name)) return Games;
            if (WorkRx.IsMatch(name)) return Work;
            if (ToolsRx.IsMatch(name)) return Tools;
            if (packaged) return null;   // Windowsi kaasapandud pisiasjad

            if (t.Contains("riotclientservices.exe")) return Games;
            foreach (string f in GameFolders)
                if (t.Contains(f) && !t.Contains("launcher")) return Games;

            // Tundmatu: näita ainult päris programme, mitte Windowsi haldustööriistu ja dokumente
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).ToLowerInvariant();
            if (windows.Length > 0 && t.StartsWith(windows + "\\")) return null;
            if (t.Length > 0 && !t.EndsWith(".exe") && !t.EndsWith(".bat") && !t.EndsWith(".cmd")) return null;
            string s = source.ToLowerInvariant();
            foreach (string f in SystemFolders)
                if (s.Contains(f)) return null;
            return Other;
        }

        static string Key(string name)
        {
            return new string(name.ToLowerInvariant().Where(delegate(char c) { return char.IsLetterOrDigit(c) || c == '+'; }).ToArray());
        }

        static void Open(string file, string args)
        {
            try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); } catch { }
        }

        /// <summary>Menüü kirje failiteest, „shell:AppsFolder\…“ või „steam://…“ aadressist.</summary>
        public static LaunchEntry MakeEntry(string id, string name)
        {
            LaunchEntry e = new LaunchEntry();
            e.PinId = id;
            if (id.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                e.IconPath = id;
                e.Run = delegate { Open("explorer.exe", id); };
            }
            else
            {
                if (id.IndexOf("://", StringComparison.Ordinal) < 0) { e.Path = id; e.IconPath = id; }
                e.Run = delegate { Open(id, ""); };
            }
            e.Name = name ?? System.IO.Path.GetFileNameWithoutExtension(id);
            return e;
        }

        static string UrlOf(string file)
        {
            try
            {
                foreach (string line in File.ReadAllLines(file))
                    if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) return line.Substring(4).Trim();
            }
            catch { }
            return "";
        }

        static bool IsGameUrl(string url)
        {
            return url.StartsWith("steam://rungameid/", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("com.epicgames.launcher://apps/", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("uplay://launch/", StringComparison.OrdinalIgnoreCase);
        }

        static void Add(Dictionary<string, LaunchEntry> found, LaunchEntry e)
        {
            string key = Key(e.Name);
            if (key.Length > 0 && !found.ContainsKey(key)) found[key] = e;
        }

        static void Scan(string dir, Dictionary<string, LaunchEntry> found, int depth, bool desktop)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext != ".lnk" && ext != ".url") continue;
                    string name = Path.GetFileNameWithoutExtension(f);
                    if (name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0 && !IsUninstallTool(name)) continue;

                    string target = null;
                    bool game = false;
                    if (ext == ".url")
                    {
                        if (!IsGameUrl(UrlOf(f))) continue;   // veebilingid ei ole rakendused
                        game = true;
                    }
                    else
                    {
                        target = ShellHelper.ResolveTarget(f);
                        // Töölaualt ainult programmid, mitte dokumentide ja kaustade otseteed
                        if (desktop && (target == null || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) continue;
                        if (target != null && target.IndexOf("\\steamapps\\common\\", StringComparison.OrdinalIgnoreCase) >= 0) game = true;
                    }
                    LaunchEntry e = MakeEntry(f, name);
                    e.Category = Categorize(name, target, f, game, false);
                    Add(found, e);
                }
                if (!desktop && depth < 6)
                    foreach (string d in Directory.GetDirectories(dir)) Scan(d, found, depth + 1, false);
            }
            catch { }
        }

        static string SteamIcon(string steam, string id)
        {
            try
            {
                string cache = Path.Combine(steam, "appcache", "librarycache");
                string old = Path.Combine(cache, id + "_icon.jpg");
                if (File.Exists(old)) return old;
                string dir = Path.Combine(cache, id);
                if (Directory.Exists(dir))
                    foreach (string f in Directory.GetFiles(dir, "*.jpg"))
                        if (Path.GetFileNameWithoutExtension(f).Length == 40) return f;   // räsinimega fail on ikoon
            }
            catch { }
            return null;
        }

        /// <summary>Kõik Steamiga installitud mängud, ka need, millel otseteed pole.</summary>
        static void ScanSteam(Dictionary<string, LaunchEntry> found)
        {
            try
            {
                string steam;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                    steam = k == null ? null : k.GetValue("SteamPath") as string;
                if (string.IsNullOrEmpty(steam)) return;
                steam = steam.Replace('/', '\\');

                HashSet<string> libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                libraries.Add(steam);
                string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                        libraries.Add(m.Groups[1].Value.Replace("\\\\", "\\"));

                foreach (string lib in libraries)
                {
                    string dir = Path.Combine(lib, "steamapps");
                    if (!Directory.Exists(dir)) continue;
                    foreach (string acf in Directory.GetFiles(dir, "appmanifest_*.acf"))
                    {
                        string text = File.ReadAllText(acf);
                        Match id = Regex.Match(text, "\"appid\"\\s+\"(\\d+)\"");
                        Match name = Regex.Match(text, "\"name\"\\s+\"([^\"]+)\"");
                        if (!id.Success || !name.Success) continue;
                        string n = name.Groups[1].Value;
                        if (Regex.IsMatch(n, "Steamworks|Redistributable|^Proton|Steam Linux Runtime|SteamVR")) continue;
                        LaunchEntry e = MakeEntry("steam://rungameid/" + id.Groups[1].Value, n);
                        e.IconPath = SteamIcon(steam, id.Groups[1].Value);
                        if (e.IconPath == null) e.Glyph = "\uE7FC";
                        e.Category = ToolsRx.IsMatch(n) ? Tools : Games;
                        Add(found, e);
                    }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        /// <summary>Microsoft Store'i rakendused (Kalkulaator, Spotify, WhatsApp jne), millel Start-menüü faili pole.</summary>
        static void ScanStore(Dictionary<string, LaunchEntry> found)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("Shell.Application");
                if (t == null) return;
                dynamic shell = Activator.CreateInstance(t);
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                if (folder == null) return;
                foreach (dynamic item in folder.Items())
                {
                    string name = item.Name;
                    string id = item.Path;
                    if (string.IsNullOrEmpty(name) || id == null || id.IndexOf('!') < 0 || id.IndexOf('\\') >= 0) continue;
                    LaunchEntry e = MakeEntry("shell:AppsFolder\\" + id, name);
                    e.Category = Categorize(name, null, "", false, true);
                    Add(found, e);
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        /// <summary>Kutsutakse taustalõimes (STA).</summary>
        public static List<LaunchEntry> Build()
        {
            Dictionary<string, LaunchEntry> found = new Dictionary<string, LaunchEntry>();
            Scan(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), found, 0, false);
            Scan(Environment.GetFolderPath(Environment.SpecialFolder.Programs), found, 0, false);
            Scan(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), found, 0, true);
            Scan(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), found, 0, true);
            ScanSteam(found);
            ScanStore(found);
            List<LaunchEntry> list = found.Values.OrderBy(delegate(LaunchEntry e) { return e.Name; }, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (LaunchEntry e in list)
                if (e.Category != null) { object warm = e.Icon; GC.KeepAlive(warm); }   // ikoonid valmis, et menüü avaneks kohe
            return list;
        }
    }
}
