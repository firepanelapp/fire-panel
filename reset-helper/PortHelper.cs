// Switches the USB port of the Fire Panel screen on again, in a fraction of a second and without ending Fire Panel.
// On 29 December 2026 a recording of the USB events showed what the freezes under graphics load are: the USB controller of the PC switches the port off by itself (still connected
// and powered, but not enabled), with no reported suspend or overcurrent. The underlying trigger remains undetermined.
// Cycling the port does. That needs admin rights, so this small program waits for Fire Panel to ask, through an event, and does this one thing to this one screen.
// It takes no device, file or port from outside. It ends by itself when Fire Panel has been closed for a minute.
//   PortHelper.exe --check   looks only, changes nothing
//   PortHelper.exe --wait    from the task "Fire Panel Port" only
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

[assembly: System.Reflection.AssemblyTitle("Fire Panel port helper")]
[assembly: System.Reflection.AssemblyVersion("1.0.1.0")]

static class PortHelper
{
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int metric);
    const string Panel = @"USB\VID_1A86&PID_5722\USB35INCHIPSV2", EnumKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\" + Panel;
    static readonly Guid HubClass = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Fire Panel Reset"), LogFile = Path.Combine(Folder, "port.log");
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);


    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node, StringBuilder name, int len, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int count, ref Guid cls, string id, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid cls, string id, [Out] char[] list, int size, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disp, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] input, int inLen, [Out] byte[] output, int outLen, out int used, IntPtr overlap);
    static void Require(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    // The hub this screen hangs on, and its port there. Refuses anything that is not exactly this screen.
    static string Find(out uint node, out int port, out string driver)
    {
        uint parent; Require(CM_Locate_DevNodeW(out node, Panel, 0) == 0, "The screen is not connected."); Require(CM_Get_Parent(out parent, node, 0) == 0, "No hub.");
        var id = new StringBuilder(512); Require(CM_Get_Device_IDW(parent, id, id.Capacity, 0) == 0, "No hub name.");
        string service = Registry.GetValue(EnumKey, "Service", null) as string; bool direct = Same(service, "WINUSB"); Require(direct || Same(service, "usbser"), "Another driver.");      // Windows' WinUSB or its serial driver
        driver = Registry.GetValue(EnumKey, "Driver", null) as string; Require(driver != null && driver.StartsWith(direct ? "{88bae032-5a81-49f0-bc3d-a4ff138216d6}\\" : "{4d36e978-e325-11ce-bfc1-08002be10318}\\", StringComparison.OrdinalIgnoreCase), "Not the expected kind of device.");
        object address = Registry.GetValue(EnumKey, "Address", null); port = address is int ? (int)address : 0; Require(port > 0 && port <= 255, "No port number.");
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
        var k = Ask(h, port, 264, 4096, out used); int actual = BitConverter.ToInt32(k, 4);
        Require(used >= 12 && used <= k.Length && (used & 1) == 0 && actual == used && BitConverter.ToInt32(k, 0) == port &&
            k[used - 2] == 0 && k[used - 1] == 0 && Same(Encoding.Unicode.GetString(k, 8, used - 8).TrimEnd('\0'), driver), "The driver name on that port does not match.");
    }

    // Never two at once: a step that took too long may still end later, and nothing new is begun before that.
    static Thread busy;
    static bool Limited(int ms, Action a) { if (busy != null && busy.IsAlive) throw new InvalidOperationException("The last try is still running."); Exception wrong = null; var t = busy = new Thread(delegate () { try { a(); } catch (Exception e) { wrong = e; } }) { IsBackground = true }; t.Start(); if (!t.Join(ms)) return false; if (wrong != null) throw wrong; return true; }
    static void Note(string s)
    {
        try { if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 200000) { File.Copy(LogFile, LogFile + ".old", true); File.Delete(LogFile); } File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + "  " + s + Environment.NewLine); } catch (Exception) { }
    }
    static bool Works() { uint node, status, problem; return CM_Locate_DevNodeW(out node, Panel, 0) == 0 && CM_Get_DevNode_Status(out status, out problem, node, 0) == 0 && problem == 0 && (status & 8) != 0; }
    static int surePort;      // the place that was confirmed last, while the screen worked
    static void Look() { uint node; int port; string driver, hub = Find(out node, out port, out driver); using (var h = CreateFileW(hub, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) { if (h.IsInvalid) throw new Win32Exception(); Confirm(h, port, driver); } surePort = port; }
    static readonly Queue<DateTime> done = new Queue<DateTime>();
    // Admission has a single winner. A submitted device request cannot be recalled.
    sealed class Admission {
        int state;
        public bool Begin(long elapsed) {
            if (elapsed >= 2200) { Cancel(); return false; }
            return Interlocked.CompareExchange(ref state,1,0)==0;
        }
        public bool Cancel() {return Interlocked.CompareExchange(ref state,2,0)!=1;}
        public bool Started {get{return Thread.VolatileRead(ref state)==1;}}
    }
    static string Cycle()
    {
        lock (done) { while (done.Count > 0 && (DateTime.UtcNow - done.Peek()).TotalMinutes > 10) done.Dequeue(); if (done.Count >= 150) return "Too often in ten minutes. Nothing was done."; }      // then something else is wrong
        if (GetSystemMetrics(0x2000) != 0) return "Windows is closing. Nothing was done.";
        var w = Stopwatch.StartNew(); int port = 0; long asked = 0; var gate = new Admission(); Exception cycleError = null;
        // The place is confirmed on the same handle right before the port is cycled. When that took too long, it is not cycled any more. All in all this is shorter than the six seconds Fire Panel waits.
        bool cycled = Limited(2200, delegate
        {
            uint node; string driver, hub = Find(out node, out port, out driver);
            using (var h = CreateFileW(hub, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) throw new Win32Exception(); Confirm(h, port, driver); asked = w.ElapsedMilliseconds; if (!gate.Begin(asked)) return;
                try { lock (done) done.Enqueue(DateTime.UtcNow); int used; Ask(h, port, 273, 8, out used); } catch (Exception e) { cycleError = e; throw; }
            }
        });
        if (!cycled) {
            if (gate.Cancel()) return "Confirmation timed out. No cycle requested.";
            // Avoid signaling completion to the sender while an admitted request is in flight.
            if (!busy.Join(2500)) return "Cycle still pending. Outcome unknown.";
            if (cycleError != null) throw new IOException("Late cycle failed: " + cycleError.Message, cycleError); return "Cycle exceeded its normal deadline. Recheck port status.";
        }
        if (!gate.Started) return "Confirmation exceeded deadline. No cycle requested."; long at = w.ElapsedMilliseconds;
        while (Works() && w.ElapsedMilliseconds - at < 500) Thread.Sleep(3); long away = w.ElapsedMilliseconds; while (!Works() && w.ElapsedMilliseconds - at < 3000) Thread.Sleep(5);
        return "Port " + port + " was switched on again: asked " + asked + " ms, cycled " + at + " ms, away " + away + " ms, " + (Works() ? "back " : "NOT back ") + w.ElapsedMilliseconds + " ms.";
    }
    static bool Open() { Mutex sender; try { if (!Mutex.TryOpenExisting(@"Global\FirePanelSender", out sender)) return false; sender.Dispose(); return true; } catch (UnauthorizedAccessException) { return true; } }
    static int Main(string[] a)
    {
        if (a.Length != 1 || (a[0] != "--check" && a[0] != "--wait")) return 1;
        if (a[0] == "--check") try { Look(); Console.WriteLine("The screen was found on port " + surePort + ". Nothing was changed."); return 0; } catch (Exception e) { Console.WriteLine(e.Message); return 2; }
        if (!Same(Process.GetCurrentProcess().MainModule.FileName, Path.Combine(Folder, "PortHelper.exe")) || !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 4;
        bool first; using (var only = new Mutex(true, @"Local\FirePanelPortHelper", out first))
        {
            if (!first) return 5; EventWaitHandle ask = null, ready = null, here = null;
            for (int i = 0; i < 50 && here == null; i++) try { ask = EventWaitHandle.OpenExisting(@"Local\FirePanelPortAsk"); ready = EventWaitHandle.OpenExisting(@"Local\FirePanelPortDone"); here = EventWaitHandle.OpenExisting(@"Local\FirePanelPortHere"); } catch (WaitHandleCannotBeOpenedException) { if (ask != null) ask.Dispose(); if (ready != null) ready.Dispose(); ask = ready = null; Thread.Sleep(100); }
            if (here == null) return 6; using (ask) using (ready) using (here) { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High; try { Look(); } catch (Exception e) { Note("The screen was not found yet: " + e.Message); }
            Note("Waiting. " + (surePort > 0 ? "The screen is on port " + surePort + "." : "")); here.Set(); int alone = 0;
            try { while (alone < 6) { if (ask.WaitOne(10000)) { string s; try { s = Cycle(); } catch (Exception e) { s = "Not done: " + e.Message; } ready.Set(); Note(s); alone = 0; } else alone = Open() ? 0 : alone + 1; } } finally { here.Reset(); }
            Note("Fire Panel is closed. Ended."); return 0; }
        }
    }
}



