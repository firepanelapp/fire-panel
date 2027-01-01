// Looks after Fire Panel on any PC: remembers what the PC is made of, finds another real number for a reading it does not have,
// leaves out a part that keeps crashing, writes problems down in plain words, and makes a report without anything personal.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace PanelApp
{
    // Small files of the kind name=value. Written to a second file first, so a power cut never leaves half of one.
    static class Ini
    {
        public static Dictionary<string, string> Read(string file)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal); try { foreach (var l in Stamina.Lines(file)) { int i = l.IndexOf('='); if (i > 0 && l[0] != '#') d[l.Substring(0, i)] = l.Substring(i + 1); } } catch (Exception) { } return d;
        }
        public static bool Write(string file, Dictionary<string, string> d)
        {
            try { var b = new StringBuilder(); foreach (var p in d) b.Append(p.Key).Append('=').Append(p.Value.Replace('\r', ' ').Replace('\n', ' ')).Append("\r\n"); Stamina.Sure(file, b.ToString()); return true; } catch (Exception) { return false; }
        }
        public static string Get(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : ""; }
        public static int Int(Dictionary<string, string> d, string k) { int v; return int.TryParse(Get(d, k), out v) ? v : 0; }
        public static long Long(Dictionary<string, string> d, string k) { long v; return long.TryParse(Get(d, k), out v) ? v : 0; }
    }

    // What this PC is made of. Read at every start: the first time everything is set up for it, later only what was changed.
    public static class Pc
    {
        public const string FileName = "this-pc.ini"; static readonly object gate = new object(); static readonly Stopwatch run = new Stopwatch(); static string file; static bool keep, compared; static Action<string> tell; static Dictionary<string, string> known = new Dictionary<string, string>();
        static HashSet<string> has = new HashSet<string>(); static readonly Dictionary<string, long> seen = new Dictionary<string, long>(); static long savedAt; static bool dirty, met; public static volatile bool On; public static Func<long> Clock = () => run.ElapsedMilliseconds;
        public static bool Settled { get { return On && (met && compared || Clock() > 25000); } }
        // keep: only the display itself writes the file. The remote and the monitors read it.
        public static void Start(string home, bool keep, Action<string> tell)
        {
            lock (gate) { file = Path.Combine(home, FileName); Pc.keep = keep; Pc.tell = tell; known = Ini.Read(file); has = new HashSet<string>(Ini.Get(known, "has").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)); seen.Clear(); compared = false; dirty = false; met = has.Count > 0; savedAt = -100000; run.Restart(); On = true; }
        }
        public static void End() { On = false; }

        static readonly string[] Parts = { "cpu", "board", "ram", "cards", "drives", "screens" }, Titles = { "Processor", "Board", "Memory", "Graphics", "Drives", "Monitors" };
        static string[] Now(Reading r) { return new[] { Hardware.Cpu, Hardware.Board, Hardware.Ram, string.Join("; ", r.Cards.ConvertAll(c => c.Name).ToArray()), string.Join("; ", Hardware.Drives), string.Join("; ", Hardware.Screens) }; }
        static string Key(Stat s, Drive d) { return s.Id.StartsWith("disk") ? s.Id + "@" + d.Letter : s.Id; }
        static readonly Look Any = new Look();
        // Every new set of readings passes here.
        public static void Take(Reading r)
        {
            if (!On) return; string to = null; Dictionary<string, string> copy = null; lock (gate)
            {
                long now = Clock(); foreach (var s in Stats.All) { if (s.Id == "none" || s.Id == "fps" || s.Id == "lat" || Stats.Exact(s.Id)) continue; if (s.Id.StartsWith("disk")) { foreach (var d in r.Drives) Mark(s, d, r, now); } else Mark(s, null, r, now); }
                if (!compared && (Hardware.Ready && (r.Cards.Count > 0 || now > 20000) || now > 60000)) { compared = true; Compare(Now(r)); }
                if (keep && dirty && now - savedAt > 20000 && compared) { savedAt = now; dirty = false; var l = new List<string>(has); l.Sort(StringComparer.Ordinal); known["has"] = string.Join(" ", l.ToArray()); to = file; copy = new Dictionary<string, string>(known); }
            }
            if (copy != null) Ini.Write(to, copy);      // outside, so the picture never waits for a busy drive
        }
        static void Mark(Stat s, Drive d, Reading r, long now) { if (s.Value(r, d, Any).StartsWith("--")) return; string k = Key(s, d); seen[k] = now; if (has.Add(k)) dirty = true; }
        internal static List<string> Compare(string[] now)
        {
            var news = new List<string>(); bool first = known.Count == 0; for (int i = 0; i < Parts.Length; i++)
            {
                string was = Ini.Get(known, Parts[i]); if (now[i] == "" || now[i] == was) continue; if (!first && was != "") news.Add(Titles[i] + ": " + was + " -> " + now[i]); known[Parts[i]] = now[i];
                // Another part may tell other things, so what the old one could do is forgotten.
                if (!first && was != "") has.RemoveWhere(k => !seen.ContainsKey(k) && (Parts[i] == "cards" ? k.StartsWith("gpu") || k.StartsWith("vram") : Parts[i] == "drives" ? k.StartsWith("disk") : (i < 2) && k.StartsWith("cpu")));
            }
            if (first || news.Count > 0) { dirty = true; known[first ? "first" : "changed"] = DateTime.Now.ToString("yyyy-MM-dd"); if (tell != null) tell(first ? "First start on this PC. " + Text(", ") : "This PC was changed. " + string.Join(", ", news.ToArray())); } return news;
        }
        public static string Text(string between) { var l = new List<string>(); lock (gate) for (int i = 0; i < Parts.Length; i++) { string v = Ini.Get(known, Parts[i]); if (v != "") l.Add(Titles[i] + ": " + v); } return string.Join(between, l.ToArray()); }

        // What to show instead when this PC does not tell a reading. The first one that has a number and is not in the same box already.
        static readonly Dictionary<string, string> Others = new Dictionary<string, string> {
            { "cputemp", "cpuload cpughz processes" }, { "cpuhot", "cpubusy cpupeak cpuload processes" }, { "cpuwatts", "cpupeak processes uptime cputhreads" }, { "cpuvolts", "cpupeak processes uptime cputhreads" }, { "cpufan", "cpuvolts cpupeak processes uptime cputhreads" }, { "cpughz", "cpupeak processes uptime cputhreads" }, { "cpupeak", "cpughz processes uptime cputhreads" }, { "cpubusy", "cpuload processes uptime cputhreads" }, { "cpuload", "cputhreads processes uptime" },
            { "gputemp", "gpuload vrampct gpughz" }, { "gpuwatts", "vrampct vramfree gpughz vram vramtotal" }, { "gpufan", "vrampct vramfree gpughz vram vramtotal" }, { "gpughz", "vrampct vramfree vram gpuload vramtotal" }, { "vram", "vrampct gpuload gpughz vramtotal" }, { "vrampct", "vram gpuload gpughz vramtotal" }, { "gpuload", "vrampct vramfree gpughz gputemp vramtotal" }, { "gpu2temp", "gpu2load gpughz vrampct" }, { "gpu2load", "gpu2temp gpughz vrampct" },
            { "disktemp", "diskfree diskread diskpct" }, { "diskpct", "diskfree diskread diskwrite" }, { "diskfree", "diskpct diskread diskwrite" }, { "diskread", "diskfree diskpct" }, { "diskwrite", "diskfree diskpct" } };
        static bool Lacks(Stat s, Drive d) { long at, now = Clock(); string k = Key(s, d); if (seen.TryGetValue(k, out at)) return now - at > 600000; return !has.Contains(k) || now > 600000; }
        // What the lines of one box show. Never the same reading twice, and not the one that is the large number already (big). Until version 0.19.4 a laptop showed its video memory three times.
        public static string[] Box(string box, Reading r, Drive d, Look l, string big)
        {
            var o = new string[5]; var used = new HashSet<string>(); var open = new List<int>(); if (big != "") used.Add(big);
            for (int i = 0; i < 5; i++) { string k = "slot." + box + i; o[i] = Look.HasSlot(k) ? l[k] : ""; if (o[i] == "") continue; bool taken = o[i] == big && big != "", gap = false; if (!taken) { string x = Instead(o[i], r, d, l, new string[0]); gap = x != o[i]; } if (taken || gap) open.Add(i); else used.Add(o[i]); }
            foreach (int i in open) { string list; if (!Others.TryGetValue(o[i], out list)) continue; foreach (string n in list.Split(' ')) if (!used.Contains(n) && !Stats.Find(n).Value(r, d, l).StartsWith("--")) { o[i] = n; used.Add(n); break; } } return o;
        }
        public static string Instead(string id, Reading r, Drive d, Look l, ICollection<string> used)
        {
            string list; var s = Stats.Find(id); if (!On || s == null || !Others.TryGetValue(id, out list) || !s.Value(r, d, l).StartsWith("--")) return id;
            lock (gate) { if (!Settled || !Lacks(s, d)) return id; foreach (string o in list.Split(' ')) if (!used.Contains(o) && !Stats.Find(o).Value(r, d, l).StartsWith("--")) return o; } return id;
        }
    }

    // Finds out by itself what makes Fire Panel stop on a PC, and goes on without it.
    // Before a part that belongs to somebody else (a graphics driver, a file) is used for the first time, its name is written down, and wiped after it went well.
    // When the last start ended right there, twice, this part is left out until the next version.
    public static class Guard
    {
        public const string FileName = "start.ini"; static readonly object gate = new object(); static string home, version = ""; static Dictionary<string, string> d = new Dictionary<string, string>(); static bool writes; static Action<string> tell; public static int Level; static bool good; public static Func<DateTime> Now = () => DateTime.UtcNow; public static Func<string> Boot = Stamina.BootId;
        static string File_ { get { return Path.Combine(home, FileName); } }
        static string LookTime() { try { string f = Path.Combine(home, Look.FileName); return File.Exists(f) ? File.GetLastWriteTimeUtc(f).Ticks.ToString() : "0"; } catch (Exception) { return "0"; } }
        static void Save() { if (writes) Ini.Write(File_, d); }
        static void Words(string kind, string words, string done) { if (tell != null) tell(words + " " + done); Problems.Note(home, kind, words, done, true); }
        // For the remote and the monitors: they leave out the same parts, but keep no book.
        public static void Read(string where, string ver) { lock (gate) { home = where; version = ver; d = Ini.Read(File_); if (Ini.Get(d, "version") != ver) d.Clear(); writes = false; int fails = Ini.Int(d, "fails"); Level = Math.Max(Ini.Int(d, "works"), fails >= 5 ? 3 : fails >= 3 ? fails - 2 : 0); } }
        public static void Begin(string where, string ver, Action<string> say)
        {
            lock (gate)
            {
                home = where; version = ver; tell = say; writes = true; good = false; d = Ini.Read(File_); if (Ini.Get(d, "version") != ver) { d.Clear(); d["version"] = ver; }
                if (Ini.Get(d, "open") == "1")
                {
                    string at = Ini.Get(d, "doing"), boot = Ini.Get(d, "boot"); if (at != "") Strike(at);
                    // Overclockers see blue screens. Those are not the fault of Fire Panel, so nothing is made simpler because of them.
                    else if (boot != "" && boot != Boot()) { if (tell != null) tell("The PC went off or restarted without warning while Fire Panel was running. Fire Panel goes on as before."); }
                    else if (Ini.Get(d, "good") != "1") d["fails"] = (Ini.Int(d, "fails") + 1).ToString();
                    else
                    {
                        // It ran well for a while first. Four of those within an hour are no accident either.
                        var l = new List<string>(); foreach (string t in Ini.Get(d, "late").Split(' ')) { long x; if (long.TryParse(t, out x) && Now().Ticks - x < TimeSpan.TicksPerHour && x <= Now().Ticks) l.Add(t); } l.Add(Now().Ticks.ToString()); d["late"] = string.Join(" ", l.ToArray()); if (l.Count >= 4) { d["fails"] = Math.Max(3, Ini.Int(d, "fails") + 1).ToString(); d["late"] = ""; }
                    }
                }
                // Whoever changed the look since then gets a fresh try with it. So does a step that has worked for a week.
                int fails = Ini.Int(d, "fails"), works = Ini.Int(d, "works"); if ((fails >= 3 || works > 0) && Ini.Get(d, "look") != "" && Ini.Get(d, "look") != LookTime()) fails = works = 0; if (works > 0 && Now().Ticks - Ini.Long(d, "since") > 7 * TimeSpan.TicksPerDay) works = 0;
                Level = Math.Max(works, fails >= 5 ? 3 : fails >= 3 ? fails - 2 : 0); d["fails"] = fails.ToString(); d["works"] = works.ToString(); d["look"] = LookTime(); d["boot"] = Boot(); d["open"] = "1"; d["good"] = "0"; d["doing"] = ""; Save();
                if (Level > 0 && works == 0) Words("safe", "Fire Panel stopped by itself several times in a row.", Level == 1 ? "It runs with the standard look now. Your own look is kept, and is tried again when you change it." : Level == 2 ? "It runs with the standard look and without flames now." : "It runs with the standard look, without flames and without graphics card readings now.");
            }
        }
        static void Strike(string step) { int n = Ini.Int(d, "strike." + step) + 1; d["strike." + step] = n.ToString(); if (n == 2) { Words("skip." + step, "Fire Panel stopped twice while it used " + Name(step) + ".", "It goes on without that until the next version."); } }
        static string Name(string s) { return s == "nvidia" ? "the NVIDIA driver" : s == "cards" ? "the readings of the other graphics cards" : s == "flames" ? "the flames" : s; }
        public static bool Skipped(string step) { lock (gate) return Ini.Int(d, "strike." + step) >= 2; }
        // False: this part is left out on this PC.
        public static bool Do(string step, Action a)
        {
            if (home == null) { a(); return true; } if (Skipped(step)) return false; if (!writes) { a(); return true; } lock (gate) { d["doing"] = step; Save(); }
            try { a(); } finally { lock (gate) { d["doing"] = ""; Save(); } } return true;
        }
        // Two minutes without trouble.
        public static void Good() { lock (gate) { if (good || !writes) return; good = true; d["good"] = "1"; d["fails"] = "0"; if (Level > 0 && Ini.Int(d, "works") == 0) { d["works"] = Level.ToString(); d["since"] = Now().Ticks.ToString(); } foreach (string k in new List<string>(d.Keys)) if (k.StartsWith("strike.") && d[k] == "1") d.Remove(k); Save(); } }
        // The end was wanted, or it was the fault of the USB port and not of this program.
        public static void End() { lock (gate) { if (!writes) return; d["open"] = "0"; d["doing"] = ""; Save(); } }
        public static bool LookChanged { get { lock (gate) return writes && Level > 0 && Ini.Get(d, "look") != LookTime(); } }
        public static void Forget() { lock (gate) { home = null; writes = false; tell = null; Level = 0; d.Clear(); } }
    }

    public sealed class Problem { public string Kind = "", Words = "", Done = ""; public DateTime First, Last; public int Times; public bool Over; }

    // The list of problems, in words that anybody understands. One entry for each kind, with how often it happened.
    public static class Problems
    {
        public const string FileName = "problems.txt"; static readonly object gate = new object(); const string Form = "yyyy-MM-dd HH:mm";
        public static List<Problem> All(string home)
        {
            var l = new List<Problem>(); try { foreach (var line in Stamina.Lines(Path.Combine(home, FileName))) { var p = line.Split('\t'); DateTime a, b; int n; if (p.Length != 7 || !DateTime.TryParse(p[1], out a) || !DateTime.TryParse(p[2], out b) || !int.TryParse(p[3], out n)) continue; l.Add(new Problem { Kind = p[0], First = a, Last = b, Times = n, Over = p[4] == "1", Words = p[5], Done = p[6] }); } } catch (Exception) { } return l;
        }
        static void Save(string home, List<Problem> l)
        {
            try { l.Sort((a, b) => b.Last.CompareTo(a.Last)); if (l.Count > 40) l.RemoveRange(40, l.Count - 40); var o = new List<string>(); foreach (var p in l) o.Add(string.Join("\t", new[] { p.Kind, p.First.ToString(Form), p.Last.ToString(Form), p.Times.ToString(), p.Over ? "1" : "0", Flat(p.Words), Flat(p.Done) })); Stamina.Sure(Path.Combine(home, FileName), string.Join("\r\n", o.ToArray()) + "\r\n", new UTF8Encoding(false)); } catch (Exception) { }
        }
        static string Flat(string s) { return s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }
        // again: it happened once more. Otherwise it is only still there. True: it is new or came back.
        public static bool Note(string home, string kind, string words, string done, bool over, bool again = true)
        {
            lock (gate) { var l = All(home); var p = l.Find(x => x.Kind == kind); bool fresh = p == null || p.Over && !over; if (p == null) l.Add(p = new Problem { Kind = kind, First = DateTime.Now }); if (again || fresh) p.Times++; else if (p.Words == words && p.Done == done && p.Over == over) return false; p.Last = DateTime.Now; p.Words = words; p.Done = done; p.Over = over; Save(home, l); return fresh; }
        }
        public static bool Solved(string home, string kind) { lock (gate) { var l = All(home); var p = l.Find(x => x.Kind == kind && !x.Over); if (p == null) return false; p.Over = true; p.Last = DateTime.Now; Save(home, l); return true; } }
    }

    // The regular look at everything that can be wrong on somebody's PC.
    public sealed class Facts { public long Run, Away; public bool Connected, OtherApp, WallOn, WallOnly, Rests, Answers, Declined, Installed, Driver, Load, CpuTemp; public int Plugged, Cards; }
    public static class Checkup
    {
        // Setup leaves this file when the CPU temperature was not wanted, or cannot be had in this Windows account.
        public const string NoTemp = "no-cpu-temp.txt"; public static readonly string[] Kinds = { "screen-none", "screen-other", "screen-stuck", "cpu-temp", "no-card" };
        public static List<Problem> Judge(Facts f)
        {
            var l = new List<Problem>(); Action<string, string, string> add = (k, w, d) => l.Add(new Problem { Kind = k, Words = w, Done = d });
            if (!f.Connected && f.Away > 60000)
            {
                if (f.Plugged != 2 && f.OtherApp) add("screen-other", "Another program is using the USB screen.", "Close the TURZX app (UsbMonitor). Fire Panel takes over by itself.");
                else if (f.Plugged != 2) add("screen-stuck", "The USB screen is plugged in but does not answer.", "Fire Panel keeps trying and switches it off and on by itself.");
                else if (!f.WallOn && !f.Rests) add("screen-none", "No USB screen is plugged in.", "It starts by itself when there is one. A monitor can show Fire Panel too: Settings, Screens.");
            }
            if (f.Run > 150000 && f.Load && !f.CpuTemp && !f.Declined) add("cpu-temp", "The CPU temperature cannot be read.", !f.Installed ? "The part that reads it is not installed. Run Fire Panel Setup again. The load is shown instead." : !f.Answers ? "The part that reads it is started again every two minutes. The load is shown instead." : !f.Driver ? "Its driver (PawnIO) is missing. Run Fire Panel Setup again. The load is shown instead." : "This processor does not share it. The load is shown instead.");
            if (f.Run > 150000 && f.Load && f.Cards == 0) add("no-card", "No graphics card answers.", "Installing the newest graphics driver usually helps. Everything else keeps working.");
            return l;
        }
        internal static bool Has(string key) { try { using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var s = k.OpenSubKey(key)) return s != null; } catch (Exception) { return true; } }
        public static void Ask(Facts f) { foreach (string n in new[] { "UsbMonitor", "UsbMonitorS" }) { var l = Process.GetProcessesByName(n); if (l.Length > 0 && !SerialLink.Direct) f.OtherApp = true; foreach (var p in l) p.Dispose(); } f.Installed = Has(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree\Fire Panel Sensors"); f.Driver = Has(@"SYSTEM\CurrentControlSet\Services\PawnIO"); }
        static int busy; static bool told;
        // On a thread of its own, so the picture never waits for it.
        public static void Look(string home, Facts f, Action<string> log, Func<Facts, List<Problem>> judge = null)
        {
            if (Interlocked.Exchange(ref busy, 1) != 0) return; ThreadPool.QueueUserWorkItem(delegate { try { Now(home, f, log); } catch (Exception e) { if (!told) { told = true; log("The checkup failed: " + e.Message); } } finally { Interlocked.Exchange(ref busy, 0); } });
        }
        public static void Now(string home, Facts f, Action<string> log)
        {
            f.Declined = File.Exists(Path.Combine(home, NoTemp)); if (!f.Connected && f.Away > 60000 || f.Load && !f.CpuTemp) Ask(f); var found = Judge(f);
            foreach (var p in found) if (Problems.Note(home, p.Kind, p.Words, p.Done, false, false)) log("Problem: " + p.Words + " " + p.Done);
            foreach (string k in Kinds) if (!found.Exists(p => p.Kind == k) && !(f.WallOnly && k.StartsWith("screen")) && (k.StartsWith("screen") ? f.Connected || f.WallOn || f.Rests : f.Run > 150000 && f.Load) && Problems.Solved(home, k)) log("Solved by itself: " + k + ".");
        }
    }

    // Everything needed to find a fault, and nothing that tells who or where somebody is, as far as Fire Panel can know that. It is only written to a file. Whoever wants to passes it on.
    public static class Report
    {
        static IEnumerable<string> Tail(string file, int lines) { try { using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f)) { if (f.Length > 400000) { f.Seek(-400000, SeekOrigin.End); r.ReadLine(); } var all = r.ReadToEnd().Replace("\r", "").Split('\n'); var l = new List<string>(); for (int i = Math.Max(0, all.Length - lines); i < all.Length; i++) l.Add(all[i]); return l; } } catch (Exception e) { return new[] { "(" + e.GetType().Name + ")" }; } }
        public static string Text(string home, string version)
        {
            var o = new List<string> { "Fire Panel problem report. It tells what this PC is made of and what Fire Panel noted while running.", "Your Windows name, your place, network addresses, own titles and names of pictures are left out. Please read it before you share it. Nothing is sent by itself.", "", "Fire Panel " + version + ", " + DateTime.Now.ToString("yyyy-MM-dd h:mm tt", System.Globalization.CultureInfo.InvariantCulture) };
            try { const string k = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion"; o.Add("Windows " + Registry.GetValue(k, "DisplayVersion", "") + ", build " + Registry.GetValue(k, "CurrentBuild", "") + ", memory " + Math.Round(GC.GetTotalMemory(false) / 1e6) + " MB in use here"); } catch (Exception) { }
            var f = new Facts(); try { Checkup.Ask(f); o.Add("CPU temperature part installed: " + f.Installed + ", its driver: " + f.Driver + ", other screen program running: " + f.OtherApp + ", USB screen: " + new[] { "there", "there, not working", "none" }[SerialLink.Plugged()] + ", connection: " + (SerialLink.Direct ? "WinUSB" : "serial")); } catch (Exception e) { o.Add("(" + e.GetType().Name + ")"); }
            o.Add(""); o.Add("--- problems"); foreach (var p in Problems.All(home)) o.Add(p.Last.ToString("yyyy-MM-dd HH:mm") + "  " + (p.Over ? "solved" : "OPEN") + "  " + p.Times + " x  " + p.Kind + ": " + p.Words + " " + p.Done);
            foreach (var part in new[] { new[] { "this PC", Pc.FileName, "40" }, new[] { "last starts", Guard.FileName, "40" }, new[] { "look", Look.FileName, "120" }, new[] { "screens", "screens.ini", "20" }, new[] { "limits", "limits.txt", "20" }, new[] { "the last lines of the log", "panel.log", "400" } }) { o.Add(""); o.Add("--- " + part[0]); o.AddRange(Plain(part[1], Tail(Path.Combine(home, part[1]), int.Parse(part[2])))); }
            return Discreet.Clean(string.Join("\r\n", o.ToArray()), Discreet.Secrets(home));
        }
        // What somebody typed or named themselves is left out, and monitors are only counted: their long names tell one single monitor from all others.
        static IEnumerable<string> Plain(string file, IEnumerable<string> lines)
        {
            var seen = new List<string>(); foreach (string l in lines)
            {
                int i = l.IndexOf((char)61); string k = i > 0 ? l.Substring(0, i).Trim() : "", v = i > 0 ? l.Substring(i + 1).Trim() : "";
                if (file == Look.FileName && v != "" && (k.StartsWith("name.") || k == "picture" && v[0] != (char)64)) { yield return k + "=(own)"; continue; }
                if (file == "screens.ini" && (k == "monitor" || k == "page" || k == "small")) { int cut = k != "monitor" ? v.IndexOf((char)124) + 1 : 0; string id = v.Substring(cut); if (id != "window") { if (!seen.Contains(id)) seen.Add(id); id = "monitor " + (seen.IndexOf(id) + 1); } yield return k + "=" + v.Substring(0, cut) + id; continue; }
                yield return l;
            }
        }
        public static string Make(string home, string version, string folder) { string to = Path.Combine(folder, "Fire Panel problem report " + DateTime.Now.ToString("yyyy-MM-dd HH-mm") + ".txt"); File.WriteAllText(to, Text(home, version), new UTF8Encoding(true)); return to; }
    }
}
