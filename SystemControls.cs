using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LiteBar
{
    /// <summary>Vaikimisi kõlarid ja mikrofon (Core Audio).</summary>
    internal sealed class AudioDevice
    {
        public static readonly AudioDevice Speaker = new AudioDevice(0);
        public static readonly AudioDevice Microphone = new AudioDevice(1);

        readonly int flow;
        AudioDevice(int flow) { this.flow = flow; }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out int count);
            [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
            [PreserveSig] int GetMasterVolumeLevel(out float level);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        IAudioEndpointVolume endpoint;
        DateTime opened = DateTime.MinValue;

        /// <summary>Vaikeseade võib muutuda (kõrvaklapid), seepärast avatakse aeg-ajalt uuesti. Ainult kasutajaliidese lõimest.</summary>
        IAudioEndpointVolume Endpoint()
        {
            if ((DateTime.UtcNow - opened).TotalSeconds < 3) return endpoint;
            opened = DateTime.UtcNow;
            endpoint = null;
            try
            {
                IMMDeviceEnumerator list = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDevice device;
                if (list.GetDefaultAudioEndpoint(flow, 1, out device) != 0 || device == null) return null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object result;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out result) == 0) endpoint = result as IAudioEndpointVolume;
            }
            catch { }
            return endpoint;
        }

        public bool TryGet(out double level, out bool muted)
        {
            level = 0;
            muted = false;
            try
            {
                IAudioEndpointVolume e = Endpoint();
                float v;
                if (e == null || e.GetMasterVolumeLevelScalar(out v) != 0) return false;
                level = v;
                e.GetMute(out muted);
                return true;
            }
            catch { return false; }
        }

        public void Set(double level)
        {
            try
            {
                IAudioEndpointVolume e = Endpoint();
                if (e == null) return;
                Guid context = Guid.Empty;
                e.SetMasterVolumeLevelScalar((float)Math.Max(0, Math.Min(1, level)), ref context);
                if (level > 0) e.SetMute(false, ref context);
            }
            catch { }
        }

        public void ToggleMute()
        {
            try
            {
                IAudioEndpointVolume e = Endpoint();
                if (e == null) return;
                bool muted;
                e.GetMute(out muted);
                Guid context = Guid.Empty;
                e.SetMute(!muted, ref context);
            }
            catch { }
        }
    }

    /// <summary>Ekraani heledus: välisel monitoril DDC/CI kaudu, sülearvutil WMI kaudu.</summary>
    internal static class Brightness
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PHYSICAL_MONITOR
        {
            public IntPtr handle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string description;
        }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);
        [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PHYSICAL_MONITOR[] list);
        [DllImport("dxva2.dll")] static extern bool GetMonitorBrightness(IntPtr monitor, out uint min, out uint current, out uint max);
        [DllImport("dxva2.dll")] static extern bool SetMonitorBrightness(IntPtr monitor, uint value);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] list);

        static readonly object gate = new object();
        static int wanted = -1;
        static bool writing;

        /// <returns>0–100 või -1, kui monitor ei luba heledust muuta. Aeglane, kutsu taustalõimes.</returns>
        public static int Read()
        {
            lock (gate)
            {
                int result = Ddc(-1);
                if (result >= 0) return result;
                try
                {
                    dynamic wmi = Marshal.BindToMoniker("winmgmts:\\\\.\\root\\wmi");
                    foreach (dynamic o in wmi.ExecQuery("SELECT * FROM WmiMonitorBrightness")) return (int)o.CurrentBrightness;
                }
                catch { }
                return -1;
            }
        }

        /// <summary>Saadab uue väärtuse taustal; liuguri lohistamisel loeb ainult viimane.</summary>
        public static void Write(int percent)
        {
            lock (typeof(Brightness))
            {
                wanted = Math.Max(0, Math.Min(100, percent));
                if (writing) return;
                writing = true;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                while (true)
                {
                    int value;
                    lock (typeof(Brightness))
                    {
                        value = wanted;
                        wanted = -1;
                        if (value < 0) { writing = false; return; }
                    }
                    try
                    {
                        lock (gate)
                        {
                            if (Ddc(value) < 0)
                            {
                                dynamic wmi = Marshal.BindToMoniker("winmgmts:\\\\.\\root\\wmi");
                                foreach (dynamic o in wmi.ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods")) o.WmiSetBrightness(1, value);
                            }
                        }
                    }
                    catch { }
                }
            });
        }

        /// <summary>set = -1 loeb, muidu kirjutab. Tagastab -1, kui DDC/CI ei tööta.</summary>
        static int Ddc(int set)
        {
            try
            {
                IntPtr monitor = MonitorFromWindow(IntPtr.Zero, 1);   // peamine ekraan
                uint count;
                if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out count) || count == 0) return -1;
                PHYSICAL_MONITOR[] list = new PHYSICAL_MONITOR[count];
                if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, list)) return -1;
                try
                {
                    int result = -1;
                    foreach (PHYSICAL_MONITOR m in list)
                    {
                        uint min, current, max;
                        if (!GetMonitorBrightness(m.handle, out min, out current, out max) || max <= min) continue;
                        if (set >= 0)
                        {
                            if (SetMonitorBrightness(m.handle, min + (uint)((max - min) * set / 100))) result = set;
                        }
                        else result = (int)((current - min) * 100 / (max - min));
                    }
                    return result;
                }
                finally { DestroyPhysicalMonitors(count, list); }
            }
            catch { return -1; }
        }
    }

    /// <summary>Windows Runtime kutsed peegelduse kaudu (nii ei vaja ehitamine Windows SDK-d).</summary>
    internal static class WinRt
    {
        static MethodInfo asTask;

        public static Type Find(string name)
        {
            string ns = name.Substring(0, name.LastIndexOf('.'));
            try { return Type.GetType(name + ", " + ns + ", ContentType=WindowsRuntime"); }
            catch { return null; }
        }

        public static object Await(object operation, Type resultType)
        {
            if (asTask == null)
            {
                Assembly asm = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
                foreach (MethodInfo m in asm.GetType("System.WindowsRuntimeSystemExtensions").GetMethods())
                {
                    ParameterInfo[] p = m.GetParameters();
                    if (m.Name == "AsTask" && m.IsGenericMethodDefinition && p.Length == 1 && p[0].ParameterType.Name == "IAsyncOperation`1")
                    { asTask = m; break; }
                }
            }
            Task task = (Task)asTask.MakeGenericMethod(resultType).Invoke(null, new object[] { operation });
            if (!task.Wait(6000)) throw new TimeoutException();
            return task.GetType().GetProperty("Result").GetValue(task, null);
        }
    }

    /// <summary>Wi-Fi ja Bluetooth sisse/välja. Kõik kutsed taustalõimes.</summary>
    internal static class Radios
    {
        public const int WiFi = 1, Bluetooth = 3;
        static bool logged;

        static void LogOnce(Exception ex)
        {
            if (logged) return;   // lugemine kordub iga paari sekundi tagant: ära täida logi
            logged = true;
            Program.Log(ex);
        }

        static IEnumerable All(out Type radio)
        {
            radio = WinRt.Find("Windows.Devices.Radios.Radio");
            if (radio == null) return new object[0];
            Type access = WinRt.Find("Windows.Devices.Radios.RadioAccessStatus");
            WinRt.Await(radio.GetMethod("RequestAccessAsync").Invoke(null, null), access);
            return (IEnumerable)WinRt.Await(radio.GetMethod("GetRadiosAsync").Invoke(null, null),
                typeof(IReadOnlyList<>).MakeGenericType(radio));
        }

        /// <summary>-1 = seadet pole (või ei saa lugeda), 0 = väljas, 1 = sees.</summary>
        public static void Read(out int wifi, out int bluetooth)
        {
            wifi = -1;
            bluetooth = -1;
            try
            {
                Type radio;
                foreach (object r in All(out radio))
                {
                    int kind = Convert.ToInt32(radio.GetProperty("Kind").GetValue(r, null));
                    int on = Convert.ToInt32(radio.GetProperty("State").GetValue(r, null)) == 1 ? 1 : 0;
                    if (kind == WiFi) wifi = Math.Max(wifi, on);
                    else if (kind == Bluetooth) bluetooth = Math.Max(bluetooth, on);
                }
            }
            catch (Exception ex) { LogOnce(ex); }
        }

        public static void Set(int which, bool on)
        {
            try
            {
                Type radio;
                IEnumerable all = All(out radio);
                Type state = WinRt.Find("Windows.Devices.Radios.RadioState");
                Type access = WinRt.Find("Windows.Devices.Radios.RadioAccessStatus");
                foreach (object r in all)
                {
                    if (Convert.ToInt32(radio.GetProperty("Kind").GetValue(r, null)) != which) continue;
                    object op = radio.GetMethod("SetStateAsync").Invoke(r, new object[] { Enum.ToObject(state, on ? 1 : 2) });
                    WinRt.Await(op, access);
                }
            }
            catch (Exception ex) { LogOnce(ex); }
        }
    }

    /// <summary>Mobiilne leviala. Kõik kutsed taustalõimes.</summary>
    internal static class Hotspot
    {
        static object Manager(out Type type)
        {
            type = WinRt.Find("Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager");
            Type info = WinRt.Find("Windows.Networking.Connectivity.NetworkInformation");
            Type profileType = WinRt.Find("Windows.Networking.Connectivity.ConnectionProfile");
            if (type == null || info == null || profileType == null) return null;
            object profile = info.GetMethod("GetInternetConnectionProfile", Type.EmptyTypes).Invoke(null, null);
            if (profile == null) return null;
            return type.GetMethod("CreateFromConnectionProfile", new Type[] { profileType }).Invoke(null, new object[] { profile });
        }

        /// <returns>-1 = ei saa lugeda, 0 = väljas, 1 = sees.</returns>
        public static int Read()
        {
            try
            {
                Type type;
                object manager = Manager(out type);
                if (manager == null) return -1;
                int state = Convert.ToInt32(type.GetProperty("TetheringOperationalState").GetValue(manager, null));
                return state == 1 ? 1 : 0;
            }
            catch { return -1; }
        }

        public static bool Set(bool on)
        {
            try
            {
                Type type;
                object manager = Manager(out type);
                Type result = WinRt.Find("Windows.Networking.NetworkOperators.NetworkOperatorTetheringOperationResult");
                if (manager == null || result == null) return false;
                object op = type.GetMethod(on ? "StartTetheringAsync" : "StopTetheringAsync", Type.EmptyTypes).Invoke(manager, null);
                object r = WinRt.Await(op, result);
                return Convert.ToInt32(result.GetProperty("Status").GetValue(r, null)) == 0;
            }
            catch (Exception ex) { Program.Log(ex); return false; }
        }
    }

    /// <summary>Ekraanid: peamise ekraani nimi ja HDR (Windowsi DisplayConfig).</summary>
    internal static class Displays
    {
        [StructLayout(LayoutKind.Sequential)]
        struct LUID { public uint low; public int high; }

        [StructLayout(LayoutKind.Sequential)]
        struct PathInfo
        {
            public LUID sourceAdapter; public uint sourceId, sourceMode, sourceStatus;
            public LUID targetAdapter; public uint targetId, targetMode, technology, rotation, scaling, refreshNum, refreshDen, scanLine;
            public int available; public uint targetStatus, flags;
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        struct ModeInfo
        {
            [FieldOffset(0)] public uint infoType;
            [FieldOffset(28)] public int x;
            [FieldOffset(32)] public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Header { public int type; public int size; public LUID adapter; public uint id; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TargetName
        {
            public Header header;
            public uint flags, technology;
            public ushort manufacturer, product;
            public uint connector;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string path;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ColorInfo { public Header header; public uint value, encoding, bits; }

        [StructLayout(LayoutKind.Sequential)]
        struct ColorState { public Header header; public uint value; }

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PathInfo[] pathList, ref uint modes, [Out] ModeInfo[] modeList, IntPtr topology);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int DisplayConfigGetDeviceInfo(ref TargetName info);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref ColorInfo info);
        [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref ColorState info);

        /// <summary>Ühendatud ekraanid, peamine esimesena.</summary>
        static List<PathInfo> Active()
        {
            List<PathInfo> result = new List<PathInfo>();
            uint pathCount, modeCount;
            if (GetDisplayConfigBufferSizes(2, out pathCount, out modeCount) != 0) return result;
            PathInfo[] paths = new PathInfo[pathCount];
            ModeInfo[] modes = new ModeInfo[modeCount];
            if (QueryDisplayConfig(2, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0) return result;
            for (int i = 0; i < pathCount; i++)
            {
                uint m = paths[i].sourceMode;
                bool primary = m < modeCount && modes[m].x == 0 && modes[m].y == 0;
                if (primary) result.Insert(0, paths[i]);
                else result.Add(paths[i]);
            }
            return result;
        }

        static Header HeaderFor(int type, int size, PathInfo p)
        {
            Header h = new Header();
            h.type = type; h.size = size; h.adapter = p.targetAdapter; h.id = p.targetId;
            return h;
        }

        public static string PrimaryName()
        {
            try
            {
                foreach (PathInfo p in Active())
                {
                    TargetName info = new TargetName();
                    info.header = HeaderFor(2, Marshal.SizeOf(typeof(TargetName)), p);
                    if (DisplayConfigGetDeviceInfo(ref info) == 0 && !string.IsNullOrEmpty(info.name)) return info.name;
                    break;
                }
            }
            catch { }
            return "Ekraan";
        }

        /// <returns>-1 = ükski ekraan ei toeta HDR-i, 0 = väljas, 1 = sees.</returns>
        public static int ReadHdr()
        {
            try
            {
                int result = -1;
                foreach (PathInfo p in Active())
                {
                    ColorInfo info = new ColorInfo();
                    info.header = HeaderFor(9, Marshal.SizeOf(typeof(ColorInfo)), p);
                    if (DisplayConfigGetDeviceInfo(ref info) != 0 || (info.value & 1) == 0) continue;
                    result = Math.Max(result, (info.value & 2) != 0 ? 1 : 0);
                }
                return result;
            }
            catch { return -1; }
        }

        public static void SetHdr(bool on)
        {
            try
            {
                foreach (PathInfo p in Active())
                {
                    ColorInfo info = new ColorInfo();
                    info.header = HeaderFor(9, Marshal.SizeOf(typeof(ColorInfo)), p);
                    if (DisplayConfigGetDeviceInfo(ref info) != 0 || (info.value & 1) == 0) continue;
                    ColorState state = new ColorState();
                    state.header = HeaderFor(10, Marshal.SizeOf(typeof(ColorState)), p);
                    state.value = on ? 1u : 0u;
                    DisplayConfigSetDeviceInfo(ref state);
                }
            }
            catch (Exception ex) { Program.Log(ex); }
        }
    }

    /// <summary>Windowsi tume režiim (sama lüliti, mis Seaded → Isikupärastamine → Värvid).</summary>
    internal static class DarkMode
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr window, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

        public static bool IsOn()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
                    return k != null && Convert.ToInt32(k.GetValue("AppsUseLightTheme", 1)) == 0;
            }
            catch { return false; }
        }

        public static void Set(bool dark)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    k.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
                    k.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { Program.Log(ex); return; }
            // Teavita avatud programme (võib võtta hetke, seepärast taustal)
            ThreadPool.QueueUserWorkItem(delegate
            {
                IntPtr result;
                SendMessageTimeout((IntPtr)0xFFFF, 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 1000, out result);
            });
        }
    }

    /// <summary>Windowsi öövalgus. Ametlikku liidest pole: olek on registris binaarplokina.</summary>
    internal static class NightLight
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\"
            + @"default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

        static byte[] Data()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
                return k == null ? null : k.GetValue("Data") as byte[];
        }

        static bool LooksOn(byte[] d) { return d.Length > 25 && d[18] == 0x15 && d[23] == 0x10 && d[24] == 0x00; }
        static bool LooksOff(byte[] d) { return d.Length > 23 && d[18] == 0x13; }

        /// <returns>-1 = tundmatu kuju (ava Windowsi seade), 0 = väljas, 1 = sees.</returns>
        public static int Read()
        {
            try
            {
                byte[] d = Data();
                if (d == null) return -1;
                return LooksOn(d) ? 1 : (LooksOff(d) ? 0 : -1);
            }
            catch { return -1; }
        }

        /// <summary>Uus plokk vastupidise olekuga või null, kui kuju pole tuttav (siis ei muudeta midagi).</summary>
        static byte[] Flip(byte[] d)
        {
            List<byte> list = new List<byte>(d);
            if (LooksOn(d)) { list.RemoveRange(23, 2); list[18] = 0x13; }
            else if (LooksOff(d)) { list.InsertRange(23, new byte[] { 0x10, 0x00 }); list[18] = 0x15; }
            else return null;
            for (int i = 10; i < 15; i++)   // ajatempel peab kasvama, muidu Windows ei märka muutust
                if (list[i] != 0xFF) { list[i]++; break; }
            return list.ToArray();
        }

        public static bool Toggle()
        {
            try
            {
                byte[] d = Data();
                byte[] next = d == null ? null : Flip(d);
                if (next == null) return false;
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key, true))
                {
                    if (k == null) return false;
                    k.SetValue("Data", next, RegistryValueKind.Binary);
                }
                return true;
            }
            catch (Exception ex) { Program.Log(ex); return false; }
        }
    }

    /// <summary>Võrguühenduse liik: 0 = pole, 1 = kaabel, 2 = Wi-Fi.</summary>
    internal static class Net
    {
        static int kind = 1;
        static string name = "";
        static DateTime read = DateTime.MinValue;
        static volatile bool reading;
        static readonly object gate = new object();

        /// <summary>Annab viimati loetud oleku kohe; uus lugemine käib taustal, sest see võib Windowsis kaua võtta.</summary>
        public static int Kind(out string adapter)
        {
            if (!reading && (DateTime.UtcNow - read).TotalSeconds >= 4)
            {
                reading = true;
                read = DateTime.UtcNow;
                ThreadPool.QueueUserWorkItem(delegate { try { Read(); } finally { reading = false; } });
            }
            lock (gate) { adapter = name; return kind; }
        }

        static void Read()
        {
            int k = 0;
            string found = "";
            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                    {
                        if (k == 0) { k = 2; found = n.Name; }
                    }
                    else if (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet) { k = 1; found = n.Name; }
                }
            }
            catch { }
            lock (gate) { kind = k; name = found; }
        }
    }
}
