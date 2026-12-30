// Keeps Fire Panel running evenly while the PC is under full load: stress tests, benchmarks, memory tests, unstable overclocks.
// It only changes how Windows treats Fire Panel's own programs. Nothing else on the PC is touched.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PanelApp
{
    public static class Stamina
    {
        [StructLayout(LayoutKind.Sequential)] struct Throttle { public uint Version, Control, State; }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct Privilege { public uint Count; public long Luid; public uint Attributes; }
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(IntPtr h, int kind, ref Throttle t, int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(IntPtr h, int kind, ref uint v, int size);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessWorkingSetSizeEx(IntPtr h, IntPtr least, IntPtr most, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessWorkingSetSizeEx(IntPtr h, out IntPtr least, out IntPtr most, out uint flags);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool LookupPrivilegeValueW(string system, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr token, bool none, ref Privilege p, int size, IntPtr was, IntPtr needed);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        // keepMb: so much of its memory stays in RAM, also when a memory test takes everything else.
        // Every step may fail on some Windows. Then the program simply runs as it did before.
        public static void On(ProcessPriorityClass rank, int keepMb)
        {
            try { Process.GetCurrentProcess().PriorityClass = rank; } catch (Exception) { }
            // No energy saving for this program: no slow cores only, and its short pauses stay short without a window in front. (4: power throttling.)
            try { var t = new Throttle { Version = 1, Control = 5, State = 0 }; if (!SetProcessInformation(GetCurrentProcess(), 4, ref t, 12)) { t.Control = 1; SetProcessInformation(GetCurrentProcess(), 4, ref t, 12); } } catch (Exception) { }
            try { uint normal = 5; SetProcessInformation(GetCurrentProcess(), 0, ref normal, 4); } catch (Exception) { }      // memory priority: tasks of Windows' scheduler start with less
            try
            {
                IntPtr token; if (OpenProcessToken(GetCurrentProcess(), 0x28, out token)) { var p = new Privilege { Count = 1, Attributes = 2 }; if (LookupPrivilegeValueW(null, "SeIncreaseWorkingSetPrivilege", out p.Luid)) AdjustTokenPrivileges(token, false, ref p, 0, IntPtr.Zero, IntPtr.Zero); CloseHandle(token); }
                SetProcessWorkingSetSizeEx(GetCurrentProcess(), new IntPtr(keepMb * 1048576L), new IntPtr(Math.Max(1024, keepMb * 4) * 1048576L), 1 | 8);      // the lower limit is kept, the upper one is not enforced
            }
            catch (Exception) { }
        }
        // How much of its memory Windows has to leave in RAM. 0: no promise.
        public static int KeptMb { get { IntPtr a, b; uint f; return GetProcessWorkingSetSizeEx(GetCurrentProcess(), out a, out b, out f) && (f & 1) != 0 ? (int)(a.ToInt64() / 1048576) : 0; } }

        // The number of this start of Windows. Another number than last time means that the PC went off in between, for example by a blue screen.
        public static string BootId()
        {
            try { object v = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "BootId", null); if (v != null) return v.ToString(); } catch (Exception) { }
            return "t" + (DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond - (long)GetTickCount64()) / 600000;      // the time of the start, in steps of ten minutes
        }

        // Written to a second file first, right down to the drive, and then put in place in one go. A blue screen a moment later leaves the old file or the new one, never an empty one.
        public static void Write(string file, string text, Encoding how, string ending = ".part")
        {
            string part = file + ending; var b = how.GetBytes(text); var head = how.GetPreamble();
            using (var f = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(head, 0, head.Length); f.Write(b, 0, b.Length); f.Flush(true); }
            if (File.Exists(file)) File.Replace(part, file, null); else File.Move(part, file);
        }
        // A virus scanner or a backup holds a small file for a moment now and then. So writing and reading are tried again, for at most a quarter of a second.
        // While a new file is put in place Windows says for an instant that there is none. Then the second file is still there, or the first one is there again.
        static bool Coming(string file) { return File.Exists(file + ".part") || File.Exists(file + ".new") || File.Exists(file); }
        public static bool There(string file) { for (int n = 0; n < 9; n++) { if (File.Exists(file)) return true; if (!Coming(file)) return false; Thread.Sleep(5); } return File.Exists(file); }
        static bool Wait(Exception e, int n, string file) { if (e is DirectoryNotFoundException || e is FileNotFoundException && (file == null || !Coming(file)) || n >= (e is IOException ? 9 : e is UnauthorizedAccessException ? 3 : 0)) return false; Thread.Sleep(25); return true; }
        public static void Sure(string file, string text, Encoding how = null) { for (int n = 0; ; n++) try { Write(file, text, how ?? new UTF8Encoding(false)); return; } catch (Exception e) { if (!Wait(e, n, null)) throw; } }
        public static T Again<T>(string file, Func<T> read) { for (int n = 0; ; n++) try { return read(); } catch (Exception e) { if (!Wait(e, n, file)) throw; } }
        public static string[] Lines(string file) { return Again(file, () => File.ReadAllLines(file)); }
    }

    // The time for pauses and waiting, which only goes forward. The clock of a PC does not: with Windows and Linux on one PC, or an empty battery on the board, it is set
    // by hours right after the start. Everything that was to happen "in five seconds" would then wait for hours.
    public static class Steady
    {
        static readonly DateTime began = DateTime.UtcNow; static readonly Stopwatch run = Stopwatch.StartNew(); internal static TimeSpan Ahead; /* for tests */ public static DateTime Now { get { return began + run.Elapsed + Ahead; } }
    }

    // Numbers and dates in files, logs and tasks are written the same way on every PC. In Thailand the year is 2569, in Denmark and Finland a time is written 11.30.00, and Windows understands neither.
    public static class Plainly
    {
        public static void Write() { var c = System.Globalization.CultureInfo.InvariantCulture; System.Globalization.CultureInfo.DefaultThreadCurrentCulture = c; Thread.CurrentThread.CurrentCulture = c; }
    }

    // Threads that were left behind because a driver never came back from a call. When it does come back after all, the thread ends and counts no more.
    public static class Strays { public static int Count; }

    // One source of readings on a thread of its own. When a driver hangs, only its own numbers wait, all others go on.
    public sealed class Apart<T> : IDisposable where T : class
    {
        readonly Func<T> work; readonly AutoResetEvent go = new AutoResetEvent(false), done = new AutoResetEvent(false); readonly Thread thread; readonly Stopwatch clock = Stopwatch.StartNew(); T last; long at = -1, since; volatile bool busy, over; bool ended, stray, shut; readonly object gate = new object(); public const int Keep = 20000;
        public Apart(string name, Func<T> work) { this.work = work; thread = new Thread(Run) { IsBackground = true, Name = name, Priority = ThreadPriority.AboveNormal }; thread.SetApartmentState(ApartmentState.MTA); thread.Start(); }
        void Run() { try { Turns(); } finally { lock (gate) { ended = true; if (stray) Interlocked.Decrement(ref Strays.Count); } } }
        void Turns()
        {
            while (true) { go.WaitOne(); if (over) return; try { var r = work(); lock (gate) { last = r; at = clock.ElapsedMilliseconds; } } catch (Exception) { } busy = false; done.Set(); if (over) return; }
        }
        // Waits at most so long for new numbers. After that the last ones count, for at most 20 seconds, then null.
        public T Get(int wait)
        {
            if (!busy) { done.Reset(); Interlocked.Exchange(ref since, clock.ElapsedMilliseconds); busy = true; go.Set(); } done.WaitOne(wait);
            lock (gate) return at >= 0 && clock.ElapsedMilliseconds - at < Keep ? last : null;
        }
        public long Stuck { get { return busy ? clock.ElapsedMilliseconds - Interlocked.Read(ref since) : 0; } }
        public bool End()
        {
            lock (gate) if (shut) return true; over = true; go.Set(); bool out1 = thread.Join(1000);
            lock (gate) { if (out1 || ended) { if (!shut) { shut = true; go.Dispose(); done.Dispose(); } return true; } if (!stray) { stray = true; Interlocked.Increment(ref Strays.Count); } return false; }
        }      // false: it still hangs, so what it uses must not be touched
        public void Dispose() { End(); }
    }
}
