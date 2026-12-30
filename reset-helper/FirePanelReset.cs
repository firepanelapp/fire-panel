// Resets the Fire Panel screen after a full freeze, without unplugging it.
// When the stuck copy does not end, its USB port is cycled first, as if the cable was pulled: that frees it in seconds instead of up to a minute.
// When Windows lost the screen altogether, the port it was on last is cycled, but only if Windows says that whatever is there failed to start.
// It takes no device, file or port from outside and only ever touches this one screen:
// wait for the stuck copy to end, switch the device off in Windows, cycle its own USB port, switch it on again, start Fire Panel.
// On 28 December 2026 exactly these steps brought the frozen screen back. The switching off is never permanent, so a restart also turns it on.
//   FirePanelReset.exe --check    looks only, changes nothing
//   FirePanelReset.exe --reset    from the task "Fire Panel Reset" only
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
using Microsoft.Win32.SafeHandles;

[assembly: System.Reflection.AssemblyTitle("Fire Panel screen reset")]
[assembly: System.Reflection.AssemblyVersion("1.2.3.0")]

static class FirePanelReset
{
    const string Panel = @"USB\VID_1A86&PID_5722\USB35INCHIPSV2", EnumKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\" + Panel;
    static readonly Guid HubClass = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Fire Panel Reset"), LogFile = Path.Combine(Folder, "reset.log");
    static bool real;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Disable_DevNode(uint node, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Enable_DevNode(uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node, StringBuilder name, int len, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int count, ref Guid cls, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid cls, string id, [Out] char[] list, int size, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disp, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] input, int inLen, [Out] byte[] output, int outLen, out int used, IntPtr overlap);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int metric);

    static void Require(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    static void Note(string s)
    {
        if (!real) { Console.WriteLine(s); return; }
        try { if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 200000) { File.Copy(LogFile, LogFile + ".old", true); File.Delete(LogFile); } File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + s + Environment.NewLine); } catch (Exception) { }
    }

    // The hub this screen hangs on, and its port there. Refuses anything that is not exactly this screen.
    static string Find(out uint node, out int port, out string driver)
    {
        uint parent; Require(CM_Locate_DevNodeW(out node, Panel, 0) == 0, "The screen is not connected."); Require(CM_Get_Parent(out parent, node, 0) == 0, "No hub.");
        var id = new StringBuilder(512); Require(CM_Get_Device_IDW(parent, id, id.Capacity, 0) == 0, "No hub name.");
        string service = Registry.GetValue(EnumKey, "Service", null) as string; bool direct = Same(service, "WINUSB"); Require(direct || Same(service, "usbser"), "Another driver.");      // Windows' WinUSB or its serial driver
        driver = Registry.GetValue(EnumKey, "Driver", null) as string; Require(driver != null && driver.StartsWith(direct ? "{88bae032-5a81-49f0-bc3d-a4ff138216d6}\\" : "{4d36e978-e325-11ce-bfc1-08002be10318}\\", StringComparison.OrdinalIgnoreCase), "Not the expected kind of device.");
        port = (int)Registry.GetValue(EnumKey, "Address", 0); Require(port > 0 && port <= 255, "No port number.");
        var cls = HubClass; int n; Require(CM_Get_Device_Interface_List_SizeW(out n, ref cls, id.ToString(), 0) == 0 && n > 1 && n <= 4096, "The hub is not available.");
        var names = new char[n]; Require(CM_Get_Device_Interface_ListW(ref cls, id.ToString(), names, n, 0) == 0, "The hub cannot be asked.");
        var paths = new string(names).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries); Require(paths.Length == 1, "More than one hub."); return paths[0];
    }
    static byte[] Ask(SafeFileHandle h, int port, int op, int len, out int used)
    {
        var o = new byte[len]; var i = new byte[len]; BitConverter.GetBytes(port).CopyTo(i, 0);
        if (!DeviceIoControl(h, (uint)(0x220000 | (op << 2)), i, len, o, len, out used, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error()); return o;
    }
    static void Confirm(SafeFileHandle h, int port, string driver)
    {
        int used; var s = Ask(h, port, 274, 4096, out used);
        Require(used >= 35 && BitConverter.ToInt32(s, 0) == port && s[4] == 18 && s[5] == 1 && BitConverter.ToUInt16(s, 12) == 0x1A86 && BitConverter.ToUInt16(s, 14) == 0x5722 && s[24] == 0 && BitConverter.ToUInt32(s, 31) == 1, "Another device is on that port.");
        var k = Ask(h, port, 264, 4096, out used); Require(used >= 12 && Same(Encoding.Unicode.GetString(k, 8, used - 8).TrimEnd('\0'), driver), "The driver name on that port does not match.");
    }

    // Asking the hub about a screen that hangs takes 26 seconds (measured on 28 December 2026), because it asks the screen itself. A healthy device answers at once,
    // so no answer within 1.5 seconds means that this really is the one that hangs. Windows itself has already said which hub and port it is on (Find).
    static bool Limited(int ms, Action a) { Exception wrong = null; var t = new Thread(delegate () { try { a(); } catch (Exception e) { wrong = e; } }) { IsBackground = true }; t.Start(); if (!t.Join(ms)) return false; if (wrong != null) throw wrong; return true; }
    static bool PullAway()
    {
        uint node; int port; string driver, path = Find(out node, out port, out driver); var clock = Stopwatch.StartNew();
        bool sure = Limited(1500, delegate { using (var hub = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { if (hub.IsInvalid) throw new Win32Exception(); Confirm(hub, port, driver); } });
        bool done = Limited(45000, delegate { using (var hub = CreateFileW(path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { if (hub.IsInvalid) throw new Win32Exception(); int used; Ask(hub, port, 273, 8, out used); } });
        Note("The old copy hangs. Port " + port + (done ? " was cycled under it" : " could not be cycled") + " after " + clock.ElapsedMilliseconds + " ms" + (sure ? "." : ", the screen itself gave no answer.")); return done;
    }

    static bool Works() { uint node, status, problem; return CM_Locate_DevNodeW(out node, Panel, 0) == 0 && CM_Get_DevNode_Status(out status, out problem, node, 0) == 0 && problem == 0 && (status & 8) != 0; }
    static bool TurnOn()
    {
        for (int i = 0; i < 30; i++)
        {
            uint node; if (Works()) return true;
            if (CM_Locate_DevNodeW(out node, Panel, 0) == 0) CM_Enable_DevNode(node, 0);
            Thread.Sleep(500);
        }
        return Works();
    }
    // Where the screen was last. Written only here, in a folder that needs admin rights.
    static readonly string LastFile = Path.Combine(Folder, "last.txt");
    static void Seen(string path, int port) { try { File.WriteAllLines(LastFile, new[] { path, port.ToString() }); } catch (Exception) { } }
    static string FindSoon(out uint node, out int port, out string driver, int ms)
    {
        var clock = Stopwatch.StartNew(); while (true) try { string p = Find(out node, out port, out driver); Seen(p, port); return p; } catch (InvalidOperationException) { if (clock.ElapsedMilliseconds >= ms) throw; Thread.Sleep(300); }
    }
    static void Revive()
    {
        if (!File.Exists(LastFile)) { Note("The screen is not connected."); return; } var l = File.ReadAllLines(LastFile); int port; if (l.Length < 2 || !int.TryParse(l[1], out port) || port < 1 || port > 255) return;
        using (var hub = CreateFileW(l[0], 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (hub.IsInvalid) { Note("Its hub is not there."); return; } int used; var s = Ask(hub, port, 274, 4096, out used); int state = used >= 35 ? BitConverter.ToInt32(s, 31) : 0;
            if (state < 2 || state > 4) { Note(state == 0 ? "Nothing is plugged in there. Nothing was changed." : "The port is used by something else. Nothing was changed."); return; }
            Ask(hub, port, 273, 8, out used); Note("Whatever is on port " + port + " did not start (" + state + "). The port was cycled.");
        }
        for (int i = 0; i < 30 && !Works(); i++) Thread.Sleep(500);
    }
    static bool Gone(int[] old, int ms)
    {
        var clock = Stopwatch.StartNew(); while (true) { var now = Copies(); int left = 0; foreach (int p in old) if (Array.IndexOf(now, p) >= 0) left++; if (left == 0) return true; if (clock.ElapsedMilliseconds >= ms) return false; Thread.Sleep(200); }
    }
    static int[] Copies() { var l = new List<int>(); foreach (var p in Process.GetProcessesByName("Fire Panel")) { l.Add(p.Id); p.Dispose(); } return l.ToArray(); }

    static int Settle()
    {
        // USB enumeration may still be finishing. Give the sender a stable device.
        // Never disable a screen that has just reappeared in this recovery.
        for(int i=0;i<10 && !Works();i++) Thread.Sleep(500);
        if(!Works()){ Note("No panel after port recovery.");return 3; }
        Thread.Sleep(2200);
        bool ok=Works(); Note(ok?"Panel enumerated. Skipped a second port cycle.":"Panel disappeared during startup.");
        return ok?0:3;
    }
    static int Main(string[] a)
    {
        if (a.Length != 1 || (a[0] != "--check" && a[0] != "--reset")) return 1; PanelApp.Stamina.On(ProcessPriorityClass.High, 8);
        uint node; int port; string driver, path;
        try
        {
            if (a[0] == "--check")
            {
                path = Find(out node, out port, out driver); using (var hub = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { if (hub.IsInvalid) throw new Win32Exception(); Confirm(hub, port, driver); }
                Seen(path, port); Note("The screen was found on port " + port + ". Nothing was changed."); return 0;
            }
            if (!Same(Process.GetCurrentProcess().MainModule.FileName, Path.Combine(Folder, "FirePanelReset.exe")) || !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 4;
            if (File.Exists(LogFile) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(LogFile)).TotalSeconds < 20) return 5;
            if (GetSystemMetrics(0x2000) != 0) return 6;
            real = true; Note("Reset asked for.");
            // A stuck copy holds the device until Windows gives up its last write, up to about a minute. Pulling the port away under it ends that wait.
            // New copies stay away while this runs.
            bool pulled=false; var old = Copies(); bool free = Gone(old, 2500);
            if (!free)
            {
                try { pulled=PullAway(); }
                catch (Exception e) { Note("The old copy hangs, and the port could not be cycled: " + e.Message); }
                free = Gone(old, 75000);
            }
            Note(free ? "No old copy holds the screen." : "An old copy still holds the screen. Going on anyway."); if (pulled) return Settle(); if (CM_Locate_DevNodeW(out node, Panel, 0) != 0) { Thread.Sleep(3000); if (CM_Locate_DevNodeW(out node, Panel, 0) != 0) Revive(); return Settle(); }
            path = FindSoon(out node, out port, out driver, 8000);
            try
            {
                using (var hub = CreateFileW(path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (hub.IsInvalid) throw new Win32Exception(); Confirm(hub, port, driver);
                    int off = CM_Disable_DevNode(node, 0); Note("Device off: " + off + "."); Thread.Sleep(1500);      // flag 0: only until the next start of the PC
                    int used; Ask(hub, port, 273, 8, out used); Note("Port " + port + " was cycled."); Thread.Sleep(2000);
                }
            }
            finally { Note(TurnOn() ? "Device on and working." : "ATTENTION: the device did not come back."); }
            return Works() ? 0 : 3;
        }
        catch (Exception e) { Note("Stopped: " + e.Message); return 2; }
        finally
        {
            if (real) try { using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"Fire Panel\"") { UseShellExecute = false, CreateNoWindow = true })) { } } catch (Exception) { }
        }
    }
}
