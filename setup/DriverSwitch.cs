// Switches the Fire Panel screen, and only this one device, between two drivers that both ship with Windows.
//   FirePanelDriver.exe --check    looks only, changes nothing
//   FirePanelDriver.exe --direct   Windows' WinUSB driver (winusb.inf, signed by Microsoft)
//   FirePanelDriver.exe --serial   back to Windows' serial driver (usbser.inf, signed by Microsoft)
//   FirePanelDriver.exe --undo     the same as --serial, but stops Fire Panel first and starts it again afterwards
// Nothing is downloaded, no certificate is added and no other device is touched. Changing needs admin rights.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;




static class FirePanelDriver
{
    const string Panel = @"USB\VID_1A86&PID_5722\USB35INCHIPSV2", Way = "{B0A35F0E-6A3B-4C0F-9D5A-51F1E9A8C3D7}";
    const string EnumKey = @"SYSTEM\CurrentControlSet\Enum\" + Panel;
    static readonly Guid UsbDevice = new Guid("88bae032-5a81-49f0-bc3d-a4ff138216d6");
    static string logFile;

    [StructLayout(LayoutKind.Sequential)] struct DevInfo { public int Size; public Guid Class; public uint Node; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct DrvInfo
    {
        public int Size, Type; public IntPtr Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Maker;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Provider;
        public long Date; public ulong Version;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Params
    {
        public int Size, Flags, FlagsEx; public IntPtr Window, Handler, Context, Queue, ClassReserved; public int Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
    }
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr cls, IntPtr window);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiOpenDeviceInfoW(IntPtr set, string id, IntPtr window, int flags, ref DevInfo dev);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstallParamsW(IntPtr set, ref DevInfo dev, ref Params p);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceInstallParamsW(IntPtr set, ref DevInfo dev, ref Params p);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref DevInfo dev, int type);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiEnumDriverInfoW(IntPtr set, ref DevInfo dev, int type, int index, ref DrvInfo drv);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDriverInfoDetailW(IntPtr set, ref DevInfo dev, ref DrvInfo drv, IntPtr detail, int size, out int need);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDriverInfoDetailW")] static extern bool DetailAll(IntPtr set, IntPtr none, ref DrvInfo drv, IntPtr detail, int size, out int need);
    // The name of an entry is translated ("WinUsb Device" is another word on a German Windows), its section and hardware number in the file are not. Found by Antigravity on 29 December 2026.
    // Places in SP_DRVINFO_DETAIL_DATA_W for 64 bit: section 32, hardware number 1576, whole size 1584.
    static bool Fits(IntPtr set, bool all, ref DevInfo dev, ref DrvInfo d, out string what)
    {
        what = "?"; const int room = 16384; IntPtr m = Marshal.AllocHGlobal(room);
        try { for (int i = 0; i < room; i += 8) Marshal.WriteInt64(m, i, 0); Marshal.WriteInt32(m, 1584); int need; if (!(all ? DetailAll(set, IntPtr.Zero, ref d, m, room, out need) : SetupDiGetDriverInfoDetailW(set, ref dev, ref d, m, room, out need))) return false; string section = Marshal.PtrToStringUni(new IntPtr(m.ToInt64() + 32)), id = Marshal.PtrToStringUni(new IntPtr(m.ToInt64() + 1576)); what = section + " " + id; return Fits(section, id, d.Provider); } finally { Marshal.FreeHGlobal(m); }
    }
    internal static bool Fits(string section, string id, string provider) { return string.Equals(id, @"USB\MS_COMP_WINUSB", StringComparison.OrdinalIgnoreCase) && string.Equals(section, "WINUSB", StringComparison.OrdinalIgnoreCase) && provider == "Microsoft"; }
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref DevInfo dev, int what, byte[] data, int size);
    [DllImport("setupapi.dll", SetLastError = true, EntryPoint = "SetupDiCreateDeviceInfoList")] static extern IntPtr ListFor(ref Guid cls, IntPtr window);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInstallParamsW")] static extern bool GetAll(IntPtr set, IntPtr none, ref Params p);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiSetDeviceInstallParamsW")] static extern bool SetAll(IntPtr set, IntPtr none, ref Params p);
    [DllImport("setupapi.dll", SetLastError = true, EntryPoint = "SetupDiBuildDriverInfoList")] static extern bool BuildAll(IntPtr set, IntPtr none, int type);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiEnumDriverInfoW")] static extern bool EnumAll(IntPtr set, IntPtr none, int type, int index, ref DrvInfo drv);
    // Looks into winusb.inf without any device and changes nothing.
    internal static void Peek()
    {
        var c = UsbDevice; IntPtr set = ListFor(ref c, IntPtr.Zero); Need(set != new IntPtr(-1), "No list");
        try
        {
            var p = new Params { Size = Marshal.SizeOf(typeof(Params)) }; Need(GetAll(set, IntPtr.Zero, ref p), "Reading"); p.Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"INF\winusb.inf"); p.Flags |= 0x10000; p.FlagsEx |= 0x800;
            Need(SetAll(set, IntPtr.Zero, ref p), "Choosing"); Need(BuildAll(set, IntPtr.Zero, 1), "Listing"); int fit = 0;
            for (int i = 0; ; i++) { var d = new DrvInfo { Size = Marshal.SizeOf(typeof(DrvInfo)) }; if (!EnumAll(set, IntPtr.Zero, 1, i, ref d)) break; string what; var no = new DevInfo(); bool ok = Fits(set, true, ref no, ref d, out what); Note("  in Windows' file: " + d.Description + " | " + d.Provider + " | " + what); if (ok) fit++; }
            Note("Fitting entries: " + fit + "."); if(fit!=1)throw new InvalidOperationException("Expected one Microsoft WinUSB entry.");
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }
    [DllImport("newdev.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool DiInstallDevice(IntPtr window, IntPtr set, ref DevInfo dev, ref DrvInfo drv, int flags, out bool reboot);
    [DllImport("newdev.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "DiInstallDevice")] static extern bool DiInstallBest(IntPtr window, IntPtr set, ref DevInfo dev, IntPtr none, int flags, out bool reboot);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Disable_DevNode(uint node, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Enable_DevNode(uint node, uint flags);

    static void Note(string s)
    {
        Setup.Note("  " + s); if (logFile == null) return;
        try { File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + s + Environment.NewLine); } catch (Exception) { }
    }
    static void Need(bool ok, string what) { if (!ok) { int c = Marshal.GetLastWin32Error(); throw new InvalidOperationException(what + ": " + new Win32Exception(c).Message + " (0x" + c.ToString("X") + ")"); } }
    static string Service() { using (var k = Registry.LocalMachine.OpenSubKey(EnumKey)) return k == null ? null : k.GetValue("Service") as string; }
    static bool Works() { uint node, status, problem; return CM_Locate_DevNodeW(out node, Panel, 0) == 0 && CM_Get_DevNode_Status(out status, out problem, node, 0) == 0 && problem == 0 && (status & 8) != 0; }
    static bool WorksSoon(int ms) { var w = Stopwatch.StartNew(); while (!Works()) { if (w.ElapsedMilliseconds > ms) return false; Thread.Sleep(200); } return true; }
    static string State() { uint node, status = 0, problem = 0; bool there = CM_Locate_DevNodeW(out node, Panel, 0) == 0 && CM_Get_DevNode_Status(out status, out problem, node, 0) == 0; return "driver " + (Service() ?? "none") + ", " + (!there ? "not connected" : Works() ? "working" : "not working, problem " + problem); }

    static IntPtr Open(out DevInfo dev)
    {
        dev = new DevInfo { Size = Marshal.SizeOf(typeof(DevInfo)) }; IntPtr set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero); Need(set != new IntPtr(-1), "No device list");
        if (!SetupDiOpenDeviceInfoW(set, Panel, IntPtr.Zero, 0, ref dev)) { int c = Marshal.GetLastWin32Error(); SetupDiDestroyDeviceInfoList(set); throw new InvalidOperationException("The screen is not known to Windows (0x" + c.ToString("X") + ")."); }
        return set;
    }
    // Windows' own WinUSB entry out of the one file winusb.inf. It has to be exactly one, and from Microsoft.
    static DrvInfo Pick(IntPtr set, ref DevInfo dev, bool tell)
    {
        var p = new Params { Size = Marshal.SizeOf(typeof(Params)) }; Need(SetupDiGetDeviceInstallParamsW(set, ref dev, ref p), "Reading the settings");
        p.Path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"INF\winusb.inf"); p.Flags |= 0x10000; p.FlagsEx |= 0x800;      // only this one file, and also entries that are not offered for the device
        Need(SetupDiSetDeviceInstallParamsW(set, ref dev, ref p), "Choosing the file"); Need(SetupDiBuildDriverInfoList(set, ref dev, 1), "Listing the drivers");
        var fit = new List<DrvInfo>();
        for (int i = 0; ; i++)
        {
            var d = new DrvInfo { Size = Marshal.SizeOf(typeof(DrvInfo)) }; if (!SetupDiEnumDriverInfoW(set, ref dev, 1, i, ref d)) break;
            string what; bool ok = Fits(set, false, ref dev, ref d, out what); if (tell) Note("  offered: " + d.Description + " | " + d.Maker + " | " + d.Provider + " | " + what); if (ok) fit.Add(d);
        }
        if (fit.Count != 1) throw new InvalidOperationException("Windows offers " + fit.Count + " fitting drivers instead of one."); return fit[0];
    }
    static void Mark(bool on)
    {
        using (var k = Registry.LocalMachine.OpenSubKey(EnumKey + @"\Device Parameters", true))
        { if (k == null) { if (!on) return; throw new InvalidOperationException("The settings of the screen cannot be opened."); } if (on) k.SetValue("DeviceInterfaceGUIDs", new[] { Way }, RegistryValueKind.MultiString); else k.DeleteValue("DeviceInterfaceGUIDs", false); }
    }
    static void Restart()
    {
        uint node; if (CM_Locate_DevNodeW(out node, Panel, 0) != 0) return; int off = CM_Disable_DevNode(node, 0); Thread.Sleep(800);
        for (int i = 0; i < 10 && !Works(); i++) { if (CM_Locate_DevNodeW(out node, Panel, 0) == 0) CM_Enable_DevNode(node, 0); Thread.Sleep(500); } Note("Restarted the device (" + off + "): " + State() + ".");
    }
    static void Direct()
    {
        DevInfo dev; IntPtr set = Open(out dev);
        try
        {
            byte[] before = Encoding.Unicode.GetBytes(dev.Class.ToString("B") + "\0"), cls = Encoding.Unicode.GetBytes(UsbDevice.ToString("B") + "\0"); bool changed = dev.Class != UsbDevice, done = false;
            if (changed) { Need(SetupDiSetDeviceRegistryPropertyW(set, ref dev, 8, cls, cls.Length), "Setting the kind of device"); SetupDiDestroyDeviceInfoList(set); set = IntPtr.Zero; set = Open(out dev); }
            try { var d = Pick(set, ref dev, true); bool reboot; Need(DiInstallDevice(IntPtr.Zero, set, ref dev, ref d, 0, out reboot), "Installing"); done = true; Note("WinUSB is installed" + (reboot ? ", Windows asks for a restart of the PC." : ".")); }
            finally { if (!done && changed && set != IntPtr.Zero) SetupDiSetDeviceRegistryPropertyW(set, ref dev, 8, before, before.Length); }
        }
        finally { if (set != IntPtr.Zero) SetupDiDestroyDeviceInfoList(set); }
        Mark(true); Restart();
    }
    static void Serial()
    {
        Mark(false); DevInfo dev; IntPtr set = Open(out dev);
        try { bool reboot; Need(DiInstallBest(IntPtr.Zero, set, ref dev, IntPtr.Zero, 0, out reboot), "Installing"); Note("Windows' usual driver is back" + (reboot ? ", Windows asks for a restart of the PC." : ".")); }
        finally { SetupDiDestroyDeviceInfoList(set); }
        if (!WorksSoon(4000)) Restart();
    }
    static bool Busy() { foreach (var n in new[] { "Fire Panel", "PanelApp", "FirePanelReset", "UsbMonitor", "UsbMonitorS" }) { var l = Process.GetProcessesByName(n); foreach (var p in l) p.Dispose(); if (l.Length > 0) return true; } return false; }

    internal static bool OriginalSerial(){
        using(var k=Registry.LocalMachine.OpenSubKey(EnumKey+@"\Device Parameters"))
            return string.Equals(Service(),"usbser",StringComparison.OrdinalIgnoreCase) && k!=null && k.GetValue("DeviceInterfaceGUIDs")==null;
    }
    internal static int SwitchForSetup(bool remove) { return InvokeSwitch(new[]{remove?"--serial":"--direct"}); }
    static int InvokeSwitch(string[] a)
    {
        string what = a.Length == 1 ? a[0] : ""; if (what != "--check" && what != "--direct" && what != "--serial" && what != "--undo") return 1;
        try
        {
            if (what == "--check")
            {
                Note("Now: " + State() + "."); DevInfo dev; IntPtr set = Open(out dev); Note("Kind of device now: " + dev.Class + ", sizes " + Marshal.SizeOf(typeof(DevInfo)) + " " + Marshal.SizeOf(typeof(DrvInfo)) + " " + Marshal.SizeOf(typeof(Params)));
                Peek(); try { Pick(set, ref dev, true); Note("The new driver can be chosen."); } catch (Exception e) { Note("Not yet: " + e.Message); } finally { SetupDiDestroyDeviceInfoList(set); } return 0;
            }
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 4;
            logFile = null; Note(what + " asked for. Before: " + State() + ".");
            if (what == "--undo")
            {
                EventWaitHandle stop; foreach (var n in new[] { @"Global\FirePanelStop", @"Local\FirePanelStop" }) if (EventWaitHandle.TryOpenExisting(n, out stop)) { stop.Set(); stop.Dispose(); }
                for (int i = 0; i < 40 && Busy(); i++) Thread.Sleep(500);
            }
            if (Busy()) { Note("Fire Panel is still running. Nothing was changed."); return 5; }
            if (what == "--direct")
            {
                try { Direct(); }
                catch (Exception e) { Note("Did not work: " + e.Message + " Going back."); try { Serial(); } catch (Exception b) { Note("Going back: " + b.Message); } Note("After: " + State() + "."); return 2; }
            }
            else Serial();
            bool ok = WorksSoon(20000) && string.Equals(Service(), what == "--direct" ? "WINUSB" : "usbser", StringComparison.OrdinalIgnoreCase); Note("After: " + State() + "."); return ok ? 0 : 3;
        }
        catch (Exception e) { Note("Stopped: " + e.Message); return 2; }
        finally
        {
            if (what == "--undo") try { using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"Fire Panel\"") { UseShellExecute = false, CreateNoWindow = true })) { } } catch (Exception) { }
        }
    }
}


