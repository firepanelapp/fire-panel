// How long this PC takes from a click to the picture on the monitor while a game runs: "PC latency", the number graphics overlays call LAT.
// It is put together from the same three parts NVIDIA describes: the wait until the game looks at the click, the work on the picture, and the way to the monitor.
// All of it comes from the notes Windows keeps about pictures (event tracing, provider DxgKrnl). The game itself is never opened, changed or asked.
// Some games write down themselves when they begin a picture (provider PCLStats). Asking for that makes a game send little test messages to itself,
// so it is only read when another program, such as the NVIDIA overlay, already asks for it. Fire Panel never is the reason for them.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

sealed class Lag
{
    sealed class Frame { public long Start, Began, Sim; public uint Thread, Seq; }
    readonly object gate = new object(); readonly List<Frame> open = new List<Frame>(); readonly Dictionary<uint, Frame> flying = new Dictionary<uint, Frame>();
    readonly Queue<KeyValuePair<long, double>> done = new Queue<KeyValuePair<long, double>>(), way = new Queue<KeyValuePair<long, double>>(); readonly Queue<long> packets = new Queue<long>();
    readonly Dictionary<ulong, long> sims = new Dictionary<ulong, long>(); long ended, lastPacket, lastPresent, click, simNow; double wait = -1, gap; int behind; uint game;

    // Another program came to the front, or none (0).
    public void Watch(uint pid) { lock (gate) if (pid != game) { game = pid; open.Clear(); flying.Clear(); done.Clear(); way.Clear(); packets.Clear(); sims.Clear(); ended = lastPacket = lastPresent = click = simNow = 0; wait = -1; gap = 0; behind = 0; } }
    public uint Game { get { return game; } }

    // The game hands over a picture, and has its hands free again.
    public void PresentStart(uint pid, uint thread, long t)
    {
        lock (gate)
        {
            if (pid != game || pid == 0) return; if (lastPresent != 0) { double g = (t - lastPresent) / 1e4; if (g < 1000) gap = gap == 0 ? g : gap * 0.95 + g * 0.05; } lastPresent = t;
            open.Add(new Frame { Start = ended == 0 ? t : ended, Began = t, Sim = simNow, Thread = thread }); simNow = 0; if (open.Count > 60) open.RemoveRange(0, 40);
        }
    }
    public void PresentStop(uint pid, uint thread, long t, int result)
    {
        lock (gate) { if (pid != game || pid == 0) return; ended = t; if (result != 0) { int i = open.FindLastIndex(f => f.Thread == thread); if (i >= 0) open.RemoveAt(i); } }      // nothing was shown, for example because the window is covered
    }

    // The picture is queued for the monitor under a number. That happens on the thread of the game or, a little later, on one of the graphics driver.
    public void Packet(uint pid, uint thread, long t, uint type, uint seq, bool present)
    {
        if (!present && type != 3) return; lock (gate)
        {
            if (pid != game || pid == 0 || seq == 0) return; if (present) { packets.Enqueue(t); while (packets.Count > 0 && t - packets.Peek() > 10000000) packets.Dequeue(); } else if (packets.Count > 0 && t - lastPacket < 10000000) return;
            Frame f; int i = open.FindIndex(x => x.Thread == thread); if (i < 0) i = 0;
            if (open.Count > 0) { f = open[i]; open.RemoveAt(i); behind = open.Count >= 1 ? behind + 1 : 0; if (behind > 40) { open.Clear(); behind = 0; } }      // a picture that never got a number would make all later ones look late
            else if (lastPresent == 0 || t - lastPresent > 10000000)
            {
                // A game that does not use DirectX (Vulkan, OpenGL). The picture before this one was handed over when its own packet was queued.
                if (lastPacket == 0 || t - lastPacket > 10000000) { lastPacket = t; return; } double g = (t - lastPacket) / 1e4; gap = gap == 0 ? g : gap * 0.95 + g * 0.05; f = new Frame { Start = lastPacket, Began = t, Sim = simNow }; simNow = 0;
            }
            else { lastPacket = t; return; }
            lastPacket = t; f.Seq = seq; flying[seq] = f; if (flying.Count > 60) { var old = new List<uint>(); foreach (var p in flying) if (t - p.Value.Began > 10000000) old.Add(p.Key); foreach (uint o in old) flying.Remove(o); if (flying.Count > 200) flying.Clear(); }
        }
    }

    // The picture with this number is on the monitor.
    public void Seen(uint seq, long t)
    {
        if (seq == 0) return; lock (gate)
        {
            Frame f; if (!flying.TryGetValue(seq, out f)) return; flying.Remove(seq); double to = (t - f.Start) / 1e4, all = (t - (f.Sim != 0 ? f.Sim : f.Start)) / 1e4 + (f.Sim != 0 && wait >= 0 ? wait : gap / 2); if (to <= 0 || all > 1000) return;
            Keep(done, t, all); Keep(way, t, to);
        }
    }
    static void Keep(Queue<KeyValuePair<long, double>> q, long t, double v) { q.Enqueue(new KeyValuePair<long, double>(t, v)); while (q.Count > 0 && t - q.Peek().Key > 10000000) q.Dequeue(); }

