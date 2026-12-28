using System;
using System.Collections;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBar
{
    /// <summary>Windowsi helitugevus (Core Audio).</summary>
    internal static class Volume
    {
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

        static IAudioEndpointVolume endpoint;
        static DateTime opened = DateTime.MinValue;

        /// <summary>Vaikeseade võib muutuda (kõrvaklapid), seepärast avatakse aeg-ajalt uuesti. Ainult kasutajaliidese lõimest.</summary>
        static IAudioEndpointVolume Endpoint()
        {
            if ((DateTime.UtcNow - opened).TotalSeconds < 3) return endpoint;
            opened = DateTime.UtcNow;
            endpoint = null;
            try
            {
                IMMDeviceEnumerator list = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDevice device;
                if (list.GetDefaultAudioEndpoint(0, 1, out device) != 0 || device == null) return null;
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                object result;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out result) == 0) endpoint = result as IAudioEndpointVolume;
            }
            catch { }
            return endpoint;
        }

        public static bool TryGet(out double level, out bool muted)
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

        public static void Set(double level)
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

        public static void ToggleMute()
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

    /// <summary>Mis praegu mängib (Spotify, brauser jne).</summary>
    internal static class NowPlaying
    {
        static object manager;

        public static bool Read(out string title, out string artist, out bool playing)
        {
            title = "";
            artist = "";
            playing = false;
            try
            {
                Type managerType = WinRt.Find("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager");
                if (managerType == null) return false;
                if (manager == null) manager = WinRt.Await(managerType.GetMethod("RequestAsync").Invoke(null, null), managerType);
                object session = managerType.GetMethod("GetCurrentSession").Invoke(manager, null);
                if (session == null) return false;
                Type sessionType = WinRt.Find("Windows.Media.Control.GlobalSystemMediaTransportControlsSession");
                Type propsType = WinRt.Find("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties");
                object props = WinRt.Await(sessionType.GetMethod("TryGetMediaPropertiesAsync").Invoke(session, null), propsType);
                title = propsType.GetProperty("Title").GetValue(props, null) as string ?? "";
                artist = propsType.GetProperty("Artist").GetValue(props, null) as string ?? "";
                object info = sessionType.GetMethod("GetPlaybackInfo").Invoke(session, null);
                Type infoType = WinRt.Find("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackInfo");
                playing = Convert.ToInt32(infoType.GetProperty("PlaybackStatus").GetValue(info, null)) == 4;
                return title.Length > 0;
            }
            catch { return false; }
        }
    }

    /// <summary>Võrguühenduse liik: 0 = pole, 1 = kaabel, 2 = Wi-Fi.</summary>
    internal static class Net
    {
        static int kind;
        static string name = "";
        static DateTime read = DateTime.MinValue;

        public static int Kind(out string adapter)
        {
            if ((DateTime.UtcNow - read).TotalSeconds >= 4)
            {
                read = DateTime.UtcNow;
                kind = 0;
                name = "";
                try
                {
                    foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (n.OperationalStatus != OperationalStatus.Up || n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                        if (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                        {
                            if (kind == 0) { kind = 2; name = n.Name; }
                        }
                        else if (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet) { kind = 1; name = n.Name; }
                    }
                }
                catch { }
            }
            adapter = name;
            return kind;
        }
    }
}
