using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace LiteBar
{
    /// <summary>Peidab Windowsi enda tegumiriba täielikult ja taastab selle väljumisel. Saadab ka Win+klahv käske.</summary>
    internal static class ShellHelper
    {
        const uint ABM_GETSTATE = 4, ABM_SETSTATE = 10;
        static uint origState;
        static bool hidden;
        static int hideCalls;

        static Native.APPBARDATA NewData()
        {
            Native.APPBARDATA d = new Native.APPBARDATA();
            d.cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA));
            return d;
        }

        static string StatePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LiteBar", "taskbar.state"); }
        }

        static IntPtr explorerTray;

        /// <summary>Windowsi enda tegumiriba aken (mitte LiteBari salveaken, millel on sama klassinimi).</summary>
        public static IntPtr ExplorerTray()
        {
            if (explorerTray != IntPtr.Zero && Native.IsWindow(explorerTray)) return explorerTray;
            uint own = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            IntPtr h = IntPtr.Zero, other = IntPtr.Zero;
            while ((h = Native.FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero)
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == own) continue;
                string exe = WindowTracker.ExePath(pid);
                if (exe != null && exe.EndsWith("\\explorer.exe", StringComparison.OrdinalIgnoreCase)) return explorerTray = h;
                if (other == IntPtr.Zero) other = h;
            }
            return other;
        }

        static List<IntPtr> TaskbarWindows()
        {
            List<IntPtr> list = new List<IntPtr>();
            IntPtr h = ExplorerTray();
            if (h != IntPtr.Zero) list.Add(h);
            IntPtr prev = IntPtr.Zero;
            while ((prev = Native.FindWindowEx(IntPtr.Zero, prev, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                list.Add(prev);
            return list;
        }

        /// <summary>Peidab akna kahel viisil: SW_HIDE ja tühi aknaregioon (siis ei paista midagi, ka kui Windows selle uuesti nähtavaks teeb).</summary>
        static void HideHard(IntPtr h)
        {
            if (Native.IsWindowVisible(h)) Native.ShowWindow(h, 0);
            Native.RECT box;
            int type = Native.GetWindowRgnBox(h, out box);
            if (type != 1)   // 1 = tühi regioon, see on juba paigas
            {
                IntPtr rgn = Native.CreateRectRgn(0, 0, 0, 0);
                if (Native.SetWindowRgn(h, rgn, true) == 0) Native.DeleteObject(rgn);
            }
        }

        static void ShowBack(IntPtr h)
        {
            Native.SetWindowRgn(h, IntPtr.Zero, true);   // eemalda tühi regioon
            Native.ShowWindow(h, 5);                     // SW_SHOW
        }

        public static void HideSystemTaskbar()
        {
            if (hidden) return;
            Native.APPBARDATA d = NewData();
            uint cur = (uint)(long)TrayHost.AppBarMessage(ABM_GETSTATE, ref d);
            try
            {
                // Kui eelmine käivitus lõppes õnnetult, kasuta salvestatud algset olekut
                if (File.Exists(StatePath)) cur = uint.Parse(File.ReadAllText(StatePath));
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(StatePath));
                    File.WriteAllText(StatePath, cur.ToString());
                }
            }
            catch { }
            origState = cur;
            SetState(origState | 1);   // automaatpeitmine
            foreach (IntPtr h in TaskbarWindows()) HideHard(h);
            hidden = true;
        }

        public static void RestoreSystemTaskbar()
        {
            if (!hidden) return;
            foreach (IntPtr h in TaskbarWindows()) ShowBack(h);
            SetState(origState);
            hidden = false;
            try { File.Delete(StatePath); } catch { }
        }

        /// <summary>Hädaabi: LiteBar.exe --restore taastab Windowsi riba, kui LiteBar jooksis kinni.</summary>
        public static void RestoreFromStateFile()
        {
            uint st = 0;
            bool have = false;
            try
            {
                if (File.Exists(StatePath)) { st = uint.Parse(File.ReadAllText(StatePath)); have = true; }
            }
            catch { }
            foreach (IntPtr h in TaskbarWindows()) ShowBack(h);
            if (have) SetState(st);
            try { File.Delete(StatePath); } catch { }
        }

        /// <summary>Kutsutakse iga 0,2 sekundi järel: hoiab Windowsi riba peidus, ka kui Windows seda uuesti näitab.</summary>
        public static void EnsureHidden()
        {
            if (!hidden) return;
            if (++hideCalls % 10 == 0)
            {
                Native.APPBARDATA d = NewData();
                uint st = (uint)(long)TrayHost.AppBarMessage(ABM_GETSTATE, ref d);
                if ((st & 1) == 0) SetState(st | 1);
            }
            foreach (IntPtr h in TaskbarWindows()) HideHard(h);
        }

        static void SetState(uint state)
        {
            Native.APPBARDATA d = NewData();
            d.hWnd = ExplorerTray();
            d.lParam = (IntPtr)state;
            TrayHost.AppBarMessage(ABM_SETSTATE, ref d);
        }

        public static void OpenStartMenu()
        {
            Native.keybd_event(0x5B, 0, 0, UIntPtr.Zero);
            Native.keybd_event(0x5B, 0, 2, UIntPtr.Zero);
        }

        /// <summary>Win+klahv: A = kiirseaded, N = teavitused, S = otsing, D = töölaud, 0x09 = Tab, 0x20 = Tühik.</summary>
        public static void WinCombo(byte key)
        {
            Native.keybd_event(0x5B, 0, 0, UIntPtr.Zero);
            Native.keybd_event(key, 0, 0, UIntPtr.Zero);
            Native.keybd_event(key, 0, 2, UIntPtr.Zero);
            Native.keybd_event(0x5B, 0, 2, UIntPtr.Zero);
        }

        public static void MediaKey(byte vk)
        {
            Native.keybd_event(vk, 0, 0, UIntPtr.Zero);
            Native.keybd_event(vk, 0, 2, UIntPtr.Zero);
        }

        static Dictionary<string, string> lnkCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>.exe jääb samaks, .lnk lahendatakse sihtfailiks.</summary>
        public static string ResolveTarget(string path)
        {
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
            string cached;
            lock (lnkCache) if (lnkCache.TryGetValue(path, out cached)) return cached;
            string result = null;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t != null)
                {
                    dynamic sh = Activator.CreateInstance(t);
                    dynamic lnk = sh.CreateShortcut(path);
                    string target = lnk.TargetPath;
                    if (!string.IsNullOrEmpty(target)) result = target;
                }
            }
            catch { }
            lock (lnkCache) lnkCache[path] = result;
            return result;
        }
    }
}