    // What the game itself writes down: 0 begins a picture, 4 is about to hand it over, 8 found a test click in it.
    public void Click(uint pid, long t) { lock (gate) if (pid == game) click = t; }
    public void Mark(uint pid, long t, uint what, ulong picture)
    {
        lock (gate)
        {
            if (pid != game || pid == 0) return; long at;
            if (what == 0) { if (sims.Count > 100) sims.Clear(); sims[picture] = t; }
            else if (what == 4) { if (sims.TryGetValue(picture, out at)) simNow = at; }
            else if (what == 8 && click != 0) { double w = Math.Max(0, ((sims.TryGetValue(picture, out at) ? at : t) - click) / 1e4); click = 0; if (w < 500) wait = wait < 0 ? w : wait * 0.9 + w * 0.1; }
        }
    }

    double? Mean(Queue<KeyValuePair<long, double>> q) { lock (gate) { if (q.Count < 3) return null; double sum = 0; long last = 0; foreach (var p in q) { sum += p.Value; last = p.Key; } return DateTime.UtcNow.ToFileTimeUtc() - last > 30000000 ? (double?)null : sum / q.Count; } }
    public double? Latency { get { return Mean(done); } }
    public double? ToMonitor { get { return Mean(way); } }      // without the wait for the click; the tests compare this with the clock of the pretend game
    // Pictures a second for a game that does not use DirectX.
    public double? Rate { get { lock (gate) { if (packets.Count < 3 || lastPresent != 0) return null; var a = packets.ToArray(); if (DateTime.UtcNow.ToFileTimeUtc() - a[a.Length - 1] > 30000000) return null; double s = (a[a.Length - 1] - a[0]) / 1e7; return s > 0.05 ? (a.Length - 1) / s : (double?)null; } } }

    // ---- reading one note of Windows
    static int I(IntPtr d, int at) { return Marshal.ReadInt32(d, at); }
    public void Kernel(ushort id, uint pid, uint thread, long t, IntPtr d, int len)
    {
        if (d == IntPtr.Zero || game == 0) return;
        if (id == 178) { if (pid == game && len >= 36) Packet(pid, thread, t, (uint)I(d, 8), (uint)I(d, 12), I(d, 32) != 0); }
        else if (id == 259) { if (len >= 24) { int how = len >= 108 ? I(d, 104) : 0; if (how != 5 && how != 15) Seen((uint)I(d, 20), t); } }      // 5 and 15: it still waits for the monitor, and one of the next two follows
        else if (id == 273 || id == 382) { if (len < 24) return; int n = I(d, 8); if (n < 0 || n > 64) return; int at = 12 + 8 * n + 8; if (at + 4 > len) return; int m = I(d, at); for (int i = 0; i < m && i < 64 && at + 12 + 8 * i <= len; i++) Seen((uint)I(d, at + 8 + 8 * i), t); }
        else if (id == 17) { if (len >= 56) Seen((uint)I(d, 52), t); }
        else if (id == 116) { if (len >= 48 && (I(d, 44) & 2) != 0) Seen((uint)I(d, 12), t); }
    }
    public void Marker(string name, uint pid, long t, IntPtr d, int len)
    {
        if (name == null) return; if (name.EndsWith("StatsInput")) Click(pid, t); else if (name.Contains("StatsEvent") && d != IntPtr.Zero && len >= 12) Mark(pid, t, (uint)I(d, 0), (ulong)Marshal.ReadInt64(d, 4));
    }
    // The name of such a note lies in an extra part of it (kind 11): its size, one or more bytes to skip, then the name.
    public static string NameOf(IntPtr extra, int count)
    {
        for (int i = 0; i < count && extra != IntPtr.Zero; i++)
        {
            int at = i * 16; if (Marshal.ReadInt16(extra, at + 2) != 11) continue; int size = (ushort)Marshal.ReadInt16(extra, at + 6); var p = new IntPtr(Marshal.ReadInt64(extra, at + 8)); int k = 2; while (k < size && (Marshal.ReadByte(p, k) & 128) != 0) k++; k++;
            var s = new StringBuilder(); for (; k < size && s.Length < 60; k++) { byte b = Marshal.ReadByte(p, k); if (b == 0) break; s.Append((char)b); } return s.ToString();
        }
        return null;
    }

    // ---- does another program already listen to this provider?
    [DllImport("advapi32.dll")] static extern uint EnumerateTraceGuidsEx(int what, ref Guid g, int size, IntPtr o, int room, out int need);
    public static bool Shared(Guid provider, ushort own)
    {
        int need; IntPtr p = Marshal.AllocHGlobal(65536);
        try
        {
            if (EnumerateTraceGuidsEx(1, ref provider, 16, p, 65536, out need) != 0) return false; int n = I(p, 0), at = 8;
            for (int i = 0; i < n && at + 16 <= need; i++) { int next = I(p, at), m = I(p, at + 4); for (int k = 0; k < m && at + 16 + 32 * (k + 1) <= need; k++) { int e = at + 16 + 32 * k; ushort who = (ushort)Marshal.ReadInt16(p, e + 6); if (I(p, e) != 0 && who != own && who != 0) return true; } if (next <= 0) break; at += next; }
            return false;
        }
        finally { Marshal.FreeHGlobal(p); }
    }
}
