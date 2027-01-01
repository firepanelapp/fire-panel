// Counts the frames a game shows each second, from the notes Windows itself keeps (event tracing, provider DXGI and D3D9).
// It never opens, changes or hooks into a game. No driver, no network, no files. Event tracing needs admin rights.
// While a game is in front it also notes which internet address the game exchanges the most small messages with (provider Kernel-Network, UDP).
// Windows only tells the address and the size, never what is in a message. The address stays in memory and is not written down anywhere.
// The number goes into a small shared block that ordinary programs of this user can read but not change.
//   FrameHelper.exe --serve            shares the number once a second, and ends a minute after Fire Panel has closed
// It also notes when another program (SignalRGB, once a second) asks a USB device for its name, so Fire Panel can leave a gap then.
//   FrameHelper.exe --beat             listens for 12 seconds and shows that beat
//   FrameHelper.exe --probe            shows 60 pictures a second in a hidden window of its own and checks that it counts them
//   FrameHelper.exe --net              plays a game for 10 seconds: asks a public name server 30 times a second and checks that it finds that address
//   FrameHelper.exe --latency FILE     plays a pretend game on the monitor for a few seconds and compares the measured delay with the clock of that game
//   FrameHelper.exe --present SECONDS  only the hidden window part, for a test without admin rights
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class FrameHelper
{
    const string MapName = @"Global\FirePanelFrames", AppMutex = @"Global\FirePanelSender"; static string Session = "Fire Panel Frames"; const int Size = 8192, Magic = 0x31535046;
    static Guid dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), d3d9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9"), usb = new Guid("36da592d-e43a-4e28-af6f-4bc57c5a11e8"), net = new Guid("7dd42a49-5329-4832-8dfd-43d979153a88"), kernel = new Guid("802ec45a-1e99-4b83-9920-87c98277ba9d"), marks = new Guid("0d216f06-82a6-4d49-bc4f-8f38ae56efab");
    static readonly Lag lag = new Lag(); static bool marking, blind;

    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint StartTraceW(out ulong session, string name, IntPtr props);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern uint ControlTraceW(ulong id, string name, IntPtr props, uint what);
    [DllImport("advapi32.dll")] static extern uint EnableTraceEx2(ulong session, ref Guid provider, uint control, byte level, ulong any, ulong all, uint timeout, IntPtr pars);
    [DllImport("advapi32.dll", SetLastError = true)] static extern ulong OpenTraceW(ref Source src);
    [DllImport("advapi32.dll")] static extern uint ProcessTrace(ref ulong handles, uint count, IntPtr begin, IntPtr end);
    [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong handle);
    [StructLayout(LayoutKind.Explicit, Size = 448)] struct Source { [FieldOffset(8)] public IntPtr Name; [FieldOffset(28)] public uint Mode; [FieldOffset(424)] public IntPtr Callback; }
    [StructLayout(LayoutKind.Explicit, Size = 112)] struct Record { [FieldOffset(8)] public uint Tid; [FieldOffset(12)] public uint Pid; [FieldOffset(16)] public long Time; [FieldOffset(24)] public Guid Provider; [FieldOffset(40)] public ushort Id; [FieldOffset(84)] public ushort Extras; [FieldOffset(86)] public ushort Len; [FieldOffset(88)] public IntPtr Extra; [FieldOffset(96)] public IntPtr Data; }
    delegate void OnRecord(ref Record r); static readonly OnRecord handler = Consume;

    [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct Mon { public int Size; public Box All, Work; public uint Flags; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box b);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr m, ref Mon i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);

    // ---- counting ----
    static readonly object gate = new object(); static readonly Dictionary<uint, Dictionary<long, Queue<long>>> shown = new Dictionary<uint, Dictionary<long, Queue<long>>>(); static long newest;
    static void Consume(ref Record r)
    {
        try
        {
            if (r.Provider == kernel) { lag.Kernel(r.Id, r.Pid, r.Tid, r.Time, r.Data, r.Len); return; }
            if (r.Provider == marks) { if (r.Pid == lag.Game) lag.Marker(Lag.NameOf(r.Extra, r.Extras), r.Pid, r.Time, r.Data, r.Len); return; }
            if (r.Provider == usb)
            {
                // Only requests for a text such as the device name. Several within 200 ms are one round.
                if ((r.Id != 20 && r.Id != 23) || r.Len < 176 || r.Data == IntPtr.Zero || Marshal.ReadByte(r.Data, 168) != 128 || Marshal.ReadByte(r.Data, 169) != 6 || Marshal.ReadByte(r.Data, 171) != 3) return;
                lock (gate) { if (rounds.Count == 0 || r.Time - rounds[rounds.Count - 1] > 2000000) { rounds.Add(r.Time); if (rounds.Count > 6) rounds.RemoveAt(0); } } return;
            }
            if (r.Provider == net)
            {
                // Process, size, and the two addresses. One of them is this PC, the other one is out on the internet.
                if ((r.Id != 42 && r.Id != 43) || r.Len < 20 || r.Data == IntPtr.Zero || (uint)Marshal.ReadInt32(r.Data, 0) != watched) return;
                uint a = Number(Marshal.ReadInt32(r.Data, 8)), b = Number(Marshal.ReadInt32(r.Data, 12)), far = Public(a) ? a : Public(b) ? b : 0; if (far == 0) return;
                lock (gate) { Talk t; if (!talks.TryGetValue(far, out t)) { if (talks.Count > 300) return; talks[far] = t = new Talk(); } if (r.Id == 42) t.Sent++; else t.Got++; } return;
            }
            if (blind) return; int result = r.Len >= 4 && r.Data != IntPtr.Zero ? Marshal.ReadInt32(r.Data, 0) : 0;
            if (r.Provider == dxgi) { if (r.Id == 43 || r.Id == 56) { lag.PresentStop(r.Pid, r.Tid, r.Time, result); return; } if (r.Id != 42 && r.Id != 55) return; int at = r.Id == 42 && r.Len == 12 ? 4 : 8; /* a 32-bit game writes shorter addresses, so everything after them comes earlier */ if (r.Len >= at + 4 && r.Data != IntPtr.Zero && (Marshal.ReadInt32(r.Data, at) & 1) != 0) return; }   // 1 means "only a test, nothing shown"
            else if (r.Provider != d3d9) return; else if (r.Id == 2) { lag.PresentStop(r.Pid, r.Tid, r.Time, result); return; } else if (r.Id != 1) return;
            lag.PresentStart(r.Pid, r.Tid, r.Time);
            lock (gate)
            {
                newest = Math.Max(newest, r.Time); bool small = r.Provider == dxgi ? r.Id == 42 && r.Len == 12 : r.Len < 12; Shown(shown, r.Pid, r.Len < 8 || r.Data == IntPtr.Zero ? 0 : small ? Marshal.ReadInt32(r.Data, 0) : Marshal.ReadInt64(r.Data, 0), r.Time);
            }
        }
        catch (Exception) { }
    }

    // ---- the server of the game ----
    sealed class Talk { public int Sent, Got, Steady; public double Rate; }
    static readonly Dictionary<uint, Talk> talks = new Dictionary<uint, Talk>(); static volatile uint watched; static uint server;
    static uint Number(int raw) { uint v = (uint)raw; return v << 24 | (v & 0xFF00) << 8 | (v >> 8 & 0xFF00) | v >> 24; }
    static bool Public(uint a)
    {
        uint x = a >> 24, y = a >> 16 & 255; return !(x == 0 || x == 10 || x == 127 || x >= 224 || (x == 169 && y == 254) || (x == 172 && y >= 16 && y < 32) || (x == 192 && y == 168) || (x == 100 && y >= 64 && y < 128));
    }
    // Once a second. A game server talks both ways without a break. Voice chat and downloads are smaller, or one way only.
    static uint Server(uint pid)
    {
        if (pid != watched)
        {
            watched = pid; lock (gate) { talks.Clear(); server = 0; }
            if (pid != 0) Enable(ref net, 0x10, new ushort[] { 42, 43 }); else EnableTraceEx2(session, ref net, 0, 0, 0, 0, 0, IntPtr.Zero); return 0;
        }
        if (pid == 0) return 0;
        lock (gate)
        {
            uint best = 0; var gone = new List<uint>();
            foreach (var p in talks)
            {
                var t = p.Value; t.Rate = t.Rate * 0.7 + (t.Sent + t.Got) * 0.3; t.Steady = t.Sent >= 5 && t.Got >= 5 ? Math.Min(10, t.Steady + 1) : Math.Max(0, t.Steady - 1); t.Sent = t.Got = 0;
                if (t.Steady >= 5 && (best == 0 || t.Rate > talks[best].Rate)) best = p.Key; if (t.Steady == 0 && t.Rate < 0.1) gone.Add(p.Key);
            }
            Talk now; bool holds = server != 0 && talks.TryGetValue(server, out now) && now.Steady > 0; if (!holds) server = best; else if (best != 0 && best != server && talks[best].Rate > talks[server].Rate * 2) server = best;
            foreach (uint g in gone) if (g != server) talks.Remove(g); return server;
        }
    }

    // Once a second: the steps of the pictures are only collected while something fills the monitor.
    static void Follow(uint pid)
    {
        if (pid != lag.Game) { bool was = lag.Game != 0; lag.Watch(pid); if (pid != 0 && !was) Enable(ref kernel, 1, new ushort[] { 17, 116, 178, 259, 273, 382 }); else if (pid == 0 && was) EnableTraceEx2(session, ref kernel, 0, 0, 0, 0, 0, IntPtr.Zero); }
        bool want = pid != 0 && Lag.Shared(marks, (ushort)session); if (want == marking) return; marking = want; if (want) Enable(ref marks); else EnableTraceEx2(session, ref marks, 0, 0, 0, 0, 0, IntPtr.Zero);
    }

    // Milliseconds of the latest round, but only when the last four came one second apart, give or take 10 ms.
    static readonly List<long> rounds = new List<long>();
    static double? Beat()
    {
        lock (gate)
        {
            int n = rounds.Count; if (n < 4 || DateTime.UtcNow.ToFileTimeUtc() - rounds[n - 1] > 40000000) return null;
            for (int i = n - 3; i < n; i++) if (Math.Abs(rounds[i] - rounds[i - 1] - 10000000) > 100000) return null; return rounds[n - 1] / 1e4;
        }
    }

    // Frames in the last full second of this program, or null when it shows nothing.
    static double? Rate(uint pid)
    {
        lock (gate)
        {
            return Fastest(shown, pid, DateTime.UtcNow.ToFileTimeUtc());
        }
    }
    // Some programs draw into more than one surface at a time, for example a game and its own chat window. Each is counted alone, or they would add up to a rate nobody sees.
    internal static void Shown(Dictionary<uint, Dictionary<long, Queue<long>>> all, uint pid, long surface, long t)
    {
        Dictionary<long, Queue<long>> mine; if (!all.TryGetValue(pid, out mine)) { if (all.Count > 200) all.Clear(); all[pid] = mine = new Dictionary<long, Queue<long>>(); }
        Queue<long> q; if (!mine.TryGetValue(surface, out q)) { if (mine.Count >= 20) { long worst = 0, oldest = long.MaxValue; foreach (var m in mine) { long last = 0; foreach (long x in m.Value) last = x; if (last < oldest) { oldest = last; worst = m.Key; } } mine.Remove(worst); } mine[surface] = q = new Queue<long>(); } q.Enqueue(t); while (q.Count > 0 && t - q.Peek() > FrameRates.Window) q.Dequeue();
    }
    internal static double? Fastest(Dictionary<uint, Dictionary<long, Queue<long>>> all, uint pid, long now)
    {
        long[] winner; return FrameRates.Fastest(all, pid, now, out winner);
    }
    static double? ReportRate(uint pid, long since, out double? low)
    {
        long[] winner; double? rate; long now;
        lock (gate) { now = DateTime.UtcNow.ToFileTimeUtc(); rate = FrameRates.Fastest(shown, pid, now, out winner); }
        low = FrameRates.Low(winner, now, since);
        return rate;
    }

    // The program in front, but only when it fills a whole monitor like a game does. The desktop itself does not count.
    static uint Game()
    {
        var h = GetForegroundWindow(); if (h == IntPtr.Zero) return 0; var name = new StringBuilder(64); GetClassNameW(h, name, 64); if (name.ToString() == "Progman" || name.ToString() == "WorkerW") return 0;
        Box b; var m = new Mon { Size = Marshal.SizeOf(typeof(Mon)) }; if (!GetWindowRect(h, out b) || !GetMonitorInfoW(MonitorFromWindow(h, 2), ref m)) return 0;
        if (b.L > m.All.L || b.T > m.All.T || b.R < m.All.R || b.B < m.All.B) return 0; uint pid; GetWindowThreadProcessId(h, out pid); return pid;
    }

    // ---- listening to Windows ----
    static ulong session, reader; static IntPtr sessionName;
    static IntPtr Props()
    {
        int n = 120 + 512; var p = Marshal.AllocHGlobal(n); for (int i = 0; i < n; i++) Marshal.WriteByte(p, i, 0);
        Marshal.WriteInt32(p, 0, n); Marshal.WriteInt32(p, 40, 1); Marshal.WriteInt32(p, 44, 0x20000); Marshal.WriteInt32(p, 48, 64); Marshal.WriteInt32(p, 52, 4); Marshal.WriteInt32(p, 56, 16);
        Marshal.WriteInt32(p, 64, 0x100); Marshal.WriteInt32(p, 68, 1); Marshal.WriteInt32(p, 116, 120); return p;
    }
    static uint Enable(ref Guid provider) { return EnableTraceEx2(session, ref provider, 1, 5, 0, 0, 0, IntPtr.Zero); }
    static uint Enable(ref Guid provider, params ushort[] ids) { return Enable(ref provider, 0, ids); }
    static uint Enable(ref Guid provider, ulong words, ushort[] ids)
    {
        // Only the listed events are collected, so this costs next to nothing.
        IntPtr list = Marshal.AllocHGlobal(4 + ids.Length * 2), desc = Marshal.AllocHGlobal(16), par = Marshal.AllocHGlobal(48);
        try
        {
            Marshal.WriteByte(list, 0, 1); Marshal.WriteByte(list, 1, 0); Marshal.WriteInt16(list, 2, (short)ids.Length); for (int i = 0; i < ids.Length; i++) Marshal.WriteInt16(list, 4 + i * 2, (short)ids[i]);
            Marshal.WriteInt64(desc, 0, list.ToInt64()); Marshal.WriteInt32(desc, 8, 4 + ids.Length * 2); Marshal.WriteInt32(desc, 12, unchecked((int)0x80000200));
            for (int i = 0; i < 48; i++) Marshal.WriteByte(par, i, 0); Marshal.WriteInt32(par, 0, 2); Marshal.WriteInt64(par, 32, desc.ToInt64()); Marshal.WriteInt32(par, 40, 1);
            return EnableTraceEx2(session, ref provider, 1, 5, words, 0, 0, par);
        }
        finally { Marshal.FreeHGlobal(list); Marshal.FreeHGlobal(desc); Marshal.FreeHGlobal(par); }
    }
    static volatile bool ended;      // the session is over, whoever ended it
    static uint Listen()
    {
        var p = Props(); ControlTraceW(0, Session, p, 1); Marshal.FreeHGlobal(p);      // a leftover of our own from a crash
        p = Props(); uint rc = StartTraceW(out session, Session, p); Marshal.FreeHGlobal(p); if (rc != 0) return rc;
        rc = Enable(ref dxgi, 42, 43, 55, 56); if (rc != 0) return rc; Enable(ref d3d9, 1, 2); Enable(ref usb, 0x8041, new ushort[] { 20, 23 });
        if (sessionName == IntPtr.Zero) sessionName = Marshal.StringToHGlobalUni(Session); var s = new Source { Name = sessionName, Mode = 0x10000100, Callback = Marshal.GetFunctionPointerForDelegate(handler) };
        reader = OpenTraceW(ref s); if (reader == ulong.MaxValue || reader == 0xFFFFFFFF) return (uint)Marshal.GetLastWin32Error();
        new Thread(delegate () { ProcessTrace(ref reader, 1, IntPtr.Zero, IntPtr.Zero); ended = true; }) { IsBackground = true }.Start(); return 0;
    }
    static void Quit() { if (session == 0) return; var p = Props(); ControlTraceW(session, null, p, 1); Marshal.FreeHGlobal(p); if (reader != 0) CloseTrace(reader); session = 0; }

    // ---- a hidden window that shows 60 pictures a second, drawn in software ----
    [StructLayout(LayoutKind.Sequential)] struct Swap { public int W, H, Num, Den, Format, Order, Scale, Samples, Quality, Usage, Count; public IntPtr Window; public int Windowed, Effect, Flags; }
    [DllImport("d3d11.dll")] static extern int D3D11CreateDeviceAndSwapChain(IntPtr a, int type, IntPtr sw, int flags, IntPtr levels, int n, int sdk, ref Swap d, out IntPtr swap, out IntPtr dev, out int level, out IntPtr ctx);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PresentCall(IntPtr self, int sync, int flags);
    static int Present(double seconds)
    {
        var w = new NativeWindow(); w.CreateHandle(new CreateParams { Caption = "frame test", Width = 64, Height = 64 }); IntPtr swap, dev, ctx; int level, n = 0;
        var d = new Swap { W = 64, H = 64, Num = 60, Den = 1, Format = 28, Samples = 1, Usage = 0x20, Count = 1, Window = w.Handle, Windowed = 1 };
        int rc = D3D11CreateDeviceAndSwapChain(IntPtr.Zero, 5, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, ref d, out swap, out dev, out level, out ctx); if (rc < 0) { w.DestroyHandle(); return -1; }
        var show = (PresentCall)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(swap), 8 * IntPtr.Size), typeof(PresentCall)); var t = Stopwatch.StartNew();
        while (t.Elapsed.TotalSeconds < seconds) { if (show(swap, 0, 0) >= 0) n++; while (t.Elapsed.TotalSeconds * 60 < n) Thread.Sleep(1); }
        Marshal.Release(ctx); Marshal.Release(swap); Marshal.Release(dev); w.DestroyHandle(); return n;
    }

    static int Probe()
    {
        try
        {
            Session = "Fire Panel Frames Probe"; ended = false;      // never the name of the live one: starting under that name ends it, as on 28 December 2026
            uint rc = Listen(); Console.WriteLine("listen|" + rc); if (rc != 0) return rc == 5 ? 4 : 5; Thread.Sleep(500);
            double? seen = null; int sent = 0; var t = new Thread(delegate () { sent = Present(6); }); t.Start(); while (t.IsAlive) { Thread.Sleep(500); var v = Rate((uint)Process.GetCurrentProcess().Id); if (v.HasValue) seen = v; }
            Console.WriteLine("shown|" + sent); Console.WriteLine("counted per second|" + (seen.HasValue ? seen.Value.ToString("0.0", CultureInfo.InvariantCulture) : "nothing"));
            bool good = sent > 300 && seen.HasValue && seen > 54 && seen < 66; Console.WriteLine(good ? "done" : "count is wrong"); return good ? 0 : 6;
        }
        catch (Exception e) { Console.WriteLine("error|" + e.GetType().Name + "|" + e.Message); return 7; }
        finally { Quit(); }
    }

    static string Usb() { var b = Beat(); return b.HasValue ? "usb|Beat|Asked|" + b.Value.ToString("0.0", CultureInfo.InvariantCulture) + "\n" : ""; }

    static int ShowBeat()
    {
        Session = "Fire Panel Frames Test";
        try { uint rc = Listen(); Console.WriteLine("listen|" + rc); if (rc != 0) return 5; string s = ""; for (int i = 0; i < 12; i++) { Thread.Sleep(1000); s = Usb(); Console.WriteLine(s.Trim()); } return s == "" ? 6 : 0; }
        finally { Quit(); }
    }

    static int NetTest()
    {
        Session = "Fire Panel Net Test"; const uint want = 0x01010101;
        try
        {
            uint rc = Listen(); Console.WriteLine("listen|" + rc); if (rc != 0) return 5; uint found = 0; int answers = 0; Server((uint)Process.GetCurrentProcess().Id);
            using (var u = new System.Net.Sockets.UdpClient())
            {
                u.Client.ReceiveTimeout = 500; u.Connect("1.1.1.1", 53); var ask = new byte[] { 1, 2, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 7, 101, 120, 97, 109, 112, 108, 101, 3, 99, 111, 109, 0, 0, 1, 0, 1 }; var over = Stopwatch.StartNew();
                new Thread(delegate () { while (over.Elapsed.TotalSeconds < 10) try { var from = new System.Net.IPEndPoint(0, 0); u.Receive(ref from); answers++; } catch (Exception) { } }) { IsBackground = true }.Start();
                for (int i = 0; over.Elapsed.TotalSeconds < 9.5; i++) { u.Send(ask, ask.Length); Thread.Sleep(33); if (i % 30 == 29) { found = Server((uint)Process.GetCurrentProcess().Id); Console.WriteLine("second " + (i / 30 + 1) + "|" + found.ToString("X8")); } }
            }
            Server(0); lock (gate) talks.Clear(); Thread.Sleep(1500); int after = talks.Count; bool good = found == want && after == 0; Console.WriteLine("answers|" + answers); Console.WriteLine("left after switching off|" + after); Console.WriteLine(good ? "done" : "wrong address"); return good ? 0 : 6;
        }
        catch (Exception e) { Console.WriteLine("error|" + e.GetType().Name + "|" + e.Message); return 7; }
        finally { Quit(); }
    }

    // The pretend game, free running with a busy graphics card and in step with the monitor, then once more as a game without DirectX, and once with marks of its own.
    static int Latency(string file)
    {
        Session = "Fire Panel Latency Test"; var say = new List<string>(); int bad = 0; uint me = (uint)Process.GetCurrentProcess().Id;
        try
        {
            if (Stage.Busy) { say.Add("a game is on the monitor, nothing tested"); return 9; } uint rc = Listen(); say.Add("listen|" + rc); if (rc != 0) return 5;
            for (int turn = 0; turn < 4; turn++)
            {
                blind = turn == 2; lag.Watch(0); Follow(me); if (turn == 3) { marking = true; Enable(ref marks); } var real = new List<double>(); var to = new List<double>(); var all = new List<double>(); var rate = new List<double>(); int n = 0, kind = turn; string note = "";
                var t = new Thread(delegate () { n = Stage.Play(3.6, kind == 1 ? 4 : 30, kind == 1 ? 1 : 0, real, out note, kind == 3); }); t.SetApartmentState(ApartmentState.STA); t.Start(); var run = Stopwatch.StartNew();
                while (t.IsAlive) { Thread.Sleep(200); if (run.Elapsed.TotalSeconds < 2.6 || !t.IsAlive) continue; var a = lag.ToMonitor; var b = lag.Latency; var c = blind ? lag.Rate : Rate(me); if (a.HasValue) to.Add(a.Value); if (b.HasValue) all.Add(b.Value); if (c.HasValue) rate.Add(c.Value); }
                real.Sort(); double truth = real.Count > 0 ? real[real.Count / 2] : 0, seen = Middle(to), whole = Middle(all), fps = Middle(rate); bool ok = truth > 0 && fps > 0 && Math.Abs(seen - truth) < (kind == 1 ? 2 : kind == 2 ? 9 : 5) && whole > seen; if (kind == 3) ok = ok && Math.Abs(whole - seen - 20) < 8; if (!ok) bad++;
                say.Add((ok ? "PASS|" : "FAIL|") + new[] { "busy graphics card", "in step with the monitor", "without DirectX", "with marks of the game" }[turn] + "|own clock " + F(truth) + "|measured " + F(seen) + "|with the click " + F(whole) + "|pictures a second " + F(fps) + "|" + note);
            }
            Follow(0); say.Add(bad == 0 ? "done" : "wrong " + bad); return bad == 0 ? 0 : 6;
        }
        catch (Exception e) { say.Add("error|" + e); return 7; }
        finally { Quit(); File.WriteAllLines(file, say.ToArray()); }
    }
    static string F(double v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }
    static double Middle(List<double> l) { if (l.Count == 0) return 0; l.Sort(); return l[l.Count / 2]; }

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
        catch (IOException) { return 3; } catch (UnauthorizedAccessException) { return 4; }
        using (map) using (var v = map.CreateViewAccessor(0, Size))
            try
            {
                if (Listen() != 0) return 5; int alone = 0, seq = 0; uint lastGame = 0; long gameSince = 0, lastReport = DateTime.UtcNow.ToFileTimeUtc(); long turned = Stopwatch.GetTimestamp();
                // If something in here hangs, end. The display starts this again within seconds. Seconds in which the whole PC slept do not count.
                new Thread(delegate () { long last = Stopwatch.GetTimestamp(); int still = 0; while (true) { Thread.Sleep(1000); long now = Stopwatch.GetTimestamp(); bool even = now - last < 3 * Stopwatch.Frequency; last = now; if (now - Interlocked.Read(ref turned) < 5 * Stopwatch.Frequency) still = 0; else if (even && ++still >= 10) Process.GetCurrentProcess().Kill(); } }) { IsBackground = true }.Start();
                while (alone < 60)      // turns, not time: after the PC slept for an hour nobody has been away
                {
                    if (ended) { ended = false; Quit(); lock (gate) { rounds.Clear(); shown.Clear(); lastGame = 0; lastReport = DateTime.UtcNow.ToFileTimeUtc(); } marking = false; Follow(0); Server(0); /* or the server of the game is not looked for again */ if (Listen() != 0) return 7; }      // listen again at once
                    uint pid = Game(); Follow(pid); long report = DateTime.UtcNow.ToFileTimeUtc();
                    if (pid != lastGame || report < lastReport || report - lastReport > 3 * FrameRates.Second) gameSince = report < lastReport ? report : Math.Max(lastReport, report - FrameRates.Second);
                    lastGame = pid; lastReport = report; double? low = null;
                    var fps = pid == 0 ? null : ReportRate(pid, gameSince, out low) ?? lag.Rate; var late = fps.HasValue ? lag.Latency : null; uint far = Server(fps.HasValue ? pid : pid != 0 && pid == watched ? pid : 0); var bytes = Encoding.UTF8.GetBytes((far != 0 ? "net|Server|Game|" + far.ToString(CultureInfo.InvariantCulture) + "\n" : "") + (late.HasValue ? "lat|Frames|Game|" + F(late.Value) + "\n" : "") + (fps.HasValue ? "fps|Frames|Game|" + fps.Value.ToString("0.0", CultureInfo.InvariantCulture) + "\n" : "") + (fps.HasValue && low.HasValue ? "fpslow|Frames|Game|" + F(low.Value) + "\n" : "") + Usb());
                    v.Write(4, ++seq); Thread.MemoryBarrier(); v.Write(0, Magic); v.Write(8, (long)GetTickCount64()); v.Write(16, bytes.Length); v.WriteArray(20, bytes, 0, bytes.Length); Thread.MemoryBarrier(); v.Write(4, ++seq);
                    Interlocked.Exchange(ref turned, Stopwatch.GetTimestamp()); if (AppRuns()) alone = 0; else alone++; Thread.Sleep(1000);
                }
                return 0;
            }
            catch (Exception) { return 6; }
            finally { Quit(); }
    }

    static int Main(string[] a)
    {
        PanelApp.Stamina.On(ProcessPriorityClass.AboveNormal, 8);
        string mode = a.Length > 0 ? a[0] : ""; if (mode == "--serve") return Serve(); if (mode == "--probe") return Probe(); if (mode == "--beat") return ShowBeat(); if (mode == "--net") return NetTest(); if (mode == "--latency" && a.Length > 1) return Latency(a[1]);
        if (mode == "--present") { Console.WriteLine("shown " + Present(3) + " in 3 s"); return 0; } return 1;
    }
}
