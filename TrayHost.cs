using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LiteBar
{
    internal class TrayIcon
    {
        public IntPtr Hwnd;
        public uint Id, Callback, Version;
        public Guid Guid;
        public bool Hidden;
        public string Tip = "";
        public ImageSource Image;
    }

    /// <summary>
    /// Windowsi teavitusala ("peidetud ikoonid") vastuvõtja. Rakendused saadavad oma salveikooni aknale klassiga
    /// Shell_TrayWnd. LiteBar loob samanimelise nähtamatu akna, hoiab selle Windowsi omast eespool, jätab ikoonid
    /// meelde ja saadab iga sõnumi Windowsile edasi, nii et LiteBari sulgemisel pole midagi kadunud.
    /// Tehnika järgib avatud lähtekoodiga ManagedShell projekti (github.com/cairoshell/managedshell).
    /// </summary>
    internal static class TrayHost
    {
        const string TrayClass = "Shell_TrayWnd", NotifyClass = "TrayNotifyWnd";

        delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASSEX
        {
            public int cbSize;
            public uint style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string lpszMenuName, lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX c);
        [DllImport("user32.dll", EntryPoint = "UnregisterClassW", CharSet = CharSet.Unicode)] static extern bool UnregisterClass(string cls, IntPtr inst);
        [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateWindowEx(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h,
            IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] static extern bool SendNotifyMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint msg, uint action, IntPtr info);
        [DllImport("shlwapi.dll")] static extern IntPtr SHAllocShared(IntPtr data, uint size, uint pid);
        [DllImport("shlwapi.dll")] static extern IntPtr SHLockShared(IntPtr handle, uint pid);
        [DllImport("shlwapi.dll")] static extern bool SHUnlockShared(IntPtr p);
        [DllImport("shlwapi.dll")] static extern bool SHFreeShared(IntPtr handle, uint pid);

        public static readonly List<TrayIcon> Icons = new List<TrayIcon>();
        /// <summary>Kutsutakse, kui ikoonid muutusid.</summary>
        public static Action Changed;
        /// <summary>Noolenupu koht ekraanil pikslites (mõni rakendus küsib, kus tema ikoon on).</summary>
        public static Func<Native.RECT> Anchor;
        public static DateTime BroadcastAt = DateTime.MinValue;

        static IntPtr hwnd, notifyHwnd;
        static WndProcDelegate proc;   // peab elus püsima
        static DispatcherTimer monitor;
        static int monitorTicks;
        static bool changePending;

        public static bool Running { get { return hwnd != IntPtr.Zero; } }

        public static void SetEnabled(bool on)
        {
            try
            {
                if (on && hwnd == IntPtr.Zero) Start();
                else if (!on && hwnd != IntPtr.Zero) Stop();
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        static bool Register(string name, uint style, IntPtr inst)
        {
            WNDCLASSEX c = new WNDCLASSEX();
            c.cbSize = Marshal.SizeOf(typeof(WNDCLASSEX));
            c.style = style;
            c.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc);
            c.hInstance = inst;
            c.lpszClassName = name;
            return RegisterClassEx(ref c) != 0;
        }

        static void Start()
        {
            proc = WndProc;
            IntPtr inst = GetModuleHandle(null);
            Register(TrayClass, 0x8, inst);   // CS_DBLCLKS
            Register(NotifyClass, 0, inst);

            // Sama asukoht mis Windowsi ribal (mõni rakendus paigutab oma hüpikakna selle järgi)
            Native.RECT r = new Native.RECT();
            IntPtr explorer = ShellHelper.ExplorerTray();
            if (explorer == IntPtr.Zero || !Native.GetWindowRect(explorer, out r) || r.Right <= r.Left)
            {
                r.Left = 0; r.Right = Native.GetSystemMetrics(0);
                r.Bottom = Native.GetSystemMetrics(1); r.Top = r.Bottom - 48;
            }

            // WS_EX_TOPMOST | WS_EX_TOOLWINDOW ; WS_POPUP | WS_CLIPCHILDREN | WS_CLIPSIBLINGS (akent ei näidata kunagi)
            hwnd = CreateWindowEx(0x8 | 0x80, TrayClass, "", 0x80000000 | 0x02000000 | 0x04000000,
                r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
            if (hwnd == IntPtr.Zero) return;
            notifyHwnd = CreateWindowEx(0, NotifyClass, "", 0x40000000 | 0x02000000 | 0x04000000,
                0, 0, r.Right - r.Left, r.Bottom - r.Top, hwnd, IntPtr.Zero, inst, IntPtr.Zero);
            try { ChangeWindowMessageFilterEx(hwnd, 0x004A, 1, IntPtr.Zero); } catch { }   // luba WM_COPYDATA

            Raise();
            monitor = new DispatcherTimer();
            monitor.Interval = TimeSpan.FromMilliseconds(100);
            monitor.Tick += delegate { Monitor(); };
            monitor.Start();
            Broadcast();   // palu rakendustel ikoonid uuesti saata
        }

        public static void Stop()
        {
            if (hwnd == IntPtr.Zero) return;
            if (monitor != null) monitor.Stop();
            IntPtr inst = GetModuleHandle(null);
            if (notifyHwnd != IntPtr.Zero) DestroyWindow(notifyHwnd);
            DestroyWindow(hwnd);
            hwnd = IntPtr.Zero;
            notifyHwnd = IntPtr.Zero;
            UnregisterClass(NotifyClass, inst);
            UnregisterClass(TrayClass, inst);
            Icons.Clear();
            Broadcast();   // ikoonid lähevad tagasi Windowsile
            RaiseChanged();
        }

        /// <summary>Pärast Exploreri taaskäivitumist palu ikoonid uuesti, kui meie aken on jälle eespool.</summary>
        public static void RebroadcastSoon()
        {
            if (hwnd == IntPtr.Zero) return;
            DispatcherTimer t = new DispatcherTimer();
            t.Interval = TimeSpan.FromSeconds(2);
            t.Tick += delegate { t.Stop(); if (hwnd != IntPtr.Zero) Broadcast(); };
            t.Start();
        }

        static void Broadcast()
        {
            BroadcastAt = DateTime.UtcNow;
            SendNotifyMessage(new IntPtr(0xFFFF), Native.RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
        }

        // HWND_TOPMOST / HWND_BOTTOM, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE
        static void Raise() { Native.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x13); }
        static void Lower() { Native.SetWindowPos(hwnd, new IntPtr(1), 0, 0, 0, 0, 0x13); }

        /// <summary>LiteBari enda appbar-käsud lähevad otse Windowsile (meie aken astub korraks eest ära).</summary>
        public static IntPtr AppBarMessage(uint msg, ref Native.APPBARDATA data)
        {
            if (hwnd == IntPtr.Zero) return Native.SHAppBarMessage(msg, ref data);
            Lower();
            try { return Native.SHAppBarMessage(msg, ref data); }
            finally { Raise(); }
        }

        static void Monitor()
        {
            if (hwnd == IntPtr.Zero) return;
            // Rakendused otsivad esimest Shell_TrayWnd akent: see peab olema meie oma
            if (Native.FindWindow(TrayClass, null) != hwnd) Raise();
            if (++monitorTicks % 20 == 0 && Icons.RemoveAll(delegate(TrayIcon i) { return i.Hwnd != IntPtr.Zero && !IsWindow(i.Hwnd); }) > 0)
                RaiseChanged();
        }

        static void RaiseChanged()
        {
            if (changePending || Changed == null || Application.Current == null) return;
            changePending = true;
            // Hiljem, et ikooni saatnud rakendus ei peaks ootama
            Application.Current.Dispatcher.BeginInvoke(new Action(delegate
            {
                changePending = false;
                if (Changed != null) Changed();
            }));
        }

        static IntPtr WndProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (msg == 0x0047)   // WM_WINDOWPOSCHANGED: see aken ei tohi kunagi nähtavaks muutuda
                {
                    int style = Native.GetWindowLong(h, -16);
                    if (h == hwnd && (style & 0x10000000) != 0) Native.SetWindowLong(h, -16, style & ~0x10000000);
                }
                else if (msg == 0x004A && lParam != IntPtr.Zero)
                {
                    return OnCopyData(wParam, lParam);
                }
                else if (msg == 0x001C || msg == 0x0111 || (msg >= 0x0400 && msg < 0xC000))
                {
                    // Windowsi enda ribale mõeldud sõnumid: saada edasi
                    IntPtr explorer = ShellHelper.ExplorerTray();
                    if (explorer != IntPtr.Zero)
                    {
                        if (msg == 0x0400 + 372) Native.PostMessage(explorer, msg, wParam, lParam);
                        else
                        {
                            IntPtr result;
                            if (SendMessageTimeout(explorer, msg, wParam, lParam, 2, 4000, out result) != IntPtr.Zero) return result;
                        }
                    }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            return DefWindowProc(h, msg, wParam, lParam);
        }

        static IntPtr Forward(IntPtr wParam, IntPtr lParam, IntPtr fallback)
        {
            IntPtr explorer = ShellHelper.ExplorerTray();
            if (explorer == IntPtr.Zero) return fallback;
            IntPtr result;
            if (SendMessageTimeout(explorer, 0x004A, wParam, lParam, 2, 4000, out result) == IntPtr.Zero) return fallback;   // SMTO_ABORTIFHUNG
            return result;
        }

        static IntPtr OnCopyData(IntPtr wParam, IntPtr lParam)
        {
            COPYDATASTRUCT cds = (COPYDATASTRUCT)Marshal.PtrToStructure(lParam, typeof(COPYDATASTRUCT));
            long kind = cds.dwData.ToInt64();
            if (kind == 0) return ForwardAppBar(wParam, lParam, cds);
            if (kind == 1 && cds.lpData != IntPtr.Zero && cds.cbData >= 32)
            {
                bool accepted = false;
                try { accepted = OnNotifyIcon(cds); }
                catch (Exception ex) { Program.Log(ex); }
                IntPtr result = Forward(wParam, lParam, IntPtr.Zero);
                return accepted ? new IntPtr(1) : result;
            }
            if (kind == 3 && cds.lpData != IntPtr.Zero && cds.cbData >= 24)
            {
                IntPtr answer;
                if (TryGetIconRect(cds, out answer)) return answer;
            }
            return Forward(wParam, lParam, IntPtr.Zero);
        }

        /// <summary>Kopeerib andmed fikseeritud suurusega puhvrisse (vanemad rakendused saadavad lühema struktuuri).</summary>
        static byte[] Copy(IntPtr p, int available, int size)
        {
            byte[] b = new byte[size];
            Marshal.Copy(p, b, 0, Math.Min(available, size));
            return b;
        }

        static IntPtr Handle32(uint value) { return new IntPtr(unchecked((int)value)); }

        static string ReadString(byte[] b, int offset, int chars)
        {
            string s = Encoding.Unicode.GetString(b, offset, chars * 2);
            int end = s.IndexOf('\0');
            return end >= 0 ? s.Substring(0, end) : s;
        }

        static TrayIcon Find(IntPtr owner, uint id, Guid guid)
        {
            foreach (TrayIcon i in Icons)
            {
                if (guid != Guid.Empty) { if (i.Guid == guid) return i; }
                else if (i.Hwnd == owner && i.Id == id) return i;
            }
            return null;
        }

        // SHELLTRAYDATA: int allkiri, uint käsk, NOTIFYICONDATAW (32-bitine paigutus, 956 baiti)
        static bool OnNotifyIcon(COPYDATASTRUCT cds)
        {
            int op = Marshal.ReadInt32(cds.lpData, 4);
            int available = cds.cbData - 8;
            byte[] d = Copy(new IntPtr(cds.lpData.ToInt64() + 8), available, 956);

            IntPtr owner = Handle32(BitConverter.ToUInt32(d, 4));
            uint id = BitConverter.ToUInt32(d, 8);
            uint flags = BitConverter.ToUInt32(d, 12);
            Guid guid = Guid.Empty;
            if ((flags & 0x20) != 0)
            {
                byte[] g = new byte[16];
                Array.Copy(d, 936, g, 0, 16);
                guid = new Guid(g);
            }
            TrayIcon icon = Find(owner, id, guid);

            if (op == 2)   // NIM_DELETE
            {
                if (icon == null) return false;
                Icons.Remove(icon);
                RaiseChanged();
                return true;
            }
            if (op == 4)   // NIM_SETVERSION
            {
                if (icon == null) return false;
                icon.Version = BitConverter.ToUInt32(d, 800);
                return true;
            }
            if (op != 0 && op != 1) return false;   // NIM_ADD, NIM_MODIFY

            bool isNew = icon == null;
            if (isNew)
            {
                if (owner == IntPtr.Zero) return false;
                icon = new TrayIcon();
                icon.Id = id;
                icon.Guid = guid;
                Icons.Add(icon);
            }
            if (owner != IntPtr.Zero) icon.Hwnd = owner;
            if ((flags & 0x1) != 0) icon.Callback = BitConverter.ToUInt32(d, 16);
            if ((flags & 0x4) != 0) icon.Tip = ReadString(d, 24, 128);
            if ((flags & 0x8) != 0 && (BitConverter.ToUInt32(d, 284) & 1) != 0)   // NIS_HIDDEN
                icon.Hidden = (BitConverter.ToUInt32(d, 280) & 1) != 0;
            if ((flags & 0x2) != 0)
            {
                ImageSource img = ToImage(BitConverter.ToUInt32(d, 20));
                if (img != null) icon.Image = img;
            }
            RaiseChanged();
            // NIM_MODIFY tundmatu ikooni kohta: jäta meelde, aga vastuse annab Windows
            return op == 0 || !isNew;
        }

        /// <summary>Teisendab ikooni kohe, sest rakendus võib selle pärast sõnumit hävitada.</summary>
        static ImageSource ToImage(uint hIcon)
        {
            if (hIcon == 0) return null;
            try
            {
                BitmapSource bs = Imaging.CreateBitmapSourceFromHIcon(Handle32(hIcon), Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bs.Freeze();
                return bs;
            }
            catch { return null; }
        }

        // WINNOTIFYICONIDENTIFIER: magic, käsk, cbSize, täide, hWnd, uID, GUID
        static bool TryGetIconRect(COPYDATASTRUCT cds, out IntPtr answer)
        {
            answer = IntPtr.Zero;
            byte[] d = Copy(cds.lpData, cds.cbData, 40);
            int what = BitConverter.ToInt32(d, 4);
            byte[] g = new byte[16];
            Array.Copy(d, 24, g, 0, 16);
            TrayIcon icon = Find(Handle32(BitConverter.ToUInt32(d, 16)), BitConverter.ToUInt32(d, 20), new Guid(g));
            if (icon == null || Anchor == null) return false;
            Native.RECT r = Anchor();
            if (what == 1) answer = MakeLParam(r.Left, r.Top);
            else if (what == 2) answer = MakeLParam(r.Right, r.Bottom);
            else return false;
            return true;
        }

        static IntPtr MakeLParam(int low, int high)
        {
            return new IntPtr(unchecked((int)((uint)(low & 0xFFFF) | ((uint)(high & 0xFFFF) << 16))));
        }

        /// <summary>
        /// Appbar-käsud (muude programmide omad) tulevad samuti meie aknale. Windowsi jaoks tuleb jagatud mälu
        /// ümber teha, muidu ta ei pääse sellele ligi.
        /// </summary>
        static IntPtr ForwardAppBar(IntPtr wParam, IntPtr lParam, COPYDATASTRUCT cds)
        {
            // APPBARMSGDATAV3: APPBARDATAV2 (40 baiti), käsk, täide, jagatud mälu (48), saatja PID (56), täide
            if (cds.cbData != 64 || cds.lpData == IntPtr.Zero) return Forward(wParam, lParam, IntPtr.Zero);
            byte[] msg = Copy(cds.lpData, 64, 64);
            long shared = BitConverter.ToInt64(msg, 48);
            if (shared == 0) return Forward(wParam, lParam, IntPtr.Zero);

            IntPtr explorer = ShellHelper.ExplorerTray();
            if (explorer == IntPtr.Zero) return IntPtr.Zero;
            uint explorerPid;
            Native.GetWindowThreadProcessId(explorer, out explorerPid);

            IntPtr oldView = SHLockShared(new IntPtr(shared), BitConverter.ToUInt32(msg, 56));
            if (oldView == IntPtr.Zero) return IntPtr.Zero;
            IntPtr copy = IntPtr.Zero, msgPtr = IntPtr.Zero, cdsPtr = IntPtr.Zero;
            try
            {
                byte[] abd = new byte[40];
                Marshal.Copy(oldView, abd, 0, 40);
                copy = SHAllocShared(IntPtr.Zero, 40, explorerPid);
                IntPtr view = SHLockShared(copy, explorerPid);
                if (view == IntPtr.Zero) return IntPtr.Zero;
                Marshal.Copy(abd, 0, view, 40);
                SHUnlockShared(view);

                Array.Copy(BitConverter.GetBytes(copy.ToInt64()), 0, msg, 48, 8);
                Array.Copy(BitConverter.GetBytes(explorerPid), 0, msg, 56, 4);
                msgPtr = Marshal.AllocHGlobal(64);
                Marshal.Copy(msg, 0, msgPtr, 64);
                COPYDATASTRUCT c = cds;
                c.lpData = msgPtr;
                cdsPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(COPYDATASTRUCT)));
                Marshal.StructureToPtr(c, cdsPtr, false);

                IntPtr result = Forward(wParam, cdsPtr, IntPtr.Zero);

                // Windows võis vastuse jagatud mällu kirjutada: kopeeri tagasi saatjale
                view = SHLockShared(copy, explorerPid);
                if (view != IntPtr.Zero)
                {
                    Marshal.Copy(view, abd, 0, 40);
                    Marshal.Copy(abd, 0, oldView, 40);
                    SHUnlockShared(view);
                }
                return result;
            }
            finally
            {
                SHUnlockShared(oldView);
                if (copy != IntPtr.Zero) SHFreeShared(copy, explorerPid);
                if (msgPtr != IntPtr.Zero) Marshal.FreeHGlobal(msgPtr);
                if (cdsPtr != IntPtr.Zero) Marshal.FreeHGlobal(cdsPtr);
            }
        }

        // ---------- Klõpsud ikoonil ----------

        static void Send(TrayIcon icon, uint mouseMessage)
        {
            if (icon.Callback == 0) return;
            POINT p;
            GetCursorPos(out p);
            IntPtr w, l;
            if (icon.Version > 3)
            {
                w = MakeLParam(p.X, p.Y);
                l = new IntPtr(unchecked((int)((mouseMessage & 0xFFFF) | (icon.Id << 16))));
            }
            else
            {
                w = Handle32(icon.Id);
                l = new IntPtr((int)mouseMessage);
            }
            SendNotifyMessage(icon.Hwnd, icon.Callback, w, l);
        }

        /// <summary>Lubab ikooni omanikul oma akna või menüü esiplaanile tuua.</summary>
        static bool Allow(TrayIcon icon)
        {
            if (!IsWindow(icon.Hwnd)) { Icons.Remove(icon); RaiseChanged(); return false; }
            uint pid;
            Native.GetWindowThreadProcessId(icon.Hwnd, out pid);
            AllowSetForegroundWindow(pid);
            return true;
        }

        public static void LeftClick(TrayIcon icon, bool isDouble)
        {
            if (!Allow(icon)) return;
            Send(icon, isDouble ? 0x0203u : 0x0201u);   // WM_LBUTTONDBLCLK / DOWN
            Send(icon, 0x0202);                          // WM_LBUTTONUP
            if (icon.Version >= 3) Send(icon, 0x0400);   // NIN_SELECT
        }

        public static void RightClick(TrayIcon icon)
        {
            if (!Allow(icon)) return;
            Send(icon, 0x0204);                          // WM_RBUTTONDOWN
            Send(icon, 0x0205);                          // WM_RBUTTONUP
            if (icon.Version >= 3) Send(icon, 0x007B);   // WM_CONTEXTMENU
        }

        public static void MouseMove(TrayIcon icon)
        {
            if (IsWindow(icon.Hwnd)) Send(icon, 0x0200);
        }
    }
}
