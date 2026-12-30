// Readings of any graphics card (NVIDIA, AMD, Intel) from Windows itself, the same source Task Manager uses. No driver, no admin rights, nothing is changed.
// It is used for every card that NVIDIA's own library does not tell about. What a card does not tell stays empty, never a guess.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PanelApp
{
    // The load and the used memory of all cards come from one look at Windows' counters, shared by the cards.
    public sealed class GpuCounts
    {
        PerformanceCounterCategory engines, memory; public InstanceDataCollectionCollection Before, Now, Memory;
        public GpuCounts() { try { engines = new PerformanceCounterCategory("GPU Engine"); Now = engines.ReadCategory(); } catch (Exception) { engines = null; } try { memory = new PerformanceCounterCategory("GPU Adapter Memory"); memory.ReadCategory(); } catch (Exception) { memory = null; } }
        public void Look()
        {
            Before = Now; Now = Memory = null; try { if (engines != null) Now = engines.ReadCategory(); } catch (Exception) { } try { if (memory != null) Memory = memory.ReadCategory(); } catch (Exception) { }
        }
    }

    public sealed class AnyGpu : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct Many { public uint Count; public IntPtr List; }
        [StructLayout(LayoutKind.Sequential)] struct Ask { public uint Adapter, Type; public IntPtr Data; public uint Size; }
        [DllImport("gdi32.dll")] static extern int D3DKMTEnumAdapters2(ref Many m);
        [DllImport("gdi32.dll")] static extern int D3DKMTQueryAdapterInfo(ref Ask a);
        [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref uint handle);

        uint card; string luid; public string Name = ""; public int Bus = -1; double own, shared; public bool Small; bool lends, turned;
        public static byte[] Info(uint adapter, uint type, int size, byte[] seed)
        {
            var p = Marshal.AllocHGlobal(size); try { var b = seed ?? new byte[size]; Marshal.Copy(b, 0, p, size); var a = new Ask { Adapter = adapter, Type = type, Data = p, Size = (uint)size }; if (D3DKMTQueryAdapterInfo(ref a) != 0) return null; var o = new byte[size]; Marshal.Copy(p, o, 0, size); return o; } finally { Marshal.FreeHGlobal(p); }
        }

        // Every card of this PC, the ones with the most memory first. Cards that are known already are kept, and those that are gone are closed.
        // Not: the ones the caller reads another way (skip), software, and screens that only pretend to be a card.
        public static List<AnyGpu> All(List<AnyGpu> have, Func<int, string, bool> skip)
        {
            var found = new List<AnyGpu>(); var close = new List<uint>(); bool asked = false;
            try
            {
                var m = new Many(); if (D3DKMTEnumAdapters2(ref m) != 0 || m.Count > 256) return have; int room = (int)m.Count + 8; m.Count = (uint)room; m.List = Marshal.AllocHGlobal(room * 20);
                try
                {
                    if (D3DKMTEnumAdapters2(ref m) != 0) return have; asked = true;
                    for (int i = 0; i < m.Count && i < room; i++)
                    {
                        uint h = (uint)Marshal.ReadInt32(m.List, i * 20); string id = "luid_0x" + Marshal.ReadInt32(m.List, i * 20 + 8).ToString("X8") + "_0x" + Marshal.ReadInt32(m.List, i * 20 + 4).ToString("X8"); var kind = Info(h, 15, 4, null); var size = Info(h, 3, 24, null); uint k = kind == null ? 0 : BitConverter.ToUInt32(kind, 0);
                        if (size == null || (k & 1) == 0 || (k & 0x44) != 0) { close.Add(h); continue; }      // it cannot draw, is only software, or only stands for a screen
                        var place = Info(h, 6, 12, null); int bus = place == null ? -1 : BitConverter.ToInt32(place, 0); string name = ""; var said = Info(h, 8, 2080, null); if (said != null) { name = System.Text.Encoding.Unicode.GetString(said, 0, 520); int z = name.IndexOf('\0'); if (z >= 0) name = name.Substring(0, z); }
                        if (skip(bus, name)) { close.Add(h); continue; } var known = have.Find(x => x.luid == id && x.card != 0); if (known != null) { close.Add(h); if (!found.Contains(known)) found.Add(known); continue; }
                        double mine = BitConverter.ToUInt64(size, 0) / 1073741824.0; found.Add(new AnyGpu { card = h, luid = id, Name = name, Bus = bus, own = mine, shared = BitConverter.ToUInt64(size, 16) / 1073741824.0, lends = mine < 1 || (k & 0x20) != 0, Small = mine < 1 || (k & 0x20) != 0 });
                    }
                }
                finally { Marshal.FreeHGlobal(m.List); foreach (uint h in close) { uint x = h; D3DKMTCloseAdapter(ref x); } }
            }
            catch (Exception) { if (!asked) return have; }
            foreach (var x in have) if (!found.Contains(x)) x.Dispose(); found.Sort((a, b) => a.Small != b.Small ? a.Small.CompareTo(b.Small) : a.own != b.own ? b.own.CompareTo(a.own) : string.CompareOrdinal(a.luid, b.luid)); return found;
        }

        // Every program has its own share of every part of the card. The busiest part counts, as in Task Manager.
        // Null: right after a start or a restart of the driver there is nothing to compare with yet. That is not the same as a card nobody uses, which is at 0.
        internal static double? Busiest(string luid, IEnumerable<string> now, IEnumerable<string> before, Func<string, double> value)
        {
            var had = new HashSet<string>(before.Where(x => x.IndexOf(luid, StringComparison.OrdinalIgnoreCase) >= 0)); var sum = new Dictionary<string, double>(); bool here = false, known = false;
            foreach (string id in now)
            {
                if (id.IndexOf(luid, StringComparison.OrdinalIgnoreCase) < 0) continue; here = true; if (!had.Contains(id)) continue; known = true; double v = value(id); if (!(v > 0)) continue;
                int e = id.IndexOf("_eng_", StringComparison.OrdinalIgnoreCase); string part = e < 0 ? id : id.Substring(e); double s; sum.TryGetValue(part, out s); sum[part] = s + v;
            }
            if (!known && (here || had.Count > 0)) return null; double top = 0; foreach (double v in sum.Values) top = Math.Max(top, v); return Math.Min(100, top);
        }
        // Null: the card is gone, for example while its driver is being updated.
        public Card Read(GpuCounts all)
        {
            var r = new Card { Name = Hardware.Clean(Name), Small = Small }; var a = Info(card, 62, 64, null); if (a != null)
            {
                double c = BitConverter.ToUInt32(a, 56) / 10.0, pct = BitConverter.ToUInt32(a, 52) / 10.0, mem = BitConverter.ToUInt64(a, 8) / 1e6; uint fan = BitConverter.ToUInt32(a, 48);
                if (c > 0 && c < 130) r.Temp = c; if (pct > 0 && pct <= 200) r.PowerPct = pct; if (mem > 0 && mem < 100000) r.MemMhz = mem; if (fan > 0 && fan < 20000) turned = true; if (turned && fan < 20000) r.FanRpm = fan;      // 0 counts only from a card that has shown its fan turning
            }
            else if (Info(card, 15, 4, null) == null) return null;
            var n = Info(card, 61, 56, null); if (n != null) { double mhz = BitConverter.ToUInt64(n, 8) / 1e6; if (mhz > 0 && mhz < 10000) r.Mhz = mhz; }
            try
            {
                if (all.Now != null && all.Before != null)
                {
                    // Every program has its own share of every part of the card. The busiest part counts, as in Task Manager.
                    const string what = "Utilization Percentage"; var nu = all.Now[what]; var old = all.Before[what];
                    if (nu != null && old != null) r.Load = Busiest(luid, nu.Keys.Cast<string>(), old.Keys.Cast<string>(), id => CounterSample.Calculate(old[id].Sample, nu[id].Sample));
                }
            }
            catch (Exception) { }
            try
            {
                if (all.Memory != null)
                {
                    var now = all.Memory; double mine = 0, lent = 0; bool any = false; foreach (string id in now["Dedicated Usage"].Keys) if (id.StartsWith(luid, StringComparison.OrdinalIgnoreCase)) { any = true; mine += now["Dedicated Usage"][id].RawValue; lent += now["Shared Usage"][id].RawValue; }
                    // A card inside the processor uses the memory of the PC, so that part counts too.
                    if (any) { r.VramUsed = (lends ? mine + lent : mine) / 1073741824.0; r.VramTotal = lends ? own + shared : own; }
                }
            }
            catch (Exception) { }
            if (!r.VramTotal.HasValue) r.VramTotal = lends ? own + shared : own; return r;
        }
        public void Dispose() { if (card != 0) { D3DKMTCloseAdapter(ref card); card = 0; } }
    }
}
