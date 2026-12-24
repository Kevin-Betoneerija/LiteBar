using System;
using System.Collections.Generic;
using System.Text;

namespace LiteBar
{
    internal class WinInfo
    {
        public IntPtr Hwnd;
        public string Title;
        public string Exe;
        public WinInfo(IntPtr h, string t, string e) { Hwnd = h; Title = t; Exe = e; }
    }

    internal static class WindowTracker
    {
        static Dictionary<uint, string> pidCache = new Dictionary<uint, string>();

        public static List<WinInfo> Enumerate(IntPtr self)
        {
            List<WinInfo> list = new List<WinInfo>();
            HashSet<uint> live = new HashSet<uint>();
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (h == self || !Native.IsWindowVisible(h)) return true;
                int len = Native.GetWindowTextLength(h);
                if (len == 0) return true;

                int ex = Native.GetWindowLong(h, -20);
                bool toolWin = (ex & 0x80) != 0, appWin = (ex & 0x40000) != 0;
                if (toolWin && !appWin) return true;
                if (Native.GetWindow(h, 4) != IntPtr.Zero && !appWin) return true;   // omanikuga aken
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;

                StringBuilder cls = new StringBuilder(64);
                Native.GetClassName(h, cls, cls.Capacity);
                string cn = cls.ToString();
                if (cn == "Progman" || cn == "WorkerW") return true;

                StringBuilder sb = new StringBuilder(len + 1);
                Native.GetWindowText(h, sb, sb.Capacity);
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                live.Add(pid);
                list.Add(new WinInfo(h, sb.ToString(), ExePath(pid)));
                return true;
            }, IntPtr.Zero);

            List<uint> stale = new List<uint>();
            foreach (uint k in pidCache.Keys) if (!live.Contains(k)) stale.Add(k);
            foreach (uint k in stale) pidCache.Remove(k);
            return list;
        }

        public static string ExeOfWindow(IntPtr h)
        {
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            return ExePath(pid);
        }

        public static string ExePath(uint pid)
        {
            string cached;
            if (pidCache.TryGetValue(pid, out cached)) return cached;
            string result = null;
            IntPtr h = Native.OpenProcess(0x1000, false, pid);   // QUERY_LIMITED_INFORMATION
            if (h != IntPtr.Zero)
            {
                StringBuilder sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (Native.QueryFullProcessImageName(h, 0, sb, ref size)) result = sb.ToString();
                Native.CloseHandle(h);
            }
            pidCache[pid] = result;
            return result;
        }
    }
}
