// Readings from Windows and the NVIDIA driver. No drivers installed, no admin rights.
// A value that cannot be read is null and is shown as "--", never as a made-up number.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace PanelApp
{
    public sealed class Drive { public string Letter, Name = ""; public double? Temp, FreeGb, UsedPct, ReadMb, WriteMb; }

    public sealed class Reading
    {
        public DateTime Time;
        public double? CpuLoad, CpuGhz, CpuPeakGhz, CpuTemp, CpuHot, CpuVolts, CpuFan, CpuWatts, CpuBusiest, Processes, Threads;
        public double[] Cores = new double[0];
        public double? GpuLoad, GpuTemp, GpuFan, GpuWatts, GpuLimitWatts, GpuMhz, GpuMemMhz, GpuMemLoad, GpuPowerPct, GpuFanRpm, PcieGen, PcieWidth, PState;
        public double? RamUsed, RamTotal, VramUsed, VramTotal, CommitUsed, CommitLimit, Cached;
        public double? Down, Up, DownTotal, UpTotal, LinkGbps, Fps, FpsLow, Hz, PcLag, Ping, OutsideF, NextF, RainChance; public double? Lat { get { return PcLag ?? Ping; } }      // PcLag: from a click to the picture, only in a game
        public string Sky, SkyNote; public TimeSpan Uptime; public uint GameServer; public bool ToGame;      // ToGame: Ping goes to the server of the game
        public List<Drive> Drives = new List<Drive>(); public List<Card> Cards = new List<Card>(); public int Main;      // Main: the card whose numbers are in the fields above
        public string CpuName = "", BoardName = "", RamName = ""; public string[] DiskNames = new string[0], ScreenNames = new string[0];
        public string CardName { get { return Main >= 0 && Main < Cards.Count ? Cards[Main].Name : ""; } }
        // A driver that answers "not a number" or "infinite" has not answered.
        static readonly System.Reflection.FieldInfo[] ofReading = Numbers(typeof(Reading)), ofCard = Numbers(typeof(Card)), ofDrive = Numbers(typeof(Drive));
        static System.Reflection.FieldInfo[] Numbers(Type t) { return Array.FindAll(t.GetFields(), f => f.FieldType == typeof(double?)); }
        static void Sane(object o, System.Reflection.FieldInfo[] all) { foreach (var f in all) { var v = (double?)f.GetValue(o); if (v.HasValue && (double.IsNaN(v.Value) || double.IsInfinity(v.Value))) f.SetValue(o, null); } }
        public void Sane() { Sane(this, ofReading); foreach (var c in Cards) Sane(c, ofCard); foreach (var d in Drives) Sane(d, ofDrive); for (int i = 0; i < Cores.Length; i++) if (double.IsNaN(Cores[i]) || double.IsInfinity(Cores[i])) Cores[i] = 0; }
        // The same moment with the numbers of another card in front.
        public Reading With(int card) { if (card == Main || card < 0 || card >= Cards.Count) return this; var r = (Reading)MemberwiseClone(); r.Main = card; Cards[card].To(r); return r; }

        public static Reading Demo()
        {
            var r = new Reading {
                Time = new DateTime(2026, 12, 27, 19, 30, 0), CpuLoad = 64, CpuGhz = 4.9, CpuPeakGhz = 5.1, CpuTemp = 58, CpuHot = 63, CpuVolts = 1.215, CpuFan = 1450, CpuWatts = 112, CpuBusiest = 91, Processes = 288, Threads = 5120,
                GpuLoad = 98, GpuTemp = 71, GpuFan = 60, GpuWatts = 216, GpuLimitWatts = 250, GpuMhz = 1950, GpuMemMhz = 7750, GpuMemLoad = 48, PcieGen = 3, PcieWidth = 16, PState = 2,
                RamUsed = 17.4, RamTotal = 31.8, VramUsed = 7.1, VramTotal = 8, CommitUsed = 35.2, CommitLimit = 37.7, Cached = 9.4,
                Down = 112.4, Up = 10.8, DownTotal = 48.6, UpTotal = 3.2, LinkGbps = 2.5, OutsideF = 64, Sky = "Sunny", NextF = 67, RainChance = 35, Fps = 144, FpsLow = 108, PcLag = 42, Ping = 24, ToGame = true, Uptime = new TimeSpan(4, 11, 0) };
            r.Cores = new double[24]; for (int i = 0; i < 24; i++) r.Cores[i] = 35 + 55 * Math.Abs(Math.Sin(i * 1.7));
            r.CpuName = "Intel Core i9-14900K"; r.BoardName = "ASUS ROG STRIX Z790-E GAMING WIFI"; r.RamName = "Corsair CMK32GX5M2B6400C32, 2 x 16 GB DDR5-6400"; r.DiskNames = new[] { "Samsung SSD 990 PRO 1TB", "ST2000DM008-2FR102", "WD_BLACK SN850X 2000GB" }; r.ScreenNames = new[] { "Dell AW2518H" };
            r.Cards.Add(Card.From("NVIDIA GeForce RTX 2080 SUPER", false, r)); Card.Number(r.Cards);
            r.Drives.Add(new Drive { Letter = "C", Temp = 46, FreeGb = 154, UsedPct = 83, Name = "Samsung SSD 990 PRO 1TB", ReadMb = 1240.5, WriteMb = 88.1 });
            r.Drives.Add(new Drive { Letter = "D", Temp = 34, FreeGb = 1438, UsedPct = 23, Name = "ST2000DM008-2FR102", ReadMb = 0, WriteMb = 0 });
            r.Drives.Add(new Drive { Letter = "Z", Temp = 37, FreeGb = 959, UsedPct = 49, Name = "WD_BLACK SN850X 2000GB", ReadMb = 310.2, WriteMb = 4.7 });
            return r;
        }
    }

    // Bridges a short gap: a reading that is missing for a moment keeps its last number, at most 20 seconds. After that it is really gone.
    public sealed class Bridge
    {
        readonly double?[] last = new double?[16]; readonly DateTime[] at = new DateTime[16];
        public double? Of(int n, double? v, DateTime now) { if (v.HasValue) { last[n] = v; at[n] = now; return v; } double age = (now - at[n]).TotalSeconds; return last[n].HasValue && age >= 0 && age <= 20 ? last[n] : null; }
        public void Fill(Card c, DateTime now)
        {
            c.Temp = Of(0, c.Temp, now); c.Load = Of(1, c.Load, now); c.Watts = Of(2, c.Watts, now); c.Mhz = Of(3, c.Mhz, now); c.Fan = Of(4, c.Fan, now); c.VramUsed = Of(5, c.VramUsed, now); c.MemMhz = Of(6, c.MemMhz, now); c.PowerPct = Of(7, c.PowerPct, now); c.FanRpm = Of(8, c.FanRpm, now);
        }
        public void Fill(Reading r, DateTime now)
        {
            r.CpuTemp = Of(0, r.CpuTemp, now); r.CpuHot = Of(1, r.CpuHot, now); r.CpuVolts = Of(2, r.CpuVolts, now); r.CpuWatts = Of(3, r.CpuWatts, now); r.CpuGhz = Of(4, r.CpuGhz, now); r.CpuPeakGhz = Of(5, r.CpuPeakGhz, now); r.CpuLoad = Of(6, r.CpuLoad, now); r.CpuBusiest = Of(7, r.CpuBusiest, now);
            r.GpuTemp = Of(8, r.GpuTemp, now); r.GpuLoad = Of(9, r.GpuLoad, now); r.GpuWatts = Of(10, r.GpuWatts, now); r.GpuMhz = Of(11, r.GpuMhz, now); r.GpuFan = Of(12, r.GpuFan, now); r.VramUsed = Of(13, r.VramUsed, now); r.Down = Of(14, r.Down, now); r.Up = Of(15, r.Up, now);
        }
    }

    public sealed class Sensors : IReader
    {
        [StructLayout(LayoutKind.Sequential)] struct MemStatus { public uint Len, Load; public ulong Total, Avail, PageTotal, PageAvail, VirtTotal, VirtAvail, Ext; }
        [StructLayout(LayoutKind.Sequential)] struct Perf { public uint Size; public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysTotal, PhysAvail, SystemCache, KTotal, KPaged, KNon, Page; public uint Handles, Processes, Threads; }
        [StructLayout(LayoutKind.Sequential)] struct Util { public uint Gpu, Mem; }
        [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong Total, Free, Used; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        [DllImport("psapi.dll")] static extern bool GetPerformanceInfo(ref Perf p, uint size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string n, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] i, int il, byte[] o, int ol, out int used, IntPtr ov);
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlShutdown();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr h);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr h, int sensor, out uint c);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr h, out Util u);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr h, out Mem m);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetFanSpeed(IntPtr h, out uint pct);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr h, out uint mw);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr h, out uint mw);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetClockInfo(IntPtr h, int type, out uint mhz);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCurrPcieLinkGeneration(IntPtr h, out uint v);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCurrPcieLinkWidth(IntPtr h, out uint v);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPerformanceState(IntPtr h, out uint v);

        sealed class DiskSource { public string Letter; public int Number; public PerformanceCounter Read, Write; public Drive Last = new Drive(); public int Bad; public void End() { if (Read != null) Read.Dispose(); if (Write != null) Write.Dispose(); } }

        readonly string adapter;
        bool nvml; DateTime gpuRetry = DateTime.MinValue;
        long idle0, kernel0, user0; bool haveCpu;
        PerformanceCounterCategory cpus; InstanceDataCollectionCollection cpu0; double baseMhz;
        PerformanceCounter power;
        readonly List<DiskSource> disks = new List<DiskSource>();
        long rx0 = -1, tx0; DateTime net0;
        DateTime slow = DateTime.MinValue; double? hz; Bridge bridge = new Bridge();

        public Sensors(string adapter)
        {
            this.adapter = adapter; Hardware.Look(); if (!string.IsNullOrEmpty(PingHost)) delay = new Delay(PingHost); if (PlaceFile != null) weather = new Weather(WeatherPlace, WeatherStation, PlaceFile);
            try { Prepare(); Read(); } catch (Exception) { Dispose(); throw; } started = true;
        }
        void Prepare()
        {
            object mhz = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 0);
            baseMhz = mhz is int ? (int)mhz : 0;
            try { if (NoCounters) throw new InvalidOperationException(); cpus = new PerformanceCounterCategory("Processor Information"); cpu0 = cpus.ReadCategory(); } catch (Exception) { cpus = null; }
            // The processor's own power meter, in milliwatts (found by Codex).
            try { if (!NoCounters) power = new PerformanceCounter("Energy Meter", "Power", "RAPL_Package0_PKG", true); if (power != null) power.NextValue(); } catch (Exception) { if (power != null) power.Dispose(); power = null; }
            cards = new Apart<List<Card>>("graphics cards", AllCards); drives = new Apart<List<Drive>>("drives", AllDrives);
        }

        double? lagKept; DateTime lagAt;
        public Reading Read()
        {
            var r = new Reading { Time = DateTime.Now, Uptime = TimeSpan.FromMilliseconds(GetTickCount64()) };
            // A driver that hangs for good is left behind, and everything is opened anew. Not while three are still hanging, because each one keeps a little memory. Until version 0.19.4 it was three times in all, so after some days nothing came back any more.
            if (started && Thread.VolatileRead(ref Strays.Count) < 3 && (cards.Stuck > 30000 || drives.Stuck > 30000)) { throw new TimeoutException((cards.Stuck > 30000 ? "The graphics driver" : "A drive") + " has not answered for 30 s."); }
            bool slowTurn = Steady.Now >= slow;
            if (slowTurn) slow = Steady.Now.AddSeconds(5);
            if (slowTurn) hz = Monitor1.Rate(); r.Hz = hz;
            Cpu(r); Memory(r); Gpu(r); Net(r); r.Drives = drives.Get(started ? 300 : 6000) ?? new List<Drive>(); CpuExtras(r); Frames(r); if (delay != null) { delay.Game = r.GameServer; var g = delay.GameDelay; r.ToGame = g.HasValue; r.Ping = g ?? delay.Latest; } if (!r.Fps.HasValue) { r.PcLag = lagKept = null; } else if (r.PcLag.HasValue) { lagKept = r.PcLag; lagAt = r.Time; } else if (lagKept.HasValue && Math.Abs((r.Time - lagAt).TotalSeconds) < 6) r.PcLag = lagKept;
            bridge.Fill(r, Steady.Now);
            var sky = weather == null ? null : weather.Latest; if (sky != null) { r.Sky = sky.Word; r.OutsideF = sky.F; sky.Hours(DateTime.UtcNow, r); } if (weather != null) r.SkyNote = weather.Where;
            r.CpuName = Hardware.Cpu; r.BoardName = Hardware.Board; r.RamName = Hardware.Ram; r.DiskNames = Hardware.Drives; r.ScreenNames = Hardware.Screens; r.Sane(); return r;
        }

        void Cpu(Reading r)
        {
            long i, k, u;
            if (GetSystemTimes(out i, out k, out u))
            {
                long total = (k - kernel0) + (u - user0);
                if (haveCpu && total > 0) r.CpuLoad = Math.Max(0, Math.Min(100, 100.0 * (total - (i - idle0)) / total));
                idle0 = i; kernel0 = k; user0 = u; haveCpu = true;
            }
            try
            {
                if (cpus != null)
                {
                    // One look gives every thread's load and speed.
                    var now = cpus.ReadCategory(); double top = 0, peak = 0;
                    var ids = new List<string>(); foreach (string key in now["% Processor Time"].Keys) if (Place(key) >= 0 && cpu0["% Processor Time"].Contains(key)) ids.Add(key); ids.Sort((a, b) => Place(a).CompareTo(Place(b))); var v = new double[ids.Count];
                    for (int c = 0; c < v.Length; c++)
                    {
                        string n = ids[c]; v[c] = Math.Max(0, Math.Min(100, Between(now, "% Processor Time", n))); top = Math.Max(top, v[c]);
                        peak = Math.Max(peak, Between(now, "% Processor Performance", n));
                    }
                    double all = Between(now, "% Processor Performance", "_Total"); cpu0 = now;
                    r.Cores = v; r.CpuBusiest = top; r.CpuLoad = Whole(r.CpuLoad, v); if (baseMhz > 0 && all > 0) { r.CpuGhz = all * baseMhz / 100000.0; r.CpuPeakGhz = peak * baseMhz / 100000.0; }
                }
            }
            catch (Exception) { try { cpu0 = cpus.ReadCategory(); } catch (Exception) { } }
            try { if (power != null) { double w = power.NextValue() / 1000.0; if (w > 0 && w < 1000) r.CpuWatts = w; } } catch (Exception) { }
        }

        // "1,5" is thread 5 of group 1. Anything else, such as "_Total", is no thread (-1).
        internal static long Place(string key) { var p = key.Split(','); int a, b; return p.Length == 2 && int.TryParse(p[0], out a) && int.TryParse(p[1], out b) && a >= 0 && b >= 0 ? a * 100000L + b : -1; }

        // Windows puts at most 64 threads into one group, and tells the load of one group only. With more threads than that the load is taken from all of them.
        internal static double? Whole(double? load, double[] threads) { if (threads.Length <= 64) return load; double sum = 0; foreach (double t in threads) sum += t; return sum / threads.Length; }

        double Between(InstanceDataCollectionCollection now, string counter, string name) { return CounterSample.Calculate(cpu0[counter][name].Sample, now[counter][name].Sample); }

        static void Memory(Reading r)
        {
            const double GB = 1073741824.0;
            var m = new MemStatus(); m.Len = (uint)Marshal.SizeOf(typeof(MemStatus));
            if (GlobalMemoryStatusEx(ref m)) { r.RamTotal = m.Total / GB; r.RamUsed = (m.Total - m.Avail) / GB; }
            var p = new Perf(); p.Size = (uint)Marshal.SizeOf(typeof(Perf));
            if (GetPerformanceInfo(ref p, p.Size))
            {
                double page = p.Page.ToUInt64() / GB;
                r.CommitUsed = p.CommitTotal.ToUInt64() * page; r.CommitLimit = p.CommitLimit.ToUInt64() * page; r.Cached = p.SystemCache.ToUInt64() * page;
                r.Processes = p.Processes; r.Threads = p.Threads;
            }
        }

        // All graphics cards: NVIDIA's own library tells the most about its cards, Windows tells about every other one.
        sealed class NvCard { public IntPtr Handle; public string Name; public int Bus; }
        [StructLayout(LayoutKind.Sequential)] struct Pci { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] Old; public uint Domain, Bus, Device, Id, SubId; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Text; }
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCount_v2(out uint n);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetName(IntPtr h, byte[] name, uint size);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPciInfo_v3(IntPtr h, out Pci p);
        readonly List<NvCard> green = new List<NvCard>(); List<AnyGpu> others = new List<AnyGpu>(); DateTime otherRetry = DateTime.MinValue, othersAt = DateTime.MinValue, cardsAt = DateTime.MinValue; GpuCounts counts; List<Card> othersRead = new List<Card>(), cardsKept = new List<Card>(); readonly Dictionary<string, Bridge> cardGaps = new Dictionary<string, Bridge>(); string mainId = "";
        static bool nvWorked, nvTried, nvLeft, otTried, otLeft; public static bool NoNvidia, NoCounters; public static string BadCounter = ""; public static int PretendCards;      // all three are for tests
        Apart<List<Card>> cards; Apart<List<Drive>> drives; bool started;
        void Gpu(Reading r)
        {
            r.Cards = cards.Get(started ? 400 : 6000) ?? new List<Card>();
            int main = Card.Best(r.Cards); if (main < 0) return; if (r.Cards[main].Id != mainId) { if (mainId != "") bridge = new Bridge(); mainId = r.Cards[main].Id; } r.Main = main; r.Cards[main].To(r);
        }
        // On a thread of its own: while a graphics driver crashes and restarts, a call into it can hang for many seconds.
        List<Card> AllCards()
        {
            var r = new Reading(); var now = Steady.Now; if (PretendCards > 0) r.Cards = Card.Pretend(PretendCards); else { if (!NoNvidia && Guard.Level < 3) { if (nvTried) { if (!nvLeft) Nvidia(r.Cards); } else { nvTried = true; nvLeft = !Guard.Do("nvidia", () => Nvidia(r.Cards)); } } if (Guard.Level < 3) { if (otTried) { if (!otLeft) Others(r.Cards, now); } else { otTried = true; otLeft = !Guard.Do("cards", () => Others(r.Cards, now)); } } }
            Card.Number(r.Cards); foreach (var c in r.Cards) { Bridge b; if (!cardGaps.TryGetValue(c.Id, out b)) cardGaps[c.Id] = b = new Bridge(); b.Fill(c, now); }
            // While a driver restarts, no card answers for some seconds. The last numbers stay for at most 20 seconds, as everywhere.
            if (r.Cards.Count > 0) { cardsKept = r.Cards; cardsAt = now; } else if ((now - cardsAt).TotalSeconds < 20 && now >= cardsAt) r.Cards = cardsKept; return r.Cards;
        }
        void Others(List<Card> to, DateTime now)
        {
            // Which cards there are is looked up again every 30 seconds, for a card in a box of its own that is plugged in later.
            if (now >= otherRetry || now < otherRetry.AddMinutes(-5)) { otherRetry = now.AddSeconds(30); others = AnyGpu.All(others, (bus, name) => nvml && (bus >= 0 && green.Exists(c => c.Bus == bus) || green.Exists(c => c.Bus < 0 && c.Name == name))); othersAt = DateTime.MinValue; if (others.Count == 0) counts = null; else if (counts == null) counts = new GpuCounts(); }
            // Beside an NVIDIA card a look every 3 seconds is enough. On its own it is every time.
            if (nvml && now < othersAt.AddSeconds(2.5) && now >= othersAt) { to.AddRange(othersRead.ConvertAll(c => c.Copy())); return; }
            othersRead = new List<Card>(); if (others.Count == 0) return; othersAt = now; counts.Look(); bool gone = false; foreach (var o in others) { var c = o.Read(counts); if (c == null) gone = true; else othersRead.Add(c); } if (gone) { others.RemoveAll(o => { if (o.Read(counts) != null) return false; o.Dispose(); return true; }); otherRetry = now.AddSeconds(5); } to.AddRange(othersRead.ConvertAll(c => c.Copy()));
        }
        void NvidiaOff() { nvml = false; green.Clear(); nvmlShutdown(); otherRetry = DateTime.MinValue; }
        void Nvidia(List<Card> to)
        {
            try
            {
                if (!nvml)
                {
                    if (Steady.Now < gpuRetry) return; gpuRetry = Steady.Now.AddSeconds(nvWorked ? 3 : 30); if (nvmlInit_v2() != 0) return; uint many; if (nvmlDeviceGetCount_v2(out many) != 0) many = 1; green.Clear();
                    for (uint i = 0; i < many && i < 32; i++)
                    {
                        IntPtr h; if (nvmlDeviceGetHandleByIndex_v2(i, out h) != 0) continue; var c = new NvCard { Handle = h, Name = "", Bus = -1 }; var b = new byte[96];
                        try { if (nvmlDeviceGetName(h, b, 96) == 0) { int z = Array.IndexOf(b, (byte)0); c.Name = Encoding.UTF8.GetString(b, 0, z < 0 ? 96 : z); } } catch (EntryPointNotFoundException) { } try { Pci p; if (nvmlDeviceGetPciInfo_v3(h, out p) == 0) c.Bus = (int)p.Bus; } catch (EntryPointNotFoundException) { }
                        if (c.Name != "" && !c.Name.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase)) c.Name = "NVIDIA " + c.Name; green.Add(c);
                    }
                    if (green.Count == 0) { nvmlShutdown(); return; } nvml = nvWorked = true; otherRetry = DateTime.MinValue;
                }
                for (int i = 0; i < green.Count; i++)
                {
                    var gpu = green[i].Handle; var r = new Card { Name = Hardware.Clean(green[i].Name) }; uint v; Util u; Mem m; int say = nvmlDeviceGetTemperature(gpu, 0, out v);
                    // The driver restarted: connect again later. One card of several that is gone does not take the others with it. (3: this card has no such reading.)
                    if (say != 0 && say != 3) { if (green.Count == 1) { NvidiaOff(); return; } green.RemoveAt(i--); otherRetry = DateTime.MinValue; continue; }
                    if (say == 0) r.Temp = v;
                    if (nvmlDeviceGetUtilizationRates(gpu, out u) == 0) { r.Load = u.Gpu; r.MemLoad = u.Mem; }
                    if (nvmlDeviceGetMemoryInfo(gpu, out m) == 0) { r.VramUsed = m.Used / 1073741824.0; r.VramTotal = m.Total / 1073741824.0; }
                    if (nvmlDeviceGetFanSpeed(gpu, out v) == 0) r.Fan = v;
                    if (nvmlDeviceGetPowerUsage(gpu, out v) == 0) r.Watts = v / 1000.0;
                    if (nvmlDeviceGetEnforcedPowerLimit(gpu, out v) == 0) r.LimitWatts = v / 1000.0;
                    if (nvmlDeviceGetClockInfo(gpu, 0, out v) == 0) r.Mhz = v;
                    if (nvmlDeviceGetClockInfo(gpu, 2, out v) == 0) r.MemMhz = v;
                    if (nvmlDeviceGetCurrPcieLinkGeneration(gpu, out v) == 0) r.PcieGen = v;
                    if (nvmlDeviceGetCurrPcieLinkWidth(gpu, out v) == 0) r.PcieWidth = v;
                    if (nvmlDeviceGetPerformanceState(gpu, out v) == 0 && v < 16) r.PState = v;
                    to.Add(r);
                }
            }
            catch (DllNotFoundException) { gpuRetry = DateTime.MaxValue; }
            catch (EntryPointNotFoundException) { }
        }
        // The connection named in settings.ini, as long as it is up. Otherwise the one that leads to the internet, cable or Wi-Fi.
        public sealed class Net1 { public string Name; public bool Up, Real, Card, Way, Best; }
        [DllImport("iphlpapi.dll")] static extern int GetBestInterface(uint to, out int index);
        // Which connection Windows would take to the internet. Only its own list is asked, nothing is sent.
        static int BestWay() { int i; try { return GetBestInterface(0x01010101, out i) == 0 ? i : -1; } catch (Exception) { return -1; } }
        static int Index(NetworkInterface n) { try { return n.GetIPProperties().GetIPv4Properties().Index; } catch (Exception) { return -2; } }
        string inUse; DateTime lookAgain = DateTime.MinValue;
        static bool HasWay(NetworkInterface n) { try { return n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0; } catch (Exception) { return false; } }
        public static string PickNet(string wanted, Net1[] all)
        {
            foreach (var n in all) if (n.Up && string.Equals(n.Name, wanted, StringComparison.OrdinalIgnoreCase)) return n.Name;
            foreach (var n in all) if (n.Up && n.Real && n.Card && n.Best) return n.Name; foreach (var n in all) if (n.Up && n.Real && n.Way && n.Card) return n.Name; foreach (var n in all) if (n.Up && n.Real && n.Way) return n.Name; return null;
        }
        // "0 C: D:" is one disk with two letters.
        public static string[] Letters(string name) { var l = new List<string>(); foreach (var p in name.Split(' ')) if (p.Length == 2 && p[1] == ':' && char.IsLetter(p[0])) l.Add(p.Substring(0, 1).ToUpperInvariant()); return l.ToArray(); }

        void Net(Reading r)
        {
            try
            {
                var all = NetworkInterface.GetAllNetworkInterfaces(); if (Steady.Now >= lookAgain || !Array.Exists(all, x => x.Name == inUse && x.OperationalStatus == OperationalStatus.Up))
                {
                    lookAgain = Steady.Now.AddSeconds(15); string was = inUse; int best = BestWay(); inUse = PickNet(adapter, Array.ConvertAll(all, x => new Net1 { Name = x.Name, Up = x.OperationalStatus == OperationalStatus.Up, Real = x.NetworkInterfaceType != NetworkInterfaceType.Loopback && x.NetworkInterfaceType != NetworkInterfaceType.Tunnel, Card = x.NetworkInterfaceType == NetworkInterfaceType.Ethernet || x.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, Way = HasWay(x), Best = Index(x) == best })); if (inUse != was) rx0 = -1;
                }
                foreach (var n in all)
                {
                    if (n.Name != inUse || n.OperationalStatus != OperationalStatus.Up) continue;
                    var s = n.GetIPStatistics(); var t = Steady.Now;
                    double sec = (t - net0).TotalSeconds;
                    if (rx0 >= 0 && sec > 0.2 && s.BytesReceived >= rx0 && s.BytesSent >= tx0)
                    { r.Down = (s.BytesReceived - rx0) / sec / 1e6; r.Up = (s.BytesSent - tx0) / sec / 1e6; }
                    rx0 = s.BytesReceived; tx0 = s.BytesSent; net0 = t;
                    r.DownTotal = rx0 / 1e9; r.UpTotal = tx0 / 1e9; r.LinkGbps = n.Speed > 0 && n.Speed < 10000000000000 ? n.Speed / 1e9 : (double?)null;      // some connections do not tell theirs
                    return;
                }
                rx0 = -1;
            }
            catch (NetworkInformationException) { rx0 = -1; }
        }

        // Two letters on one drive each have their own speed. The counters of the whole drive would show the same number for both.
        static void Count(DiskSource d, string drive, bool shared)
        {
            if (shared) Count(d, "LogicalDisk", d.Letter + ":"); else Count(d, "PhysicalDisk", drive);
        }
        static void Count(DiskSource d, string kind, string name) { d.Read = new PerformanceCounter(kind, "Disk Read Bytes/sec", name); d.Write = new PerformanceCounter(kind, "Disk Write Bytes/sec", name); d.Read.NextValue(); d.Write.NextValue(); }
        // Looked up again when a drive is plugged in or pulled out.
        string letters = ""; void FindDisks()
        {
            letters = string.Join("", Environment.GetLogicalDrives()); foreach (var d in disks) d.End(); disks.Clear();
            try
            {
                if (!NoCounters) foreach (var name in new PerformanceCounterCategory("PhysicalDisk").GetInstanceNames())
                {
                    int sp = name.IndexOf(' '), n;                      // for example "1 C:"
                    if (sp < 1 || !int.TryParse(name.Substring(0, sp), out n) ) continue;
                    foreach (string letter in Letters(name))
                    {
                        if (BadCounter == "no " + letter) continue;
                        // A drive whose counters do not work keeps its space and temperature, and the others are not lost with it (found by Codex).
                        var d = new DiskSource { Number = n, Letter = letter }; try { if (BadCounter == letter) throw new InvalidOperationException(); Count(d, name, Letters(name).Length > 1); } catch (Exception) { d.End(); d.Read = d.Write = null; } disks.Add(d);
                    }
                }
            }
            catch (Exception) { }
            // Windows' own counters are damaged on some PCs. The drives are still there: their space is known, only their speed and temperature are not.
            // The same for a single drive that is missing there. Then only real ones are added, not folders of a cloud service that look like a drive.
            bool none = disks.Count == 0; try { foreach (var d in DriveInfo.GetDrives()) { string letter = d.Name.Substring(0, 1).ToUpperInvariant(); if (d.DriveType == DriveType.Fixed && !disks.Exists(x => x.Letter == letter) && (none || OnDisk(letter))) disks.Add(new DiskSource { Number = -1, Letter = letter }); } } catch (Exception) { }
            disks.Sort(delegate (DiskSource a, DiskSource b) { return string.CompareOrdinal(a.Letter, b.Letter); });
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern int QueryDosDeviceW(string name, StringBuilder to, int max);
        static bool OnDisk(string letter) { var b = new StringBuilder(1024); return QueryDosDeviceW(letter + ":", b, b.Capacity) > 0 && b.ToString().StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase); }
        DateTime diskSlow = DateTime.MinValue; bool looked;
        List<Drive> AllDrives()
        {
            if (!looked) { looked = true; FindDisks(); } var r = new Reading(); bool slowTurn = Steady.Now >= diskSlow; if (slowTurn) diskSlow = Steady.Now.AddSeconds(5);
            try { if (slowTurn && string.Join("", Environment.GetLogicalDrives()) != letters) { FindDisks(); Hardware.Again(); } } catch (Exception) { }
            foreach (var d in disks)
            {
                if (slowTurn)
                {
                    d.Last.Letter = d.Letter; d.Last.Temp = d.Number < 0 ? null : DiskTemp(d.Number);
                    try { var i = new DriveInfo(d.Letter); d.Last.FreeGb = i.TotalFreeSpace / 1073741824.0; d.Last.UsedPct = i.TotalSize > 0 ? 100.0 * (i.TotalSize - i.TotalFreeSpace) / i.TotalSize : (double?)null; }
                    catch (Exception) { d.Last.FreeGb = d.Last.UsedPct = null; }
                }
                var o = new Drive { Letter = d.Letter, Name = Hardware.Drive(d.Number), Temp = d.Last.Temp, FreeGb = d.Last.FreeGb, UsedPct = d.Last.UsedPct };
                try { if (d.Read != null) { o.ReadMb = d.Read.NextValue() / 1e6; o.WriteMb = d.Write.NextValue() / 1e6; d.Bad = 0; } } catch (Exception) { if (++d.Bad == 60) letters = ""; }      // a minute without an answer: all drives are looked up anew
                r.Drives.Add(o);
            }
            return r.Drives;
        }

        // Asks Windows for the drive's own temperature. The handle has no read or write access to the drive.
        static double? DiskTemp(int number)
        {
            using (var h = CreateFileW(@"\\.\PhysicalDrive" + number, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var i = new byte[12]; i[0] = 52; var o = new byte[512]; int used;
                if (!DeviceIoControl(h, 0x2D1400, i, 12, o, o.Length, out used, IntPtr.Zero) || used < 28 || BitConverter.ToInt16(o, 12) < 1) return null;
                int c = BitConverter.ToInt16(o, 26);
                return c > 0 && c < 120 ? (double?)c : null;
            }
        }

        // Temperature, voltage and fan speed need admin rights, so the separate SensorHelper reads them and shares the numbers.
        void CpuExtras(Reading r)
        {
            string text = SharedSensors.Read(SharedSensors.MapName);
            if (text != null) { HelperAt = Steady.Now; SharedSensors.Apply(text, r, CpuFanName); helperRetry = Steady.Now.AddSeconds(3); helperTries = 0; return; }
            if (StartHelper == null || Steady.Now < helperRetry) return;
            // The protection of some games keeps the driver for the processor from loading. After five tries it is left alone until the game is over.
            if (helperTries >= 5 && Playing()) { helperRetry = Steady.Now.AddSeconds(15); return; }
            helperRetry = Steady.Now.AddSeconds(++helperTries < 5 ? 15 : 120); try { StartHelper(); } catch (Exception) { }
        }
        // The frame rate of the game in front, counted by the separate FrameHelper. "--" on the desktop.
        void Frames(Reading r)
        {
            string text = SharedSensors.Read(SharedSensors.FramesName);
            if (text != null) { SharedSensors.Apply(text, r, ""); framesRetry = Steady.Now.AddSeconds(3); framesTries = 0; return; }
            if (StartFrames == null || Steady.Now < framesRetry) return;
            framesRetry = Steady.Now.AddSeconds(++framesTries < 5 ? 15 : 120); try { StartFrames(); } catch (Exception) { }
        }
        DateTime framesRetry = DateTime.MinValue; readonly Delay delay; readonly Weather weather; public static string PlaceFile, PingHost = "", WeatherPlace = "", WeatherStation = "";
        public static void Helpers() { StartHelper = delegate { Run("Fire Panel Sensors"); }; StartFrames = delegate { Run("Fire Panel Frames"); }; }
        // A part that setup did not install, because it finds nothing on this PC, is not asked for again and again.
        static void Run(string task) { if (!Checkup.Has(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree\" + task)) return; using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"" + task + "\"") { UseShellExecute = false, CreateNoWindow = true })) { } }
        public static Action StartHelper, StartFrames;            // set only while the real panel runs
        public static DateTime HelperAt; public static string CpuFanName = "";        // from settings.ini, because the board does not say which plug is which
        public static Func<bool> Playing = Games.On; DateTime helperRetry = DateTime.MinValue; int helperTries, framesTries;
        public void Dispose()
        {
            bool calm = cards == null || cards.End(), still = drives == null || drives.End(); if (calm) { if (nvml) { nvml = false; nvmlShutdown(); } foreach (var o in others) o.Dispose(); others.Clear(); } if (delay != null) delay.Dispose(); if (weather != null) weather.Dispose();
            if (power != null) power.Dispose();
            if (still) foreach (var d in disks) d.End();
        }
    }

    // SignalRGB asks the panel for its name once a second. Nothing is sent from 14 ms before to 6 ms after that moment.
    // FrameHelper hears the beat. Without it, or when it has not been heard for 10 seconds, nothing waits.
    public static class Gap
    {
        [DllImport("kernel32.dll")] static extern void GetSystemTimePreciseAsFileTime(out long t);
        public static double Beat; public static long Waits; const int Before = 14, After = 6;
        public static double Clock() { long t; GetSystemTimePreciseAsFileTime(out t); return t / 1e4; }
        public static bool Now(double clock, double beat) { double age = clock - beat; if (beat <= 0 || age < -2000 || age > 10000) return false; double at = (age % 1000 + 1000) % 1000; return at < After || at > 1000 - Before; }
        public static void Wait() { if (!Now(Clock(), Beat)) return; Waits++; for (int i = 0; i < 40 && Now(Clock(), Beat); i++) Thread.Sleep(1); }
    }

    // Reads the block that SensorHelper fills. This side can only look at it.
    public static class SharedSensors
    {
        public const string MapName = @"Global\FirePanelSensors", FramesName = @"Global\FirePanelFrames"; const int Size = 8192, Magic = 0x31535046;
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        // Null when the helper is not running, was caught in the middle of writing, or has gone quiet for 6 seconds.
        public static string Read(string name)
        {
            try
            {
                using (var m = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read)) using (var v = m.CreateViewAccessor(0, Size, MemoryMappedFileAccess.Read))
                    for (int turn = 0; turn < 5; turn++)
                    {
                        int before = v.ReadInt32(4); Thread.MemoryBarrier();
                        long age = (long)GetTickCount64() - v.ReadInt64(8); int n = v.ReadInt32(16); bool ok = v.ReadInt32(0) == Magic && n >= 0 && n <= Size - 20; var b = new byte[ok ? n : 0];
                        if (ok) v.ReadArray(20, b, 0, n); Thread.MemoryBarrier();
                        if ((before & 1) == 0 && before != 0 && v.ReadInt32(4) == before) return ok && age >= -1000 && age <= 6000 ? Encoding.UTF8.GetString(b) : null;
                        Thread.Sleep(2);
                    }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return null;
        }

        // Lines look like "cpu|Temperature|CPU Package|58". Impossible values are left out and stay "--".
        public static void Apply(string text, Reading r, string fan)
        {
            // Some Ryzen and Threadripper processors tell two temperatures: Tctl is up to 27 degrees too high on purpose, for the fans. Tdie is the real one.
            // Processors from before about 2010 and the AMD FX have no "CPU Package", only their cores: then the warmest one counts.
            bool real = false, gameRate = false; double? spare = null, low = null;
            foreach (var line in text.Split('\n'))
            {
                var c = line.Split('|'); double v; if (c.Length != 4 || !double.TryParse(c[3], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                if (c[0] == "cpu" && c[1] == "Temperature" && v > 0 && v < 125) { if (c[2].IndexOf("Distance", StringComparison.Ordinal) < 0 && !(spare > v)) spare = v; if (c[2] == "CPU Package" || c[2].StartsWith("Core (T", StringComparison.Ordinal)) { bool die = c[2].StartsWith("Core (Tdie", StringComparison.Ordinal); if (die || !real) r.CpuTemp = v; real |= die; } else if (c[2] == "Core Max" || c[2] == "CCDs Max (Tdie)" || c[2] == "CCD1 (Tdie)" && !r.CpuHot.HasValue) r.CpuHot = v; }
                else if (c[0] == "cpu" && c[1] == "Power" && (c[2] == "CPU Package" || c[2] == "Package") && v > 0 && v < 1000) { if (!r.CpuWatts.HasValue) r.CpuWatts = v; }
                else if (c[0] == "cpu" && c[1] == "Voltage" && (c[2] == "CPU Core" || c[2].StartsWith("Core (SVI")) && v > 0.2 && v < 2.5) r.CpuVolts = v;
                else if (c[0] == "fps" && c[1] == "Frames" && v >= 0 && v < 2000) { r.Fps = v; gameRate = c[2] == "Game" && v > 0; }
                else if (c[0] == "fpslow" && c[1] == "Frames" && c[2] == "Game" && v > 0 && v < 2000) low = v;
                else if (c[0] == "lat" && c[1] == "Frames" && v >= 1 && v < 1000) r.PcLag = v;
                else if (c[0] == "net" && c[1] == "Server" && v >= 0x01000000 && v < 0xE0000000 && v == Math.Floor(v)) r.GameServer = (uint)v;
                else if (c[0] == "usb" && c[1] == "Beat") Gap.Beat = v;
                else if (c[0] == "board" && c[1] == "Fan" && v >= 0 && v < 20000 && c[2] == (string.IsNullOrEmpty(fan) ? "CPU Fan" : fan)) r.CpuFan = v;
            }
            if (!r.CpuTemp.HasValue) r.CpuTemp = spare;
            if (gameRate || low.HasValue || text.IndexOf("fps", StringComparison.Ordinal) >= 0) r.FpsLow = gameRate ? low : null;
        }
    }

    public interface IReader : IDisposable { Reading Read(); }

    // Reads once a second on its own thread, so a slow reading never holds up the panel.
    // A failed source is closed and opened again after a pause. A stuck one is left behind and replaced, at most three times at once.
    public sealed class SensorFeed : IDisposable
    {
        sealed class Shift { public long Beat; public volatile bool Over; }
        readonly Func<IReader> make; readonly int every, stuck; readonly Stopwatch clock = Stopwatch.StartNew(); readonly object gate = new object();
        Thread worker; Shift shift; Reading last; long lastAt = -1; int left; volatile bool stop;
        public int Restarts, Replaced;

        public SensorFeed(Func<IReader> make, int every, int stuck) { this.make = make; this.every = every; this.stuck = stuck; Start(); }

        void Start()
        {
            var me = new Shift { Beat = clock.ElapsedMilliseconds }; shift = me;
            worker = new Thread(delegate () {
                int pause = every;
                while (!stop && !me.Over)
                {
                    try
                    {
                        using (var s = make())
                            while (!stop && !me.Over)
                            {
                                Thread.Sleep(every); Interlocked.Exchange(ref me.Beat, clock.ElapsedMilliseconds);
                                var r = s.Read(); Pc.Take(r);
                                lock (gate) if (!me.Over) { last = r; lastAt = clock.ElapsedMilliseconds; }
                                pause = every;
                            }
                    }
                    catch (Exception e)
                    {
                        Interlocked.Increment(ref Restarts); Console.WriteLine("Sensors failed, trying again in " + pause + " ms: " + e.GetType().Name + " " + e.Message);
                        for (int w = 0; w < pause && !stop && !me.Over; w += 50) { Thread.Sleep(50); Interlocked.Exchange(ref me.Beat, clock.ElapsedMilliseconds); }
                        pause = Math.Min(pause * 2, every * 60);
                    }
                }
                if (me.Over) Interlocked.Decrement(ref left);
            }) { IsBackground = true, Name = "sensors", Priority = ThreadPriority.AboveNormal };
            worker.SetApartmentState(ApartmentState.MTA); worker.Start();
        }

        // Readings older than six turns are dropped, so a frozen number is never shown as live.
        public Reading Latest
        {
            get
            {
                lock (gate)
                {
                    long now = clock.ElapsedMilliseconds;
                    if (!stop && now - Interlocked.Read(ref shift.Beat) > stuck && left < 3) { shift.Over = true; Interlocked.Increment(ref left); Replaced++; Start(); }
                    return lastAt >= 0 && now - lastAt < every * 6 ? last : new Reading { Time = DateTime.Now };
                }
            }
        }
        public void Dispose() { Thread w; lock (gate) { stop = true; w = worker; } w.Join(1500); }
    }
}