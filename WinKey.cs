using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace LiteBar
{
    /// <summary>
    /// Klaviatuuri Windowsi klahv avab LiteBari menüü. Kui Win vajutatakse alla, saadetakse vahele
    /// määramata klahv (0xE8), nii et Windows oma Start-menüüd ei ava. Kombinatsioonid (Win+E jt) jäävad tööle.
    /// Ühtegi päris klahvivajutust kinni ei peeta.
    /// </summary>
    internal static class WinKey
    {
        /// <summary>Märk LiteBari enda saadetud klahvidel, et neile siin ei reageeritaks.</summary>
        public static readonly UIntPtr Own = new UIntPtr(0x4C697465u);

        /// <summary>Win vajutati üksi ja lasti lahti (kutsutakse kasutajaliidese lõimes).</summary>
        public static Action Tapped;

        [StructLayout(LayoutKind.Sequential)]
        struct KBDLLHOOKSTRUCT
        {
            public uint vkCode, scanCode, flags, time;
            public UIntPtr dwExtraInfo;
        }

        delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

        static volatile bool enabled;
        static bool alone;          // Win on all ja midagi muud pole vajutatud
        static HookProc proc;       // hoiab delegaadi mälus
        static IntPtr hook;
        static Thread thread;
        static Dispatcher hookDispatcher, uiDispatcher;

        public static void SetEnabled(bool on)
        {
            enabled = on;
            if (!on || thread != null) return;
            uiDispatcher = Dispatcher.CurrentDispatcher;
            // Eraldi lõim: klaviatuur ei jää toppama, kui LiteBar parajasti midagi muud teeb
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();
        }

        static void Run()
        {
            try
            {
                hookDispatcher = Dispatcher.CurrentDispatcher;
                proc = Hook;
                hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);   // WH_KEYBOARD_LL
                if (hook == IntPtr.Zero)
                {
                    Program.Log(new Exception(Lang.T("Could not watch the Windows key, error ", "Windowsi klahvi ei saanud jälgida, viga ", "Не удалось отслеживать клавишу Windows, ошибка ") + Marshal.GetLastWin32Error()));
                    return;
                }
                Dispatcher.Run();
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        static IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0 && enabled)
                {
                    KBDLLHOOKSTRUCT k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                    if (k.dwExtraInfo != Own) Key((int)k.vkCode, wParam.ToInt32());
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        static void Key(int vk, int message)
        {
            bool down = message == 0x100 || message == 0x104;   // WM_KEYDOWN, WM_SYSKEYDOWN
            bool win = vk == 0x5B || vk == 0x5C;
            if (down)
            {
                if (!win) { alone = false; return; }
                alone = !Down(0x10) && !Down(0x11) && !Down(0x12);   // Shift, Ctrl, Alt pole all
                // Vahele-klahv peab jõudma Windowsini pärast Win-i ennast, seega alles peale haagist naasmist
                if (alone) hookDispatcher.BeginInvoke(new Action(Mask));
            }
            else if (win && alone)
            {
                alone = false;
                if (Tapped != null) uiDispatcher.BeginInvoke(Tapped);
            }
        }

        /// <summary>Määramata klahvi vajutus, mis ei tee midagi.</summary>
        public static void Mask()
        {
            Native.keybd_event(0xE8, 0, 0, Own);
            Native.keybd_event(0xE8, 0, 2, Own);
        }
    }
}
