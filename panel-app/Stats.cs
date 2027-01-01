// Every reading that can be put on a line of the main page.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace PanelApp
{
    public sealed class Stat
    {
        public string Id, Menu, Key; public Func<Reading, Drive, Look, string> Value;      // Menu: the name in the remote, Key: the short label on the screen
        public override string ToString() { return Menu; }
    }

    public static class Stats
    {
        static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
        public static string N(double? v, string format, string unit) { return v.HasValue ? v.Value.ToString(format, En) + unit : "--"; }
        public static string Speed(double? v) { return !v.HasValue ? "--" : v >= 9999.5 ? N(v / 1000, "0.0", " GB/s") : v.Value.ToString(v < 99.95 ? "0.0" : "0", En) + " MB/s"; }
        public static string Amount(double? gb) { return gb >= 999.95 ? N(gb / 1000, "0.0", " TB") : gb < 0.9995 ? N(gb * 1000, "0", " MB") : N(gb, "0.0", " GB"); }
        public static string Duration(TimeSpan t) { return t.TotalHours < 1 ? t.Minutes + " min" : t.Days > 0 ? t.Days + "d " + t.Hours + "h" : t.Hours + "h " + t.Minutes + "m"; }
        public static double? Pct(double? used, double? total) { return used.HasValue && total.HasValue && total > 0 ? used / total * 100 : null; }
        public static double? Deg(double? c, Look l) { return l.Is("fahrenheit") ? c * 9 / 5 + 32 : c; }
        public static string Unit(Look l) { return l.Is("fahrenheit") ? "\u00B0F" : "\u00B0C"; }
        public static string Temp(double? c, Look l) { return N(Deg(c, l), "0", Unit(l)); }
        public static string Outside(double? f, Look l) { bool c = l.Is("weather_celsius"); return N(c ? (f - 32) * 5 / 9 : f, "0", c ? "\u00B0C" : "\u00B0F"); }
        public static bool Exact(string id) { return id == "fpslow" || id == "wxnext" || id == "wxrain"; }
        public static string Delay(double? ms) { return ms >= 999.5 ? N(ms / 1000, "0.0", " s") : N(ms, "0", " ms"); }

        public static string GpuFan(Reading r) { return r.GpuFan.HasValue || !r.GpuFanRpm.HasValue ? N(r.GpuFan, "0", "%") : N(r.GpuFanRpm, "0", " RPM"); }

        static readonly Card none = new Card();
        // With several cards: the first one that is not in front already.
        static Card Second(Reading r) { for (int i = 0; i < r.Cards.Count; i++) if (i != r.Main) return r.Cards[i]; return none; }
        static readonly List<Stat> all = new List<Stat>();
        static void Add(string id, string menu, string key, Func<Reading, Drive, Look, string> v) { all.Add(new Stat { Id = id, Menu = menu, Key = key, Value = v }); }
        static Stats()
        {
            Add("none", "(empty)", "", (r, d, l) => "");
            Add("fps", "FPS in games, otherwise monitor Hz", "FPS", (r, d, l) => N(r.Fps ?? r.Hz, "0", "")); Add("lat", "LAT in games, otherwise PING", "LAT", (r, d, l) => Delay(r.Lat)); Add("ping", "Ping (game server or internet)", "PING", (r, d, l) => Delay(r.Ping));
            Add("cputemp", "CPU temperature", "Temp", (r, d, l) => Temp(r.CpuTemp, l)); Add("cpuload", "CPU load", "Load", (r, d, l) => N(r.CpuLoad, "0", "%")); Add("cpughz", "CPU clock", "Clock", (r, d, l) => N(r.CpuGhz, "0.0", " GHz"));
            Add("cpupeak", "CPU fastest core clock", "Boost", (r, d, l) => N(r.CpuPeakGhz, "0.0", " GHz")); Add("cpuwatts", "CPU power", "Power", (r, d, l) => N(r.CpuWatts, "0", " W")); Add("cpubusy", "CPU busiest core", "Top core", (r, d, l) => N(r.CpuBusiest, "0", "%"));
            Add("cpuhot", "CPU hottest core", "Hottest", (r, d, l) => Temp(r.CpuHot, l)); Add("cpuvolts", "CPU voltage", "Volts", (r, d, l) => N(r.CpuVolts, "0.00", " V")); Add("cpufan", "CPU fan (volts if there is no fan reading)", "Fan", (r, d, l) => N(r.CpuFan, "0", " RPM"));
            Add("gputemp", "GPU temperature", "Temp", (r, d, l) => Temp(r.GpuTemp, l)); Add("gpuload", "GPU load", "Load", (r, d, l) => N(r.GpuLoad, "0", "%")); Add("gpughz", "GPU clock", "Clock", (r, d, l) => N(r.GpuMhz / 1000, "0.0", " GHz"));
            Add("gpuwatts", "GPU power", "Power", (r, d, l) => r.GpuWatts.HasValue ? N(r.GpuWatts, "0", " W") : N(r.GpuPowerPct, "0", "%")); Add("vram", "Video memory used", "VRAM", (r, d, l) => N(r.VramUsed, "0.0", " GB")); Add("vrampct", "Video memory usage in percent", "VRAM", (r, d, l) => N(Pct(r.VramUsed, r.VramTotal), "0", "%")); Add("gpufan", "GPU fan", "Fan", (r, d, l) => GpuFan(r));
            Add("gpu2temp", "Second graphics card temperature", "GPU 2", (r, d, l) => Temp(Second(r).Temp, l)); Add("gpu2load", "Second graphics card load", "GPU 2", (r, d, l) => N(Second(r).Load, "0", "%"));
            Add("cputhreads", "CPU threads", "Threads", (r, d, l) => N(r.Cores.Length > 0 ? r.Cores.Length : (double?)null, "0", "")); Add("vramfree", "Video memory free", "Free", (r, d, l) => N(r.VramTotal - r.VramUsed, "0.0", " GB")); Add("vramtotal", "Video memory size", "Total", (r, d, l) => N(r.VramTotal, "0.0", " GB"));
            Add("ramused", "Memory used", "Used", (r, d, l) => N(r.RamUsed, "0.0", " GB")); Add("ramfree", "Memory free", "Free", (r, d, l) => N(r.RamTotal - r.RamUsed, "0.0", " GB")); Add("rampct", "Memory usage in percent", "Usage", (r, d, l) => N(Pct(r.RamUsed, r.RamTotal), "0", "%"));
            Add("down", "Download speed", "Down", (r, d, l) => Speed(r.Down)); Add("up", "Upload speed", "Up", (r, d, l) => Speed(r.Up)); Add("downtotal", "Downloaded since start", "Got", (r, d, l) => Amount(r.DownTotal)); Add("uptotal", "Uploaded since start", "Sent", (r, d, l) => Amount(r.UpTotal));
            Add("disktemp", "Drive temperature", "Temp", (r, d, l) => Temp(d.Temp, l)); Add("diskpct", "Drive space used in percent", "Used", (r, d, l) => N(d.UsedPct, "0", "%")); Add("diskfree", "Drive free space", "Free", (r, d, l) => Amount(d.FreeGb)); Add("diskread", "Drive read speed", "Read", (r, d, l) => Speed(d.ReadMb)); Add("diskwrite", "Drive write speed", "Write", (r, d, l) => Speed(d.WriteMb));
            Add("fpslow", "1% low FPS in games", "1% low", (r, d, l) => N(r.Fps.HasValue ? r.FpsLow : null, "0", ""));
            Add("wxnext", "Temperature in 3 hours", "In 3h", (r, d, l) => Outside(r.NextF, l));
            Add("wxrain", "Rain chance in next 3 hours", "Rain", (r, d, l) => N(r.RainChance, "0", "%"));
            Add("processes", "Running processes", "Tasks", (r, d, l) => N(r.Processes, "0", "")); Add("uptime", "PC on for", "On for", (r, d, l) => Duration(r.Uptime));
        }
        // Some numbers mean something else in a game than on the desktop. Their name changes in the same moment, and the unit comes with the value.
        public static string NameNow(string id, Reading r) { if (id == "fps") return r.Fps.HasValue || !r.Hz.HasValue ? "FPS" : "Hz"; if (id == "lat") return r.PcLag.HasValue ? "LAT" : "PING"; var s = Find(id); return s == null ? "" : s.Key; }
        public static IList<Stat> All { get { return all; } }
        public static Stat Find(string id) { foreach (var s in all) if (s.Id == id) return s; return null; }
    }
}
