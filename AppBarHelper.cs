using System;
using System.Runtime.InteropServices;

namespace LiteBar
{
    /// <summary>Paigutab riba ekraani serva. Soovi korral reserveerib ruumi, et aknad ei läheks selle alla.</summary>
    internal class AppBarHelper
    {
        const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
        const uint ABE_TOP = 1, ABE_BOTTOM = 3;
        IntPtr hwnd;
        bool registered;

        Native.APPBARDATA NewData()
        {
            Native.APPBARDATA d = new Native.APPBARDATA();
            d.cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA));
            d.hWnd = hwnd;
            return d;
        }

        public void Remove()
        {
            if (!registered) return;
            Native.APPBARDATA d = NewData();
            TrayHost.AppBarMessage(ABM_REMOVE, ref d);
            registered = false;
        }

        public void Place(IntPtr h, bool top, int heightPx, bool reserve, int offsetPx)
        {
            hwnd = h;
            int sw = Native.GetSystemMetrics(0), sh = Native.GetSystemMetrics(1);
            Remove();
            Native.RECT rc;
            if (reserve)
            {
                Native.APPBARDATA d = NewData();
                d.uCallbackMessage = Native.RegisterWindowMessage("LiteBarAppBar");
                TrayHost.AppBarMessage(ABM_NEW, ref d);
                registered = true;
                d.uEdge = top ? ABE_TOP : ABE_BOTTOM;
                // Paigutame ise ekraani serva (ilma Windowsi enda riba arvestamata, sest see on peidetud)
                d.rc = new Native.RECT();
                d.rc.Left = 0; d.rc.Right = sw;
                if (top) { d.rc.Top = offsetPx; d.rc.Bottom = offsetPx + heightPx; }
                else { d.rc.Top = sh - offsetPx - heightPx; d.rc.Bottom = sh - offsetPx; }
                TrayHost.AppBarMessage(ABM_SETPOS, ref d);
                rc = d.rc;
            }
            else
            {
                rc = new Native.RECT();
                rc.Left = 0; rc.Right = sw;
                if (top) { rc.Top = offsetPx; rc.Bottom = offsetPx + heightPx; }
                else { rc.Top = sh - offsetPx - heightPx; rc.Bottom = sh - offsetPx; }
            }
            // HWND_TOPMOST = -1, SWP_NOACTIVATE = 0x10
            Native.SetWindowPos(h, new IntPtr(-1), rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top, 0x10);
        }
    }
}
