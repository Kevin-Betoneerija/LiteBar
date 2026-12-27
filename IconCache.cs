using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LiteBar
{
    internal static class IconCache
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP
        {
            public int bmType, bmWidth, bmHeight, bmWidthBytes;
            public ushort bmPlanes, bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(SIZE size, int flags, out IntPtr bitmap);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] static extern int GetObject(IntPtr h, int size, out BITMAP bm);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr hdc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

        static Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public static ImageSource Get(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            ImageSource v;
            lock (cache) if (cache.TryGetValue(path, out v)) return v;
            ImageSource img = Load(path);
            lock (cache) cache[path] = img;
            return img;
        }

        static ImageSource Load(string path)
        {
            try
            {
                string lower = path.ToLowerInvariant();
                if (lower.EndsWith(".jpg") || lower.EndsWith(".png"))
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.UriSource = new Uri(path);
                    bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
            }
            catch { return null; }

            // Windowsi enda ikoon: terav ja ilma otsetee nooleta
            ImageSource shell = null;
            try { shell = FromShell(path); }
            catch { }
            if (shell != null) return shell;

            try
            {
                using (System.Drawing.Icon ic = System.Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    if (ic == null) return null;
                    BitmapSource bs = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bs.Freeze();
                    return bs;
                }
            }
            catch { return null; }
        }

        static ImageSource FromShell(string path)
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            IShellItemImageFactory factory;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory) != 0 || factory == null) return null;
            IntPtr bitmap = IntPtr.Zero;
            try
            {
                SIZE size = new SIZE();
                size.cx = size.cy = 48;
                if (factory.GetImage(size, 0x4, out bitmap) != 0 || bitmap == IntPtr.Zero) return null;   // SIIGBF_ICONONLY

                BITMAP bm;
                if (GetObject(bitmap, Marshal.SizeOf(typeof(BITMAP)), out bm) == 0 || bm.bmBitsPixel != 32) return null;
                int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
                if (w <= 0 || h <= 0) return null;

                BITMAPINFOHEADER info = new BITMAPINFOHEADER();
                info.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                info.biWidth = w;
                info.biHeight = -h;   // ülevalt alla
                info.biPlanes = 1;
                info.biBitCount = 32;
                byte[] pixels = new byte[w * h * 4];
                IntPtr dc = GetDC(IntPtr.Zero);
                int lines = GetDIBits(dc, bitmap, 0, (uint)h, pixels, ref info, 0);
                ReleaseDC(IntPtr.Zero, dc);
                if (lines == 0) return null;

                bool alpha = false, color = false;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    if (pixels[i + 3] != 0) alpha = true;
                    if (pixels[i] != 0 || pixels[i + 1] != 0 || pixels[i + 2] != 0) color = true;
                }
                if (!alpha && !color) return null;   // tühi pilt
                if (!alpha) for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;

                BitmapSource bs = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
                bs.Freeze();
                return bs;
            }
            finally
            {
                if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                Marshal.ReleaseComObject(factory);
            }
        }
    }
}
