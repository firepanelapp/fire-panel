// Reads processor temperature, clocks and voltage with LibreHardwareMonitorLib (MPL 2.0).
// It only reads the processor. The motherboard stays off, because reading its fan chip can change that chip's access settings
// and nobody has confirmed that this is safe next to SignalRGB. No network connection, no commands.
// The numbers go into a small shared block that ordinary programs can read but not change.
//   SensorHelper.exe --serve            shares the numbers once a second, and ends a minute after Fire Panel has closed
//   SensorHelper.exe --probe SECONDS    prints what it can read, then ends
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Diagnostics;
using LibreHardwareMonitor.Hardware;

static class SensorHelper
{
    public const string MapName = @"Global\FirePanelSensors", AppMutex = @"Global\FirePanelSender"; const int Size = 8192, Magic = 0x31535046;
    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

    static int Main(string[] a)
    {
        // Until December 29, 2026 it ran below normal. One busy processor core was enough to make its numbers 7 seconds old. It needs about 0.1% of one core.
        PanelApp.Stamina.On(ProcessPriorityClass.High, 14);
        string mode = a.Length > 0 ? a[0] : "";
        if (mode == "--probe") { int s; return Probe(a.Length > 1 && int.TryParse(a[1], out s) ? Math.Max(2, Math.Min(60, s)) : 10); }
        if (mode == "--serve") return Serve();
        return 1;
    }

    // Processor only. Motherboard, drives, memory modules, graphics cards and fan or light controllers stay off.
    static Computer Open() { var c = new Computer { IsCpuEnabled = true }; c.Open(); return c; }

    static void Collect(IEnumerable<IHardware> all, List<ISensor> to)
    {
        foreach (var h in all) { h.Update(); to.AddRange(h.Sensors); Collect(h.SubHardware, to); }
    }

    static string Text(Computer c)
    {
        var list = new List<ISensor>(); Collect(c.Hardware, list); var b = new StringBuilder(); int size = 0;
        foreach (var s in list)
        {
            var k = s.SensorType; if (k != SensorType.Temperature && k != SensorType.Clock && k != SensorType.Voltage && k != SensorType.Power) continue;
            if (!s.Value.HasValue || float.IsNaN(s.Value.Value) || float.IsInfinity(s.Value.Value)) continue;
            if (s.Hardware.HardwareType != HardwareType.Cpu) continue;
            string line = "cpu|" + k + "|" + s.Name.Replace('|', ' ').Replace('\n', ' ') + "|" + s.Value.Value.ToString("0.###", CultureInfo.InvariantCulture) + "\n";
            int more = Encoding.UTF8.GetByteCount(line); if (size + more > Size - 20) break; size += more; b.Append(line);
        }
        return b.ToString();
    }

    static int Probe(int seconds)
    {
        Computer c = null;
        try
        {
            c = Open(); var end = Stopwatch.StartNew(); string t = "";
            while (end.Elapsed.TotalSeconds < seconds) { Thread.Sleep(1000); t = Text(c); }
            foreach (var h in c.Hardware) { Console.WriteLine("hardware|" + h.HardwareType + "|" + h.Name); foreach (var s in h.SubHardware) Console.WriteLine("chip|" + s.HardwareType + "|" + s.Name); }
            bool good = false; foreach (var line in t.Split('\n')) { double v; if (line.StartsWith("cpu|Temperature|", StringComparison.Ordinal) && line.IndexOf("Distance", StringComparison.Ordinal) < 0 /* older processors have no "CPU Package", only their cores */ && double.TryParse(line.Substring(line.LastIndexOf((char)124) + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 5 && v < 115) good = true; }
            Console.Write(t); Console.WriteLine(good ? "done" : "no valid temperature"); return good ? 0 : 6;
        }
        catch (Exception e) { Console.WriteLine("error|" + e.GetType().Name + "|" + e.Message); return 5; }
        finally { if (c != null) try { c.Close(); } catch (Exception) { } }
    }

    static bool AppRuns()
    {
        Mutex m; try { if (!Mutex.TryOpenExisting(AppMutex, MutexRights.Synchronize, out m) && !Mutex.TryOpenExisting(@"Global\FirePanelWallReads", MutexRights.Synchronize, out m)) return false; m.Dispose(); return true; } catch (UnauthorizedAccessException) { return true; }
    }

    static int Serve()
    {
        var who = new MemoryMappedFileSecurity();
        who.AddAccessRule(new AccessRule<MemoryMappedFileRights>(WindowsIdentity.GetCurrent().User, MemoryMappedFileRights.Read, AccessControlType.Allow));
        who.AddAccessRule(new AccessRule<MemoryMappedFileRights>(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), MemoryMappedFileRights.FullControl, AccessControlType.Allow));
        MemoryMappedFile map;
        try { map = MemoryMappedFile.CreateNew(MapName, Size, MemoryMappedFileAccess.ReadWrite, MemoryMappedFileOptions.None, who, HandleInheritability.None); }
        catch (IOException) { return 3; }                        // already running
        catch (UnauthorizedAccessException) { return 4; }        // not started with admin rights
        Computer c = null; long beat = Stopwatch.GetTimestamp();
        // If a hardware read hangs, end. The panel then shows -- and may start this again. Seconds in which the whole PC slept do not count.
        var dog = new Thread(delegate () { long last = Stopwatch.GetTimestamp(); int still = 0; while (true) { Thread.Sleep(2000); long now = Stopwatch.GetTimestamp(); bool even = now - last < 6 * Stopwatch.Frequency; last = now; if (now - Interlocked.Read(ref beat) < 4 * Stopwatch.Frequency) still = 0; else if (even && ++still >= 14) Process.GetCurrentProcess().Kill(); } }) { IsBackground = true }; dog.Start();
        using (map) using (var v = map.CreateViewAccessor(0, Size))
            try
            {
                c = Open(); int alone = 0, seq = 0;      // turns, not time: after the PC slept for an hour nobody has been away
                while (alone < 60)
                {
                    var bytes = Encoding.UTF8.GetBytes(Text(c));
                    // An odd number means "being written". Readers check it before and after.
                    v.Write(4, ++seq); Thread.MemoryBarrier();
                    v.Write(0, Magic); v.Write(8, (long)GetTickCount64()); v.Write(16, bytes.Length); v.WriteArray(20, bytes, 0, bytes.Length);
                    Thread.MemoryBarrier(); v.Write(4, ++seq);
                    Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp()); if (AppRuns()) alone = 0; else alone++; Thread.Sleep(1000);
                }
                return 0;
            }
            catch (Exception) { return 5; }
            finally { if (c != null) try { c.Close(); } catch (Exception) { } }
    }
}
