// A pretend game for the tests: fills the main monitor for a few seconds, keeps the graphics card busy and shows pictures as fast as it can.
// It never takes the keyboard or the mouse. Its own clock tells when a picture really was on the monitor, to compare the measured delay with.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Marks like a game writes them that supports latency measuring. A pretend click comes every 8 pictures, 20 ms before the picture that notices it.
[System.Diagnostics.Tracing.EventSource(Name = "FirePanelMarks", Guid = "0d216f06-82a6-4d49-bc4f-8f38ae56efab")]
sealed class Marks : System.Diagnostics.Tracing.EventSource
{
    static readonly Marks one = new Marks(); Marks() : base(System.Diagnostics.Tracing.EventSourceSettings.EtwSelfDescribingEventFormat) { }
    public static void Say(uint what, ulong picture, long from) { if (what == 0 && picture % 8 == 7) { one.Write("PCLStatsInput", new { IdThread = 1u }); System.Threading.Thread.Sleep(20); } one.Write("PCLStatsEvent", new { Marker = what, FrameID = picture }); if (what == 0 && picture % 8 == 7) one.Write("PCLStatsEvent", new { Marker = 8u, FrameID = picture }); }
}

static class Stage
{
    [StructLayout(LayoutKind.Sequential)] struct Swap { public int W, H, Num, Den, Format, Order, Scale, Samples, Quality, Usage, Count; public IntPtr Window; public int Windowed, Effect, Flags; }
    [StructLayout(LayoutKind.Sequential)] struct Tex { public int W, H, Mips, Array, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)] public struct Stats { public uint PresentCount, PresentRefresh, SyncRefresh; public long SyncTime, GpuTime; }
    [DllImport("d3d11.dll")] static extern int D3D11CreateDeviceAndSwapChain(IntPtr a, int type, IntPtr sw, int flags, IntPtr levels, int n, int sdk, ref Swap d, out IntPtr swap, out IntPtr dev, out int level, out IntPtr ctx);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PresentCall(IntPtr self, int sync, int flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int StatsCall(IntPtr self, out Stats s);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CountCall(IntPtr self, out uint n);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeCall(IntPtr self, ref Tex d, IntPtr data, out IntPtr t);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyCall(IntPtr self, IntPtr to, IntPtr from);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int LatencyCall(IntPtr self, int n);
    static T Method<T>(IntPtr o, int n) { return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), n * IntPtr.Size), typeof(T)); }
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int s);
    public static bool Busy { get { int s; return SHQueryUserNotificationState(out s) != 0 || s == 2 || s == 3; } }

    // Shows pictures. Real delays, from the start of a picture (the end of the one before) to the monitor, are added to "real" when the swap chain tells them.
    public static int Play(double seconds, int copies, int sync, List<double> real, out string note, bool marks = false)
    {
        note = ""; var b = Screen.PrimaryScreen.Bounds; var w = new NativeWindow(); w.CreateHandle(new CreateParams { Caption = "Fire Panel test", Style = unchecked((int)0x90000000), ExStyle = 0x08000088, X = b.X, Y = b.Y, Width = b.Width, Height = b.Height });
        IntPtr swap, dev, ctx, one = IntPtr.Zero, two = IntPtr.Zero; int level, n = 0; var d = new Swap { W = b.Width, H = b.Height, Format = 28, Samples = 1, Usage = 0x20, Count = 3, Window = w.Handle, Windowed = 1, Effect = 4, Flags = 0x800 };
        int rc = D3D11CreateDeviceAndSwapChain(IntPtr.Zero, 1, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, ref d, out swap, out dev, out level, out ctx); if (rc < 0) { w.DestroyHandle(); note = "no device " + rc.ToString("X8"); return -1; }
        try
        {
            var show = Method<PresentCall>(swap, 8); var stats = Method<StatsCall>(swap, 16); var last = Method<CountCall>(swap, 17); var make = Method<MakeCall>(dev, 5); var copy = Method<CopyCall>(ctx, 47);
            var t = new Tex { W = 4096, H = 4096, Mips = 1, Array = 1, Format = 28, Samples = 1, Bind = 0x20 }; make(dev, ref t, IntPtr.Zero, out one); make(dev, ref t, IntPtr.Zero, out two);
            var began = new Dictionary<uint, long>(); long from = Stopwatch.GetTimestamp(); var run = Stopwatch.StartNew(); uint seen = 0; int refused = 0;
            while (run.Elapsed.TotalSeconds < seconds)
            {
                if (marks) Marks.Say(0, (ulong)n, from); Application.DoEvents(); if (marks) Marks.Say(4, (ulong)n, 0); for (int i = 0; i < copies; i++) copy(ctx, one, two); if (show(swap, sync, sync == 0 ? 0x200 : 0) < 0) break; n++; uint id; last(swap, out id); began[id] = from; from = Stopwatch.GetTimestamp(); Stats s;
                if (stats(swap, out s) < 0) refused++; else if (s.PresentCount != seen && (sync == 0 || s.SyncRefresh == s.PresentRefresh)) { seen = s.PresentCount; long a; if (real != null && run.Elapsed.TotalSeconds > 2 && began.TryGetValue(seen, out a)) real.Add((s.SyncTime - a) * 1000.0 / Stopwatch.Frequency); }
                if (began.Count > 500) began.Clear();
            }
            note = n + " pictures, own clock refused " + refused;
        }
        finally { if (one != IntPtr.Zero) Marshal.Release(one); if (two != IntPtr.Zero) Marshal.Release(two); Marshal.Release(ctx); Marshal.Release(swap); Marshal.Release(dev); w.DestroyHandle(); }
        return n;
    }
}
