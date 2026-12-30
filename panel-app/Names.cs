// What the parts of this PC are called, and one set of readings for every graphics card. Only model names are read, never serial numbers.
using System;
using System.Collections.Generic;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace PanelApp
{
    // One graphics card. Small: it is part of the processor and borrows the memory of the PC.
    public sealed class Card
    {
        public string Name = "", Id = ""; public bool Small; public double? Load, Temp, Fan, Watts, LimitWatts, Mhz, MemMhz, MemLoad, PowerPct, FanRpm, PcieGen, PcieWidth, PState, VramUsed, VramTotal;
        public static Card From(string name, bool small, Reading r)
        {
            return new Card { Name = Hardware.Clean(name), Small = small, Load = r.GpuLoad, Temp = r.GpuTemp, Fan = r.GpuFan, Watts = r.GpuWatts, LimitWatts = r.GpuLimitWatts, Mhz = r.GpuMhz, MemMhz = r.GpuMemMhz, MemLoad = r.GpuMemLoad, PowerPct = r.GpuPowerPct, FanRpm = r.GpuFanRpm, PcieGen = r.PcieGen, PcieWidth = r.PcieWidth, PState = r.PState, VramUsed = r.VramUsed, VramTotal = r.VramTotal };
        }
        public void To(Reading r)
        {
            r.GpuLoad = Load; r.GpuTemp = Temp; r.GpuFan = Fan; r.GpuWatts = Watts; r.GpuLimitWatts = LimitWatts; r.GpuMhz = Mhz; r.GpuMemMhz = MemMhz; r.GpuMemLoad = MemLoad; r.GpuPowerPct = PowerPct; r.GpuFanRpm = FanRpm; r.PcieGen = PcieGen; r.PcieWidth = PcieWidth; r.PState = PState; r.VramUsed = VramUsed; r.VramTotal = VramTotal;
        }
        public Card Copy() { return (Card)MemberwiseClone(); }
        // A name of its own for each, also for two of the same kind: "RTX 5090" and "RTX 5090 #2". The settings keep it to find the card again.
        public static void Number(List<Card> all)
        {
            for (int i = 0; i < all.Count; i++) { string s = Hardware.Short(all[i].Name); if (s == "") s = "Graphics card"; if (s.Length > 50) s = s.Substring(0, 50).Trim(); int n = 1; for (int k = 0; k < i; k++) if (all[k].Id == s || all[k].Id.StartsWith(s + " #")) n++; all[i].Id = n > 1 ? s + " #" + n : s; }
        }
        // The strongest one: a real card before one inside the processor, then the most memory of its own.
        public static int Best(List<Card> all) { int best = -1; for (int i = 0; i < all.Count; i++) if (best < 0 || all[best].Small && !all[i].Small || all[best].Small == all[i].Small && (all[i].VramTotal ?? 0) > (all[best].VramTotal ?? 0) + 0.01) best = i; return best; }
        // For tests and pictures: cards with very different names and numbers.
        public static List<Card> Pretend(int n)
        {
            string[] names = { "NVIDIA GeForce RTX 5090", "NVIDIA GeForce RTX 5090", "AMD Radeon RX 7900 XTX", "NVIDIA RTX PRO 6000 Blackwell Max-Q Workstation Edition", "Intel Arc A770 Graphics", "ASUS ROG Astral GeForce RTX 5090 32GB GDDR7 OC Edition White", "NVIDIA GeForce RTX 2080 SUPER", "AMD Radeon PRO W7900 Dual Slot" }; var l = new List<Card>();
            for (int i = 0; i < n; i++) l.Add(new Card { Name = names[i % names.Length], Load = i % 3 == 2 ? 7 : 100 - i * 3, Temp = 71 - i * 4, Fan = 60 - i * 5, Watts = i % 3 == 2 ? 38 : 575 - i * 40, Mhz = 2850 - i * 130, MemMhz = 7750, MemLoad = 48, VramUsed = 27.4 - i, VramTotal = 32, PcieGen = 5, PcieWidth = 16, PState = 2 }); Number(l); return l;
        }
    }

    public static class Hardware
    {
        public static volatile string Cpu = "", Board = "", Ram = ""; static volatile Dictionary<int, string> drives = new Dictionary<int, string>(); static volatile string[] screens = new string[0]; static int asked; public static volatile bool Ready;
        public static string Drive(int n) { string s; return drives.TryGetValue(n, out s) ? s : ""; }
        public static string[] Screens { get { return screens; } }
        public static string[] Drives { get { var d = drives; var k = new List<int>(d.Keys); k.Sort(); var l = new List<string>(); foreach (int n in k) if (d[n] != "") l.Add(d[n]); return l.ToArray(); } }

        // Asked once, on a thread of its own, because Windows can take seconds to answer. Each answer that fails leaves its name empty.
        public static void Look()
        {
            if (Interlocked.Exchange(ref asked, 1) != 0) return;
            Try(() => Cpu = Clean(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "") as string));
            Try(() => { const string k = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS"; Board = Join(Maker(Registry.GetValue(k, "BaseBoardManufacturer", "") as string), Clean(Registry.GetValue(k, "BaseBoardProduct", "") as string)); });
            var t = new Thread(delegate ()
            {
                Try(() => { var l = new List<string[]>(); Ask(null, "SELECT Manufacturer, PartNumber, Capacity, ConfiguredClockSpeed, SMBIOSMemoryType FROM Win32_PhysicalMemory", o => l.Add(new[] { S(o, "Manufacturer"), S(o, "PartNumber"), S(o, "Capacity"), S(o, "ConfiguredClockSpeed"), S(o, "SMBIOSMemoryType") })); Ram = Sticks(l); });
                Try(() => { var d = new Dictionary<int, string>(); Ask(null, "SELECT Index, Model FROM Win32_DiskDrive", o => { int n; if (int.TryParse(S(o, "Index"), out n)) d[n] = Disk(S(o, "Model")); }); drives = d; });
                Try(() => { var l = new List<string>(); Ask(@"root\wmi", "SELECT UserFriendlyName FROM WmiMonitorID", o => { var c = o["UserFriendlyName"] as ushort[]; if (c == null) return; var b = new StringBuilder(); foreach (ushort u in c) if (u > 31) b.Append((char)u); string s = Clean(b.ToString()); if (s != "") l.Add(s); }); screens = l.ToArray(); }); Ready = true;
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "hardware names" }; t.Start();
        }
        // The names of the drives once more, after one was plugged in.
        public static void Again() { ThreadPool.QueueUserWorkItem(delegate { Try(() => { var d = new Dictionary<int, string>(); Ask(null, "SELECT Index, Model FROM Win32_DiskDrive", o => { int n; if (int.TryParse(S(o, "Index"), out n)) d[n] = Disk(S(o, "Model")); }); drives = d; }); }); }
        static void Try(Action a) { try { a(); } catch (Exception) { } }
        static string S(ManagementBaseObject o, string k) { var v = o[k]; return v == null ? "" : v.ToString().Trim(); }
        static void Ask(string where, string what, Action<ManagementBaseObject> each)
        {
            using (var s = where == null ? new ManagementObjectSearcher(what) : new ManagementObjectSearcher(where, what)) { s.Options.Timeout = TimeSpan.FromSeconds(20); using (var all = s.Get()) foreach (ManagementBaseObject o in all) using (o) each(o); }
        }

        static readonly string[] Empty = { "to be filled", "default string", "system product name", "not specified", "not available", "unknown", "undefined", "o.e.m", "none", "n/a", "type2 - board" };
        // "12th Gen Intel(R) Core(TM) i9-12900KF CPU @ 3.20GHz" becomes "Intel Core i9-12900KF".
        public static string Clean(string s)
        {
            if (s == null) return ""; var b = new StringBuilder(); foreach (char c in s) b.Append(char.IsControl(c) || c == '|' ? ' ' : c); s = b.ToString();
            s = Regex.Replace(s, @"\((R|TM|C)\)|\u00AE|\u2122", " ", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"\s+(CPU\s*)?@\s*[\d.,]+\s*[GM]Hz.*$", "", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"^\s*\d+(st|nd|rd|th) Gen\s+", "", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"\s+(with Radeon.*|w/\s*Radeon.*|\d+-Core Processor|(Dual|Quad|Six|Eight|Twelve|Sixteen)-Core Processor|Processor|CPU)\s*$", "", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"\s+-(?=\w)", "-"); s = Regex.Replace(s, @"\s+", " ").Trim();
            string low = s.ToLowerInvariant(); foreach (var e in Empty) if (low == e || e.Length > 4 && low.StartsWith(e)) return ""; return s.Length > 120 ? s.Substring(0, 120).Trim() : s;
        }
        // For narrow places: only what tells one model from another.
        public static string Short(string s)
        {
            s = Clean(s); s = Regex.Replace(s, @"^(NVIDIA|AMD|Intel|ATI)\s+", "", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"^(GeForce|Radeon|Core|Quadro)\s+(?=\S)", "", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"\s+Graphics$", "", RegexOptions.IgnoreCase); return s;
        }
        static string Maker(string s)
        {
            s = Clean(s); string l = s.ToLowerInvariant(); if (l.StartsWith("asus")) return "ASUS"; if (l.StartsWith("micro-star")) return "MSI"; if (l.StartsWith("gigabyte")) return "Gigabyte"; if (l.StartsWith("hewlett")) return "HP"; if (Regex.IsMatch(s, "^(0x)?[0-9A-F]{4,}$", RegexOptions.IgnoreCase)) return "";
            return Regex.Replace(s, @"[,\s]+(Co\.?,?\s*Ltd\.?|Inc\.?|Corp\.?|Corporation|Computer|Technology|International|Limited|LLC|GmbH)(?=[,\s.]|$)", "", RegexOptions.IgnoreCase).Trim(' ', ',', '.');
        }
        static string Join(string maker, string name) { return maker == "" || name.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? name : name == "" ? maker : maker + " " + name; }
        static string Disk(string s) { s = Clean(s); s = Regex.Replace(s, @"\s+(SCSI Disk Device|ATA Device|USB Device|SCSI Device)$", "", RegexOptions.IgnoreCase); return Regex.Replace(s, @"^(NVMe|ATA)\s+(?=\S)", "", RegexOptions.IgnoreCase); }
        // Maker, part number, bytes, speed and kind of each stick. The same sticks are counted together.
        public static string Sticks(List<string[]> all)
        {
            var kinds = new List<string>(); var many = new List<int>(); foreach (var s in all)
            {
                string kind; switch (s[4]) { case "20": kind = "DDR"; break; case "21": kind = "DDR2"; break; case "24": kind = "DDR3"; break; case "26": kind = "DDR4"; break; case "30": kind = "LPDDR4"; break; case "34": kind = "DDR5"; break; case "35": kind = "LPDDR5"; break; default: kind = ""; break; }
                ulong size; ulong.TryParse(s[2], out size); int mhz; int.TryParse(s[3], out mhz); string name = Join(Maker(s[0]), Clean(s[1])), more = (size > 0 ? size / 1073741824.0 >= 1 ? (size / 1073741824) + " GB" : (size / 1048576) + " MB" : "") + (kind == "" ? "" : " " + kind + (mhz > 0 ? "-" + mhz : "")); string one = name + "|" + more.Trim(); int at = kinds.IndexOf(one); if (at < 0) { kinds.Add(one); many.Add(1); } else many[at]++;
            }
            var b = new StringBuilder(); for (int i = 0; i < kinds.Count; i++) { var p = kinds[i].Split('|'); if (b.Length > 0) b.Append(" + "); string size = many[i] > 1 && p[1] != "" ? many[i] + " x " + p[1] : p[1]; b.Append(p[0]).Append(p[0] != "" && size != "" ? ", " : "").Append(size); } string t = b.ToString(); return t.Length > 160 ? t.Substring(0, 160) : t;
        }
    }
}
