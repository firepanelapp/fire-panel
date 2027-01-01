// Command line, main loop and self-tests.
//   PanelApp.exe --bake                         simulates the fire and saves it as fire.loop (once)
//   PanelApp.exe --selftest
//   PanelApp.exe --preview FILE.png [--page 0..6] [--demo] [--at SECONDS]
//   PanelApp.exe --simulate SECONDS [--speed BYTES_PER_SECOND] [--fault gen31|partial|block|gone|busy] [--at WRITE] [--count N] [--shots FOLDER]
//   PanelApp.exe --stop                         asks a running panel app to finish
//   PanelApp.exe --panel                        real panel; refused unless settings.ini says allow_real_panel=true
//   PanelApp.exe --panel --rehearse             the same start, run and stop, but with a pretend panel and names of its own
//   PanelApp.exe --sitter PID                   watches a running Fire Panel and starts it again after a crash (Sitter.cs)
//   Fire Panel.exe is the same program without a console window. The startup task "Fire Panel" runs it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

[assembly: System.Reflection.AssemblyTitle("Fire Panel")]
[assembly: System.Reflection.AssemblyVersion("0.25.2.0")]

namespace PanelApp
{
    static class Program
    {
        static readonly string Home = AppDomain.CurrentDomain.BaseDirectory;
        static readonly Dictionary<string, string> Settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static long beat;
        static volatile bool stopping, released; static volatile Sender current;
        static int[] order = { 0, 1, 2, 3, 4 }; static string remoteName, pageFile; static int pageMs = 0; static long trialMs; static bool linkTest, gamesNow; static double fixedPace = 0; static long Turns; [DllImport("winmm.dll")] static extern int timeBeginPeriod(int ms); [DllImport("winmm.dll")] static extern int timeEndPeriod(int ms);
        static bool thrifty; static bool RecentReset(string file, DateTime now) { return ScreenReset.Ago(file, now) < 1800; }
        static int paintSeconds; static volatile bool resetAsked;
        // A full freeze needs the screen switched off and on in Windows, which only the installed helper may do (task "Fire Panel Reset").
        static volatile bool calmNow;
        static bool AskReset()
        {
            bool yes = own == "" && useGap && ScreenReset.Run(Path.Combine(Home, "reset.txt"), calmNow);      // never from a test
            if (yes) Guard.End(); return yes;
        }
        internal static bool MayReset(string file, DateTime now)
        {
            return ScreenReset.May(file, now);
        }
        static string limitFile, spareHome; static volatile bool asleep, darkAtEnd; static int naps; static readonly ManualResetEvent parked = new ManualResetEvent(false), finished = new ManualResetEvent(false);
        delegate bool CtrlHandler(int what); [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(CtrlHandler h, bool add); static CtrlHandler onClose;

        // Windows reports 2 or 3 while something fills the screen, which is how a game looks to it.
        static bool Gaming() { return Games.On(); }

        // Shutdown and sleep: finish the block that is on its way, turn the screen off, let go of the port. Windows is never held up for long.
        static void HaltNow() { var s = current; if (s != null) s.Halt = true; }
        // Windows ends this program the moment this returns, so the good end is written down first. Otherwise every shutdown would look like a crash at the next start. Also when the screen could not be let go in time.
        static void Farewell() { stopping = true; HaltNow(); finished.WaitOne(4000); Guard.End(); Written(400); }
        static PowerWatch Watch()
        {
            return new PowerWatch(
                delegate { darkAtEnd = true; Farewell(); },
                delegate { parked.Reset(); Interlocked.Increment(ref naps); asleep = true; HaltNow(); parked.WaitOne(1500); },
                delegate { asleep = false; });
        }

        // What the owner set in the remote. In tests it is read from the folder given with --look, otherwise it is the normal look.
        static string lookHome; static Look StartLook() { var l = new Look(Settings); if (lookHome != null) try { l = Look.Load(lookHome, l); } catch (Exception) { } l.PaintFlames(l.BrightnessAt(DateTime.Now)); return l; }

        static string rehearsedFault = "none"; static long rehearsedAt = -1; static string own = ""; static string StopName { get { return @"Global\FirePanelStop" + own; } }

        static string Get(string k, string d) { string v; return Settings.TryGetValue(k, out v) ? v : d; }
        static bool Flag(string k, bool d) { return Get(k, d ? "true" : "false").Equals("true", StringComparison.OrdinalIgnoreCase); }
        static int Number(string k, int d, int min, int max) { int v; return int.TryParse(Get(k, ""), out v) ? Math.Max(min, Math.Min(max, v)) : d; }

        static void Log(string s)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + s;
            Console.WriteLine(line);
            lock (lines) { if (lines.Count < 2000) lines.Enqueue(line); if (scribe == null) { scribe = new Thread(Scribe) { IsBackground = true, Name = "log" }; scribe.Start(); } Monitor.PulseAll(lines); }
        }
        // The log is written on a thread of its own, so a drive that is busy with a benchmark never holds up the picture.
        static readonly Queue<string> lines = new Queue<string>(); static Thread scribe; static bool writing;
        static void Scribe()
        {
            while (true)
            {
                string text; lock (lines) { writing = false; Monitor.PulseAll(lines); while (lines.Count == 0) Monitor.Wait(lines); writing = true; text = string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine; lines.Clear(); }
                try
                {
                    string f = Path.Combine(Home, "panel.log");
                    if (File.Exists(f) && new FileInfo(f).Length > 1000000) { File.Copy(f, f + ".old", true); File.Delete(f); }
                    File.AppendAllText(f, text);
                }
                catch (Exception) { }
            }
        }
        static void Written(int ms) { var w = Stopwatch.StartNew(); lock (lines) while ((lines.Count > 0 || writing) && w.ElapsedMilliseconds < ms) Monitor.Wait(lines, 50); }

        static string Arg(string[] a, string name, string d) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : d; }

        static int Main(string[] a) { try { return Begin(a); } finally { Written(2000); } }
        static int Begin(string[] a)
        {
            bool metric = Look.Metric; Plainly.Write();      // first what this country uses, then one way of writing for all files
            if (a.Length > 1 && a[0] == "--sitter") return Sitter.Run(int.Parse(a[1]), Home, Array.IndexOf(a, "--rehearse") >= 0 ? "Rehearsal" : "", Array.IndexOf(a, "--wall") >= 0, Log);
            string ini = Path.Combine(Home, "settings.ini"); bool real = a.Length > 0 && a[0] == "--panel" && Array.IndexOf(a, "--rehearse") < 0, mended = real && Spare.Settings(Home);
            if (Stamina.There(ini)) foreach (var l in Stamina.Lines(ini))
                { int i = l.IndexOf('='); if (i > 0 && !l.TrimStart().StartsWith("#")) Settings[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); }
            // The display goes first: it needs about 4% of one core, and has to run evenly while a stress test takes all the others. Tests step back.
            if (a.Length > 0 && a[0] == "--panel" && Array.IndexOf(a, "--weak") < 0) { Stamina.On(ProcessPriorityClass.AboveNormal, 120); Thread.CurrentThread.Priority = ThreadPriority.Highest; Limits.Aside = true; }
            if (a.Length == 0 || a[0] != "--panel") try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
            Sensors.CpuFanName = Get("cpu_fan", ""); Sensors.PingHost = Get("ping_host", "1.1.1.1"); Sensors.WeatherPlace = Get("weather_place", ""); Sensors.WeatherStation = Get("weather_station", "");
            trialMs = 1000L * int.Parse(Arg(a, "--trial", "0")); linkTest = Array.IndexOf(a, "--linktest") >= 0; paintSeconds = int.Parse(Arg(a, "--painttest", "0"));
            if (Array.IndexOf(a, "--rehearse") >= 0) own = "Rehearsal"; string mode = a.Length > 0 ? a[0] : "", loop = Arg(a, "--loop", Path.Combine(Home, "fire.loop"));
            if (mode == "--bake") { FireBaker.Size = int.Parse(Arg(a, "--size", Number("fire_size", 70, 40, 200).ToString())) / 100f; FireBaker.Flick = int.Parse(Arg(a, "--flicker", Number("fire_flicker", 35, 0, 120).ToString())) / 100f; FireBaker.Air = float.Parse(Arg(a, "--air", "20")); FireBaker.Burn = int.Parse(Arg(a, "--burn", "122")) / 100f; FireBaker.Bake(loop, int.Parse(Arg(a, "--frames", "360")), 20, int.Parse(Arg(a, "--speed", Number("fire_speed", 48, 3, 100).ToString())) / 100.0, int.Parse(Arg(a, "--amount", Number("fire_amount", 57, 20, 100).ToString())) / 100.0, int.Parse(Arg(a, "--stretch", Number("fire_stretch", 116, 80, 250).ToString())) / 100.0, 5, Console.WriteLine); return 0; }
            lookHome = Arg(a, "--look", mode == "--panel" ? Home : null); if (own != "") { rehearsedFault = Arg(a, "--fault", "none"); rehearsedAt = long.Parse(Arg(a, "--at", "-1")); }
            Sensors.PlaceFile = Path.Combine(lookHome ?? Home, Places.FileName); PanelApp.Pictures.Home = lookHome ?? Home; if (mode == "--selftest") { Updater.Tally = ""; /* nobody is counted by a test */ Tests.To(Arg(a, "--pictures", null)); string part = a.Length > 1 ? a[1] : ""; return part == "" ? Tests.Run() : Tests.Part(part); } if (mode == "--weather") return ShowWeather(Arg(a, "--weather", ""));
            if (mode == "--preview" && a.Length > 1) return Preview(a, FireLoop.Load(loop));
            if (mode == "--simulate" && a.Length > 1) return Simulate(a, FireLoop.Load(loop));
            if (mode == "--put-in" && a.Length > 2) return PutIn(a[1], a[2], Array.IndexOf(a, "--wall") > 2 ? "wall" : "usb"); if (mode == "--put-back") return PutBack(Home); if (mode == "--report") { Console.WriteLine(Report.Text(lookHome ?? Home, VersionNow)); return 0; }
            if (mode == "--stop") { EventWaitHandle ev; if (!EventWaitHandle.TryOpenExisting(StopName, out ev)) { Console.WriteLine("Not running."); return 3; } ev.Set(); ev.Dispose(); return 0; }
            if (mode == "--probe")
            {
                bool first; using (var owner = new Mutex(true, @"Global\FirePanelSender", out first))
                {
                    var wait = Stopwatch.StartNew(); while (!first && wait.ElapsedMilliseconds < 80000) try { first = owner.WaitOne(500); } catch (AbandonedMutexException) { first = true; } if (!first) { Console.WriteLine("busy"); return 3; }
                    Log("Probe starts, waited " + wait.ElapsedMilliseconds + " ms for the port."); var reset = Stopwatch.StartNew(); while (reset.ElapsedMilliseconds < 100000 && (reset.ElapsedMilliseconds < 3000 || Process.GetProcessesByName("FirePanelReset").Length > 0)) Thread.Sleep(200); Log("The way is free after " + reset.ElapsedMilliseconds + " ms."); SerialLink.OnlyUs(); string port = SerialLink.FindPort(); if (port == null) { Log("no port"); return 2; } Probe.Speeds = Array.ConvertAll(Arg(a, "--speeds", "8,40,90").Split(','), int.Parse); timeBeginPeriod(1); var look = StartLook(); var picture = new ushort[Proto.W * Proto.H]; long next = 0; var run = Stopwatch.StartNew();
                    using (var face = new Face(look, 100)) using (var feed = new SensorFeed(delegate { return new Sensors(Get("network", "Ethernet")); }, 1000, 30000))
                    { Thread.Sleep(2500); int code = Probe.Run(port, int.Parse(a[1]), delegate { return true; }, Log, delegate { if (run.ElapsedMilliseconds >= next) { next = run.ElapsedMilliseconds + 1000; face.Draw(feed.Latest, 0, false, picture); face.Burn(null, 0, false, picture); } return picture; }); owner.ReleaseMutex(); return code; }
                }
            }
            if (mode == "--panel")
            {
                return Real(delegate {
                FireLoop f = null; string picked = StartLook()["flame_file"]; if (picked != "") { try { f = FireLoop.Load(Path.Combine(Home, picked)); } catch (Exception) { } if (f == null) Log("The flames " + picked + " cannot be read. The usual ones are used."); }
                if (f == null) try { f = FireLoop.Load(loop); } catch (Exception) { }
                if (mended) { Log("Repaired: settings.ini was missing or damaged. The spare copy is back."); Problems.Note(Home, "settings", "The file with the basic settings was damaged.", "A spare copy was put back.", true); } if (f == null && real) { f = Spare.Flames(Home); if (f != null) { Log("Repaired: fire.loop was missing or damaged. The spare copy is back."); Problems.Note(Home, "flames", "The file with the flames was damaged.", "A spare copy was put back.", true); } }
                if (real) { limitFile = Path.Combine(Home, "limits.txt"); spareHome = Home; } return f; });
            }
            Console.WriteLine("Use --bake, --selftest, --preview FILE, --simulate SECONDS or --panel."); return 1;
        }

        // --weather "51.51,-0.13|London" asks once for that place. --weather auto asks Windows where this PC is, and only says how far that is from settings.ini.
        static int ShowWeather(string text)
        {
            if (text == Places.Auto)
            {
                var clock = Stopwatch.StartNew(); var here = Places.Here(); var home = Spot.Of(Get("weather_place", ""), ""); Console.WriteLine(here == null ? "Windows shares no location (" + clock.ElapsedMilliseconds + " ms)" : "Windows shares a location (" + clock.ElapsedMilliseconds + " ms)" + (home == null ? "" : ", about " + Math.Round(Math.Sqrt(Math.Pow((here.A - home.A) * 111, 2) + Math.Pow((here.B - home.B) * 111 * Math.Cos(home.A * Math.PI / 180), 2))) + " km from the one in settings.ini")); return here == null ? 3 : 0;
            }
            string file = Path.Combine(Path.GetTempPath(), "FirePanelPlace" + Process.GetCurrentProcess().Id + ".ini"); try { Places.Save(file, text); using (var w = new Weather("off", "", file)) for (int i = 0; i < 300; i++) { var n = w.Latest; if (n != null) { Console.WriteLine(w.Where + " " + n.Word + ", " + n.F.ToString("0") + " F, " + ((n.F - 32) * 5 / 9).ToString("0") + " C"); return 0; } Thread.Sleep(100); } } finally { try { File.Delete(file); } catch (Exception) { } } Console.WriteLine("no answer"); return 3;
        }

        static void Save(ushort[] p, int turned, string file) { using (var b = Face.FromPanel(p, turned)) b.Save(file, ImageFormat.Png); }

        static int Preview(string[] a, FireLoop fire)
        {
            bool flip = false; int page = int.Parse(Arg(a, "--page", "0")); var o = new ushort[Proto.W * Proto.H]; lookHome = lookHome ?? Home; var look = StartLook(); look.Put("turn", int.Parse(Arg(a, "--turn", look["turn"]))); foreach (var set in Arg(a, "--set", "").Split(new[] { (char)59 }, StringSplitOptions.RemoveEmptyEntries)) { int at = set.IndexOf((char)61); look[set.Substring(0, at)] = set.Substring(at + 1); } look.PaintFlames(look.BrightnessAt(DateTime.Now)); if (!look.Is("flames")) fire = null;
            using (var face = new Face(look, look.BrightnessAt(DateTime.Now)))
            {
                Reading r;
                int cards = int.Parse(Arg(a, "--cards", "0")); if (Array.IndexOf(a, "--demo") >= 0) { r = Reading.Demo(); if (cards > 0) { r.Cards = Card.Pretend(cards); r.Cards[r.Main = Card.Best(r.Cards)].To(r); } }
                else using (var s = new Sensors(Get("network", "Ethernet"))) { Thread.Sleep(4000); r = s.Read(); }
                var heat = Arg(a, "--temps", "").Split(new[] { (char)44 }); if (heat.Length == 2) { r.CpuTemp = double.Parse(heat[0]); r.GpuTemp = double.Parse(heat[1]); }
                if (page == TeamOptions.Page) { DateTime now = DateTime.UtcNow; face.CampClock = now; face.CampPreview = Array.IndexOf(a, "--demo") >= 0 ? TeamView.Demo(now, 4, false) : new TeamView(TeamOptions.Load(lookHome)); }
                face.Draw(r, page, flip, o); var pic = new ushort[o.Length]; if (fire != null) fire.At(double.Parse(Arg(a, "--at", "3")), pic); face.Burn(fire == null ? null : pic, page, flip, o); if (page == TeamOptions.Page) face.Campfires(fire, double.Parse(Arg(a, "--at", "3")), o, null); if (fire != null) face.Glowing(double.Parse(Arg(a, "--at", "3")) + 18, page, o);
                Save(o, look.Turn, a[1]);
            }
            return 0;
        }

        // A trial ends by itself. After a failed write the app reconnects as it would every day. Only when that has not worked
        // within 20 seconds, or after six failures in one trial, it gives up so that the TURZX app can take over.
        static long brokenAt = -1; static bool gaveUp, useGap;
        static readonly Stopwatch trialClock = Stopwatch.StartNew();
        static bool TrialOver()
        {
            if (trialMs <= 0) return false; long t = trialClock.ElapsedMilliseconds; var c = current;
            if (c != null && c.Failures > 0) { if (c.Connected) brokenAt = -1; else if (brokenAt < 0) brokenAt = t; if (c.Failures >= 6 || (brokenAt >= 0 && t - brokenAt > 20000)) gaveUp = true; }
            return gaveUp || t >= trialMs;
        }

        // Redraws the whole live picture again and again in two ways, turn about, and counts which way loses the connection more often.
        // Same amount of data and same pauses per byte, only the size of the pieces differs.
        static int PaintTest(ILink link, FireLoop fire, int seconds)
        {
            var styles = new[] { new[] { 64, 16 }, new[] { 64, 4 } }; var tries = new int[2]; var lost = new int[2]; var sent = new long[2]; var frame = new ushort[Proto.W * Proto.H]; var pic = new ushort[frame.Length];
            bool open = false; int owed = 0; var run = Stopwatch.StartNew(); timeBeginPeriod(1);
            using (var face = new Face(Flag("flip", false))) using (var feed = new SensorFeed(delegate { return new Sensors(Get("network", "Ethernet")); }, 1000, 30000)) try
            {
                for (int round = 0; run.ElapsedMilliseconds < seconds * 1000L && !stopping; round++)
                {
                    int k = (round % 4 == 1 || round % 4 == 2) ? 1 : 0, w = styles[k][0], hh = styles[k][1]; double wait = 0; long bytes = 0; Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp());
                    face.Draw(feed.Latest, 0, Flag("flip", false), frame); if (fire != null) { fire.At(round, pic); face.Burn(pic, 0, Flag("flip", false), frame); }
                    try
                    {
                        if (!open)
                        {
                            link.Open(); open = true; if (owed > 0) { link.Write(new byte[owed]); Thread.Sleep(50); }
                            link.Write(Proto.Command(0, 0, 0, 0, Proto.CmdWake)); Thread.Sleep(100); link.Write(Proto.PortraitCommand()); Thread.Sleep(20); link.Write(Proto.BrightnessCommand(Number("brightness", 100, 5, 100))); Thread.Sleep(20); owed = 0;
                        }
                        tries[k]++;
                        for (int y = 0; y < Proto.H && !stopping; y += hh) for (int x = 0; x < Proto.W && !stopping; x += w)
                        {
                            Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp()); owed = w * hh * 2; link.Write(Proto.Command(x, y, x + w - 1, y + hh - 1, Proto.CmdBitmap)); link.Write(Proto.Pixels(frame, x, y, w, hh)); owed = 0; bytes += w * hh * 2 + 6;
                            wait += w * hh * 18 / 1024.0; if (wait >= 2) { Thread.Sleep((int)wait); wait -= (int)wait; }
                        }
                        sent[k] += bytes;
                    }
                    catch (Exception e)
                    {
                        if (open) { lost[k]++; sent[k] += bytes; } link.Close(); open = false; Log("Redraw test: lost in pieces of " + w * hh * 2 + " after " + bytes / 1024 + " KB, " + (feed.Latest == null ? "" : feed.Latest.GpuWatts + " W, ") + e.GetType().Name + " 0x" + System.Runtime.InteropServices.Marshal.GetHRForException(e).ToString("X8"));
                        for (int i = 0; i < 30 && !stopping; i++) { Thread.Sleep(100); Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp()); }
                    }
                }
            }
            finally { link.Close(); timeEndPeriod(1); }
            for (int k = 0; k < 2; k++) Log("Redraw test: pieces of " + styles[k][0] * styles[k][1] * 2 + " bytes: " + tries[k] + " pictures, " + lost[k] + " lost, " + sent[k] / 1024 + " KB"); return 0;
        }

        // Redraws one still picture with blocks of different sizes and measures how fast the panel takes them. Stops at the first error.
        static int LinkTest(ILink link)
        {
            var frame = new ushort[Proto.W * Proto.H]; bool flip = Flag("flip", false); using (var face = new Face(flip)) { face.Draw(Reading.Demo(), 0, flip, frame); face.Burn(null, 0, flip, frame); }
            try
            {
                link.Open(); link.Write(Proto.Command(0, 0, 0, 0, Proto.CmdWake)); Thread.Sleep(100); link.Write(Proto.PortraitCommand()); Thread.Sleep(20); link.Write(Proto.BrightnessCommand(Number("brightness", 100, 5, 100))); Thread.Sleep(20);
                foreach (var size in new[] { new[] { 16, 8, 0 }, new[] { 32, 16, 0 }, new[] { 64, 16, 0 } })
                {
                    int w = size[0], h = size[1]; var times = new List<double>(); long bytes = 0; var all = Stopwatch.StartNew();
                    for (int y = 0; y < Proto.H && all.ElapsedMilliseconds < 4000 && !stopping; y += h) for (int x = 0; x < Proto.W && !stopping; x += w)
                        {
                            Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp());
                            var head = Proto.Command(x, y, x + w - 1, y + h - 1, Proto.CmdBitmap); var body = Proto.Pixels(frame, x, y, w, h); var one = Stopwatch.StartNew();
                            link.Write(head); link.Write(body);
                            times.Add(one.Elapsed.TotalMilliseconds); bytes += head.Length + body.Length;
                        }
                    if (stopping || times.Count == 0) return 5; double sec = all.Elapsed.TotalSeconds; times.Sort(); Log("Speed test " + w * h * 2 + " bytes" + ": " + (bytes / sec / 1000).ToString("0") + " KB/s, block median " + times[times.Count / 2].ToString("0.00") + " ms, slowest 5% " + times[times.Count * 95 / 100].ToString("0.00") + " ms, longest " + times[times.Count - 1].ToString("0.0") + " ms");
                    Thread.Sleep(400);
                }
                return 0;
            }
            catch (Exception e) { Log("Speed test stopped: " + e.GetType().Name + " " + e.Message.Trim()); return 5; }
            finally { link.Close(); }
        }

        static bool Pin = true; static int WholeWrong;
        static int Simulate(string[] a, FireLoop fire)
        {
            var sim = new SimPanel { Fault = Arg(a, "--fault", "none"), FaultAtWrite = long.Parse(Arg(a, "--at", "-1")), FaultCount = int.Parse(Arg(a, "--count", "1")), BytesPerSecond = int.Parse(Arg(a, "--speed", "169000")) };
            Sender.CellX = int.Parse(Arg(a, "--cx", Sender.CellX.ToString())); Sender.CellY = int.Parse(Arg(a, "--cy", Sender.CellY.ToString()));
            Sender.TileW = int.Parse(Arg(a, "--tw", Sender.TileW.ToString())); Sender.TileH = int.Parse(Arg(a, "--th", Sender.TileH.ToString())); Sender.Patience = int.Parse(Arg(a, "--patience", Sender.Patience.ToString()));
            if (Array.IndexOf(a, "--squares") >= 0) Sender.Whole = false; if (Array.IndexOf(a, "--wipe") >= 0) Fades = false; if (Arg(a, "--games", null) != null) Settings["fire_percent_in_games"] = Arg(a, "--games", "45"); Sender.Clean = Array.IndexOf(a, "--haze") < 0; Sender.Steep = Array.IndexOf(a, "--steep") >= 0; Sender.Dead = int.Parse(Arg(a, "--dead", Sender.Dead.ToString())); Sender.Soft = int.Parse(Arg(a, "--soft", Sender.Soft.ToString())); if (Arg(a, "--fade", null) != null) Settings["number_fade"] = Settings["number_fade_in_games"] = Arg(a, "--fade", "3"); foreach (var one in new[] { "glow", "glow_rate", "glow_rate_in_games" }) if (Arg(a, "--" + one, null) != null) Settings[one] = Arg(a, "--" + one, "0"); if (Arg(a, "--embers", null) != null) Settings["embers"] = Arg(a, "--embers", "0"); Sender.CutCost = double.Parse(Arg(a, "--cut", "1"), System.Globalization.CultureInfo.InvariantCulture); Sender.Widest = int.Parse(Arg(a, "--widest", Sender.Widest.ToString()));
            fixedPace = double.Parse(Arg(a, "--rate", "0"), System.Globalization.CultureInfo.InvariantCulture); TurnMs = int.Parse(Arg(a, "--turn", TurnMs.ToString())); Even = Array.IndexOf(a, "--uneven") < 0; Sender.Setup = int.Parse(Arg(a, "--setup", Sender.Setup.ToString())); Sender.Least = int.Parse(Arg(a, "--least", "8")); Sender.Hurry = double.Parse(Arg(a, "--hurry", "0.7"), System.Globalization.CultureInfo.InvariantCulture);
            if (linkTest) return LinkTest(sim); if (paintSeconds > 0) return PaintTest(sim, fire, paintSeconds);
            remoteName = Arg(a, "--remote", null); limitFile = Arg(a, "--limits", null); thrifty = Array.IndexOf(a, "--thrifty") >= 0; Pin = Array.IndexOf(a, "--no-pin") < 0; sim.Spell = int.Parse(Arg(a, "--spell", "0")); sim.Swallow = int.Parse(Arg(a, "--swallow", "0")); Sender.Repeat = Array.IndexOf(a, "--no-repeat") < 0; if (sim.Spell > 0) sim.KeepOpen = sim.KeepPartialOnReopen = true;
            var run = Stopwatch.StartNew(); long limit = long.Parse(a[1]) * 1000, nextShot = 4000; int shot = 0; string shots = Arg(a, "--shots", null);
            string tape = Arg(a, "--record", null); long tapeMs = fire == null ? 0 : (long)(fire.Frames * 1000 / fire.Fps / (fixedPace > 0 ? fixedPace : 1)); if (tape != null) { limit = 5000 + tapeMs; pageMs = 7500; }
            if (Arg(a, "--pages", null) != null) order = Array.ConvertAll(Arg(a, "--pages", "0").ToCharArray(), delegate (char c) { return c - '0'; });
            gamesNow = Array.IndexOf(a, "--as-in-game") >= 0; if (Array.IndexOf(a, "--power-test") >= 0) return PowerTest(sim, fire);
            var sender = Loop(sim, fire, delegate {
                if (tape != null && sim.Tape == null && run.ElapsedMilliseconds >= 5000)
                {
                    sim.Tape = new BinaryWriter(File.Create(tape)); sim.TapeClock = Stopwatch.StartNew(); sim.Tape.Write((int)tapeMs); foreach (var c in sim.Screen) sim.Tape.Write(c);
                }
                if (shots != null && run.ElapsedMilliseconds >= nextShot && shot < 60) { nextShot += 125; Save(sim.Screen, shownTurn, Path.Combine(shots, "shot" + (shot++).ToString("000") + ".png")); }
                return run.ElapsedMilliseconds < limit && !TrialOver() && !stopping;
            });
            if (sim.Tape != null) sim.Tape.Dispose();
            var me = Process.GetCurrentProcess(); double sec = run.Elapsed.TotalSeconds;
            Console.WriteLine("seconds=" + sec.ToString("0.0") + " writes=" + sender.Writes + " KBps=" + (sender.BytesSent / sec / 1000).ToString("0.0") + " fireTilesPerSec=" + (sender.FireTiles / sec).ToString("0.0") + " KBps(text,gaps,strip)=" + (TextBytes / (double)Math.Max(1, Steady1 - Steady0)).ToString("0") + "," + (GapBytes / (double)Math.Max(1, Steady1 - Steady0)).ToString("0") + "," + (StripBytes / (double)Math.Max(1, Steady1 - Steady0)).ToString("0") + " picturesPerSec=" + (Pictures / sec).ToString("0.0") + " behind=" + (Behind / Math.Max(1, Looks)).ToString("0.00") + " wrongPercent=" + (Wrong / Math.Max(1, Looks)).ToString("0.0") + " ofFlamesAlone=" + (WrongFlames / Math.Max(1, Looks)).ToString("0.00") + " besideEmbers=" + (WrongNear / Math.Max(1, Looks)).ToString("0.00") + " seams=" + (Seams / Math.Max(1, Looks)).ToString("0.000") + " edges=" + (Edges / Math.Max(1, Looks)).ToString("0.0") + " straightLines=" + (Faint / Math.Max(1, Looks)).ToString("0.00") + " haze=" + (Haze / Math.Max(1, Looks)).ToString("0.00") + " numberMs=" + (sender.NumberMs / (double)Math.Max(1, sender.NumberSteps)).ToString("0.0") + " slowestNumberMs=" + sender.SlowestNumber + " numberStepsPerSec=" + (sender.NumberSteps / sec).ToString("0.0") + " linkKBps=" + (sender.Throughput / 1000).ToString("0") + " failures=" + sender.Failures +
                " embers(KBps,pieces a second)=" + (SparkBytes / (double)Math.Max(1, Steady1 - Steady0)).ToString("0.0") + "," + (sender.SparkPieces / sec).ToString("0") + " glow(KBps,pieces a second,behind)=" + (sender.GlowBytes / sec / 1000).ToString("0.0") + "," + (sender.GlowPieces / sec).ToString("0") + "," + (sender.GlowBehind / Math.Max(1, sender.GlowLooks)).ToString("0.000") + " glowStep=" + sender.GlowStep.ToString("0.000") + " breaths=" + sender.Breath.ToString("0.0") + " sweepBytes=" + (lampsNow == null ? 0 : lampsNow.Bytes) + " fades=" + sender.FadesDone + " fadeMs(mean,slowest)=" + sender.FadeMs / Math.Max(1, sender.FadesDone) + "," + sender.SlowestFade + " recoveries=" + sender.Recoveries + " lastRecoveryMs=" + sender.LastRecoveryMs + " slowestPageChangeMs=" + PageChange + " cardPixelsWrongAtEnd=" + LastWrong + " anyPixelVisiblyWrongAtEnd=" + WholeWrong + " badCommands=" + sim.BadCommands + " cpuPercentOfOneCore=" + (me.TotalProcessorTime.TotalSeconds / sec * 100).ToString("0.0") + " memMB=" + me.PrivateMemorySize64 / 1048576);
            return sim.BadCommands == 0 ? 0 : 4;
        }

        // Sends the hidden window what Windows would send. Nothing outside this test is told to sleep or shut down.
        static int PowerTest(SimPanel sim, FireLoop fire)
        {
            int bad = 0; Action<bool, string> check = delegate (bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) bad++; };
            using (var watch = Watch())
            {
                Action<int, int> tell = delegate (int m, int w) { PowerWatch.SendMessage(watch.Handle, m, new IntPtr(w), IntPtr.Zero); };
                var loop = new Thread(delegate () { Loop(sim, fire, delegate { return !stopping; }); }) { IsBackground = true }; loop.Start(); Thread.Sleep(5000);
                tell(PowerWatch.QueryEnd, 0); tell(PowerWatch.End, 0); Thread.Sleep(1200); long w0 = sim.WritesSeen; Thread.Sleep(400); check(sim.Awake && sim.WritesSeen > w0, "a cancelled shutdown changes nothing");
                var t = Stopwatch.StartNew(); tell(PowerWatch.Power, PowerWatch.Suspend); long took = t.ElapsedMilliseconds; w0 = sim.WritesSeen; Thread.Sleep(1500);
                check(!sim.Awake && sim.Offs == 1 && sim.WritesSeen == w0 && sim.WritesAfterOff == 0 && took < 1500, "sleep: the screen goes off within " + took + " ms and nothing is sent after that");
                tell(PowerWatch.Power, PowerWatch.Resume); tell(PowerWatch.Power, PowerWatch.ResumeByUser); Thread.Sleep(6500); w0 = sim.WritesSeen; Thread.Sleep(400); check(sim.Awake && sim.Opens == 2 && sim.WritesSeen > w0 && current.Failures == 0, "waking: the screen comes back once, by itself");
                parked.Reset(); Interlocked.Increment(ref naps); HaltNow(); Thread.Sleep(6500); w0 = sim.WritesSeen; Thread.Sleep(400); check(sim.Awake && !current.Halt && sim.WritesSeen > w0 && current.Failures == 0, "waking before the app noticed the sleep: it carries on by itself");
                tell(PowerWatch.QueryEnd, 0); t.Restart(); tell(PowerWatch.End, 1); took = t.ElapsedMilliseconds; w0 = sim.WritesSeen; bool over = loop.Join(3000); Thread.Sleep(300);
                check(over && !sim.Awake && sim.Offs == 2 && sim.WritesSeen == w0 && sim.WritesAfterOff == 0 && sim.BadCommands == 0 && took < 4000, "shutdown: the last block is finished, the screen is off within " + took + " ms, nothing follows");
            }
            Console.WriteLine(bad == 0 ? "POWER ALL PASSED" : "POWER FAILED " + bad); return bad == 0 ? 0 : 4;
        }

        internal static string VersionNow { get { return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } } static string book; static volatile bool again;
        static int Real(Func<FireLoop> loadFlames)
        {
            if (own != "" && linkTest) { Console.WriteLine("A rehearsal has no speed test. Nothing was opened."); return 2; }
            if (own == "" && !Flag("allow_real_panel", false)) { Console.WriteLine("The real panel is switched off in settings.ini (allow_real_panel). Nothing was opened."); return 2; }
            bool first;
            Mutex owner; try { owner = new Mutex(true, @"Global\FirePanelSender" + own, out first); } catch (UnauthorizedAccessException) { Console.WriteLine("Already running for another user."); return 3; }
            using (owner) using (var ask = new EventWaitHandle(false, EventResetMode.ManualReset, StopName))
            {
                if (!first) { Console.WriteLine("Already running."); return 3; }
                // A stuck USB driver can hold a call forever. Then this copy ends, and the sitter or the reset helper starts it fresh.
                Sitter.QuickCrash(delegate (string s) { Log(s); Written(1200); });
                Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp());
                var dog = new Thread(delegate () {
                    // Stays on guard until the panel is let go, because letting go can hang too.
                    long letGoBy = 0, last = Stopwatch.GetTimestamp(); int even = 0; var pulse = Sitter.Pulse(own, false); Process sitter = null; long sitterAt = 0;
                    while (!released)
                    {
                        if (pulse != null) pulse.Set();
                        // The sitter is looked after too. If it is gone, a new one comes within the minute.
                        if (trialMs <= 0 && !linkTest && paintSeconds <= 0 && !stopping && Stopwatch.GetTimestamp() >= sitterAt) { sitterAt = Stopwatch.GetTimestamp() + 30 * Stopwatch.Frequency; bool gone = true; try { gone = sitter == null || sitter.HasExited; } catch (Exception) { } if (gone) { if (sitter != null) sitter.Dispose(); sitter = Sitter.Start(Home, own, false); } }
                        if (ask.WaitOne(stopping ? 0 : 1000)) stopping = true;
                        // If this guard itself stood still, the whole PC was asleep. That is no fault of the USB driver.
                        long tick = Stopwatch.GetTimestamp(); if (tick - last > 5 * Stopwatch.Frequency) Interlocked.Exchange(ref beat, tick); even = tick - last < 2.5 * Stopwatch.Frequency ? even + 1 : 0; last = tick;
                        if (stopping)
                        {
                            var s = current; if (s != null) s.Halt = true;
                            if (letGoBy == 0) letGoBy = Stopwatch.GetTimestamp() + 6 * Stopwatch.Frequency;
                            Thread.Sleep(100); if (released || Stopwatch.GetTimestamp() < letGoBy) continue;
                            ThreadPool.QueueUserWorkItem(delegate { Guard.End(); Log("The panel was not released within 6 s. Ending anyway."); }); Thread.Sleep(500); if (released) return; Sitter.End(0);
                        }
                        // Only counted while this guard itself runs evenly, so a very busy PC is not taken for a stuck driver.
                        bool stuck = even >= 3 && SerialLink.StuckFor > 5; if (stuck || even >= 3 && (Stopwatch.GetTimestamp() - Interlocked.Read(ref beat)) / (double)Stopwatch.Frequency > 15)
                        {
                            // The note is written on another thread, so a stuck disk cannot stop this either.
                            ThreadPool.QueueUserWorkItem(delegate { Guard.End(); bool asked = AskReset(); Log((stuck ? "The USB driver has not answered for 5 s. " : "Nothing moved for 15 s. ") + (asked ? "Asking Windows to reset the screen, then a fresh copy starts." : "Ending so a fresh copy can start.")); });
                            Thread.Sleep(1500); Sitter.End(9);
                        }
                    }
                }) { IsBackground = true, Priority = ThreadPriority.Highest };
                dog.Start();
                onClose = delegate (int what) { if (what < 2) return false; darkAtEnd = what > 2; Farewell(); return true; }; SetConsoleCtrlHandler(onClose, true);
                Console.CancelKeyPress += delegate (object s, ConsoleCancelEventArgs e) { e.Cancel = true; stopping = true; };
                book = lookHome ?? Home; Guard.Begin(book, VersionNow, Log); if (Guard.Level > 0) lookHome = null; Pc.Start(book, true, Log); FireLoop fire = null; if (Guard.Level < 2) Guard.Do("flames", delegate { fire = loadFlames(); });
                if (own == "") Sensors.Helpers();
                remoteName = RemoteLink.Name + own; pageFile = own != "" ? null : Path.Combine(Home, "page.txt"); order[0] = RemoteLink.Load(Path.Combine(Home, "page.txt"));
                if (linkTest) { int res = LinkTest(new SerialLink()); released = true; return res; } if (paintSeconds > 0) { int res = PaintTest(new SerialLink(), fire, paintSeconds); released = true; return res; }
                useGap = true; RawPort.Tell = Log; Log(own == "" ? "Fire Panel starts." : "Rehearsal starts.");
                using (Watch()) Loop(own == "" ? (ILink)new SerialLink() : new SimPanel { BytesPerSecond = 157000, Fault = rehearsedFault, FaultAtWrite = rehearsedAt }, fire, delegate { return !stopping && !resetAsked && !again && !TrialOver() && SerialLink.Aborted < 6; }); if (SerialLink.Aborted >= 6 && !stopping && !resetAsked) { Log("The port keeps refusing to open. " + (AskReset() ? "Asking Windows to reset the screen." : "Ending, so a fresh copy can start.")); released = true; Guard.End(); return 6; } if (again) { released = true; Guard.End(); return 6; } if (gaveUp) { released = true; return 5; }
                released = true; Log("The screen has been let go."); Guard.End();
                // Windows is closing and ends this program itself. Staying until then keeps the startup task from starting a second copy.
                if (darkAtEnd) Thread.Sleep(120000);
            }
            return 0;
        }

        public static long PageChange, Pictures, Looks, TextBytes, GapBytes, StripBytes, SparkBytes, Steady0, Steady1; public static double Behind, Wrong, Seams, Edges, Faint, Haze; static double WrongFlames, WrongNear; static LampSet lampsNow; public static bool Fades = true, Even = true; public static int TurnMs = 50;
        static ushort[] lastFrame; static int lastPage; public static int LastWrong = -1; static volatile int shownTurn; static volatile FireLoop arrived; static volatile string arrivedName;
        // Now and then: is everything as it should be on this PC?
        static long careAt = 20000, heardAt; static bool wentWell;
        static void Care(long now, Sender sender, SensorFeed feed, bool rests, bool full)
        {
            if (sender.Connected || naps != careNaps) { heardAt = now; careNaps = naps; } if (!wentWell && now > 120000) { wentWell = true; careAt = Math.Max(careAt, now + 5000); /* not while the note is being written */ ThreadPool.QueueUserWorkItem(delegate { Guard.Good(); }); } if (now < careAt) return; careAt = now + 20000; if (Guard.LookChanged) { Log("The look was changed, so it is tried again."); again = true; return; }
            var r = feed.Latest; Mutex m; bool wall = false; try { if (wall = Mutex.TryOpenExisting(Games.WallMutex, out m)) m.Dispose(); } catch (Exception) { } var f = new Facts { Run = now, Away = now - heardAt, Connected = sender.Connected, Rests = rests, WallOn = wall, Plugged = SerialLink.Plugged(), Load = r.CpuLoad.HasValue, CpuTemp = r.CpuTemp.HasValue, Cards = r.Cards.Count, Answers = (Steady.Now - Sensors.HelperAt).TotalSeconds < 60 }; Checkup.Look(book, f, Log);
            if (own == "") Renewal.Step(Home, System.Reflection.Assembly.GetExecutingAssembly().GetName().Version, now, full, Guard.Level > 0, "", Log);
        }
        static int careNaps, pretended; static long slowestTurn, slowestAt, turnAt, shortUntil, shortSaid = -100000; static double late, oldest, missing;
        // Done by the version that runs here already. It can put a new one in its own place, because Windows lets a running program be renamed.
        // Only its own folder, and only what the updater loaded into it.
        static int PutIn(string home, string from, string asked)
        {
            Func<string, string> full = p => Path.GetFullPath(p).TrimEnd((char)92); if (!full(home).Equals(full(Home), StringComparison.OrdinalIgnoreCase) || !full(Path.GetDirectoryName(full(from))).Equals(Path.Combine(full(Home), "updates"), StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("Not a folder of this Fire Panel."); return 2; }
            return Renew(full(home), asked, (parts, say, stop, start, runs) => Updater.PutIn(full(home), full(from), say, stop, start, runs, Thread.Sleep, parts));
        }
        // Started from updates\back, the copy of the old version, after an update that was cut off.
        static int PutBack(string here)
        {
            string back = Path.GetFullPath(here).TrimEnd((char)92), updates = Path.GetDirectoryName(back); if (Path.GetFileName(back) != "back" || Path.GetFileName(updates) != "updates") { Console.WriteLine("Only the kept copy does this."); return 2; } string home = Path.GetDirectoryName(updates);
            return Renew(home, "", (parts, say, stop, start, runs) => Updater.PutBack(home, say, stop, start, Thread.Sleep));
        }
        // Whether the program that gives this sign of life lies in this folder. Another Fire Panel in another folder is never touched for an update of this one.
        static bool Ours(string sign, string home) { Alive.Sign s; if (!Alive.Read(sign, out s)) return false; try { using (var p = Process.GetProcessById(s.Id)) return Path.GetDirectoryName(p.MainModule.FileName).Equals(home, StringComparison.OrdinalIgnoreCase); } catch (Exception) { return false; } }
        // Somebody who closes the window during an update means it. That is no fault of the new version.
        static bool Wanted(string home) { try { foreach (string l in Stamina.Lines(Path.Combine(home, "screens.ini"))) if (l.Trim() == "window=1" || l.StartsWith("monitor=") || l.StartsWith("small=")) return true; return false; } catch (Exception) { return true; } }
        // Everything that shows Fire Panel is stopped, started and watched together: the USB screen, and the windows and monitors.
        static int Renew(string home, string asked, Func<string, Action<string>, Func<bool>, Action, Func<bool>, bool> act)
        {
            Action<string> say = s => { try { File.AppendAllText(Path.Combine(home, "panel.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + s + Environment.NewLine); } catch (Exception) { } Console.WriteLine(s); };
            return Updater.Alone(own, delegate
            {
                var note = Updater.Note.Read(home); string parts = note != null ? note.Parts : asked; bool usb = parts.Contains("usb") || note == null && Ours(Alive.Usb(own), home), wall = parts.Contains("wall") || note == null && own == "" && Ours(Alive.Wall, home); parts = usb && wall ? "usb+wall" : usb ? "usb" : "wall";
                Process mine = null; string usbName = @"Global\FirePanelSender" + own; Mutex holdUsb = null, holdWall = null; var seeUsb = new Alive.Watch(Alive.Usb(own)); var seeWall = new Alive.Watch(Alive.Wall);
                Func<string, bool> there = name => { Mutex m; try { if (!Mutex.TryOpenExisting(name, out m)) return false; m.Dispose(); return true; } catch (Exception) { return false; } }; Action<string> end = name => { EventWaitHandle ev; try { if (EventWaitHandle.TryOpenExisting(name, out ev)) { ev.Set(); ev.Dispose(); } } catch (Exception) { } };
                Func<string, Version> on = file => { try { return System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(home, file)).Version; } catch (Exception) { return null; } };
                Func<string, Mutex> take = name => { bool first; try { var m = new Mutex(true, name, out first); if (first) return m; m.Dispose(); } catch (Exception) { } return null; };
                Action free = delegate { foreach (var m in new[] { holdUsb, holdWall }) if (m != null) { try { m.ReleaseMutex(); } catch (Exception) { } m.Dispose(); } holdUsb = holdWall = null; };
                Func<bool> stop = delegate
                {
                    free(); if (usb) end(StopName); if (wall) end(Games.WallStop); Func<bool> gone = () => !(usb && there(usbName)) && !(wall && there(Games.WallMutex)); for (int i = 0; i < 25 && !gone(); i++) Thread.Sleep(200);
                    if (mine != null) try { if (!mine.HasExited) mine.Kill(); } catch (Exception) { }      // only one that was started here
                    // While these names are held, a Fire Panel that Windows starts in between takes this for another copy of itself and ends at once.
                    for (int i = 0; i < 100; i++) { if (gone()) { if (usb && holdUsb == null) holdUsb = take(usbName); if (wall && holdWall == null) holdWall = take(@"Local\FirePanelWall"); if ((!usb || holdUsb != null) && (!wall || holdWall != null)) { Thread.Sleep(1000); return true; } } Thread.Sleep(200); if (holdUsb != null) { free(); if (usb) end(StopName); } }
                    free(); return false;
                };
                Action start = delegate
                {
                    free();
                    if (wall) try { mine = Process.Start(new ProcessStartInfo(Path.Combine(home, "Fire Panel Remote.exe"), "--wall") { UseShellExecute = false, WorkingDirectory = home }); } catch (Exception e) { say("It could not be started: " + e.Message); }
                    if (usb) try
                    {
                        if (own == "") using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"Fire Panel\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(5000);
                        else using (Process.Start(new ProcessStartInfo(Path.Combine(home, "Fire Panel.exe"), "--panel --rehearse --look \"" + home + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = home })) { }
                    }
                    catch (Exception e) { say("It could not be started: " + e.Message); }
                };
                Func<bool> runs = delegate { bool a = !usb || seeUsb.Good(on("Fire Panel.exe")), b = !wall || seeWall.Good(on("Fire Panel Remote.exe")) || !Wanted(home); return a && b; };
                try { return act(parts, say, stop, start, runs) ? 0 : 4; } finally { free(); }
            });
        }        static Sender Loop(ILink link, FireLoop flames, Func<bool> go)
        {
            var clock = Stopwatch.StartNew(); const bool flip = false; var normal = new Look(Settings); var look = StartLook(); var watch = lookHome == null ? null : new LookWatch(lookHome, normal); if (watch != null) watch.Next(); long nextLook = 1000; string flameFile = look["flame_file"]; shownTurn = look.Turn; int mark = look.Mark; bool whole = false; var none = new bool[Proto.W * Proto.H];
            string rests = lookHome ?? (Guard.Level > 0 ? book : null); bool resting = rests != null && UsbRest.Off(rests); if (resting) { UsbRest.Dark(look).PaintFlames(100); Log("The USB screen is turned off in the settings. It stays black."); } var fire = look.Is("flames") && !resting ? flames : null; int effort = look.Num("flame_load"), speed = look.Num("flame_speed"), speedInGames = look.Num("flame_speed_games"), fade = Number("number_fade", 3, 1, 6), fadeInGames = Number("number_fade_in_games", 1, 1, 6); bool restInGames = Number("number_rest_in_games", 0, 0, 1) == 1;
            var sender = new Sender(link, Number("brightness", 100, 5, 100), delegate { return clock.ElapsedMilliseconds; }, Thread.Sleep, Log); if (useGap) sender.Wait = Gap.Wait; sender.Thrifty = useGap || thrifty; Sender.Direct = ScreenReset.Fast = useGap && own == "" && SerialLink.Direct; if (Sender.Direct) { SerialLink.Last.Folder = Path.Combine(Home, "freezes"); SwiftPort.Start(); } if (useGap && own == "" && !Sender.Direct && RecentReset(Path.Combine(Home, "reset.txt"), DateTime.UtcNow)) /* the slow start was for the serial driver, and made a repair take 31 s instead of 4 on WinUSB */ sender.BeCareful(ScreenReset.Lately(Path.Combine(Home, "reset.txt"), DateTime.UtcNow) >= 3 ? 1200000 : 300000);      // on a calm desktop Relax() ends it after 45 s
            sender.Tall = look.Upright; if (flames == null) Log("No fire.loop found, so the background stays black. Run --bake once.");
            current = sender; string adapter = Get("network", "Ethernet");
            timeBeginPeriod(1);     // short, even pauses
            // Leaving: the panel is let go first, then the sensors.
            int light = look.BrightnessAt(DateTime.Now); Face face = new Face(resting ? UsbRest.Dark(look) : look, light); Sender.DarkText = face.DarkText;
            using (var side = new Side(rests, watch, resting)) using (var remote = remoteName == null ? null : new RemoteLink(remoteName) { Folder = lookHome ?? Home }) using (var feed = new SensorFeed(delegate { return new Sensors(adapter); }, 1000, 30000)) try
            {
                // held: where the screen shows flames that stay as they are during a change. bare: the change is still at the empty boxes.
                var held = new bool[Proto.W * Proto.H]; var empty = new ushort[Proto.W * Proto.H]; bool bare = false; Action hold = null;
                var frame = new ushort[Proto.W * Proto.H]; var gaps = new bool[frame.Length]; var strip = new bool[frame.Length]; bool changed = false; long changing = 0, changedAt = 0; var picture = new ushort[frame.Length]; double pace = 0, fireTime = 0; long fireClock = 0; long nextCamp = 0; double campTime = 0; TeamOptions teamSeen = TeamFeed.View.Options; int spot = 0, page = teamSeen.Accept(order[0]); long freeAt = 0, nextRead = 0, pageUntil = 5000 + pageMs;
                long swiftAt = -1; var comeback = new Comeback(); bool swiftCame = false; long pinUntil = -1, quietUntil = Sender.Direct && ScreenReset.Often(Path.Combine(Home, "reset.txt"), DateTime.UtcNow) ? clock.ElapsedMilliseconds + 600000 : -1; if (quietUntil > 0) Log("The screen froze more than once in the last ten minutes. The numbers go on, and the flames hold still for ten minutes."); double pinAim = double.NaN; bool pinned = false; int top = effort, calm = Math.Min(top, look.Num("flame_load_games")); bool game = false; long nextNote = 10000, notedAt = 0, notedBytes = 0, notedPictures = 0;
                bool full = false; var picks = new Picks(); var load = new HardWork(); var limits = new Limits(limitFile); long drops = 0, goodAt = 0; var lost = new Lost(); long nextPlug = 0, nextHung = 0, settleUntil=120000, settleBytes=0; int previousPlug=-1; bool hungNoted = false, workedNoted = false; int napsSeen = Thread.VolatileRead(ref naps); int turn = TurnMs, every = 400 / TurnMs;                                     // milliseconds
                // Called while the old page is still known. In the middle of another change only what was flames before and after is certain.
                hold = delegate { var was = face.FireArea(page); if (changing == 0 && !changed) Array.Copy(was, held, held.Length); else for (int i = 0; i < held.Length; i++) held[i] &= was[i]; };
                long glowAt = 0; double flow = 1; int glowing = Number("glow", 0, 0, 100), glowRate = Number("glow_rate", 54000, 0, 90000), glowInGames = Number("glow_rate_in_games", 28000, 0, 90000), embers = Number("embers", 35, 0, 60), glowW = 0; Embers ember = null; var dots = new Dot[60]; var sparks = new Spark[embers]; var withEmbers = new ushort[Proto.W * Proto.H]; for (int i = 0; i < embers; i++) sparks[i] = new Spark(); int tight = 0; long tightSaid = -100000; while (go()) { try
                {
                    long start = clock.ElapsedMilliseconds; Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp()); Alive.Beat(Alive.Usb(own)); if (start > slowestAt + 10000) { slowestAt = start; slowestTurn = 0; } if (turnAt > 0) { slowestTurn = Math.Max(slowestTurn, start - turnAt); } turnAt = start;
                    // The numbers come first (the owner, 29 December 2026). When this PC leaves too little time, the flames hold still and new numbers appear at once instead of fading, until it has kept up for five seconds.
                    if (late > 40 && start > 8000) { if (shortUntil < start && start - shortSaid > 60000) { shortSaid = start; Log("The processor leaves little time. The numbers go first, and the flames hold still."); } shortUntil = start + 5000; } bool hurried = start < shortUntil; if (rehearsedFault == "memory" && start > 6000 && pretended < 4) { pretended++; throw new OutOfMemoryException(); }
                    // Each sleep is counted, so one that is already over before this loop sees it is still handled. (Found by Codex.)
                    if (asleep || napsSeen != Thread.VolatileRead(ref naps))
                    {
                        napsSeen = Thread.VolatileRead(ref naps); if (!asleep) Thread.Sleep(20); bool dark = asleep && sender.Rest(); sender.Stop(); parked.Set(); Log(dark ? "The PC is going to sleep. The screen is off." : "The PC is going to sleep.");
                        while (asleep && go()) { Interlocked.Exchange(ref beat, Stopwatch.GetTimestamp()); Thread.Sleep(100); }
                        if (!stopping) { sender.Halt = false; sender.Later(2000); lost.Restart(); Log("The PC is awake again."); } continue;
                    }
                    if (trialMs > 0)
                        top = start < 20000 ? 0 : start < 60000 ? 30 : start < 120000 ? 50 : look.Num("flame_load");          // numbers only first, then the flames build up in steps
                    // A line about how it goes: every 10 seconds in a trial and in the first three minutes, later every 10 minutes.
                    if ((trialMs > 0 || useGap) && start >= nextNote)
                        {
                            double span = Math.Max(1, start - notedAt); Log((trialMs > 0 ? "Trial " : "Running ") + start / 1000 + " s, fire load " + effort + "%: " + ((sender.BytesSent - notedBytes) / span).ToString("0") + " KB/s, " + ((Pictures - notedPictures) * 1000 / span).ToString("0.0") + " pictures/s, link " + (sender.Throughput / 1000).ToString("0") + " KB/s, slowest write " + sender.SlowestWrite + " ms, slowest turn " + slowestTurn + " ms, oldest numbers " + oldest.ToString("0") + " ms" + (missing > 0 ? ", missing " + missing + " times" : "") + ", failures " + sender.Failures + ", guarded " + sender.Guarded + "/" + sender.CheckedPackets + ", openings " + sender.Heals + (sender.StepChecks > 0 ? ", step checks " + sender.StepChecks + " (lost " + sender.StepLost + ")" : "") + (useGap ? ", gaps " + Gap.Waits + (Gap.Now(Gap.Beat, Gap.Beat) && Gap.Clock() - Gap.Beat < 10000 ? "" : " (no beat heard)") : ""));
                            nextNote = start + (trialMs > 0 || start < 180000 ? 10000 : 600000); notedAt = start; notedBytes = sender.BytesSent; notedPictures = Pictures; sender.SlowestWrite = 0; oldest = missing = 0;
                        }
                    // New settings from the remote. They are taken over while running: the port stays open, and the picture is repainted in portions like a new page.
                    if (watch != null && start >= nextLook)
                    {
                        nextLook = start + 500; bool restNow = side.Rest, turned = restNow != resting; resting = restNow; var fresh = side.Fresh(); int lightNow = (fresh ?? look).BrightnessAt(DateTime.Now); bool timed = fresh == null && lightNow != light; if (timed || turned && fresh == null) fresh = look;
                        if (fresh != null && (timed || turned || !fresh.Same(look))) try
                            {
                                var newFace = new Face(resting ? UsbRest.Dark(fresh) : fresh, lightNow); light = lightNow; for (int n = 0; n < Face.Pages; n++) newFace.FireArea(n); hold(); var gone = face; face = newFace; Sender.DarkText = face.DarkText; gone.Dispose(); look = fresh; (resting ? UsbRest.Dark(look) : look).PaintFlames(light); sender.Tall = look.Upright; shownTurn = look.Turn; mark = look.Mark;
                                speed = look.Num("flame_speed"); speedInGames = look.Num("flame_speed_games"); top = look.Num("flame_load"); calm = Math.Min(top, look.Num("flame_load_games"));
                                fire = look.Is("flames") && !resting ? flames : null; changed = whole = true; changing = Math.Max(1, start); changedAt = start; nextRead = start; Log(turned ? (resting ? "The USB screen was turned off in the settings. It stays black." : "The USB screen was turned on again.") : timed ? "Brightness for this time of day: " + light + "%." : "New settings from the remote.");
                                string file = look["flame_file"] == "" ? "fire.loop" : look["flame_file"];
                                if (look["flame_file"] != flameFile) { flameFile = look["flame_file"]; string path = Path.Combine(lookHome, file); ThreadPool.QueueUserWorkItem(delegate { FireLoop l = null; try { l = FireLoop.Load(path); } catch (Exception) { } if (l == null) Log("The flames " + file + " cannot be read. The old ones stay."); arrivedName = flameFile; arrived = l; }); }
                            }
                            catch (Exception e) { Log("The new settings could not be used, the old ones stay: " + e.Message); look = fresh; }
                    }
                    if (arrived != null) { if (arrivedName == flameFile) { flames = arrived; if (look.Is("flames") && !resting) fire = flames; fireTime = 0; } arrived = null; }
                    // The owner sees that the picture is wrong, which this program cannot always see itself.
                    if (remote != null && remote.RestartAsked())
                    {
                        if (AskReset()) { resetAsked = true; Log("The remote asked to restart the screen."); continue; }
                        Log(useGap && own == "" ? "The remote asked to restart the screen, but that is not possible right now." : "The remote asked to restart the screen. This is a test, so nothing is restarted.");
                    }
                    // The page only changes when it is picked on the remote. (A recording for the preview turns pages by the clock.)
                    int next = remote == null ? -1 : remote.Picked(); if (pageMs > 0 && start >= pageUntil) { spot = (spot + 1) % order.Length; next = order[spot]; pageUntil += pageMs; }
                    next = picks.Now(next, start);
                    if (next == TeamOptions.Page && !TeamFeed.On && lookHome != null) TeamFeed.Load(lookHome); /* switched on and picked with the same press */ var teamNow = TeamFeed.View.Options;
                    if (next == TeamOptions.Page && !teamNow.On) next = -1;
                    if (page == TeamOptions.Page && !teamNow.On) next = 0;
                    if (teamSeen != teamNow) { teamSeen = teamNow; if (page == TeamOptions.Page && teamNow.On) { hold(); Array.Clear(held, 0, held.Length); changed = whole = true; changing = Math.Max(1, start); changedAt = start; nextRead = start; } }
                     if (next >= 0 && next != page) { Log("Page " + next + " was picked."); hold(); if (page == TeamOptions.Page || next == TeamOptions.Page) Array.Clear(held, 0, held.Length); page = next; changed = true; changing = Math.Max(1, start); changedAt = start; nextRead = start; if (pageFile != null) { int keep = page; ThreadPool.QueueUserWorkItem(delegate { RemoteLink.Save(pageFile, keep); }); } }
                    if (start >= nextRead && (changing == 0 || changed || start - changedAt > 3000))      // the readings wait for a change to be complete, it takes about a second
                    {
                        nextRead = start + 1000;
                        // The flames take it easy during games, so the screen and the USB port stay well inside their limits.
                        bool was = game, fullWas = full; full = gamesNow || side.Full; game = load.Now(full, feed.Latest, start);
                        if (full != fullWas) Log(full ? "A game fills the screen. The flames use less of the USB port." : "No game any more.");
                        if (game != was && !full) Log(game ? "The graphics card works hard. The flames use less of the USB port." : "The graphics card is calm. Full flames.");
                        { var seenNow = feed.Latest; oldest = Math.Max(oldest, (DateTime.Now - seenNow.Time).TotalMilliseconds); if (start > 6000 && !seenNow.CpuLoad.HasValue) missing++; } face.HoldText = sender.Settling || (sender.FireResting && !pinned);
                        if (page == TeamOptions.Page) { face.CampDark = resting; nextCamp = 0; }
                        face.Draw(feed.Latest, page, flip, frame); freeAt = start + 350; if (changed) { freeAt = 0; face.Release(page); }
                    }
                    // Where a number was a moment ago, the flames come back once the old number has faded.
                    if (freeAt > 0 && start >= freeAt && (sender.Fading == 0 || start >= freeAt + 400)) { freeAt = 0; face.Release(page); } sender.Glass = face.Glass(page); sender.Ground = face.GroundOf(page); sender.Solo = face.Tubes(page);
                    int hard = game ? 1 : 0, asked = game ? Math.Min(top, calm) : top;
                    if (book != null) Care(start, sender, feed, resting, full); if (sender.Drops > drops) { drops = sender.Drops; if (book != null) ThreadPool.QueueUserWorkItem(delegate { Problems.Note(book, "screen-lost", "The USB screen stopped answering for a moment.", "It was brought back by itself.", true); }); if (asked > 0) { limits.Drop(hard, asked); Log("Adjusted after the dropout: flame load " + (game ? "under heavy work " : "on the desktop ") + limits.Of(hard, asked) + "% instead of " + asked + "%. It rises again after good half hours."); } }
                    else if (sender.Connected && start - goodAt >= 1000) { if (limits.Good(hard, Math.Min(2000, start - goodAt))) Log("Half an hour without trouble: flame load " + (game ? "under heavy work " : "on the desktop ") + limits.Of(hard, asked) + "%."); goodAt = start; }
                    if (spareHome != null && start > 600000 && drops == 0) { string home = spareHome; spareHome = null; ThreadPool.QueueUserWorkItem(delegate { Spare.Keep(home); }); }
                    // The first seconds are gentle too, until it is known how hard the graphics card works.
                    effort = sender.LimitFire(limits.Of(hard, asked)); sender.Calm = game || (useGap && start < 15000); sender.Heavy = game; sender.NumberRest = !game || restInGames;
                    if (!game) sender.Relax();
                    // Under heavy graphics load the PC now and then switches the port of the screen off by itself. The helper switches it on again, and the picture goes on where it was.
                    bool swiftNow = false; if (Sender.Direct && own == "" && useGap && !resetAsked)
                    {
                        Sender.Swift = RawPort.Helper = SwiftPort.Ready; if (swiftAt < 0) SwiftPort.Care(start); comeback.Watch(sender, start);
                        if (swiftAt < 0 && sender.Gone && comeback.Since(start) > 350 && comeback.More && SwiftPort.Ask()) { swiftAt = start; comeback.Used(); swiftCame = false; }
                        if (swiftAt >= 0) { swiftCame |= SwiftPort.Done; if (swiftCame && RawPort.Closing == 0) { swiftAt = -1; sender.Cycled = true; comeback.Back(start); SerialLink.Freed(); } else if (start - swiftAt < 6000) { Thread.Sleep(4); continue; } else { swiftAt = -1; comeback.GiveUp(); if (swiftCame) Log("The port is on again, but the driver still holds the old connection."); else { SwiftPort.Lost(); Log("The port helper did not answer."); } } }
                        // Windows is still finding the screen again: look every few milliseconds, so not one is lost, and only try when it is there.
                        if (swiftAt < 0 && sender.Cycled && !sender.Connected && comeback.Since(start) < 1000 && SerialLink.Plugged() != 0) { Thread.Sleep(4); continue; }
                        swiftNow = comeback.Now(sender, start);
                    }
                    // Gone from Windows, or there but not working: nothing can be sent, so no failure is counted. A software replug can bring it back.
                    if (useGap && own == "" && !resetAsked && !swiftNow && start >= nextPlug) { nextPlug = start + 1000; int plug = sender.Connected ? 0 : SerialLink.Plugged();
                        // On 30 December 2026 the screen stayed dark for seven minutes: it was still on its port but no longer said what it is, and this was only looked at within half an hour after a reset.
                        bool mute = plug==2 && SerialLink.FailedEnumeration(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Fire Panel Reset","last.txt")); if (mute) plug=1;
                        if(plug==0 && previousPlug>0){settleBytes=sender.BytesSent;settleUntil=start+120000;Log("USB screen returned. Allowing two minutes for a clean connection before automatic resets.");} previousPlug=plug; if(sender.Connected && sender.BytesSent-settleBytes>=307200) settleUntil=0;
                        if (lost.Now(sender.Connected, plug, start) && plug!=2 && Lost.Settled(mute, start, settleUntil) && AskReset()) { resetAsked = true; Log("Windows cannot reach the screen. Asking Windows to reset it."); continue; } }
                    calmNow = !game && start > 25000 && feed.Latest != null;
                    // The driver does not come back: straight to the replug, or wait quietly for the next one. The port is not touched until then.
                    // Right after a start the screen gets two minutes to settle. But one that already took something and then hangs does not come back by waiting (8:50 PM on 28 December 2026: three minutes dark).
                    bool early = start >= settleUntil - (Sender.Direct ? 118500 : 108000) && (sender.BytesSent > settleBytes || Sender.Direct);      // twelve seconds after the start, or after Windows had the screen back
                    if (useGap && own == "" && (start>=settleUntil || early) && previousPlug!=2 && SerialLink.Hung && !resetAsked && !swiftNow && start >= nextHung)
                    {
                        nextHung = start + 1000; if (AskReset()) { resetAsked = true; Log("The screen hangs. Asking Windows to reset it."); continue; }
                        if (!hungNoted) { hungNoted = true; Log("The screen hangs. The next reset is in " + ScreenReset.Wait(Path.Combine(Home, "reset.txt"), DateTime.UtcNow, calmNow) + " s, or sooner when the graphics card is calm. Nothing is sent until then."); }
                    }
                    if (sender.Connected) hungNoted = false;
                    if (!workedNoted && useGap && own == "" && start > 20000 && sender.Connected && !sender.NeedsAll) { workedNoted = true; ScreenReset.Worked(Path.Combine(Home, "reset.txt"), DateTime.UtcNow); }
                    if (useGap && previousPlug!=2 && (start>=settleUntil && sender.Row >= 4 || (start>=settleUntil || early) && sender.Gone) && !resetAsked && !swiftNow && AskReset()) { resetAsked = true; Log((sender.Gone ? "The screen stopped working for Windows, and more tries would not help." : "Four failures in a row.") + " Asking Windows to reset the screen."); continue; }
                    bool camp = page == TeamOptions.Page; var area = face.FireArea(page); var low = face.Low(page); int s0 = face.LowFrom(page), s1 = face.LowTo(page); bool all = sender.NeedsAll || changed || (changing == 0 && Turns++ % every == 0);
                    // New settings while the flames rest after a dropout: then nobody renews the strip, so it is painted with the rest, as a still.
                    if (changing == 0) whole = false; bool still = whole && !changed && sender.FireResting;
                    // In a game with a weak connection too little gets through for moving flames. Until v0.13.10 only the sending stopped while they went on in the picture, so patches of many moments
                    // stayed on the screen, new numbers came with flames of yet another moment around them, and old numbers left traces. It looked shifted and mixed (the owner, 28 December 2026, 10 PM).
                    // So the flames stand still at one moment, and twenty good seconds must pass before they move again.
                    if (Pin && fire != null && game && sender.Thrifty && (sender.FireResting || sender.Spells)) pinUntil = start + 20000; if (hurried && fire != null) pinUntil = Math.Max(pinUntil, shortUntil); bool quiet = start < quietUntil; if (quiet && fire != null) pinUntil = Math.Max(pinUntil, quietUntil);
                    bool pin = fire != null && (game || hurried || quiet) && start < pinUntil && changing == 0 && !changed; if (start >= pinUntil || !game && !hurried && !quiet) pinAim = double.NaN; if (pin && !pinned) all = true;
                    if (camp)
                    {
                        // The team uses the existing fire material even in a still style.
                        // With motion off its working fires hold a single picture.
                        if (start >= nextCamp || changed)
                        {
                            if (!pin && !still && (changing == 0 || changed) && fire != null && effort > 0 && !sender.FireResting)
                                campTime += Math.Min(150, Math.Max(0, start - fireClock)) / 1000.0 * (game ? speedInGames : speed) / 100.0;
                            fireClock = start; nextCamp = start + 95;
                            face.Campfires(resting ? null : flames, campTime, frame, null); Pictures++;
                        }
                        if (fire == null || effort == 0 || resting) area = low = none;
                        pinned = pin;
                    }
                    else if (fire != null && !still)
                    {
                        // Flames move as fast as this panel can follow. The pace glides, so a change is never seen as a jump.
                        double want = fixedPace > 0 ? fixedPace : Math.Max(0.7, Math.Min(1.4, sender.Throughput / 165000)) * (game ? speedInGames : speed) / 100;
                        pace = pace == 0 || fixedPace > 0 ? want : pace + (want - pace) * 0.01; fireTime += pace * flow * Math.Min(110, start - fireClock) / 1000; fireClock = start;      // after a hold-up they go on where they were, they never jump ahead
                        // Aimed at the middle of the time this picture will be seen. The narrow gaps between the cards are renewed less often.
                        double aim = fireTime + pace * turn * 0.75 / 1000; Pictures++;
                        if (pin) { if (double.IsNaN(pinAim)) pinAim = aim; aim = pinAim; fireTime = aim - pace * turn * 0.75 / 1000; if (!pinned) sender.Settle(area); } pinned = pin;
                        // The open strip always gets the same soft shutter. Until v0.8.18 every eighth picture was sharper, a small pulse. (Found by Codex.)
                        // During a change the flames stand still, so all of the line is free for it.
                        if (all) { fire.At(aim, picture); face.Burn(picture, page, flip, frame); } if (changing > 0 && !changed) fireTime -= pace * Math.Min(500, turn) / 1000; else if (!all || Even) face.Strip(fire, aim, page, frame);
                    }
                    else if (changed) face.Burn(null, page, flip, frame);
                    // Embers rise from the flames to the top. They wait whenever something matters more: a new page, trouble with the connection, little time.
                    bool free = fire != null && effort > 0 && !still && !changed && changing == 0 && !pin && !hurried && !quiet && sender.Connected && !sender.NeedsAll && !sender.FireResting && !sender.Careful && !sender.Spells, glow = !camp && free && embers > 0;
                    if (glow) { if (glowW != (look.Upright ? 320 : 480)) { glowW = look.Upright ? 320 : 480; ember = new Embers(glowW, 800 - glowW, embers, 7); } int alight = ember.Fill(fireTime, dots); face.Sparks(dots, game ? alight * 3 / 5 : alight, page, frame, sparks); }
                    sender.SparksAway(frame, area, !glow);
                    double sinceGlow = Math.Min(200, start - glowAt) / 1000.0; glowAt = start;
                    var lit = fire != null && !resting ? face.Lamps(page, frame, glowing / 100.0, game) : null; lampsNow = lit; sender.Lit = lit == null ? null : lit.Mask;
                    lastFrame = frame; lastPage = page; if (remote != null) { var seen = frame; if (glow) Face.With(sparks, frame, seen = withEmbers); remote.Publish(seen, page, sender.Connected, look.Turn, mark); }
                    // A new page goes out in quick portions, so another press is noticed at once. Until it is complete only the strip counts as fire.
                    if (changed) { changed = false; bare = !sender.NeedsAll; if (camp || fire == null || still) Array.Clear(held, 0, held.Length); }
                    // First the old page makes room for the empty boxes of the new one, then its numbers appear. The owner saw two pages mixed for seconds, while it went from left to right in one go.
                    if (changing > 0)
                    {
                        if (bare) { Array.Copy(frame, empty, frame.Length); face.Bare(page, empty); }
                        for (int i = 0; i < strip.Length; i++) strip[i] = held[i] && (low[i] || bare && !area[i] && sender.Glass[i]);
                    }
                    // While the graphics card works hard, or after trouble, one block a turn is enough: about 40 KB/s, and the flames wait.
                    bool easy = game || sender.Gentle && !sender.Spells; int portion = easy ? 2000 : 20000; long b0 = sender.BytesSent; bool ok = changing > 0 || sender.NeedsAll || !Fades || hurried ? changing > 0 ? sender.Step(bare ? empty : frame, still ? none : strip, portion, true) : sender.Step(frame, still ? none : area, 1800) : sender.Numbers(frame, pin && !camp && !sender.Settling ? none : area, sender.Careful ? 1 : game ? fadeInGames : fade, game && restInGames || sender.Careful ? 2600 : 3600); if (changing > 0 && ok && sender.Done && bare) bare = false; else if (changing > 0 && ok && sender.Done) { changing = 0; sender.Recheck(); if (start > 4000) PageChange = Math.Max(PageChange, clock.ElapsedMilliseconds - changedAt); } if (start > 4000) { if (Steady0 == 0) Steady0 = start; Steady1 = start; TextBytes += sender.BytesSent - b0; }
                    if (ok && sender.Thrifty) sender.Renew();
                    if (ok && glow) { b0 = sender.BytesSent; sender.Sparks(sparks, frame, area, sender.Flowing ? 2 : game ? 4 : sparks.Length); if (start > 4000) SparkBytes += sender.BytesSent - b0; }
                    // The glow of borders and titles comes after the numbers. In a game it gets less.
                    long glowFrom = clock.ElapsedMilliseconds; if (ok && free && lit != null) sender.Glow(lit, sinceGlow, game ? 13 : 8, game ? glowInGames : glowRate, sender.Flowing ? 0 : 3000); /* while a big number changes the glow waits, that time belongs to the numbers and the flames */ int glowMs = (int)(clock.ElapsedMilliseconds - glowFrom);
                    if (camp && ok && fire != null && effort > 0 && changing == 0 && !pin && !still && !hurried && !quiet && !sender.FireResting && !sender.NeedsAll && sender.Fading == 0 && sender.RoomForFire())
                    {
                        // The four fires occupy separate parts of the picture. The tile
                        // sender reaches them without sending the space between cards.
                        int room = turn * effort / 100 - (int)(clock.ElapsedMilliseconds - start);
                        if (room > 2) { b0 = sender.BytesSent; sender.Fire(frame, area, Math.Min(room, game ? 14 : 30)); if (start > 4000) StripBytes += sender.BytesSent - b0; }
                    }
                    else if (!camp && ok && fire != null && effort > 0 && changing == 0 && !pin && sender.RoomForFire())
                    {
                        if (all)
                        {
                            for (int i = 0; i < area.Length; i++) gaps[i] = area[i] && !low[i] && !sender.Sparked[i];
                            b0 = sender.BytesSent; sender.Fire(frame, gaps, 3); if (start > 4000) GapBytes += sender.BytesSent - b0;
                        }
                        int left = Math.Max(changing > 0 ? 25 : game ? 7 : 15, turn * effort / 100 - (int)(clock.ElapsedMilliseconds - start) + (game ? 0 : glowMs / 2));      // on the desktop the glow takes only a part of its time from the flames
                        // With less time than usual the flames get a little slower for that moment, instead of standing still and catching up.
                        double part = Math.Min(1, left / (game ? 14.0 : 24.0)); flow += (0.5 + 0.5 * part - flow) * 0.5;
                        b0 = sender.BytesSent; if (left > 2) sender.Moves(frame, low, s0, s1, left); if (start > 4000) StripBytes += sender.BytesSent - b0;
                    }
                    var pretend = link as SimPanel;
                    if (!camp && pretend != null && start > 4000 && Pictures % 23 == 0)   // now and then only, because looking takes time that a real panel would not lose
                    {
                        // How far the panel is from perfectly smooth video, in brightness steps out of 63, flames below the cards only.
                        if (fire != null) { double seen = fireTime + pace * (clock.ElapsedMilliseconds - start) / 1000.0; fire.At(seen, picture); face.Burn(picture, page, flip, frame); face.Strip(fire, seen, page, frame); if (glow) { int alight = ember.Fill(seen, dots); face.Sparks(dots, game ? alight * 3 / 5 : alight, page, frame, sparks); } }
                        // Where an ember is or just was. So it can be told apart whether the flames run behind, or only the embers.
                        var round = new bool[frame.Length]; if (glow) for (int back = 0; back < 5; back++) { int alight = ember.Fill(fireTime - back * 0.1, dots); if (game) alight = alight * 3 / 5; for (int n = 0; n < alight; n++) if (dots[n].Heat >= 40) for (int y = -9; y <= 9; y++) for (int x = -7; x <= 7; x++) { int i = face.Spot((int)dots[n].X + x, (int)dots[n].Y + y); if (i >= 0) round[i] = true; } }
                        long apart = 0, apartBad = 0;
                        long off = 0, count = 0, bad = 0; var m = low;
                        for (int i = 0; i < frame.Length; i++) { if (!m[i]) continue; int d = Math.Abs(((frame[i] >> 5) & 63) - ((pretend.Screen[i] >> 5) & 63)); off += d; if (d > 12) bad++; count++; if (!round[i]) { apart++; if (d > 12) apartBad++; } } WrongFlames += 100.0 * apartBad / Math.Max(1, apart); WrongNear += 100.0 * (bad - apartBad) / count;
                        // Seams: jumps between neighbours that the ideal picture does not have.
                        double seam = 0; int pairs = 0;
                        for (int i = Proto.W; i < frame.Length; i++) { int x = i % Proto.W; if (x == 0 || !m[i]) continue; int shownNow = (pretend.Screen[i] >> 5) & 63, i0 = (frame[i] >> 5) & 63;
                            seam += Math.Max(0, Math.Abs(shownNow - ((pretend.Screen[i - 1] >> 5) & 63)) - Math.Abs(i0 - ((frame[i - 1] >> 5) & 63))) + Math.Max(0, Math.Abs(shownNow - ((pretend.Screen[i - Proto.W] >> 5) & 63)) - Math.Abs(i0 - ((frame[i - Proto.W] >> 5) & 63))); pairs++; }
                        // Edges: straight steps of six pixels or more that the ideal picture does not have. These are what the eye sees as squares.
                        int edges = 0, x0 = face.Upright ? 0 : s0, x1 = face.Upright ? Proto.W : s1; Func<int, int, bool> step = delegate (int i, int j) { return Math.Abs(((pretend.Screen[i] >> 5) & 63) - ((pretend.Screen[j] >> 5) & 63)) - Math.Abs(((frame[i] >> 5) & 63) - ((frame[j] >> 5) & 63)) > 7; };
                        for (int y = 1; y < Proto.H; y++) for (int x = x0, len = 0; x < x1; x++) { int i = y * Proto.W + x; len = m[i] && step(i, i - Proto.W) ? len + 1 : 0; if (len == 6) edges++; }
                        for (int x = x0 + 1; x < x1; x++) for (int y = 0, len = 0; y < Proto.H; y++) { int i = y * Proto.W + x; len = m[i] && step(i, i - 1) ? len + 1 : 0; if (len == 6) edges++; }
                        // Straight lines: a jump clearly larger than the jumps right beside it, eight pixels long. Flames have soft sides, cuts do not.
                        int faint = 0; Func<ushort[], int, int, int> jump = delegate (ushort[] s, int i, int by) { return Math.Abs(((s[i] >> 5) & 63) - ((s[i - by] >> 5) & 63)); };
                        Func<ushort[], int> lines = delegate (ushort[] s) { int found = 0;
                            for (int y = 2; y < Proto.H - 1; y++) for (int x = x0, len = 0; x < x1; x++) { int i = y * Proto.W + x; len = m[i] && jump(s, i, Proto.W) - Math.Max(jump(s, i - Proto.W, Proto.W), jump(s, i + Proto.W, Proto.W)) > 3 ? len + 1 : 0; if (len == 8) found++; }
                            for (int x = x0 + 2; x < x1 - 1; x++) for (int y = 0, len = 0; y < Proto.H; y++) { int i = y * Proto.W + x; len = m[i] && jump(s, i, 1) - Math.Max(jump(s, i - 1, 1), jump(s, i + 1, 1)) > 3 ? len + 1 : 0; if (len == 8) found++; } return found; };
                        faint = lines(pretend.Screen) - lines(frame);
                        long hazy = 0, dark = 0; for (int i = 0; i < frame.Length; i++) { int x = i % Proto.W; if (m[i] && frame[i] == FireLoop.Ground) { dark++; hazy += FireLoop.Bright(pretend.Screen[i]) - FireLoop.Bright(FireLoop.Ground); } } Haze += hazy / (double)Math.Max(1, dark);
                        Faint += faint; Edges += edges; Seams += seam / pairs; Behind += (double)off / count; Wrong += 100.0 * bad / count; Looks++;
                    }
                    int rest = (int)(turn - (clock.ElapsedMilliseconds - start)); long nap = clock.ElapsedMilliseconds; rest = Math.Max(4, rest); if (Sender.Swift && sender.Gone && comeback.More && !resetAsked) rest = 1; /* the port helper is asked at once */ Thread.Sleep(rest); late = late * 0.8 + Math.Min(1000, Math.Max(0, clock.ElapsedMilliseconds - nap - rest)) * 0.2; tight = 0;      // late: how much later than asked Windows lets this go on. A slow screen does not count.
                }
                // A memory test can take the last bit of memory for a moment. The picture stays as it is, and this waits until there is some again.
                catch (OutOfMemoryException) { if (++tight > 240) throw; Thread.Sleep(250); changed = true; changing = Math.Max(1, clock.ElapsedMilliseconds); changedAt = changing; nextRead = 0; if (tight == 1) sender.Shaken(); if (clock.ElapsedMilliseconds - tightSaid > 60000) { tightSaid = clock.ElapsedMilliseconds; try { Log("The memory of this PC was full for a moment. Fire Panel waits and goes on."); } catch (OutOfMemoryException) { } } } }
            }
            finally { var pretend = link as SimPanel; if (pretend != null && lastFrame != null) { LastWrong = 0; WholeWrong = 0; for (int i = 0; i < lastFrame.Length; i++) if (Math.Abs(((pretend.Screen[i] >> 5) & 63) - ((lastFrame[i] >> 5) & 63)) > 3) WholeWrong++; var m = face.FireArea(lastPage); for (int i = 0; i < lastFrame.Length; i++) if (!m[i] && !sender.Sparked[i] && !(sender.Lit != null && sender.Lit[i]) && pretend.Screen[i] != lastFrame[i]) LastWrong++; } face.Dispose(); if (darkAtEnd && sender.Rest()) Log("Windows is closing. The screen is off."); sender.Stop(); finished.Set(); timeEndPeriod(1); if (TeamFeed.On) TeamFeed.Stop(); if (remoteName != null) using (var bye = new RemoteLink(remoteName)) bye.Leaving(); }
            return sender;
        }
    }

    // Looks at the settings files and at whether a game fills the screen, on a thread of its own. The picture only takes what is ready.
    sealed class Side : IDisposable
    {
        public volatile bool Rest, Full; volatile bool over; Look fresh; readonly Thread thread;
        public Side(string home, LookWatch watch, bool rest)
        {
            Rest = rest; Full = Games.On();
            thread = new Thread(delegate () { while (!over) { Thread.Sleep(250); try { if (home != null) Rest = UsbRest.Off(home); if (watch != null) { var l = watch.Next(); if (l != null) Interlocked.Exchange(ref fresh, l); } Full = Games.On(); } catch (Exception) { } } }) { IsBackground = true, Name = "settings" }; thread.Start();
        }
        public Look Fresh() { return Interlocked.Exchange(ref fresh, null); }
        public void Dispose() { over = true; }
    }

    // On 28 December 2026 the panel held for 8 minutes in a full-screen game, and failed 6 seconds after the game window was left:
    // the flames had gone back to full while the graphics card still used 230 watts. So the power it uses counts too, and for 20 seconds after.
    sealed class HardWork
    {
        long until = -1; bool hard;
        public bool Now(bool fullScreen, Reading r, long ms)
        {
            // Two limits, so it does not switch to and fro. Without a power reading the load has to do.
            double? w = r == null ? null : r.GpuWatts, l = r == null ? null : r.GpuLoad; if (r != null) foreach (var c in r.Cards) { if (c.Watts > (w ?? 0)) w = c.Watts; if (c.Load > (l ?? 0) && !c.Small) l = c.Load; }
            hard = w.HasValue ? w > (hard ? 90 : 110) : l > (hard ? 60 : 80);
            if (fullScreen || hard) until = ms + 20000; return ms < until;
        }
    }

    // After each dropout the flames send a little less, on the desktop and under heavy work apart, and after every 30 good minutes a little more again.
    // So the app finds by itself what this cable and port can carry. Kept in limits.txt, so a restart does not forget it.
    sealed class Limits
    {
        readonly string file; readonly int[] cut = new int[2]; readonly long[] good = new long[2];
        public Limits(string file)
        {
            this.file = file; if (file == null) return;
            try { var p = File.ReadAllText(file).Split(' '); for (int i = 0; i < 2; i++) { int v; if (int.TryParse(p[i].Trim(), out v)) cut[i] = Math.Max(0, Math.Min(90, v)); } } catch (Exception) { }
        }
        // Never below 30%: on 28 December 2026 the panel also failed twice in 18 minutes with the flames standing still, so stopping them does not cure it.
        public int Of(int mode, int wanted) { return Math.Max(Math.Min(wanted, 30), wanted - cut[mode]); }
        public void Drop(int mode, int wanted) { good[mode] = 0; cut[mode] = Math.Min(Math.Max(0, wanted - 30), cut[mode] + 15); Save(); }
        public bool Good(int mode, long ms) { if (cut[mode] == 0) return false; good[mode] += ms; if (good[mode] < 1800000) return false; good[mode] = 0; cut[mode] = Math.Max(0, cut[mode] - 5); Save(); return true; }
        public static bool Aside;      // written on another thread, so the picture never waits for the drive
        void Save() { if (file == null) return; string text = cut[0] + " " + cut[1]; if (Aside) ThreadPool.QueueUserWorkItem(delegate { Write(text); }); else Write(text); }
        void Write(string text) { lock (cut) try { Stamina.Write(file, text, System.Text.Encoding.ASCII); } catch (Exception) { } }
    }

    // Spare copies of the flames and the settings, taken after ten minutes without trouble, and put back when a file is missing or damaged.
    static class Spare
    {
        static bool Whole(string ini) { try { foreach (var l in File.ReadAllLines(ini)) if (l.TrimStart().StartsWith("allow_real_panel=")) return true; } catch (Exception) { } return false; }
        public static bool Settings(string home)
        {
            string ini = Path.Combine(home, "settings.ini"), spare = Path.Combine(home, "spare", "settings.ini"); if (Whole(ini) || !Whole(spare)) return false;
            try { if (File.Exists(ini)) File.Copy(ini, Path.Combine(home, "settings.damaged.ini"), true); File.Copy(spare, ini, true); return true; } catch (Exception) { return false; }
        }
        public static FireLoop Flames(string home)
        {
            string spare = Path.Combine(home, "spare", "fire.loop"); FireLoop f = null; try { f = FireLoop.Load(spare); } catch (Exception) { } if (f == null) return null;
            try { File.Copy(spare, Path.Combine(home, "fire.loop"), true); } catch (Exception) { } return f;
        }
        public static void Keep(string home)
        {
            try
            {
                string to = Path.Combine(home, "spare"); Directory.CreateDirectory(to);
                foreach (var n in new[] { "settings.ini", "fire.loop" })
                {
                    var a = new FileInfo(Path.Combine(home, n)); var b = new FileInfo(Path.Combine(to, n)); if (!a.Exists || (b.Exists && a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc)) continue;
                    if (n == "settings.ini" ? !Whole(a.FullName) : FireLoop.Load(a.FullName) == null) continue;
                    string part = b.FullName + ".new"; File.Copy(a.FullName, part, true); if (b.Exists) File.Replace(part, b.FullName, null); else File.Move(part, b.FullName);
                }
            }
            catch (Exception) { }
        }
    }

    // On 28 December 2026 the panel hung for good about a second after a page was picked, with the graphics card at 99%.
    // Every press used to start a new picture at once. Now a page is drawn only when no other press came for 300 ms, so flipping through sends one picture.
    sealed class Picks
    {
        int waiting = -1; long since;
        public int Now(int picked, long ms)
        {
            if (picked >= 0) { waiting = picked; since = ms; }
            if (waiting < 0 || ms - since < 300) return -1;
            int page = waiting; waiting = -1; return page;
        }
    }

    // Uses a pretend clock, so hours of retries run in a moment.
    static class Tests
    {
        static int failed; static bool Split; public static void To(string folder) { PicturesTo = folder; }
        // The self-test in parts that can run side by side: "looks", "cards" and "rest" together are the whole test.
        public static int Part(string p) { if (p == "rest") { Split = true; return Run(); } if (p == "looks") Looks(); else if (p == "cards") Cards(); else if (p == "backs") Backs(); else if (p == "others") Others(); else if (p == "pcs") Pcs(); else if (p == "audit") AuditTests.Run(Check); else { Console.WriteLine("no such part"); return 2; } Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED"); return failed == 0 ? 0 : 1; }
        static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) failed++; }
        static bool Same(ushort[] a, ushort[] b) { for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false; return true; }

        sealed class Rig
        {
            public long T; public SimPanel Sim = new SimPanel(); public Sender S; public List<string> Notes = new List<string>(); public ushort[] Frame;
            public readonly Random Rnd = new Random(7);
            public Rig()
            {
                Frame = new ushort[Proto.W * Proto.H];
                for (int i = 0; i < Frame.Length; i++) Frame[i] = (ushort)Rnd.Next(65536);
                S = new Sender(Sim, 100, delegate { return T; }, delegate (int ms) { T += ms; }, Notes.Add);
            }
            public bool Tick(int ms) { for (int i = 0; i < 40; i++) Frame[Rnd.Next(Frame.Length)] = (ushort)Rnd.Next(65536); bool ok = S.Step(Frame); T += ms; return ok; }
            public bool Until(int ms, int limit) { long end = T + limit; while (T < end) if (Tick(ms)) return true; return false; }
        }

        sealed class FakeReader : IReader
        {
            public static int Made, Closed; public static volatile string Mode = "ok"; public static readonly ManualResetEvent Let = new ManualResetEvent(false);
            public FakeReader() { Interlocked.Increment(ref Made); }
            public Reading Read()
            {
                if (Mode == "throw") { Mode = "ok"; throw new InvalidOperationException("test"); }
                if (Mode == "block") { Mode = "ok"; Let.WaitOne(); }
                return new Reading { CpuLoad = 5 };
            }
            public void Dispose() { Interlocked.Increment(ref Closed); }
        }
        static bool Soon(Func<bool> f) { for (int i = 0; i < 150; i++) { if (f()) return true; Thread.Sleep(20); } return false; }
        static void Feed()
        {
            using (var f = new SensorFeed(delegate { return new FakeReader(); }, 20, 400))
            {
                bool a = Soon(delegate { return f.Latest.CpuLoad == 5; }); FakeReader.Mode = "throw";
                bool b = Soon(delegate { return f.Restarts == 1 && FakeReader.Made == 2 && FakeReader.Closed == 1 && f.Latest.CpuLoad == 5; });
                Check(a && b, "a failed sensor reading starts the sensors again");
                FakeReader.Mode = "block"; bool c = Soon(delegate { return f.Latest.CpuLoad == null; }), d = Soon(delegate { return f.Latest.CpuLoad == 5 && f.Replaced == 1; });
                FakeReader.Let.Set(); bool e = Soon(delegate { return FakeReader.Closed == 2; }); Thread.Sleep(100);
                Check(c && d && e && FakeReader.Made == 3 && f.Replaced == 1, "a stuck sensor shows -- , is replaced, and leaves no extra worker");
            }
            Check(Soon(delegate { return FakeReader.Closed == 3; }), "sensors close when the app stops");
        }

        static Reading Wide(bool more)
        {
            var r = Reading.Demo(); r.Time = new DateTime(2026, 9, 30, 22, 58, 0); r.CpuTemp = r.CpuHot = r.GpuTemp = 108; r.CpuVolts = 1.488; r.Fps = more ? (double?)null : 1288; r.Hz = 540; r.PcLag = more ? (double?)null : 888; r.Ping = 999; r.ToGame = more; r.CpuLoad = r.CpuBusiest = r.GpuLoad = r.GpuFan = r.GpuMemLoad = r.OutsideF = 100; r.Sky = "Sprinkling"; r.CpuFan = more ? (double?)null : 8888; r.CpuGhz = 5.29; r.CpuPeakGhz = 5.29; r.CpuWatts = 253;
            r.CpuName = more ? "AMD Ryzen Threadripper PRO 7995WX" : "Intel Xeon w9-3595X Extreme Workstation Engineering Sample"; r.BoardName = "Gigabyte Z790 AORUS ELITE AX ICE Limited Edition rev. 1.0"; r.RamName = "G.Skill F5-6000J3040G32GX2-TZ5NR, 2 x 32 GB DDR5-6000 + Kingston KF560C40-16, 2 x 16 GB DDR5-6000"; foreach (var d in r.Drives) d.Name = "Samsung MZVL22T0HBLB-00B00 with a very long name 2TB"; r.DiskNames = new[] { r.Drives[0].Name, "WDC WD80EFZZ-68BTXN0", "Corsair MP700 PRO XT Heatsink 4TB" }; r.ScreenNames = new[] { "Dell AW2518H", "LG ULTRAGEAR+ 45GX950A-B OLED" }; r.Cards = Card.Pretend(more ? 8 : 4); foreach (var c in r.Cards) { c.Temp = 108; c.Load = c.Fan = 100; c.Watts = 1288; c.VramUsed = 127.9; c.VramTotal = 128; c.Mhz = 3888; }
            r.GpuWatts = 599; r.GpuLimitWatts = 650; r.GpuMhz = 3888; r.GpuMemMhz = 12000; r.VramUsed = 31.9; r.VramTotal = 32; r.RamUsed = 188.8; r.RamTotal = 512; r.CommitUsed = 188.8; r.CommitLimit = 640.8; r.Threads = 88888; r.Processes = 1288;
            r.Down = more ? 1224.8 : 99.9; r.Up = 999.8; r.DownTotal = 999.9; r.UpTotal = 88888.8; r.Uptime = TimeSpan.FromHours(more ? 23.98 : 23845.98); if (more) r.CpuTemp = null;
            foreach (var d in r.Drives) { d.FreeGb = 19999; d.Temp = 108; d.UsedPct = 100; d.ReadMb = 14888; d.WriteMb = 12888; } return r;
        }

        // The shared block: good, half written, old, damaged and missing.
        static void LowFrames()
        {
            const long now = 500000000L;
            Func<int, long[]> steady = count => { var a = new long[count]; for (int i = 0; i < count; i++) a[i] = now - (count - 1 - i) * 100000L; return a; };
            Check(FrameRates.Low(steady(100), now, 0) == 100 && FrameRates.Low(steady(1000), now, 0) == 100, "1% low: a steady game stays at 100 FPS");
            var uneven = steady(200); for (int i = 0; i < 100; i++) uneven[i] -= 300000; for (int i = 0; i < 50; i++) uneven[i] -= 500000;
            Check(FrameRates.Low(uneven, now, 0) == 20, "1% low: the two slowest frames take 40 and 60 ms, giving 20 FPS");
            Check(FrameRates.Low(steady(99), now, 0) == null && FrameRates.Low(null, now, 0) == null && FrameRates.Low(steady(200), now, now - 9800000) == null && FrameRates.Low(steady(200), now + 31000000, 0) == null, "1% low: too few frames, a new game or an old last frame gives --");
            var all = new Dictionary<uint, Dictionary<long, Queue<long>>>(); var surfaces = new Dictionary<long, Queue<long>>(); all[7] = surfaces;
            var history = steady(1001); for (int i = 0; i < 400; i++) history[i] -= 10000000;
            surfaces[1] = new Queue<long>(history); var other = new Queue<long>(); for (int i = 0; i <= 50; i++) other.Enqueue(now - (50 - i) * 200000L); surfaces[2] = other;
            var mixed = steady(300); for (int i = 10; i < 290; i += 20) { long swap = mixed[i]; mixed[i] = mixed[i + 1]; mixed[i + 1] = swap; } mixed[150] = mixed[149];
            var odd = FrameRates.Low(mixed, now, 0); Check(odd.HasValue && odd > 45 && odd <= 100, "1% low: frames out of order or reported twice do not switch the number off");
            Check(FrameRates.Low(steady(300), now + 16000000, 0) == 100 && FrameRates.Low(steady(300), now - 200000, 0) == 100, "1% low: a batch of frames that comes late does not switch the number off");
            var kept = new FrameRates.Keeper(); long s0 = kept.Since(5, now); bool first = kept.Keep(5, now, 80) == 80; kept.Since(0, now + 10000000); long s1 = kept.Since(5, now + 20000000);
            Check(first && s1 == s0 && kept.Keep(0, now + 10000000, null) == null && kept.Keep(5, now + 30000000, null) == 80 && kept.Keep(5, now + 60000000, null) == null && kept.Since(6, now + 30000000) > s0 && kept.Keep(6, now + 30000000, null) == null, "1% low: a short gap keeps the last real value for five seconds, another game starts fresh");
            long[] winner; var rate = FrameRates.Fastest(all, 7, now, out winner); var firstLow = FrameRates.Low(winner, now, 0);
            var expired = steady(1001); expired[0] -= 2000000;
            Check(rate == 100 && firstLow < 100 && FrameRates.Low(expired, now, 0) == 100 && FrameRates.Fastest(all, 0, now, out winner) == null && winner == null && FrameRates.Fastest(all, 7, now + 31000000, out winner) == null, "1% low: one surface, ten seconds, unchanged one-second FPS and no desktop reading");
            var got = new Reading(); SharedSensors.Apply("fpslow|Frames|Game|82.5\nfps|Frames|Game|144.0\n", got, ""); bool ok = got.FpsLow == 82.5;
            SharedSensors.Apply("fps|Frames|Game|144.0\nfpslow|Frames|Game|NaN\nfpslow|Frames|Game|5000\n", got, ""); var alone = new Reading { Hz = 144 }; SharedSensors.Apply("fpslow|Frames|Game|90\n", alone, "");
            Check(ok && !got.FpsLow.HasValue && Stats.Find("fpslow").Value(alone, null, new Look()) == "--", "1% low: a damaged or unpaired value never takes the place of a game");
        }

        static void Sky()
        {
            var at = new DateTime(2026, 12, 28, 5, 30, 0, DateTimeKind.Utc); Func<string, string, string, string> model = (f, c, g) => "{\"current_units\":{\"temperature_2m\":\"F\"},\"current\":{\"time\":\"x\",\"temperature_2m\":" + f + ",\"weather_code\":" + c + ",\"is_day\":1,\"wind_speed_10m\":8.1,\"wind_gusts_10m\":" + g + "}}";
            Func<string, string, string> seen = (time, words) => "{ \"timestamp\": \"" + time + "\", \"textDescription\": \"" + words + "\" }"; string bad = "";
            Action<Weather.Now, string> want = (n, word) => { if ((n == null ? null : n.Word) != word) bad += " wanted " + word + " got " + (n == null ? "nothing" : n.Word); };
            want(Weather.Read(model("44.0", "3", "9"), seen("2026-12-28T04:55:00+00:00", "Clear"), at), "Sunny"); want(Weather.Read(model("44.0", "3", "9"), seen("2026-12-28T01:55:00+00:00", "Clear"), at), "Cloudy");
            want(Weather.Read(model("44.0", "63", "9"), null, at), "Raining"); want(Weather.Read(model("44.0", "0", "9"), seen("2026-12-28T05:15:00+00:00", "Light Rain and Fog/Mist"), at), "Sprinkling"); want(Weather.Read(model("44.0", "0", "9"), seen("2026-12-28T05:15:00+00:00", "Thunderstorms and Small Hail"), at), "Hailing");
            want(Weather.Read(model("44.0", "1", "35"), seen("2026-12-28T05:15:00+00:00", ""), at), "Windy"); want(Weather.Read("<html>busy</html>", null, at), null); want(Weather.Read(model("null", "1", "3"), null, at), null); want(Weather.Read(null, seen("2026-12-28T05:15:00+00:00", "Clear"), at), null);
            string hourly = "\"hourly\":{\"time\":[\"2026-12-28T05:00\",\"2026-12-28T06:00\",\"2026-12-28T07:00\",\"2026-12-28T08:00\",\"2026-12-28T09:00\"],\"temperature_2m\":[44,45,48,50,53],\"precipitation_probability\":[99,12,78,21,90]}";
            Func<string, Weather.Now> forecast = h => { string m = model("44", "3", "9"); return Weather.Read(m.Substring(0, m.Length - 1) + "," + h + "}", null, at); };
            var reading = new Reading(); var units = new Look(); var good = forecast(hourly); good.Hours(at, reading);
            bool goodHours = reading.NextF == 50 && reading.RainChance == 78 && Stats.Find("wxnext").Value(reading, null, units) == "50\u00B0F" && Stats.Find("wxrain").Value(reading, null, units) == "78%";
            units.Put("weather_celsius", true); Check(goodHours && Stats.Find("wxnext").Value(reading, null, units) == "10\u00B0C", "weather hours: the third temperature, highest rain chance and both weather units");
            Weather.Read(model("44", "3", "9"), null, at).Hours(at, reading); bool missing = !reading.NextF.HasValue && !reading.RainChance.HasValue;
            forecast(hourly.Replace("48,50,53", "48,null,53").Replace("12,78,21", "12,null,21")).Hours(at, reading);
            Check(missing && Stats.Find("wxnext").Value(reading, null, units) == "--" && Stats.Find("wxrain").Value(reading, null, units) == "--", "weather hours: missing arrays or a missing hour give --");
            forecast(hourly.Replace("48,50,53", "48,999,53").Replace("12,78,21", "12,101,21")).Hours(at, reading); bool damaged = !reading.NextF.HasValue && !reading.RainChance.HasValue;
            forecast(hourly.Replace("T07:00", "T07:30")).Hours(at, reading); damaged &= !reading.NextF.HasValue && !reading.RainChance.HasValue;
            forecast(hourly.Replace("44,45,48,50,53", "44,45").Replace("12,78,21", "12,-1,21")).Hours(at, reading);
            Check(damaged && !reading.NextF.HasValue && !reading.RainChance.HasValue, "weather hours: shifted times, damaged arrays and impossible values are refused");
            good.Hours(at.AddMinutes(10), reading); bool expiredHours = !reading.NextF.HasValue && !reading.RainChance.HasValue;
            var nearHour = at.AddMinutes(29); string nearModel = model("44", "3", "9"); var rollover = Weather.Read(nearModel.Substring(0, nearModel.Length - 1) + "," + hourly + "}", null, nearHour); rollover.Hours(nearHour.AddMinutes(2), reading);
            Check(expiredHours && reading.NextF == 53 && reading.RainChance == 90, "weather hours: the window moves on the hour and an expired forecast is cleared");
            var cold = Weather.Read(model("-6.4", "75", "3"), null, at); if (cold == null || cold.F != -6.4 || cold.Word != "Snowing") bad += " cold"; Check(bad == "", "weather: recent airport reports win, old or damaged answers are refused" + bad);
        }

        static void Block()
        {
            Check(Gap.Now(5000, 5000) && Gap.Now(5992, 5000) && Gap.Now(8004, 5000) && !Gap.Now(5500, 5000) && !Gap.Now(5980, 5000) && !Gap.Now(6010, 5000) && !Gap.Now(5000, 0) && !Gap.Now(16000, 5000), "the gap covers only the moment another program talks to the panel, and ends when the beat is lost");
            Sky(); LowFrames();
            var f = new Reading(); SharedSensors.Apply("fps|Frames|Game|143.6\n", f, ""); var f2 = new Reading(); SharedSensors.Apply("fps|Frames|Game|99999\n", f2, "");
            using (var d = new Delay("")) { Thread.Sleep(50); foreach (var ms in new double?[] { 20, 300, 22, null, 21, 23 }) d.Take(ms); bool steady = d.Latest == 22; d.Take(null); d.Take(null); d.Take(null); Check(steady && d.Latest == null && f.Fps == 143.6 && f2.Fps == null, "frame rate and delay: spikes are smoothed, lost and impossible values show --"); }
            Func<int, int, int, uint, uint, byte[][]> screen = (x, y, kind, num, den) => { var p = new byte[72]; var m = new byte[64]; BitConverter.GetBytes(kind).CopyTo(m, 0); BitConverter.GetBytes(x).CopyTo(m, 28); BitConverter.GetBytes(y).CopyTo(m, 32); BitConverter.GetBytes(num).CopyTo(p, 48); BitConverter.GetBytes(den).CopyTo(p, 52); return new[] { p, m }; };
            var side = screen(1920, 0, 1, 60, 1); var main = screen(0, 0, 1, 143981, 1000); main[0][12] = 1; var both = new byte[144]; side[0].CopyTo(both, 0); main[0].CopyTo(both, 72); var places = new byte[128]; side[1].CopyTo(places, 0); main[1].CopyTo(places, 64); var none0 = screen(0, 0, 1, 60, 0); var far = screen(0, 0, 1, 60, 1); far[0][12] = 9;
            var gap = new Bridge(); var t0 = new DateTime(2026, 12, 28, 12, 0, 0); var g1 = new Reading { CpuTemp = 50, Up = 3 }; gap.Fill(g1, t0); var g2 = new Reading { Up = 4 }; gap.Fill(g2, t0.AddSeconds(20)); var g3 = new Reading(); gap.Fill(g3, t0.AddSeconds(21)); Check(g1.GpuTemp == null && g2.CpuTemp == 50 && g2.Up == 4 && g3.CpuTemp == null && g3.Up == 4, "a short gap in a reading is bridged for 20 seconds, never longer");
            var stat = Stats.Find("fps"); Check(Monitor1.Pick(both, 2, places, 2) == 143.981 && Monitor1.Pick(none0[0], 1, none0[1], 1) == null && Monitor1.Pick(far[0], 1, far[1], 1) == null && stat.Value(new Reading { Hz = 143.981 }, null, null) == "144" && stat.Value(new Reading { Hz = 144, Fps = 87 }, null, null) == "87" && stat.Value(new Reading(), null, null) == "--", "the main monitor's refresh rate shows on the desktop, FPS in a game");
            Places_(); OtherPcs();
            using (var d = new Delay(""))
            {
                Thread.Sleep(50); d.Take(5); bool ok = d.GameDelay == null && d.GameTurn() == 0; d.Game = 0x01020304; ok &= d.GameDelay == null && d.Latest == 5 && d.GameTurn() == 0x01020304; d.TakeGame(0x01020304, 40); ok &= d.GameDelay == 40; d.TakeGame(0x09090909, 1); ok &= d.GameDelay == 40;
                for (int i = 0; i < 3; i++) d.TakeGame(0x01020304, null); ok &= d.GameDelay == null && d.Latest == 5; int quiet = 0; while (d.GameTurn() == 0 && quiet < 99) quiet++; ok &= quiet >= 29 && quiet <= 30; d.TakeGame(0x01020304, null); ok &= d.GameTurn() == 0; d.Game = 0x05060708; ok &= d.GameTurn() == 0x05060708; d.TakeGame(0x05060708, 70); d.Game = 0; ok &= d.GameDelay == null && d.Latest == 5;
                var s = new Reading(); SharedSensors.Apply("net|Server|Game|16909060\n", s, ""); var s2 = new Reading(); SharedSensors.Apply("net|Server|Game|5\nnet|Server|Game|4294967295\nnet|Server|Game|x\n", s2, ""); ok &= s.GameServer == 0x01020304 && s2.GameServer == 0 && Delay.Address(0x01020304).ToString() == "1.2.3.4";
                Check(ok, "ping in games: the game server counts when it answers, otherwise the ordinary delay stays, never --");
            }
            string name = @"Local\FirePanelSensorsTest" + Process.GetCurrentProcess().Id, text = "cpu|Temperature|CPU Package|58.4\ncpu|Temperature|Core Max|63\ncpu|Voltage|CPU Core|1.21\nboard|Fan|Fan #2|1180\nboard|Fan|Fan #1|700\nboard|Temperature|CPU Package|11\nrubbish\ncpu|Temperature|CPU Core #1 Distance to TjMax|42\n";
            bool none = SharedSensors.Read(name) == null; var b = System.Text.Encoding.UTF8.GetBytes(text);
            using (var m = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(name, 8192)) using (var v = m.CreateViewAccessor())
            {
                Action<int, long, int> put = delegate (int seq, long age, int len) { v.Write(0, 0x31535046); v.Write(4, seq); v.Write(8, (long)Ticks() - age); v.Write(16, len); v.WriteArray(20, b, 0, b.Length); };
                put(2, 500, b.Length); string good = SharedSensors.Read(name); put(3, 500, b.Length); bool torn = SharedSensors.Read(name) == null; put(4, 9000, b.Length); bool old = SharedSensors.Read(name) == null; put(6, 500, 99999); bool wild = SharedSensors.Read(name) == null;
                var r = new Reading(); if (good != null) SharedSensors.Apply(good, r, "Fan #2"); var q = new Reading(); SharedSensors.Apply("cpu|Temperature|CPU Package|0\ncpu|Temperature|CPU Package|255\nboard|Fan|Fan #1|900\n", q, "");
                var amd = new Reading(); SharedSensors.Apply("cpu|Temperature|Core (Tctl/Tdie)|61.5\ncpu|Temperature|CCD1 (Tdie)|59\ncpu|Temperature|CCDs Max (Tdie)|60\ncpu|Voltage|Core (SVI2 TFN)|1.3\ncpu|Power|Package|88\n", amd, ""); Check(amd.CpuTemp == 61.5 && amd.CpuHot == 60 && amd.CpuVolts == 1.3 && amd.CpuWatts == 88, "an AMD processor: temperature, hottest part, voltage and power land in the right place");
                Check(none && good == text && torn && old && wild, "shared sensor block: missing, half written, old and damaged are all refused");
                Check(r.CpuTemp == 58.4 && r.CpuHot == 63 && r.CpuVolts == 1.21 && r.CpuFan == 1180 && q.CpuTemp == null && q.CpuFan == null, "sensor numbers land in the right place, impossible ones stay --");
            }
        }
        [DllImport("kernel32.dll", EntryPoint = "GetTickCount64")] static extern ulong Ticks();

        // The quick flame updates: they reach the ideal picture, leave everything else alone, and stop at once when asked.
        static void Flames()
        {
            var r = new Rig(); r.S.Step(r.Frame); var mask = new bool[r.Frame.Length]; for (int i = 0; i < mask.Length; i++) mask[i] = i % Proto.W < 62;
            var old = (ushort[])r.Sim.Screen.Clone(); for (int i = 0; i < r.Frame.Length; i++) r.Frame[i] = (ushort)r.Rnd.Next(65536);
            r.S.Halt = true; long w = r.S.Writes; r.S.Moves(r.Frame, mask, 0, 62, 1000); bool halted = r.S.Writes == w && Same(old, r.Sim.Screen); r.S.Halt = false;
            r.S.Moves(r.Frame, mask, 0, 62, 0); bool budget = r.S.Writes == w; for (int n = 0; n < 12; n++) { r.T += 50; r.S.Moves(r.Frame, mask, 0, 62, 1000); }
            int far = 0, outside = 0;
            for (int i = 0; i < old.Length; i++)
            {
                if (!mask[i]) { if (r.Sim.Screen[i] != old[i]) outside++; continue; }
                int a = r.Sim.Screen[i], b = r.Frame[i]; if (2 * Math.Abs((a >> 11) - (b >> 11)) + Math.Abs(((a >> 5) & 63) - ((b >> 5) & 63)) + Math.Abs((a & 31) - (b & 31)) >= 8) far++;
            }
            Check(halted && budget, "flame updates stop at once when asked, and keep to their time"); Check(far == 0 && outside == 0 && r.Sim.BadCommands == 0, "flame updates reach the right picture and touch nothing else");
        }

        static void Repairs()
        {
            string home = Path.Combine(Path.GetTempPath(), "FirePanelTest" + Process.GetCurrentProcess().Id), ini = Path.Combine(home, "settings.ini"), loop = Path.Combine(home, "fire.loop"), lim = Path.Combine(home, "limits.txt"); Directory.CreateDirectory(home);
            try
            {
                var l = new Limits(lim); bool ok = l.Of(0, 80) == 80 && l.Of(1, 0) == 0; l.Drop(1, 45); ok &= l.Of(0, 80) == 80 && l.Of(1, 45) == 30; l.Drop(1, 45); ok &= l.Of(1, 45) == 30 && l.Of(1, 0) == 0;
                l = new Limits(lim); ok &= l.Of(1, 45) == 30 && !l.Good(1, 1799999) && l.Good(1, 1) && l.Of(1, 45) == 35; for (int i = 0; i < 5; i++) l.Good(1, 1800000); ok &= l.Of(1, 45) == 45; File.WriteAllText(lim, "nonsense"); ok &= new Limits(lim).Of(0, 80) == 80;
                Check(ok, "after a dropout less is sent, after good half hours more again, also over a restart");
                using (var o = new BinaryWriter(File.Create(loop))) { o.Write(FireLoop.Magic); o.Write(FireLoop.W); o.Write(FireLoop.H); o.Write(1); o.Write(10.0); o.Write(new byte[FireLoop.W * FireLoop.H]); }
                File.WriteAllText(ini, "allow_real_panel=true\r\nflame_speed=160\r\n"); ok = !Spare.Settings(home); Spare.Keep(home);
                File.WriteAllText(ini, ""); ok &= Spare.Settings(home) && File.ReadAllText(ini).Contains("flame_speed=160"); File.Delete(ini); ok &= Spare.Settings(home); File.WriteAllText(ini, "allow_real_panel=false"); ok &= !Spare.Settings(home);
                File.WriteAllText(loop, "damaged"); Spare.Keep(home); ok &= Spare.Flames(home) != null && FireLoop.Load(loop) != null; File.Delete(loop); ok &= Spare.Flames(home) != null && FireLoop.Load(loop) != null;
                Check(ok, "damaged or missing flames and settings are put back from the spare copy");
            }
            finally { try { Directory.Delete(home, true); } catch (Exception) { } }
        }

        static void Presses()
        {
            var k = new Picks(); bool ok = k.Now(-1, 0) == -1 && k.Now(1, 1000) == -1 && k.Now(2, 1150) == -1 && k.Now(3, 1300) == -1 && k.Now(-1, 1599) == -1 && k.Now(-1, 1600) == 3 && k.Now(-1, 5000) == -1 && k.Now(0, 6000) == -1 && k.Now(-1, 6300) == 0;
            Check(ok, "quick presses on the remote draw only the page where they stop");
        }

        // A panel that reads whole packets: a write of 6 bytes is a command, 16 the orientation, and everything counts as pixels while a block is unfinished.
        sealed class ShutPanel : ILink { public int Code; public void Open() { throw new IOException("refused", Code); } public void Close() { } public void Write(byte[] d) { } }
        sealed class PacketPanel : ILink
        {
            public int Need, Cut = -1, Writes, Wrong; bool open;
            public void Open() { open = true; } public void Close() { open = false; }
            public void Write(byte[] d)
            {
                if (!open) throw new InvalidOperationException(); bool cut = Writes++ == Cut; int n = cut ? Math.Min(64, d.Length / 2) : d.Length;
                for (int at = 0; at < n; at += 64)
                {
                    int len = Math.Min(64, n - at); if (Need > 0) { Need = Math.Max(0, Need - len); continue; }
                    byte c = len > 5 ? d[at + 5] : (byte)0; if (len == 6 && c == Proto.CmdBitmap) { int x = (d[0] << 2) | (d[1] >> 6), y = ((d[1] & 63) << 4) | (d[2] >> 4), ex = ((d[2] & 15) << 6) | (d[3] >> 2), ey = ((d[3] & 3) << 8) | d[4]; Need = (ex - x + 1) * (ey - y + 1) * 2; }
                    else if (len > 16 && c != 0) Wrong++;          // pixels taken for a command
                }
                if (cut) throw new IOException("cut", unchecked((int)0x8007001F));
            }
        }
        static void Refill()
        {
            var pic = new ushort[Proto.W * Proto.H]; for (int i = 0; i < pic.Length; i++) pic[i] = 0xC5C5; int wrong = 0, back = 0;
            foreach (int cut in new[] { 4, 14, 151, 302 }) { long ms = 0; var link = new PacketPanel { Cut = cut }; var s = new Sender(link, 100, delegate { return ms; }, delegate (int n) { ms += n; }, delegate { }); for (int i = 0; i < 4000 && s.Recoveries == 0; i++) { s.Step(pic); ms += 50; } wrong += link.Wrong; if (s.Recoveries == 1 && link.Need == 0) back++; }
            Check(wrong == 0 && back == 4, "after a cut-off block no pixels are ever taken for commands (" + wrong + " wrong, " + back + " of 4 back)");
        }

        // Other people's PCs: parts that are missing, changed or crash, reports without anything personal, and updates that can go back.
        static void Others()
        {
            TeamChecks.States(Check);
            string home = Path.Combine(Path.GetTempPath(), "firepanel-care-" + Guid.NewGuid().ToString("N").Substring(0, 8)), bad = ""; Directory.CreateDirectory(home); var say = new List<string>(); long now = 0; var clock = Pc.Clock; var time = Guard.Now; var at = new DateTime(2027, 1, 5, 12, 0, 0, DateTimeKind.Utc);
            try
            {
                // ---- a reading this PC does not have
                Pc.Clock = () => now; Func<Reading> plain = delegate { var r = new Reading { Time = DateTime.Now, CpuLoad = 12, CpuGhz = 3.1, CpuPeakGhz = 4.2, CpuBusiest = 40, Processes = 210, Uptime = TimeSpan.FromHours(3), RamUsed = 8, RamTotal = 16, Down = 0.1, Up = 0.1, DownTotal = 1, UpTotal = 1, CpuName = "AMD Ryzen 7 7840U" }; r.Cards.Add(new Card { Name = "AMD Radeon 780M", Id = "780M", Small = true, Load = 5, VramUsed = 0.6, VramTotal = 4 }); r.Cards[0].To(r); r.Drives.Add(new Drive { Letter = "C", FreeGb = 200, UsedPct = 60, ReadMb = 0, WriteMb = 0 }); return r; };
                var look = new Look(); Func<Reading, string, string[]> box = (r, b) => { var o = new List<string>(); for (int i = b.Length > 3 || b == "ram" || b == "net" ? 1 : 0; i < 5; i++) { string k = "slot." + b + i; if (!Look.HasSlot(k)) continue; var used = new List<string>(); for (int j = 0; j < 5; j++) if (j != i && Look.HasSlot("slot." + b + j)) used.Add(look["slot." + b + j]); o.Add(Pc.Instead(look[k], r, r.Drives[0], look, used)); } return o.ToArray(); };
                Pc.Start(home, true, say.Add); var lap = plain(); Pc.Take(lap); if (string.Join(" ", box(lap, "cpu")) != "cpufan cpuload cpughz cpuwatts cpubusy") bad += " changed too early"; now = 30000; Pc.Take(lap); foreach (string b in "cpu gpu ram net disk".Split((char)32)) { var ids = box(lap, b); foreach (string id in ids) if (Stats.Find(id).Value(lap, lap.Drives[0], look).StartsWith("--") && !(b == "gpu")) bad += " " + b + " still has no " + id; }
                var gone = plain(); gone.CpuLoad = null; if (Pc.Instead("cpuload", gone, null, look, new string[0]) != "cpuload") bad += " a short gap was taken for a missing part"; now = 700000; if (Pc.Instead("cpuload", gone, null, look, new string[0]) == "cpuload") bad += " a long gap was not filled"; Check(bad == "", "a laptop without fan, power and drive temperature gets other real numbers instead of --" + bad); bad = "";
                // ---- first start, then another card
                now = 0; File.Delete(Path.Combine(home, Pc.FileName)); say.Clear(); Pc.Start(home, true, say.Add); Pc.Compare(new[] { "CPU A", "Board A", "RAM A", "Card A", "Disk A", "Screen A" }); if (Pc.Settled) bad += " judged before it knew the PC"; if (say.Count != 1 || !say[0].StartsWith("First start")) bad += " first"; if (Pc.Compare(new[] { "CPU A", "Board A", "", "Card A", "Disk A", "Screen A" }).Count != 0) bad += " an empty answer counted as a change"; var news = Pc.Compare(new[] { "CPU A", "Board A", "RAM A", "Card B", "Disk A", "Screen A" }); if (news.Count != 1 || news[0] != "Graphics: Card A -> Card B") bad += " change"; Check(bad == "", "the first start is noticed, and later a changed part" + bad); bad = ""; Pc.End();
                // ---- crashes
                Guard.Now = () => at; string start = Path.Combine(home, Guard.FileName); Action<string> begin = v => { Guard.Begin(home, v, say.Add); }; begin("1.0.0"); Guard.Good(); Guard.End(); begin("1.0.0"); if (Guard.Level != 0) bad += " good end counted";
                for (int i = 0; i < 2; i++) { try { Guard.Do("nvidia", delegate { throw new InvalidOperationException(); }); } catch (InvalidOperationException) { } } if (Guard.Skipped("nvidia")) bad += " an error that was handled counted"; begin("1.0.0"); Guard.Forget();
                File.WriteAllText(start, "version=1.0.0\r\nopen=1\r\ndoing=nvidia\r\n"); begin("1.0.0"); if (Guard.Skipped("nvidia")) bad += " skipped after one"; File.WriteAllText(start, File.ReadAllText(start).Replace("doing=", "doing=nvidia")); begin("1.0.0"); bool ran = false; if (!Guard.Skipped("nvidia") || Guard.Do("nvidia", delegate { ran = true; }) || ran || Guard.Level != 0) bad += " not skipped after two"; begin("1.0.1"); if (Guard.Skipped("nvidia")) bad += " a new version does not try again"; Check(bad == "", "a graphics driver that crashes twice is left out until the next version" + bad); bad = "";
                File.Delete(start); File.WriteAllText(Path.Combine(home, Look.FileName), "flames=1"); var levels = ""; for (int i = 0; i < 7; i++) { begin("2.0.0"); levels += Guard.Level; } if (levels != "0001233") bad += " steps " + levels; Guard.Good(); Guard.End(); begin("2.0.0"); if (Guard.Level != 3) bad += " the step that works was lost"; Guard.Good(); Guard.End(); File.SetLastWriteTimeUtc(Path.Combine(home, Look.FileName), at.AddDays(1)); if (!Guard.LookChanged) bad += " new look not seen"; begin("2.0.0"); if (Guard.Level != 0) bad += " new look not tried"; Guard.Good(); Guard.End();
                for (int i = 0; i < 5; i++) { begin("2.0.0"); Guard.Good(); at = at.AddMinutes(5); } if (Guard.Level == 0) bad += " slow crashes not seen"; File.Delete(start); for (int i = 0; i < 6; i++) { begin("2.0.0"); Guard.Good(); at = at.AddHours(9); } if (Guard.Level != 0) bad += " a power cut now and then counted"; Check(bad == "", "a display that keeps crashing goes on in simpler steps, and finds its way back" + bad); bad = ""; Guard.Forget();
                // ---- full load, blue screens, drivers that hang
                string bootNow = "7"; Guard.Boot = () => bootNow; File.Delete(start); for (int i = 0; i < 8; i++) { begin("3.0.0"); bootNow = (8 + i).ToString(); } if (Guard.Level != 0) bad += " blue screens counted as crashes"; int told = say.FindAll(x => x.Contains("restarted without warning")).Count; if (told != 7) bad += " told " + told; for (int i = 0; i < 4; i++) begin("3.0.0"); if (Guard.Level == 0) bad += " real crashes no longer seen"; Guard.Forget(); Guard.Boot = Stamina.BootId; if (Stamina.BootId() == "" || Stamina.BootId() != Stamina.BootId()) bad += " no boot number"; Check(bad == "", "a PC that keeps crashing from an overclock does not make Fire Panel simpler" + bad); bad = "";
                using (var hold = new ManualResetEvent(false)) { int asks = 0; bool hang = false; var ap = new Apart<string>("test", delegate { asks++; if (hang) hold.WaitOne(); return "n" + asks; }); if (ap.Get(2000) != "n1" || ap.Get(2000) != "n2") bad += " first"; hang = true; var w0 = Stopwatch.StartNew(); string kept = ap.Get(100); ap.Get(100); if (kept != "n2" || w0.ElapsedMilliseconds > 600) bad += " waited " + w0.ElapsedMilliseconds; if (ap.Stuck < 150 || asks != 3) bad += " stuck not seen"; hang = false; hold.Set(); Thread.Sleep(200); if (ap.Stuck != 0 || ap.Get(2000) != "n4") bad += " not back"; if (!ap.End()) bad += " did not end"; } Check(bad == "", "a driver that hangs only holds up its own numbers, and comes back by itself" + bad); bad = "";
                string safe = Path.Combine(home, "safe.txt"); Stamina.Write(safe, "one", new System.Text.UTF8Encoding(false)); Stamina.Write(safe, "two", new System.Text.UTF8Encoding(false)); if (File.ReadAllText(safe) != "two" || File.Exists(safe + ".part") || new FileInfo(safe).Length != 3) bad += " file"; Stamina.On(ProcessPriorityClass.BelowNormal, 20); if (Stamina.KeptMb != 20) bad += " memory kept " + Stamina.KeptMb; Check(bad == "", "settings go right down to the drive, and Windows leaves Fire Panel its memory" + bad); bad = "";
                // ---- the checkup
                Func<Facts, string> judge = f => string.Join(",", Checkup.Judge(f).ConvertAll(p => p.Kind).ToArray()); Func<Facts> ok = () => new Facts { Run = 200000, Connected = true, Load = true, CpuTemp = true, Cards = 1, Installed = true, Driver = true, Answers = true }; Facts x1; if (judge(ok()) != "") bad += " healthy"; x1 = ok(); x1.Connected = false; x1.Away = 30000; x1.Plugged = 2; if (judge(x1) != "") bad += " too early"; x1.Away = 90000; if (judge(x1) != "screen-none") bad += " none"; x1.WallOn = true; if (judge(x1) != "") bad += " monitor"; x1.Plugged = 0; if (judge(x1) != "screen-stuck") bad += " stuck"; x1.OtherApp = true; if (judge(x1) != "screen-other") bad += " other"; x1 = ok(); x1.CpuTemp = false; x1.Cards = 0; if (judge(x1) != "cpu-temp,no-card") bad += " readings"; x1.Declined = true; if (judge(x1) != "no-card") bad += " left out on purpose"; x1.Declined = false; x1.Run = 60000; if (judge(x1) != "") bad += " readings too early";
                File.Delete(Path.Combine(home, Problems.FileName)); x1 = ok(); x1.Cards = 0; Checkup.Now(home, x1, say.Add); Checkup.Now(home, x1, say.Add); var all = Problems.All(home); if (all.Count != 1 || all[0].Times != 1 || all[0].Over) bad += " noted " + all.Count; Checkup.Now(home, ok(), say.Add); if (!Problems.All(home)[0].Over) bad += " not solved"; Checkup.Now(home, x1, say.Add); if (Problems.All(home)[0].Times != 2 || Problems.All(home)[0].Over) bad += " not back"; File.Delete(Path.Combine(home, Problems.FileName)); x1 = ok(); x1.Connected = false; x1.Away = 90000; x1.Plugged = 0; Checkup.Now(home, x1, say.Add); x1 = ok(); x1.Connected = false; x1.WallOn = x1.Rests = x1.WallOnly = true; x1.Plugged = 2; Checkup.Now(home, x1, say.Add); if (Problems.All(home).Count != 1 || Problems.All(home)[0].Over) bad += " the window said the USB screen is fine"; File.WriteAllText(Path.Combine(home, Problems.FileName), "rubbish\t\t\n\0"); if (Problems.All(home).Count != 0) bad += " damaged file"; Check(bad == "", "problems are noted once in plain words, and crossed off when they are gone" + bad); bad = "";
                // ---- the report
                File.WriteAllText(Path.Combine(home, Places.FileName), "47.12,-121.34|Smallville, Kansas"); string log = "C:\\Users\\" + Environment.UserName + "\\Documents x " + Environment.MachineName + " mail a.b@example.org at 192.168.1.20 and 2001:db8:0:1::5 card 00-1A-2B-3C-4D-5E in Smallville at 47.1234, -121.3456 took 12:14:08 version 0.16.0.0 link 152 KB/s S-1-5-21-111-222-333-1001 end"; File.WriteAllText(Path.Combine(home, "panel.log"), log + " Grandma at the lake"); File.WriteAllText(Path.Combine(home, Look.FileName), "name.gpu=Joes Box\r\npicture=Grandma at the lake.jpg\r\nplain=1\r\n"); File.WriteAllText(Path.Combine(home, "screens.ini"), "monitor=\\\\?\\DISPLAY#ABC1234#5&1a2b\r\npage=2|\\\\?\\DISPLAY#ABC1234#5&1a2b\r\npage=1|window\r\n"); string rep = Report.Text(home, "9.9.9"); foreach (string secret in new[] { "Joes Box", "Grandma", "ABC1234", Environment.UserName, Environment.MachineName, "example.org", "192.168", "2001:db8", "1A-2B", "Smallville", "47.12", "121.34", "S-1-5-21" }) if (secret.Length > 2 && rep.IndexOf(secret, StringComparison.OrdinalIgnoreCase) >= 0) bad += " " + (secret == Environment.UserName || secret == Environment.MachineName ? "a name" : secret); foreach (string keep in new[] { "monitor=monitor 1", "page=2|monitor 1", "page=1|window", "plain=1", "12:14:08", "152 KB/s", "Fire Panel 9.9.9", "--- problems" }) if (!rep.Contains(keep)) bad += " lost " + keep; Check(bad == "", "a report holds no name, mail, address or place, and keeps what helps" + bad); bad = "";
                // ---- updates
                string app = Path.Combine(home, "app"); Directory.CreateDirectory(app); foreach (string n in Updater.Names) File.WriteAllText(Path.Combine(app, n), "old " + n); Updater.Feed = Updater.Key = ""; Updater.AtSignIn = s => true; if (Updater.On) bad += " on without a website"; if (Updater.Tally != "") bad += " a test could be counted"; int asked = 0; Updater.Load = (u, m) => { asked++; return new byte[0]; }; if (Updater.Fetch(app, new Version("1.0.0")) != null || asked > 0) bad += " asked without a website";
                using (var maker = new System.Security.Cryptography.RSACryptoServiceProvider(2048, new System.Security.Cryptography.CspParameters(24)) { PersistKeyInCsp = false })
                {
                    Func<string, string, string> offer = (v, url) => { string body = "version=" + v + "\n"; foreach (string n in Updater.Names) { var b = System.Text.Encoding.UTF8.GetBytes("new " + n); using (var h = System.Security.Cryptography.SHA256.Create()) body += "file=" + n + "|" + url + n.Replace(" ", "") + "|" + BitConverter.ToString(h.ComputeHash(b)).Replace("-", "") + "|" + b.Length + "\n"; } return body + "sign=" + Convert.ToBase64String(maker.SignData(System.Text.Encoding.UTF8.GetBytes(body), "SHA256")); };
                    string text = offer("2.0.0", "https://example.org/"), harm = ""; Updater.Feed = "https://example.org/offer.txt"; Updater.Key = maker.ToXmlString(false); Updater.Load = (u, m) => { if (u.EndsWith("offer.txt")) return System.Text.Encoding.UTF8.GetBytes(text); foreach (string n in Updater.Names) if (u.EndsWith("/" + n.Replace(" ", ""))) return System.Text.Encoding.UTF8.GetBytes((harm == n ? "bad " : "new ") + n); throw new IOException(); };
                    Func<string> get = () => { try { return Updater.Fetch(app, new Version("1.0.0")) == null ? "none" : "got"; } catch (Exception) { return "refused"; } }; string good = text; text = good.Replace("2.0.0", "3.0.0"); if (get() != "refused") bad += " a changed offer"; text = good.Substring(0, good.LastIndexOf("sign=")); if (get() != "refused") bad += " no signature"; text = offer("2.0.0", "http://example.org/"); if (get() != "refused") bad += " an unsafe address"; text = offer("0.9.0", "https://example.org/"); if (get() != "none") bad += " an older version"; text = good; harm = Updater.Names[1]; if (get() != "refused") bad += " a damaged program"; harm = ""; using (var other = new System.Security.Cryptography.RSACryptoServiceProvider(2048, new System.Security.Cryptography.CspParameters(24)) { PersistKeyInCsp = false }) { string mine = Updater.Key; Updater.Key = other.ToXmlString(false); if (get() != "refused") bad += " a strange key"; Updater.Key = mine; } if (get() != "got") bad += " the right one was refused"; Check(bad == "", "an update is only taken when it is signed, newer, complete and from a safe address" + bad); bad = "";
                    string from = Path.Combine(Path.Combine(app, "updates"), "2.0.0"); Func<string> now1 = () => File.ReadAllText(Path.Combine(app, Updater.Names[0])).Substring(0, 3) + File.ReadAllText(Path.Combine(app, Updater.Names[2])).Substring(0, 3); int starts = 0; if (Updater.PutIn(app, from, say.Add, () => true, () => starts++, () => now1() == "oldold", ms => { }) || now1() != "oldold" || starts != 2) bad += " it did not go back: " + now1() + " " + starts; if (get() != "none") bad += " the bad one is offered again"; File.Delete(Path.Combine(app, "update.ini")); if (Updater.PutIn(app, from, say.Add, () => false, () => { }, () => true, ms => { }) || now1() != "oldold") bad += " changed while running"; File.AppendAllText(Path.Combine(from, Updater.Names[2]), "x"); if (Updater.PutIn(app, from, say.Add, () => true, () => { }, () => true, ms => { }) || now1() != "oldold") bad += " a file changed later was used"; if (get() != "got" || !Updater.PutIn(app, from, say.Add, () => true, () => { }, () => true, ms => { }) || now1() != "newnew") bad += " the good one is not in place"; Check(bad == "", "an update that does not run goes back to the old version by itself" + bad); bad = "";
                    // ---- who decides about it
                    Func<string, string> sign = body => body + "sign=" + Convert.ToBase64String(maker.SignData(System.Text.Encoding.UTF8.GetBytes(body), "SHA256")); string all0 = good.Substring(good.IndexOf('\n') + 1); all0 = all0.Substring(0, all0.LastIndexOf("sign=")); var one = new Version("1.0.0"); foreach (string f in new[] { "update.ini", Updater.ChoiceFile, Updater.KnownFile }) File.Delete(Path.Combine(app, f)); Func<bool, bool, string, string> turn = (game, remote, has) => Updater.Turn(app, one, game, remote, has);
                    if (turn(false, false, "") != "") bad += " something without an offer"; text = sign("version=2.0.0\nnews=Works on\tmore PCs.\n" + all0); var n1 = Updater.Newer(app, one); if (n1 == null || n1.News != "Works on more PCs." || n1.Page != "") bad += " the news"; Updater.Know(app, n1);
                    if (turn(false, false, "") != "ask" || turn(true, false, "") != "" || turn(false, true, "") != "") bad += " asked at the wrong time"; Updater.Asked(app, "2.0.0"); if (turn(false, false, "") != "") bad += " asked twice"; Updater.Know(app, n1); if (turn(false, false, "") != "") bad += " asked again a day later"; Updater.Choose(app, "mode", "off"); if (turn(false, false, "") != "") bad += " not quiet";
                    Updater.Choose(app, "yes", "2.0.0"); if (turn(false, false, "") != "load" || turn(true, false, "") != "" || turn(false, true, "2.0.0") != "" || turn(false, false, "2.0.0") != "put") bad += " a yes"; text = sign("version=2.1.0\n" + all0); Updater.Know(app, Updater.Newer(app, one)); if (turn(false, false, "2.0.0") != "") bad += " a yes was used for another version"; Updater.Choose(app, "mode", "ask"); if (turn(false, false, "2.0.0") != "ask") bad += " the next one was not asked about"; Updater.Choose(app, "mode", "auto"); if (turn(false, false, "") != "load" || turn(false, false, "2.1.0") != "put") bad += " by itself";
                    File.WriteAllText(Path.Combine(app, "update.ini"), "bad=2.1.0\r\n"); if (turn(false, false, "2.1.0") != "") bad += " one that failed here"; File.Delete(Path.Combine(app, "update.ini")); if (Updater.Turn(app, new Version("2.1.0"), false, false, "") != "") bad += " the one that runs already";
                    text = sign("version=3.0.0\npage=https://example.org/get\n"); var n2 = Updater.Newer(app, one); if (n2 == null || n2.Page != "https://example.org/get" || Updater.Fetch(app, one) != null) bad += " an installer page"; Updater.Know(app, n2); if (turn(false, false, "") != "ask") bad += " a page is only offered"; foreach (string wrong in new[] { "page=http://example.org/get\n", "page=file:///c:/x.exe\n", "", "page=https://example.org/get\n" + all0 }) { text = sign("version=3.0.0\n" + wrong); if (get() != "refused") bad += " wrong page"; }
                    // all the steps in a row, as the display and the window take them
                    foreach (string f in new[] { "update.ini", Updater.ChoiceFile, Updater.KnownFile }) File.Delete(Path.Combine(app, f)); text = good; Renewal.Again(); bool open = false; Renewal.Open = () => open; var done = new List<string>(); Renewal.Step(app, one, 61000, false, true, "", say.Add); for (int i = 0; i < 200 && Renewal.Busy; i++) Thread.Sleep(10); if (!File.Exists(Path.Combine(app, Updater.KnownFile))) bad += " a program with trouble does not ask sooner"; File.Delete(Path.Combine(app, Updater.KnownFile)); Renewal.Again(); Renewal.Open = () => open; Renewal.Start = (f, args) => done.Add(Path.GetFileName(f) + " " + args.Split(' ')[0]); Func<long, bool, bool> step = (ms, game) => { bool r = Renewal.Step(app, one, ms, game, false, " --wall", say.Add); for (int i = 0; i < 200 && Renewal.Busy; i++) Thread.Sleep(10); return r; };
                    try { if (step(500000, false) || File.Exists(Path.Combine(app, Updater.KnownFile))) bad += " asked too early"; step(600000, false); step(620000, true); if (done.Count != 0) bad += " asked during a game"; step(640000, false); step(660000, false); if (string.Join(",", done.ToArray()) != "Fire Panel Remote.exe --offer") bad += " question: " + string.Join(",", done.ToArray()); Updater.Choose(app, "yes", "2.0.0"); if (step(680000, false) || done.Count != 1) bad += " put before it was loaded"; if (step(700000, true)) bad += " put during a game"; open = true; if (step(710000, false)) bad += " put while the remote is open"; open = false; if (!step(720000, false) || done.Count != 2 || done[1] != "PanelApp.exe --put-in") bad += " not put"; }
                    finally { Renewal.Again(); } if (!Updater.Left("PanelApp.exe.638000000000000000.old", "PanelApp.exe") || !Updater.Left("PanelApp.exe.previous.638000000000000000.old", "PanelApp.exe") || Updater.Left("PanelApp.exe.mine.old", "PanelApp.exe") || Updater.Left("PanelApp.exe.2024.old", "PanelApp.exe")) bad += " names of left files";
                    Updater.Know(app, null); if (turn(false, false, "") != "") bad += " an offer that was taken back"; Check(bad == "", "a new version is asked about once, never during a game, and a yes counts for that version only" + bad); bad = "";
                    // ---- a program that still runs, like the one that shows Fire Panel on a monitor, does not get in the way
                    text = good; File.Delete(Path.Combine(app, Updater.ChoiceFile)); string busy = Path.Combine(app, Updater.Names[2]); File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), busy, true); File.WriteAllText(Path.Combine(app, Updater.Names[0]), "old"); using (var p = Process.Start(new ProcessStartInfo(busy, "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                        try { Thread.Sleep(300); if (get() != "got" || !Updater.PutIn(app, from, say.Add, () => true, () => { }, () => true, ms => { }) || now1() != "newnew" || p.HasExited) bad += " not put in place"; if (Updater.PutIn(app, from, say.Add, () => true, () => { }, () => false, ms => { }) || now1() != "newnew") bad += " the way back"; } finally { try { p.Kill(); p.WaitForExit(5000); } catch (Exception) { } }
                    Check(bad == "", "an update works while the monitor display still runs" + bad); bad = "";
                    // ---- the same version, a page only, a power cut in the middle, and a way back that is blocked
                    foreach (string f in new[] { "update.ini", Updater.KnownFile }) File.Delete(Path.Combine(app, f)); string all4 = "version=2.0.0.0\n" + all0; text = sign(all4); if (Updater.Newer(app, new Version("2.0.0")) != null || Updater.Newer(app, new Version("2.0.0.0")) != null || Updater.Newer(app, new Version("1.9.9")) == null) bad += " the version that runs already"; Updater.Know(app, Updater.Newer(app, one)); if (Updater.Waiting(app, new Version("2.0.0")) != null) bad += " waits for itself"; Check(bad == "", "a version is never offered to itself, however many numbers it is written with" + bad); bad = "";
                    { var loader = Updater.Load; var knock = Updater.Knock; var went = new List<string>(); bool closed = false; Action meanwhile = null; bool heard; string count = Path.Combine(app, Updater.CountFile), known = Path.Combine(app, Updater.KnownFile); File.Delete(count); File.WriteAllText(known, "version=9.0.0\r\nasked=9.0.0\r\n"); Updater.Tally = "https://example.org/count/";
                    Updater.Load = (u, m) => { went.Add("the website"); return System.Text.Encoding.UTF8.GetBytes(text); }; Updater.Knock = u => { went.Add(u.Substring(u.LastIndexOf((char)47) + 1)); if (meanwhile != null) { var act = meanwhile; meanwhile = null; act(); } if (closed) throw new IOException("closed"); };
                    Func<int, string> day = i => { went.Clear(); Updater.Tell(app, new DateTime(2027, 1, i)); return string.Join("+", went.ToArray()); }; Func<string, string> whileHeld = file => { using (new FileStream(Path.Combine(app, file), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) return day(4); };
                    try
                    {
                        closed = true; if (day(1) != Updater.FirstFile) bad += " the first day"; closed = false; if (day(1) != "") bad += " counted again after a doubtful answer"; if (day(2) != Updater.DayFile) bad += " a second first day"; if (day(2) != "") bad += " counted twice a day"; if (day(3) != Updater.DayFile || day(3) != "") bad += " the next day";
                        Updater.Choose(app, "count", "off"); using (new FileStream(Path.Combine(app, Updater.ChoiceFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) if (Updater.Choose(app, "mode", "auto")) bad += " saved over choices it could not read"; if (Updater.Counts(app) || !Updater.Choose(app, "mode", "auto", "count", null) || Updater.Counts(app) || Updater.Mode(app) != "auto") bad += " a choice was lost"; if (!Updater.Choose(app, "mode", "ask", "count", "on") || !Updater.Counts(app) || Updater.Mode(app) != "ask") bad += " two choices at once";
                        if (whileHeld(Updater.CountFile) != "") bad += " counted without being able to write it down"; Updater.Choose(app, "mode", "off"); if (whileHeld(Updater.ChoiceFile) != "") bad += " counted while the choice could not be read"; if (day(4) != "" || Updater.Daily(app, one, out heard) != null || heard || went.Count != 0) bad += " asked although it should not look"; Updater.Choose(app, "mode", "ask"); Updater.Choose(app, "count", "off"); if (day(4) != "" || Updater.Daily(app, one, out heard) == null || !heard || went.Count != 1) bad += " the counting switched off alone"; Updater.Choose(app, "count", "on");
                        using (new FileStream(Path.Combine(app, Updater.ChoiceFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) try { went.Clear(); Updater.Daily(app, one, out heard); bad += " asked while the choice could not be read"; } catch (IOException) { if (went.Count != 0) bad += " asked first"; } if (day(4) != Updater.DayFile) bad += " not counted after a held file";
                        string second = null; meanwhile = delegate { int had = went.Count; Updater.Tell(app, new DateTime(2027, 1, 5)); second = went.Count == had ? "quiet" : "counted"; }; if (day(5) != Updater.DayFile || second != "quiet") bad += " two programs were counted"; foreach (string junk in new[] { "", "x", new string('9', 5000), "2027-01-06" }) { File.WriteAllText(count, junk); if (day(6) != (junk == "2027-01-06" ? "" : Updater.DayFile)) bad += " a damaged note of " + junk.Length; } if (new FileInfo(count).Length > 20) bad += " the note grew";
                        if (File.ReadAllText(known) != "version=9.0.0\r\nasked=9.0.0\r\n") bad += " it touched the notes of an update"; Updater.Tally = ""; if (day(7) != "") bad += " counted without an address"; Updater.Tally = "https://example.org/count/"; string key = Updater.Key; Updater.Key = ""; if (day(8) != "") bad += " a build of one's own was counted"; Updater.Key = key;
                        // a counter that never answers holds nothing up: the question about new versions is through, and the next step goes on
                        using (var gate = new ManualResetEvent(false)) using (var rang = new ManualResetEvent(false)) { File.Delete(known); File.Delete(count); Renewal.Again(); Renewal.Open = () => true; Updater.Knock = u => { rang.Set(); gate.WaitOne(5000); }; Renewal.Step(app, one, 600000, false, false, "", say.Add); bool rung = rang.WaitOne(5000); if (!rung || Renewal.Busy || Ini.Get(Ini.Read(known), "version") == "") bad += " a silent counter held up the update"; gate.Set(); for (int i = 0; i < 100 && !File.Exists(count); i++) Thread.Sleep(10);
                          // without an answer of the website nobody is counted, so a PC that is offline on its first day is not lost
                          File.Delete(count); rang.Reset(); var site = Updater.Load; Updater.Load = (u, m) => { throw new IOException("offline"); }; Renewal.Again(); Renewal.Open = () => true; Renewal.Step(app, one, 600000, false, false, "", say.Add); for (int i = 0; i < 200 && Renewal.Busy; i++) Thread.Sleep(10); if (rang.WaitOne(200) || File.Exists(count)) bad += " counted while offline"; Updater.Load = site;
                          // switched off while the website answers: nobody is counted any more
                          foreach (string m0 in new[] { "off", "ask" }) { Updater.Choose(app, "mode", m0); rang.Reset(); File.Delete(count); Updater.Load = (u, m) => { Updater.Choose(app, "count", "off"); return site(u, m); }; Renewal.Again(); Renewal.Open = () => true; Renewal.Step(app, one, 600000, false, false, "", say.Add); for (int i = 0; i < 200 && Renewal.Busy; i++) Thread.Sleep(10); if (rang.WaitOne(200) || File.Exists(count)) bad += " counted although it was switched off, " + m0; Updater.Load = site; Updater.Choose(app, "count", "on"); } Renewal.Again(); }
                    }
                    finally { Updater.Tally = ""; Updater.Load = loader; Updater.Knock = knock; foreach (string f in new[] { known, count }) File.Delete(f); }foreach (string s in new[] { "https://github.com/a/b", "https://release-assets.githubusercontent.com/x?y=1" }) if (!Updater.Trusted(new Uri(s))) bad += " refused " + s; foreach (string s in new[] { "http://github.com/a", "https://github.com.example.org/a", "https://github.com:444/a", "https://me@github.com/a", "https://githubusercontent.com.example.org/a", "https://evilgithubusercontent.com/a", "file:///c:/a" }) if (Updater.Trusted(new Uri(s))) bad += " trusted " + s; Check(bad == "", "a PC is counted at most once a day, never against its choice, and an update never depends on it" + bad); bad = ""; }
                    Action old = delegate { foreach (string n in Updater.Names) File.WriteAllText(Path.Combine(app, n), "old " + n); File.Delete(Path.Combine(app, "update.ini")); }; Action<string, string> copy = null; copy = (a0, b0) => { Directory.CreateDirectory(b0); foreach (string f in Directory.GetFiles(a0)) File.Copy(f, Path.Combine(b0, Path.GetFileName(f)), true); foreach (string f in Directory.GetDirectories(a0)) copy(f, Path.Combine(b0, Path.GetFileName(f))); };
                    text = good; old(); get(); string page0 = Path.Combine(Path.Combine(app, "updates"), "4.0.0"); Directory.CreateDirectory(page0); File.WriteAllText(Path.Combine(page0, "offer.txt"), sign("version=4.0.0\npage=https://example.org/get\n")); foreach (string n in Updater.Names) File.WriteAllText(Path.Combine(app, n + ".new"), "bad"); int began = 0; if (Updater.PutIn(app, page0, say.Add, () => { began++; return true; }, () => { }, () => true, ms => { }) || began > 0 || now1() != "oldold") bad += " a page was put in place"; foreach (string n in Updater.Names) File.Delete(Path.Combine(app, n + ".new"));
                    string cut = Path.Combine(home, "cut"), later = null; Updater.AtSignIn = s => { later = s; return true; }; if (!Updater.PutIn(app, from, say.Add, () => true, () => copy(app, cut), () => true, ms => { }, "wall") || later != null || File.Exists(Path.Combine(app, "update.pending"))) bad += " the note stayed"; Func<string> now2 = () => { string r = ""; foreach (string n in Updater.Names) r += File.Exists(Path.Combine(cut, n)) ? File.ReadAllText(Path.Combine(cut, n)).Substring(0, 3) : "---"; return r; };
                    if (now2() != "newnewnew" || Updater.Note.Read(cut) == null || Updater.Note.Read(cut).Parts != "wall" || !Updater.Unfinished(cut)) bad += " no note of the cut: " + now2(); File.Delete(Path.Combine(cut, Updater.Names[1])); File.WriteAllText(Path.Combine(cut, Updater.Names[2]), ""); string note1 = File.ReadAllText(Path.Combine(cut, "update.pending")); starts = 0; if (!Updater.PutBack(cut, say.Add, () => true, () => starts++, ms => { }) || now2() != "oldoldold" || starts != 1 || Updater.Unfinished(cut)) bad += " after a cut: " + now2(); if (Ini.Get(Ini.Read(Path.Combine(cut, "update.ini")), "bad") != "") bad += " no second chance";
                    File.WriteAllText(Path.Combine(cut, "update.pending"), note1); Updater.PutBack(cut, say.Add, () => true, () => { }, ms => { }); if (Ini.Get(Ini.Read(Path.Combine(cut, "update.ini")), "bad") != "") bad += " the same cut counted twice"; File.WriteAllText(Path.Combine(cut, "update.pending"), note1.Replace("id=", "id=2")); Updater.PutBack(cut, say.Add, () => true, () => { }, ms => { }); if (Ini.Get(Ini.Read(Path.Combine(cut, "update.ini")), "bad") != "2.0.0") bad += " tried for ever"; if (!Updater.PutBack(cut, say.Add, () => { bad += " stopped for nothing"; return true; }, () => { }, ms => { })) bad += " nothing to do"; File.WriteAllText(Path.Combine(cut, "update.pending"), note1); File.WriteAllText(Path.Combine(cut, Updater.Names[1]), "new"); File.WriteAllText(Path.Combine(Path.Combine(Path.Combine(cut, "updates"), "back"), Updater.Names[1]), "damaged"); if (Updater.PutBack(cut, say.Add, () => true, () => { }, ms => { }) || !Updater.Unfinished(cut) || later == null) bad += " a damaged copy was called good"; using (new FileStream(Path.Combine(cut, "update.pending"), FileMode.Open, FileAccess.Read, FileShare.None)) if (!Updater.Pending(cut) || Updater.PutBack(cut, say.Add, () => { bad += " stopped without knowing"; return true; }, () => { }, ms => { }) || later == null) bad += " a note that is held was thrown away"; if (Updater.Note.Read(cut) == null) bad += " the held note is gone"; var ini2 = Ini.Read(Path.Combine(cut, "update.ini")); ini2["done"] = Updater.Note.Read(cut).Id; Ini.Write(Path.Combine(cut, "update.ini"), ini2); if (Updater.Pending(cut)) bad += " a good update would be undone"; using (new FileStream(Path.Combine(cut, "update.ini"), FileMode.Open, FileAccess.Read, FileShare.None)) if (!Updater.Pending(cut) || Updater.PutBack(cut, say.Add, () => { bad += " undone without knowing"; return true; }, () => { }, ms => { })) bad += " notes that are held were taken for empty"; ini2.Remove("done"); Ini.Write(Path.Combine(cut, "update.ini"), ini2); Renewal.Start = (x0, y0) => bad += " tried again at once"; if (Updater.Heal(cut)) bad += " heals without a pause"; Renewal.Again(); File.WriteAllText(Path.Combine(cut, "update.pending"), "rubbish"); if (Updater.Unfinished(cut) || !Updater.PutBack(cut, say.Add, () => { bad += " stopped for rubbish"; return true; }, () => { }, ms => { }) || File.Exists(Path.Combine(cut, "update.pending"))) bad += " a damaged note"; Check(bad == "", "a power cut in the middle of an update: the whole old version comes back" + bad); bad = "";
                    { string kept = Path.Combine(Path.Combine(Path.Combine(cut, "updates"), "back"), "PanelApp.exe"); var st = Ini.Read(Path.Combine(cut, "update.ini")); st.Remove("done"); st.Remove("failed"); Ini.Write(Path.Combine(cut, "update.ini"), st); File.WriteAllText(Path.Combine(cut, "update.pending"), note1); Renewal.Start = (x0, y0) => bad += " started something";
                    bool here0 = File.Exists(kept); if (!here0 || !Updater.Pending(cut)) bad += " the trial itself"; Renewal.Again(); Renewal.Step(cut, one, 60000, true, false, "", say.Add); if (!Updater.Pending(cut)) bad += " touched during a game"; File.Delete(kept); Renewal.Again(); Renewal.Step(cut, one, 60000, true, false, "", say.Add); if (!Updater.Pending(cut)) bad += " cleared during a game"; Renewal.Step(cut, one, 60000, false, false, "", say.Add); if (Updater.Pending(cut)) bad += " blocked for ever"; Renewal.Again();
                    var sees = Updater.Load; int asks = 0; Updater.Load = (a1, b1) => { asks++; return sees(a1, b1); }; Renewal.Open = () => true; Renewal.Step(cut, one, 700000, true, false, "", say.Add); for (int i = 0; i < 20 && Renewal.Busy; i++) Thread.Sleep(10); if (asks != 0) bad += " asked during a game"; Renewal.Step(cut, one, 700001, false, false, "", say.Add); for (int i = 0; i < 200 && Renewal.Busy; i++) Thread.Sleep(10); if (asks != 1) bad += " not asked after the game"; Updater.Load = sees; Renewal.Again();
                    Check(bad == "", "an update that lost its way back blocks nothing, and during a game nothing of an update happens" + bad); bad = ""; }
                    { var a1 = new DrawHealth(); var b1 = new DrawHealth(); for (long k = 0; k < 30000; k += 500) { a1.Record(-1, k); b1.Record(k % 1000 == 0 ? 1 : 0, k); } if (a1.Repair) bad += " too soon"; a1.Record(-1, 30000); if (!a1.Repair) bad += " never repaired"; if (b1.Repair) bad += " a good monitor is made anew"; a1.Record(0, 30500); if (!a1.Repair) bad += " nothing to do hides the fault"; a1.Record(1, 31000); if (a1.Repair) bad += " after it works again"; for (long k = 40000; k < 69000; k += 500) a1.Record(-1, k); a1.Record(-1, 76000); if (a1.Repair) bad += " an old fault counts on"; if (DrawHealth.Missing(true, true) != 0 || DrawHealth.Missing(true, false) != -1 || DrawHealth.Missing(false, true) != -1 || DrawHealth.Missing(false, false) != -1) bad += " a locked PC and a fault are mixed up"; Check(bad == "", "one monitor that cannot draw is made anew, the others go on" + bad); bad = ""; }
            { var m1 = new Moving(); if (!m1.Still(0)) bad += " at the start"; for (long k = 1000; k <= 600000; k += 1000) { m1.Went(false, k); if (k < 600000 && !m1.Still(k)) { bad += " started again all the time"; break; } } if (m1.Still(600000)) bad += " never started again"; m1.Went(true, 700000); if (!m1.Still(900000)) bad += " after it works again"; for (long k = 1000000; k <= 1029000; k += 1000) m1.Went(false, k); if (!m1.Still(1029999)) bad += " too soon"; m1.Went(false, 1030000); if (m1.Still(1030000)) bad += " a frozen picture looks healthy"; if (!m1.Still(1100000)) bad += " ended during a pause"; m1.Went(false, 1200000); if (!m1.Still(1200000)) bad += " an old fault counts on"; Check(bad == "", "a window that cannot draw for half a minute is started again, but not all the time" + bad); bad = ""; }
                    old(); say.Clear(); FileStream held = null; try { if (Updater.PutIn(app, from, say.Add, () => true, () => { if (held == null) held = new FileStream(Path.Combine(app, Updater.Names[1]), FileMode.Open, FileAccess.Read, FileShare.None); }, () => false, ms => { })) bad += " good"; } finally { if (held != null) held.Dispose(); } string said9 = string.Join(" ", say.ToArray()); if (said9.Contains("is back.") || !said9.Contains("could not be put back completely") || !File.Exists(Path.Combine(app, "update.pending")) || later == null) bad += " a failed way back was called good: " + said9; if (!Updater.PutBack(app, say.Add, () => true, () => { }, ms => { }) || now1() != "oldold" || later != null) bad += " not finished later"; Check(bad == "", "a way back that is blocked is said so, and finished at the next sign-in" + bad); bad = "";
                    using (var gate = new ManualResetEvent(false)) using (var inside = new ManualResetEvent(false)) { var t1 = new Thread(() => Updater.Alone("Test", () => { inside.Set(); gate.WaitOne(5000); return 0; })) { IsBackground = true }; t1.Start(); inside.WaitOne(5000); if (Updater.Alone("Test", () => 0) != 5) bad += " two at once"; gate.Set(); t1.Join(5000); if (Updater.Alone("Test", () => 0) != 0) bad += " locked for ever"; } Check(bad == "", "two updates, or an update and setup, never work on the same files at once" + bad); bad = "";
                    old(); Updater.AtSignIn = s => { later = s; return s == null; }; starts = 0; if (Updater.PutIn(app, from, say.Add, () => true, () => starts++, () => true, ms => { }) || now1() != "oldold" || starts != 1 || Ini.Get(Ini.Read(Path.Combine(app, "update.ini")), "bad") != "" || File.Exists(Path.Combine(app, "update.pending"))) bad += " without a way back"; Updater.AtSignIn = s => { later = s; return true; }; File.Delete(Path.Combine(app, Updater.Names[1])); if (Updater.PutIn(app, from, say.Add, () => { bad += " stopped"; return true; }, () => { }, () => true, ms => { })) bad += " with a program missing"; old(); Check(bad == "", "an update is only begun when the way back is sure" + bad); bad = "";
                    string sign0 = @"Local\FirePanelAliveTest"; var here = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version; var see = new Alive.Watch(sign0); if (see.Good(here)) bad += " nobody is there"; Alive.Beat(sign0); if (see.Good(here)) bad += " at first sight"; if (!see.Good(here)) bad += " not seen"; if (see.Good(new Version(9, 9, 9, 9))) bad += " another version"; Check(bad == "", "an update only believes a sign of life from the new version itself" + bad);
                }
            }
            finally { Pc.End(); Pc.Clock = clock; Guard.Forget(); Guard.Now = time; Updater.Feed = Updater.Key = ""; Updater.AtSignIn = s => true; try { Directory.Delete(home, true); } catch (Exception) { } }
        }

        // ---- other people's PCs. Nobody who works on Fire Panel owns them, so they are described here: what each of them tells, and what it does not.
        static Card Gpu(string name, bool small, double? load, double? temp, double? watts, double? fan, double? used, double? total) { return new Card { Name = Hardware.Clean(name), Small = small, Load = load, Temp = temp, Watts = watts, Fan = fan, Mhz = load.HasValue ? 1800 : (double?)null, VramUsed = used, VramTotal = total }; }
        static Reading Built(string cpu, int threads, double? temp, params Card[] cards)
        {
            var r = new Reading { Time = new DateTime(2027, 3, 4, 9, 5, 0), CpuName = Hardware.Clean(cpu), CpuLoad = 23, CpuGhz = 3.9, CpuPeakGhz = 4.6, CpuBusiest = 71, CpuTemp = temp, CpuHot = temp + 4, CpuWatts = temp.HasValue ? 65 : (double?)null, CpuVolts = temp.HasValue ? 1.1 : (double?)null, Processes = 240, Threads = 3300, Cores = new double[threads], RamUsed = 11.2, RamTotal = 31.9, CommitUsed = 20, CommitLimit = 40, Cached = 8,
                Down = 0.4, Up = 0.1, DownTotal = 12, UpTotal = 1.4, LinkGbps = 1, Ping = 18, Hz = 60, OutsideF = 48, Sky = "Cloudy", Uptime = TimeSpan.FromHours(31), BoardName = "MSI B650 TOMAHAWK WIFI", RamName = "Kingston KF560C36-16, 2 x 16 GB DDR5-6000", DiskNames = new[] { "Samsung SSD 980 1TB" }, ScreenNames = new[] { "LG ULTRAGEAR" } };
            for (int i = 0; i < threads; i++) r.Cores[i] = i * 37 % 101; r.Cards.AddRange(cards); Card.Number(r.Cards); r.Drives.Add(new Drive { Letter = "C", Name = "Samsung SSD 980 1TB", Temp = 41, FreeGb = 400, UsedPct = 57, ReadMb = 3.2, WriteMb = 1.1 }); int m = Card.Best(r.Cards); if (m >= 0) { r.Main = m; r.Cards[m].To(r); } return r;
        }
        static List<KeyValuePair<string, Reading>> PretendPcs()
        {
            var l = new List<KeyValuePair<string, Reading>>(); Action<string, Reading> add = (n, r) => l.Add(new KeyValuePair<string, Reading>(n, r)); Reading p;
            p = Built("AMD Ryzen 7 9800X3D 8-Core Processor", 16, 62, Gpu("AMD Radeon RX 9070 XT", false, 97, 66, null, null, 11.2, 16), Gpu("AMD Radeon(TM) Graphics", true, 1, null, null, null, 0.3, 16)); p.Cards[0].PowerPct = 92; p.Cards[0].FanRpm = 1650; p.Cards[0].To(p); add("gaming PC, all AMD", p);
            p = Built("Intel(R) Core(TM) Ultra 7 155H", 22, null, Gpu("Intel(R) Arc(TM) Graphics", true, 6, null, null, null, 0.9, 16)); add("laptop without a graphics card, no admin rights", p);
            p = Built("AMD Ryzen 9 7945HX with Radeon Graphics", 32, 78, Gpu("NVIDIA GeForce RTX 4070 Laptop GPU", false, 88, 74, 115, null, 6.8, 8), Gpu("AMD Radeon(TM) 610M", true, 3, 60, null, null, 0.4, 16)); add("gaming laptop, two graphics cards", p);
            p = Built("Intel(R) Core(TM) i3-8100 CPU @ 3.60GHz", 4, null, Gpu("Intel(R) UHD Graphics 630", true, 2, null, null, null, 0.2, 4)); p.Ping = null; p.Down = p.Up = p.DownTotal = p.UpTotal = p.LinkGbps = null; p.Sky = null; p.OutsideF = null; p.SkyNote = "Windows does not share a location."; p.Drives[0].Temp = null; p.RamTotal = 7.9; p.RamUsed = 6.6; add("office PC without internet", p);
            p = Built("AMD Ryzen Threadripper PRO 7995WX 96-Cores", 192, 71, Card.Pretend(4).ToArray()); p.RamTotal = 1023.6; p.RamUsed = 611.4; p.CommitLimit = 2047; p.CommitUsed = 1300; for (int i = 0; i < 25; i++) p.Drives.Add(new Drive { Letter = ((char)('A' + i)).ToString(), Name = "WDC WD221KFGX-68B9KN0", Temp = 39, FreeGb = 20011, UsedPct = 9, ReadMb = 255, WriteMb = 249 }); add("workstation, 192 threads, 4 cards, 26 drives", p);
            p = Built("Intel(R) Xeon(R) CPU E5-2670 0 @ 2.60GHz", 2, null); p.CpuName = p.BoardName = p.RamName = ""; p.DiskNames = p.ScreenNames = new string[0]; p.Drives[0].Name = ""; p.Drives[0].Temp = null; p.Hz = null; add("virtual machine, no graphics card, no names", p);
            p = Built("Intel(R) Core(TM) i5-10400F CPU @ 2.90GHz", 0, 48, Gpu("NVIDIA GeForce GTX 1650", false, 30, 51, null, 34, 1.9, 4)); p.CpuGhz = p.CpuPeakGhz = p.CpuBusiest = null; p.Drives[0].Temp = p.Drives[0].ReadMb = p.Drives[0].WriteMb = null; add("damaged Windows counters", p);
            p = Built("AMD FX(tm)-8350 Eight-Core Processor", 8, 55, Gpu("NVIDIA GeForce GT 710", false, null, 40, null, 30, 0.4, 2)); p.CpuWatts = p.CpuVolts = null; p.RamName = "0215, 2 x 8 GB DDR3-1866"; add("old PC", p);
            p = Built("Snapdragon(R) X Elite - X1E80100 - Qualcomm(R) Oryon(TM) CPU", 12, null, Gpu("Qualcomm(R) Adreno(TM) X1-85 GPU", true, 4, null, null, null, 0.7, 8)); add("Snapdragon laptop", p);
            p = Built("\u5146\u82AF KaiXian KX-7000/8", 8, null, Gpu("\u666F\u5609\u5FAE JM9271", false, 12, 45, null, null, 1.1, 8)); p.BoardName = "\u8054\u60F3 \u7535\u8111\u4E3B\u677F"; p.Drives[0].Name = "\u957F\u6C5F\u5B58\u50A8 SSD 1TB"; p.ScreenNames = new[] { "\u5C0F\u7C73 \u663E\u793A\u5668", "\u0627\u0644\u0634\u0627\u0634\u0629" }; add("names in other scripts", p);
            p = Built("Intel(R) Core(TM) i9-14900KS", 32, 104, Gpu("NVIDIA GeForce RTX 5090", false, 100, 88, 1040, 100, 31.8, 32)); p.CpuGhz = 9.1; p.CpuPeakGhz = 9.13; p.CpuWatts = 812; p.CpuVolts = 1.85; p.CpuLoad = p.CpuBusiest = 100; p.Fps = 999; p.Hz = 540; p.PcLag = 3; p.OutsideF = -38; add("extreme overclock", p);
            p = Built("Intel(R) Core(TM) i7-4790K CPU @ 4.00GHz", 8, 50, Gpu("NVIDIA GeForce GTX 970", false, 10, 45, 60, 0, 0.8, 4)); p.Drives.Clear(); p.DiskNames = new string[0]; add("no drive with a letter", p);
            p = Built("AMD Ryzen 5 5600X 6-Core Processor", 12, -12, Gpu("NVIDIA GeForce RTX 3060", false, 100, 3, 170, 0, 5, 12)); add("cooled below zero", p);
            add("nothing answers at all", new Reading { Time = new DateTime(2027, 3, 4, 9, 5, 0) });
            // the next four were asked for by Antigravity
            p = Built("AMD Ryzen 5 3600 6-Core Processor", 12, 0, Gpu("NVIDIA GeForce GTX 1060", false, 0, 0, 0, 0, 0, 0)); p.CpuLoad = p.CpuGhz = p.CpuPeakGhz = p.CpuBusiest = p.CpuWatts = p.CpuVolts = p.CpuFan = p.RamUsed = p.RamTotal = p.CommitUsed = p.CommitLimit = p.Down = p.Up = p.DownTotal = p.UpTotal = p.LinkGbps = p.Fps = p.PcLag = p.Ping = p.OutsideF = p.Processes = p.Threads = 0; p.Uptime = TimeSpan.Zero; p.Drives[0] = new Drive { Letter = "Z", Temp = 0, FreeGb = 0, UsedPct = 100, ReadMb = 0, WriteMb = 0 }; add("every number is zero", p);
            p = Built("Intel(R) Core(TM) i7-13700K", 24, double.NaN, Gpu("NVIDIA GeForce RTX 4080", false, double.NaN, double.PositiveInfinity, double.NaN, double.NegativeInfinity, double.NaN, 0)); p.CpuLoad = double.NaN; p.RamUsed = double.PositiveInfinity; p.Drives[0].UsedPct = double.NaN; p.Ping = double.NaN; p.Cores[3] = double.NaN; add("sensors that answer nonsense", p);
            p = Built("AMD Ryzen 9 9950X3D 16-Core Processor", 32, 95, Gpu("NVIDIA GeForce RTX 5090", false, 100, 90, 600, 100, 37.9, 32)); p.Uptime = TimeSpan.FromDays(400); p.RamUsed = 260.4; p.RamTotal = 255.7; p.CommitUsed = 4096; p.CommitLimit = 4096; p.Processes = 12345; p.Threads = 123456; p.Down = 9500; p.Up = 9500; p.DownTotal = 999999; p.UpTotal = 999999; p.LinkGbps = 100; p.Ping = 9999; p.OutsideF = 134; p.Drives[0].ReadMb = 14500; p.Drives[0].WriteMb = 12500; p.Drives[0].Temp = 95; p.Drives[0].FreeGb = 0.01; p.Drives[0].UsedPct = 100; add("very large numbers", p);
            string far = "\u0645\u0639\u0627\u0644\u062C \u0625\u0646\u062A\u0644 \u0643\u0648\u0631 ", lon = "Au\u00DFergew\u00F6hnlich langer Ger\u00E4tename mit Zusatzbezeichnung und Seriennummer 0123456789 e\u0301\u0308 \uD83D\uDD25"; p = Built("x", 16, 55, Gpu("x", false, 40, 60, 120, 40, 4, 8)); p.CpuName = far + far + "i7"; p.Cards[0].Name = lon; p.BoardName = lon; p.RamName = far + lon; p.Drives[0].Name = lon; p.DiskNames = new[] { lon, far }; p.ScreenNames = new[] { far, lon, "" }; add("very long and right-to-left names", p);
            foreach (var one in l) one.Value.Sane(); return l;
        }
        static string PicturesTo;
        // Every page, both styles, all four directions, on each of these PCs. No error, no text outside its box or across another, no page without numbers, and no "--" where this PC has a real number.
        static void Pcs()
        {
            string home = Path.Combine(Path.GetTempPath(), "firepanel-pcs-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(home); long now = 0; var clock = Pc.Clock; Pc.Clock = () => now; int number = 0;
            try
            {
                foreach (var pc in PretendPcs())
                {
                    number++; var r = pc.Value; var bad = new List<string>(); var empty = new List<string>(); int drawn = 0; try { File.Delete(Path.Combine(home, Pc.FileName)); } catch (Exception) { } now = 0; Pc.Start(home, true, null); for (int i = 0; i < 62; i++) { now = i * 1000; Pc.Take(r); }
                    var l0 = new Look(); foreach (string b in new[] { "cpu", "gpu", "ram", "net", "disk" }) { var d = r.Drives.Count > 0 ? r.Drives[0] : new Drive(); string big = b == "cpu" && !r.CpuTemp.HasValue && r.CpuLoad.HasValue ? "cpuload" : b == "gpu" && !r.GpuTemp.HasValue && r.GpuLoad.HasValue ? "gpuload" : ""; var ids = new List<string>(); if (big != "") ids.Add(big); foreach (string id in Pc.Box(b, r, d, l0, big)) { if (id == "" || id == "none") continue; bool none = Stats.Find(id).Value(r, d, l0).StartsWith("--"); if (ids.Contains(id)) bad.Add("box " + b + " shows " + id + " twice"); ids.Add(id); if (none) empty.Add(id); } }
                    foreach (string style in new[] { "", "plain" }) foreach (int turn in new[] { 0, 1, 2, 3 })
                    {
                        var look = new Look(); look.Put("turn", turn); if (style != "") look.Put("plain", true); if (turn == 1 || turn == 0 && style != "") look.Put("fahrenheit", true); if (turn == 2) { look["card"] = "RTX 5090 #2"; look["gpupage"] = "gone"; look["drive1"] = "Q"; }
                        using (var f = new Face(look, 100))
                        {
                            var o = new ushort[Proto.W * Proto.H]; for (int page = 0; page < Face.Pages; page++) try
                            {
                                o = new ushort[o.Length]; f.Placed = new List<System.Drawing.RectangleF>(); f.Draw(r, page, o); drawn++; string at = " (page " + page + ", turn " + turn + (style == "" ? "" : ", plain") + ")"; var boxes = look.BoxesShown(page);
                                for (int i = 0; i < f.Placed.Count; i++) { var t = f.Placed[i]; bool inside = false; foreach (var b in boxes) if (t.Left >= b.Left + 3 && t.Right <= b.Right - 3 && t.Top >= b.Top + 2 && t.Bottom <= b.Bottom - 2) inside = true; if (!inside) bad.Add("text " + i + " leaves its box" + at); for (int j = 0; j < i; j++) { var q = f.Placed[j]; q.Inflate(0.5f, 0.5f); if (q.IntersectsWith(t)) bad.Add("texts " + j + " and " + i + " touch" + at); } }
                                if (f.Placed.Count < 3) bad.Add("nearly nothing on it" + at); if (PicturesTo != null && turn == 0 && style == "") f.Burn(null, page, o); if (PicturesTo != null && turn == 0 && style == "") using (var b = Face.FromPanel(o, 0)) b.Save(Path.Combine(PicturesTo, "pc" + number.ToString("00") + "-" + page + ".png"), ImageFormat.Png);
                            }
                            catch (Exception e) { bad.Add("page " + page + ", turn " + turn + ": " + e.GetType().Name + " " + e.Message + " " + (e.StackTrace ?? "").Split('\n')[0].Trim()); }
                        }
                    }
                    Pc.End(); Check(bad.Count == 0 && drawn == 48, "PC " + number + ", " + pc.Key + ": " + drawn + " pictures" + (empty.Count == 0 ? ", every box has real numbers" : ", without a number: " + string.Join(" ", empty.ToArray())) + (bad.Count == 0 ? "" : ". " + bad.Count + " wrong, first: " + string.Join("; ", bad.GetRange(0, Math.Min(4, bad.Count)).ToArray())));
                }
            }
            finally { Pc.End(); Pc.Clock = clock; try { Directory.Delete(home, true); } catch (Exception) { } }
            // a PC with more than 64 threads, a processor with two temperatures, the program that came with the screen, a repair with a held write
            var many = new double[128]; for (int i = 0; i < 128; i++) many[i] = i < 64 ? 100 : 0; Check(PanelApp.Sensors.Whole(100, many) == 50 && PanelApp.Sensors.Whole(33, new double[24]) == 33 && PanelApp.Sensors.Whole(33, new double[0]) == 33, "more than 64 threads: the load is that of the whole processor");
            Func<string, double?> heat = s => { var x = new Reading(); SharedSensors.Apply(s, x, ""); return x.CpuTemp; }; const string die = "cpu|Temperature|Core (Tdie)|55\n", ctl = "cpu|Temperature|Core (Tctl)|82\n"; Check(heat(die + ctl) == 55 && heat(ctl + die) == 55 && heat(ctl) == 82 && heat("cpu|Temperature|Core (Tctl/Tdie)|61\n") == 61 && heat("cpu|Temperature|CPU Core #1|48\ncpu|Temperature|CPU Core #1 Distance to TjMax|57\ncpu|Temperature|Core Max|51\n") == 51 && heat("cpu|Temperature|CPU Cores|44\n") == 44 && heat("cpu|Temperature|Core Max|70\ncpu|Temperature|CPU Package|66\n") == 66, "an old processor without a package temperature shows its warmest core. A processor with two temperatures: the real one is shown, not the one for the fans");
            Check(!SerialLink.Rival("UsbMonitor", true) && SerialLink.Rival("UsbMonitor", false) && SerialLink.Rival("FirePanelReset", true) && SerialLink.Rival("PanelPort", true), "the program that came with the screen holds up nobody on WinUSB, but still does on the serial driver");
            { string off = ""; foreach (var size in new[] { System.Drawing.Rectangle.Empty, new System.Drawing.Rectangle(4, 60, 160, 110), new System.Drawing.Rectangle(4, 60, 330, 220) }) { var l = new Look(); if (!size.IsEmpty) { l.Put(0, "cpu", size); l.Put(0, "gpu", size); } l.Put("flames", false); var o = new ushort[Proto.W * Proto.H]; using (var f = new Face(l)) { var r = Reading.Demo(); r.CpuTemp = r.GpuTemp = 100; f.Draw(r, 0, o); var m = f.Tubes(0); var hot = l.Col("hot"); int all = 0, good = 0; for (int i = 0; i < o.Length; i++) if (m[i]) { all++; int red = o[i] >> 11, green = o[i] >> 5 & 63; if (Math.Abs(red - (hot.R >> 3)) < 4 && Math.Abs(green - (hot.G >> 2)) < 8) good++; } if (all < 200 || good < all * 0.5 /* the edges of a small bar are only half colored, a wrong place gives almost none */) off += " " + size.Width + ": " + good + " of " + all; } } Check(off == "", "the temperature bars are known at their right place in boxes of every size" + off); }
            Check(RawPort.Patience(true, true, true) < 100 && RawPort.Patience(true, true, false) == 1500 && RawPort.Patience(false, true, true) == 1500 && RawPort.Patience(true, false, true) == 1500, "only a held write on WinUSB with the helper ready is not waited for");
            var t0 = Steady.Now; Thread.Sleep(30); double went = (Steady.Now - t0).TotalMilliseconds; Check(went >= 25 && went < 2000 && Math.Abs((Steady.Now - DateTime.UtcNow).TotalMinutes) < 5, "pauses run on a clock that nobody can set back");
            // Windows without its counters and without an NVIDIA driver, for real on this PC
            { string ping1 = PanelApp.Sensors.PingHost, place1 = PanelApp.Sensors.PlaceFile; bool nv1 = PanelApp.Sensors.NoNvidia; PanelApp.Sensors.NoNvidia = true; PanelApp.Sensors.PingHost = ""; PanelApp.Sensors.PlaceFile = null; try { Func<List<Drive>> now2 = () => { using (var s = new Sensors("nothing of that name")) { Thread.Sleep(1200); s.Read(); Thread.Sleep(300); return s.Read().Drives; } }; var all = now2(); PanelApp.Sensors.BadCounter = "C"; var some = now2(); var c1 = some.Find(d => d.Letter == "C"); Check(all.Count > 0 && some.Count == all.Count && c1 != null && c1.FreeGb > 0 && !c1.ReadMb.HasValue && some.TrueForAll(d => d.Letter == "C" || d.ReadMb.HasValue), "one drive with damaged counters: all " + some.Count + " drives are still there, only its speed is missing"); } finally { PanelApp.Sensors.BadCounter = ""; PanelApp.Sensors.NoNvidia = nv1; PanelApp.Sensors.PingHost = ping1; PanelApp.Sensors.PlaceFile = place1; } }
            bool nv = PanelApp.Sensors.NoNvidia, nc = PanelApp.Sensors.NoCounters; string ping = PanelApp.Sensors.PingHost, place = PanelApp.Sensors.PlaceFile; PanelApp.Sensors.NoNvidia = PanelApp.Sensors.NoCounters = true; PanelApp.Sensors.PingHost = ""; PanelApp.Sensors.PlaceFile = null; try { using (var s = new Sensors("nothing of that name")) { Thread.Sleep(1200); var x = s.Read(); Check(x.CpuLoad.HasValue && x.RamUsed.HasValue && x.Drives.Count > 0 && x.Drives[0].FreeGb > 0 && !x.Drives[0].ReadMb.HasValue && x.Cores.Length == 0, "damaged Windows counters: load, memory and the space of " + x.Drives.Count + " drives are still there"); } } finally { PanelApp.Sensors.NoNvidia = nv; PanelApp.Sensors.NoCounters = nc; PanelApp.Sensors.PingHost = ping; PanelApp.Sensors.PlaceFile = place; }
        }

        // Pictures behind the boxes: every scene is painted, letters stay easy to read on any picture, and a file that is damaged or gone never stops the display.
        static void Backs()
        {
            string home = Path.Combine(Path.GetTempPath(), "firepanel-back-" + Guid.NewGuid().ToString("N").Substring(0, 8)), had = PanelApp.Pictures.Home; Directory.CreateDirectory(home); PanelApp.Pictures.Home = home; var o = new ushort[Proto.W * Proto.H]; var q = new ushort[o.Length]; string bad = "";
            try
            {
                foreach (string id in Scenes.Ids) for (int turn = 0; turn < 3; turn++) { var l = new Look(); l.Put("plain", true); l["picture"] = id; l.Put("turn", turn); using (var f = new Face(l, turn == 1 ? 55 : 100)) { f.Draw(Reading.Demo(), 0, o); f.Release(0); f.Burn(null, 0, o); var kinds = new HashSet<ushort>(o); if (kinds.Count < 100) bad += " " + id + " has only " + kinds.Count + " colors"; f.Bare(0, q); var g = f.GroundOf(0); for (int i = 0; i < q.Length; i++) if (q[i] != g[i]) { bad += " ground of " + id; break; } } }
                Check(bad == "", "all eight scenes are drawn in every direction" + bad); bad = "";
                // White, black and noisy pictures, as strong as the settings allow, with light and with dark letters.
                double least = 99; var rnd = new Random(3); string[] tries = "white black noise".Split((char)32); foreach (string kind in tries) using (var b = new System.Drawing.Bitmap(700, 500)) { for (int y = 0; y < 500; y++) for (int x = 0; x < 700; x++) b.SetPixel(x, y, kind == "white" ? System.Drawing.Color.White : kind == "black" ? System.Drawing.Color.Black : System.Drawing.Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256))); b.Save(Path.Combine(home, kind + " one.png")); }
                foreach (string kind in tries) { string id = PanelApp.Pictures.Import(Path.Combine(home, kind + " one.png")); if (id == null || Array.IndexOf(PanelApp.Pictures.Own(), id) < 0) { bad += " " + kind + " not taken"; continue; } if (PanelApp.Pictures.Import(Path.Combine(home, kind + " one.png")) != id) bad += " " + kind + " taken twice"; for (int dark = 0; dark < 2; dark++) { var l = new Look(); l.Put("plain", true); l["picture"] = id; l.Put("picture_light", 100); l.Put("picture_boxes", 90); if (dark == 1) { l["box"] = "F2F2F2"; l["text"] = "101010"; l["label"] = "303030"; l["title"] = "202060"; } using (var f = new Face(l)) { var g = f.GroundOf(0); var r = l.Box(0, "cpu"); for (int y = r.Top + 12; y < r.Bottom - 12; y++) for (int x = r.Left + 12; x < r.Right - 12; x++) { int p = g[Face.At(x, y, 0)]; var c = System.Drawing.Color.FromArgb((p >> 11) * 255 / 31, (p >> 5 & 63) * 255 / 63, (p & 31) * 255 / 31); least = Math.Min(least, Math.Min(Look.Contrast(l.Col("text"), c), Look.Contrast(l.Col("label"), c))); } } } }
                foreach (string kind in tries) { var l = new Look(); l.Put("plain", true); l["picture"] = PanelApp.Pictures.Import(Path.Combine(home, kind + " one.png")); l.Put("picture_light", 100); l.Put("border", 0); using (var f = new Face(l)) { var g = f.GroundOf(0); f.Draw(Reading.Demo(), 0, o); int white = 0, clear = 0; for (int y = 2; y < 318; y++) for (int x = 2; x < 478; x++) { int i = Face.At(x, y, 0); if (o[i] != 0xFFFF || g[i] == 0xFFFF && o[i] == g[i] && o[Face.At(x + 1, y, 0)] == 0xFFFF && o[Face.At(x - 1, y, 0)] == 0xFFFF) continue; white++; for (int k = -2; k <= 2; k++) if (FireLoop.Bright(o[Face.At(x + k, y, 0)]) < 90 || FireLoop.Bright(o[Face.At(x, y + k, 0)]) < 90) { clear++; break; } } if (white < 1500 || clear < white * 0.45) bad += " without boxes on " + kind + ": " + clear + " of " + white; } }
            Check(bad == "" && least >= 4, "letters stay easy to read on white, black and noisy pictures (at least " + least.ToString("0.0") + " times the ground)" + bad); bad = "";
                var two = new Look(); two.Put("plain", true); two["picture"] = new string((char)46, 2) + (char)92 + "secret.png"; if (two["picture"] != "") bad += " a path was taken"; two["picture"] = "C:x.png"; if (two["picture"] != "") bad += " a drive was taken"; string broken = Path.Combine(home, "broken.jpg"); File.WriteAllText(broken, "this is no picture"); Directory.CreateDirectory(Path.Combine(home, "backgrounds")); File.Copy(broken, Path.Combine(Path.Combine(home, "backgrounds"), "broken.jpg")); if (PanelApp.Pictures.Import(broken) != null) bad += " a broken file was taken";
                foreach (string id in "gone.jpg broken.jpg".Split((char)32)) { two["picture"] = id; using (var f = new Face(two)) { f.Draw(Reading.Demo(), 0, o); f.Release(0); f.Burn(null, 0, o); } two["picture"] = ""; using (var f = new Face(two)) { f.Draw(Reading.Demo(), 0, q); f.Release(0); f.Burn(null, 0, q); } if (!Same(o, q)) bad += " " + id + " is not the plain color"; }
                var three = new Look(); three.Put("plain", true); three["picture"] = "@aurora"; three.Put("picture_light", 60); var four = new Look(); four.Take(three.Text()); if (!four.Same(three) || four["picture"] != "@aurora") bad += " not kept"; if (!PanelApp.Pictures.Remove("white one.jpg") || PanelApp.Pictures.Remove("@aurora")) bad += " removing"; Check(bad == "", "a picture that is gone, damaged or named with a path never harms the display" + bad); bad = "";
                // The big numbers fade over a picture just as well as over a plain color.
                using (var f = new Face(three)) { var rig = new Rig(); var rd = Reading.Demo(); f.Draw(rd, 0, rig.Frame); var no = new bool[o.Length]; rig.S.Ground = f.GroundOf(0); rig.S.Step(rig.Frame); int flowed = 0; for (int n = 0; n < 6; n++) { rd.CpuTemp = 47 + n * 7; rd.GpuTemp = 81 - n * 5; f.Draw(rd, 0, rig.Frame); int k = 0; for (; k < 60; k++) { rig.S.Numbers(rig.Frame, no, 3, 3600); rig.T += 50; if (rig.S.Flowing) flowed++; if (Same(rig.Sim.Screen, rig.Frame) && rig.S.Fading == 0) break; } if (k >= 60) bad += " not done"; } if (flowed < 20) bad += " only " + flowed + " soft turns"; Check(bad == "", "the big numbers fade softly over a picture too" + bad); }
            }
            finally { PanelApp.Pictures.Home = had; try { Directory.Delete(home, true); } catch (Exception) { } }
        }

        // Any number of graphics cards and any name: everything fits, the right card is in front, and none is listed twice.
        static void Cards()
        {
            string bad = null; int texts = 0, lost = 0; var o = new ushort[Proto.W * Proto.H]; string[] real = { "", "NVIDIA GeForce GT 710", "NVIDIA GeForce RTX 4090 Laptop GPU", "NVIDIA RTX PRO 6000 Blackwell Max-Q Workstation Edition", "AMD Radeon RX 7900 XTX", "AMD Radeon(TM) Graphics", "Intel(R) UHD Graphics 770", "Intel(R) Iris(R) Xe Graphics", "ASUS ROG Astral GeForce RTX 5090 32GB GDDR7 OC Edition White" };
            for (int turn = 0; turn < 3; turn += 2) for (int n = 0; n <= 10; n++) for (int kind = 0; kind < 3; kind++)
                    {
                        var r = Reading.Demo(); r.Cards = Card.Pretend(n); if (kind == 1) foreach (var c in r.Cards) { c.Watts = c.Fan = c.VramUsed = c.Temp = null; } if (kind == 2) for (int i = 0; i < n; i++) { r.Cards[i].Name = Hardware.Clean(real[i % real.Length]); r.Cards[i].Small = i % 2 == 1; } Card.Number(r.Cards); r.Main = Math.Max(0, Card.Best(r.Cards));
                        foreach (string want in new[] { "", "all", n > 1 ? r.Cards[1].Id : "RTX that is gone" })
                        {
                            var l = new Look(); l.Put("turn", turn); l["gpupage"] = want; if (want != "all") l["card"] = want; using (var f = new Face(l)) foreach (int page in new[] { 0, 2, 5 })
                                {
                                    f.Placed = new List<System.Drawing.RectangleF>(); f.Draw(r, page, o); if (f.Shortened > 0) bad = bad ?? n + " cards, turn " + turn + ", page " + page + ": " + f.ShortenedName; lost += f.Shortened; f.Shortened = 0;
                                    for (int i = 0; i < f.Placed.Count; i++)
                                    {
                                        var t = f.Placed[i]; texts++; bool inside = false; foreach (var b in l.BoxesShown(page)) if (t.Left >= b.Left + 3 && t.Right <= b.Right - 3 && t.Top >= b.Top + 2 && t.Bottom <= b.Bottom - 2) inside = true; if (!inside && bad == null) bad = n + " cards, kind " + kind + ", turn " + turn + ", page " + page + ": text " + i + " leaves its box " + t;
                                        for (int j = 0; j < i; j++) { var q = f.Placed[j]; if (q.Width > 0 && t.Width > 0 && System.Drawing.RectangleF.Intersect(q, t).Width > 0.5f && System.Drawing.RectangleF.Intersect(q, t).Height > 0.5f && bad == null) bad = n + " cards, kind " + kind + ", turn " + turn + ", page " + page + ": texts " + j + " " + q + " and " + i + " " + t + " touch"; }
                                    }
                                }
                        }
                    }
            Check(bad == null && lost == 0, "0 to 10 graphics cards of any name fit on every page (" + texts + " texts, " + lost + " names shortened)" + (bad == null ? "" : ": " + bad));
            string[][] names = { new[] { "12th Gen Intel(R) Core(TM) i9-12900KF", "Intel Core i9-12900KF" }, new[] { "Intel(R) Core(TM) i7-8700K CPU @ 3.70GHz", "Intel Core i7-8700K" }, new[] { "AMD Ryzen 7 5800X3D 8-Core Processor           ", "AMD Ryzen 7 5800X3D" }, new[] { "AMD Ryzen 5 3400G with Radeon Vega Graphics", "AMD Ryzen 5 3400G" }, new[] { "Intel(R) Core(TM) Ultra 9 285K", "Intel Core Ultra 9 285K" }, new[] { "To Be Filled By O.E.M.", "" }, new[] { "Default string", "" }, new[] { null, "" }, new[] { "AMD Radeon(TM) RX 6600", "AMD Radeon RX 6600" }, new[] { "Unknown", "" } };
            string off = ""; foreach (var p in names) if (Hardware.Clean(p[0]) != p[1]) off += " [" + p[0] + " > " + Hardware.Clean(p[0]) + "]"; if (Hardware.Short("NVIDIA GeForce RTX 2080 SUPER") != "RTX 2080 SUPER" || Hardware.Short("Intel Arc A770 Graphics") != "Arc A770" || Hardware.Short("NVIDIA GeForce") != "GeForce") off += " short";
            string s1 = Hardware.Sticks(new List<string[]> { new[] { "Corsair", "CMK32GX5M2B6400C32  ", "17179869184", "6400", "34" }, new[] { "Corsair", "CMK32GX5M2B6400C32", "17179869184", "6400", "34" } }), s2 = Hardware.Sticks(new List<string[]> { new[] { "04CB", "", "8589934592", "3200", "26" }, new[] { "Unknown", "", "0", "", "" } }); Check(off == "" && s1 == "Corsair CMK32GX5M2B6400C32, 2 x 16 GB DDR5-6400" && s2.StartsWith("8 GB DDR4-3200"), "names of parts are tidied: " + s1 + " / " + s2 + off);
            var a = Card.Pretend(4); a[0].Small = true; bool ok = Card.Best(new List<Card>()) == -1 && Card.Best(a) == 1 && Card.Pretend(2)[1].Id == "RTX 5090 #2"; var q1 = Reading.Demo(); q1.Cards = Card.Pretend(3); q1.Main = 0; q1.Cards[0].To(q1); var q2 = q1.With(2); ok &= q2.GpuTemp == q1.Cards[2].Temp && q2.CardName == "AMD Radeon RX 7900 XTX" && q1.GpuTemp == q1.Cards[0].Temp && q1.With(9) == q1 && Stats.Find("gpu2temp").Value(q1, null, new Look()) != "--" && Stats.Find("gpu2temp").Value(q2, null, new Look()) == Stats.Temp(q1.Cards[0].Temp, new Look()) && Stats.Find("gpu2load").Value(new Reading(), null, new Look()) == "--";
            var h = new HardWork(); ok &= h.Now(false, new Reading { GpuWatts = 20, Cards = Card.Pretend(2) }, 0); var b1 = new Bridge(); var t0 = new DateTime(2026, 12, 28, 12, 0, 0); b1.Fill(new Card { Temp = 60 }, t0); var c1 = new Card(); b1.Fill(c1, t0.AddSeconds(5)); var c2 = new Card(); b1.Fill(c2, t0.AddSeconds(30)); ok &= c1.Temp == 60 && c2.Temp == null; Check(ok, "the strongest card is in front, another one can be picked, and heavy work on any card counts");
            using (var s = new Sensors("")) { Thread.Sleep(1200); var r = s.Read(); Hardware.Look(); var seen = new HashSet<string>(); bool twice = false; foreach (var c in r.Cards) twice |= !seen.Add(c.Id); Sensors.NoNvidia = true; using (var s3 = new Sensors("")) { Thread.Sleep(1200); var r3 = s3.Read(); Console.WriteLine("     here: " + string.Join(", ", r.Cards.ConvertAll(c => c.Name + (c.Small ? " (small)" : ""))) + " | through Windows: " + string.Join(", ", r3.Cards.ConvertAll(c => c.Name + (c.Small ? " (small)" : ""))) + " | " + r.CpuName); Check(!twice && r.Cards.Count == r3.Cards.Count, "both ways of asking find the same number of cards here (" + r.Cards.Count + "), none twice"); } Sensors.NoNvidia = false; }
        }

        // Whatever is picked in the remote, no text leaves its box or touches another one, and a damaged file is harmless.
        static void ReadyLooks()
        {
            var pixels = new ushort[Proto.W * Proto.H];
            for (int n = 0; n < Look.OwnLayout; n++)
            {
                var l = new Look(); l.UseMain(Look.LayoutText(n)); string title = Look.LayoutNames[n]; var boxes = l.BoxesShown(0);
                bool valid = l.ReadyIndex() == n && boxes.Length == new[] { 9, 7, 4, 4 }[n] && l.LowestContrast() >= 6;
                for (int i = 0; i < boxes.Length; i++)
                {
                    var b = boxes[i]; valid &= b.Left >= 0 && b.Top >= 0 && b.Right <= 480 && b.Bottom <= 320;
                    for (int j = 0; j < i; j++) valid &= !b.IntersectsWith(boxes[j]);
                }
                Check(valid && (n != 0 || l.Same(new Look())), title + ": the right boxes fit inside 480 by 320 without overlap");
                using (var f = new Face(l)) for (int kind = 0; kind < 3; kind++)
                {
                    var r = kind == 0 ? Reading.Demo() : kind == 1 ? new Reading { Time = new DateTime(2026, 12, 31, 23, 58, 0) } : Wide(false);
                    if (kind == 2) { r.FpsLow = 1288; r.NextF = -130; r.RainChance = 100; r.Ping = 999; }
                    f.Placed = new List<System.Drawing.RectangleF>(); f.Draw(r, 0, pixels); string error = null;
                    for (int i = 0; i < f.Placed.Count; i++)
                    {
                        var t = f.Placed[i]; bool inside = false;
                        foreach (var b in boxes) if (t.Left >= b.Left + 3 && t.Right <= b.Right - 3 && t.Top >= b.Top + 2 && t.Bottom <= b.Bottom - 2) inside = true;
                        if (!inside && error == null) error = " outside " + t;
                        for (int j = 0; j < i; j++) { var q = f.Placed[j]; if (q.Width > 0 && t.Width > 0 && System.Drawing.RectangleF.Intersect(q, t).Width > (kind == 2 ? 1.5f : 0) && error == null) error = " touching " + q + " and " + t; }
                    }
                    Check(error == null && f.Placed.Count >= boxes.Length, title + ": letters fit with " + new[] { "normal", "empty", "very wide" }[kind] + " readings" + error);
                }
            }
            var own = new Look(); own.Take("slot.lat1=up\nname.net=My network\nbox.U.0.time=7,7,140,34\nhide.L.1.body=1\nflames=0\nback=102030\nbrightness=65\nbox.L.0.time=5,4,111,40\n");
            string original = own.Text(), main = own.MainText(); bool kept = own.ReadyIndex() == Look.OwnLayout;
            for (int n = 0; n < 4; n++)
            {
                own.UseMain(Look.LayoutText(n)); var round = new Look(); round.Take(own.Text()); round.Put("turn", 2);
                kept &= own.ReadyIndex() == n && round["name.net"] == "My network" && round["slot.lat1"] == "up" && round.Box(0, "time").X == 7 && !own.Shown(1, "body") && !own.Is("flames") && own["back"] == "102030" && own.Num("brightness") == 65;
            }
            own.UseMain(main); Check(kept && own.Text() == original, "ready layouts preserve tall readings and titles, other pages, colors, brightness and flames, and restore my own exactly");
        }

        static void Looks()
        {
            ReadyLooks(); TeamChecks.Drawing(Check);
            string bad = null; int texts = 0; var o = new ushort[Proto.W * Proto.H]; var all = Stats.All; var slots = new[] { "fps1", "lat1", "cpu0", "cpu1", "cpu2", "cpu3", "cpu4", "gpu0", "gpu1", "gpu2", "gpu3", "gpu4", "ram1", "ram2", "net1", "net2", "disk1", "disk2" };
            for (int n = 0; n < all.Count * 4; n++)
            {
                var l = new Look(); l.Put("turn", n % 4); l.Put("fahrenheit", n % 3 == 0); l.Put("weather_celsius", n % 2 == 0); if (n % 5 == 0) l["drive"] = "Z"; for (int k = 0; k < slots.Length; k++) l["slot." + slots[k]] = all[(n + k * 5) % all.Count].Id;
                if (n % 4 < 2 && n % 8 > 3) foreach (var id in Look.Boxes(0)) { var b = l.Box(0, id); double by = 0.6 + n % 7 * 0.15; b.Width = (int)(b.Width * by); b.Height = (int)(b.Height * (n % 3 == 0 ? by : 1)); l.Put(0, id, b); }
                using (var f = new Face(l)) for (int page = 0; page < (n < 12 ? Face.Pages : 1); page++) for (int kind = 0; kind < 2; kind++)
                        {
                            f.Placed = new List<System.Drawing.RectangleF>(); f.Draw(kind == 0 ? Reading.Demo() : Wide(false), page, o);
                            for (int i = 0; i < f.Placed.Count; i++)
                            {
                                var t = f.Placed[i]; texts++; bool inside = false; if (n % 8 > 3 && n % 4 < 2) inside = true;
                                foreach (var b in l.BoxesShown(page)) if (t.Left >= b.Left + 3 && t.Right <= b.Right - 3 && t.Top >= b.Top + 2 && t.Bottom <= b.Bottom - 2) inside = true;
                                if (!inside && bad == null) bad = "look " + n + " page " + page + " kind " + kind + " text " + i + " leaves its box " + t;
                                if (n % 8 < 4 || n % 4 > 1) for (int j = 0; j < i; j++) { var q = f.Placed[j]; if (q.Width > 0 && t.Width > 0 && System.Drawing.RectangleF.Intersect(q, t).Width > (kind == 0 ? 0 : 1.5f) && bad == null) bad = "look " + n + " page " + page + " kind " + kind + " texts " + j + " " + q + " and " + i + " " + t + " touch"; }
                            }
                        }
            }
            Check(bad == null, texts + " pieces of text fit with other readings, sizes and orientations" + (bad == null ? "" : ": " + bad));
            var one = new Look(); one.Put("turn", 2); one.Put("brightness", 55); one.Put("back", System.Drawing.Color.FromArgb(10, 20, 30)); one.Put(0, "cpu", new System.Drawing.Rectangle(-50, 900, 5000, 3)); one["name.cpu"] = "My = CPU"; var two = new Look(); two.Take(one.Text()); bool ok = one.Same(two) && one.Mark == two.Mark && two.Box(0, "cpu").Right <= 320 && two.Box(0, "cpu").Bottom <= 480 && two["name.cpu"] == "My = CPU";
            var odd = new Look(); odd.Take("turn=9\nbrightness=-4\nback=red\nbox.L.0.cpu=1,2\nbox.L.9.cpu=1,2,3,4\nslot.cpu1=nonsense\nflame_file=..\\..\\x.loop\nhide.L.0.cpu=7\n\0\0garbage\n=\nzzz=1\nflame_speed=99999999999999\nname.cpu=" + new string((char)65, 500)); ok &= odd.Same(new Look());
            var night = new Look(); night.Put("night", true); ok &= night.BrightnessAt(new DateTime(2026, 1, 1, 23, 0, 0)) == 50 && night.BrightnessAt(new DateTime(2026, 1, 1, 6, 59, 0)) == 50 && night.BrightnessAt(new DateTime(2026, 1, 1, 7, 0, 0)) == 100;
            Check(ok, "settings survive saving and reading, and damaged ones fall back to the normal look");
            string rest = Path.Combine(Path.GetTempPath(), "firepanel-rest-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(rest); ok = !UsbRest.Off(rest); File.WriteAllText(Path.Combine(rest, "screens.ini"), "# x\r\nusb=0\r\nplace=1,2,300,400\r\n"); ok &= UsbRest.Off(rest); File.Delete(Path.Combine(rest, "screens.ini")); ok &= !UsbRest.Off(rest); Directory.Delete(rest);
            for (int turn = 0; turn < 4; turn++) for (int page = 0; page < Face.Pages; page++) { var l = new Look(); l.Put("turn", turn); if (page == 2) l.Put("plain", true); l["back"] = "0A1E46"; l["flame_color"] = "2C7CFF"; UsbRest.Dark(l).PaintFlames(100); using (var f = new Face(UsbRest.Dark(l))) { f.Draw(Reading.Demo(), page, o); f.Release(page); f.Burn(null, page, o); foreach (var c in o) if (c != 0) ok = false; } }
            new Look().PaintFlames(100); Check(ok, "a USB screen that is turned off stays completely black on every page, and comes back");
            // Every flame colour gets brighter step by step on every background, which the smooth movement relies on.
            ok = true; foreach (var back in new[] { "000000", "0A1E46", "FFFFFF", "808080", "FF0000" }) foreach (var flame in new[] { "", "0000FF", "00FF00", "FF00FF", "FFFFFF", "010101" }) { var l = new Look(); l["back"] = back; l["flame_color"] = flame; l.PaintFlames(100); double last = -1; for (int b = 0; b <= 156; b += 4) { int now = FireLoop.Bright(FireLoop.OfBright(b, 1, 1, false)); if (now < last - 1) ok = false; last = now; } }
            new Look().PaintFlames(100); Check(ok && FireLoop.Ground == 0, "every flame colour gets brighter step by step on every background");
        }

        static void CarefulMode()
        {
            int good = 0, tried = 0; long worst = 0, most = 0; string bad = "";
            foreach (var kind in new[] { "gen31", "partial" }) foreach (bool keep in new[] { false, true }) foreach (int at in new[] { 310, 340, 341, 420 })
            {
                var r = new Rig(); r.S.Thrifty = true; r.S.Calm = true; r.Sim.KeepPartialOnReopen = keep; r.Sim.Fault = kind; r.Sim.FaultAtWrite = at; tried++; var none = new bool[r.Frame.Length]; long mark = 0, from = -1, bytes = 0; bool rested = false;
                for (int n = 0; n < 2400; n++)
                {
                    if (n % 20 == 0) for (int i = 0; i < 6; i++) { int c = r.Rnd.Next(300 * 300); for (int k = 0; k < 40; k++) r.Frame[c + k] ^= 0x7BEF; }
                    if (r.S.NeedsAll) r.S.Step(r.Frame, none, 1800); else r.S.Numbers(r.Frame, none, 1, 2600); r.S.Renew(); r.T += 50;
                    if (r.S.Reconnects > 0 && r.S.Careful) { rested = r.S.FireResting; if (from < 0) { from = r.T; mark = r.S.BytesSent; } else if (r.T - from >= 1000) { most = Math.Max(most, (r.S.BytesSent - mark) * 1000 / (r.T - from)); from = r.T; mark = r.S.BytesSent; } }
                }
                for (int n = 0; n < 100; n++) { r.S.Numbers(r.Frame, none, 1, 2600); r.T += 50; } bytes = r.S.BytesSent; worst = Math.Max(worst, r.S.LastRecoveryMs);
                if (r.S.Failures == 1 && r.S.Recoveries == 1 && Same(r.Sim.Screen, r.Frame) && r.Sim.BadCommands == 0 && rested && !r.S.FireResting) good++; else bad += " " + kind + keep + at + ":" + r.S.Failures + "/" + r.S.Recoveries + "/" + Same(r.Sim.Screen, r.Frame) + "/" + r.Sim.BadCommands;
            }
            Check(good == tried && worst < 4000 && most < 13000, "after a dropout it goes on within " + worst + " ms at no more than " + most / 1000 + " KB/s, and every pixel is right (" + good + " of " + tried + bad + ")");
            var q = new Rig(); q.S.Thrifty = true; q.S.BeCareful(300000); int turns = 0; long b = 0; while (q.S.NeedsAll && turns < 2000) { q.S.Step(q.Frame, null, 1800); q.T += 50; turns++; if (turns == 40) b = q.S.BytesSent; }
            Check(b < 26000 && turns > 400 && turns < 900 && Same(q.Sim.Screen, q.Frame) && q.Notes.FindAll(delegate (string s) { return s.StartsWith("Connected."); }).Count == 1, "a start in troubled times draws the picture slowly (" + turns / 20 + " s)");
            q = new Rig(); q.S.Thrifty = true; q.S.Calm = true; q.Tick(50); int fails = 0; for (int n = 0; n < 5; n++) { q.Sim.Fault = "partial"; q.Sim.KeepPartialOnReopen = true; q.Sim.FaultCount = 1; q.Sim.FaultAtWrite = q.Sim.WritesSeen + 3 + n; for (int i = 0; i < 120; i++) { for (int k = 0; k < 60; k++) q.Frame[i * 960 + k] ^= 0x7BEF; if (q.S.NeedsAll) q.S.Step(q.Frame, null, 1800); else q.S.Numbers(q.Frame, new bool[q.Frame.Length], 1, 2600); q.S.Renew(); q.T += 50; } fails = (int)q.S.Failures; }
            q.Sim.FaultAtWrite = -1; for (int i = 0; i < 1400; i++) { if (q.S.NeedsAll) q.S.Step(q.Frame, null, 1800); else q.S.Numbers(q.Frame, new bool[q.Frame.Length], 1, 2600); q.S.Renew(); q.T += 50; }
            Check(fails == 5 && Same(q.Sim.Screen, q.Frame) && q.Sim.BadCommands == 0 && q.S.Recoveries == 1, "five dropouts shortly after each other end in a right picture (" + fails + " " + Same(q.Sim.Screen, q.Frame) + " " + q.Sim.BadCommands + " " + q.S.Recoveries + ")");
        }

        static void Relaxing()
        {
            var r = new Rig(); r.S.Thrifty = true; r.S.BeCareful(300000); while (r.S.NeedsAll) { r.S.Step(r.Frame, null, 1800); r.S.Relax(); r.T += 50; } bool ok = r.S.FireResting && r.T < 45000; while (r.T < 44900) { r.S.Relax(); r.T += 50; } ok &= r.S.FireResting; r.T = 45100; r.S.Relax(); ok &= !r.S.FireResting && !r.S.Careful;
            Check(ok, "with a calm graphics card the flames move again after 45 seconds, never before the picture is complete");
        }

        static void Resets()
        {
            string f = Path.Combine(Path.GetTempPath(), "FirePanelReset" + Process.GetCurrentProcess().Id + ".txt"); var t = new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);
            try { bool ok = Program.MayReset(f, t) && !Program.MayReset(f, t.AddSeconds(29)) && Program.MayReset(f, t.AddSeconds(30)) && Program.MayReset(f, t.AddSeconds(60)) && !Program.MayReset(f, t.AddSeconds(239)) && ScreenReset.Wait(f, t.AddSeconds(120)) == 120 && Program.MayReset(f, t.AddSeconds(240)) && !Program.MayReset(f, t.AddSeconds(270)) && Program.MayReset(f, t.AddMinutes(30)); File.WriteAllText(f, "nonsense"); ok &= Program.MayReset(f, t) && ScreenReset.Wait(f + "x", t) == 0; File.WriteAllText(f, t.ToString("o")); ok &= Math.Abs(ScreenReset.Ago(f, t.AddSeconds(12)) - 12) < 0.01; Check(ok, "a frozen screen is reset at once, again after 30 s, and after three times in ten minutes only every three minutes"); } finally { try { File.Delete(f); } catch (Exception) { } }
            long ms = 0; var sim = new SimPanel { Fault = "gen31", FaultAtWrite = 1, FaultCount = 5 }; var s = new Sender(sim, 100, delegate { return ms; }, delegate (int n) { ms += n; }, delegate { }); var pic = new ushort[Proto.W * Proto.H]; int most = 0;
            for (int i = 0; i < 4000 && s.Recoveries == 0; i++) { s.Step(pic); most = Math.Max(most, s.Row); ms += 50; } Check(most == 5 && s.Row == 0, "failures in a row are counted, and forgotten after a complete picture");
            var gone = new Lost(); Func<bool, int, long, long, int> count = delegate (bool on, int plugged, long from, long to) { int n = 0; for (long m = from; m < to; m += 1000) if (gone.Now(on, plugged, m)) n++; return n; };
            Check(Lost.Settled(true, 12000, 120000) && !Lost.Settled(true, 11999, 120000) && !Lost.Settled(false, 119999, 120000) && Lost.Settled(false, 120000, 120000) && Lost.Settled(true, 1, 0) && !SerialLink.FailedEnumeration(Path.Combine(Path.GetTempPath(), "no-such-place.txt")), "a screen that is on its port but does not say what it is waits 12 s after a start, any other two minutes");
            Check(count(false, 2, 0, 60000) == 0 && count(true, 0, 60000, 70000) == 0 && count(false, 0, 70000, 90000) == 0 && count(false, 1, 90000, 97000) == 0 && count(false, 1, 97000, 100000) == 1 && count(true, 0, 100000, 101000) == 0 && count(false, 2, 101000, 300000) == 1, "a screen that Windows lost is reset after 8 s, once when it is gone, never when it was not there from the start");
            long mm = 0; var glass = new SimPanel(); var mend = new Sender(glass, 100, delegate { return mm; }, delegate (int n) { mm += n; }, delegate { }) { Thrifty = true }; var want = new ushort[Proto.W * Proto.H]; for (int i = 0; i < want.Length; i++) want[i] = (ushort)(i * 7 + 1); while (!mend.Step(want)) mm += 50; mm += 60000; for (int i = 0; i < 9000; i++) { mm += 50; mend.Step(want); mend.Renew(); }
            for (int i = 5000; i < 90000; i += 3) glass.Screen[i] = 0; long sentFrom = mend.BytesSent, since = mm; for (int i = 0; i < 12400; i++) { mm += 50; mend.Step(want); mend.Renew(); } bool healed = true; for (int i = 0; i < want.Length; i++) healed &= glass.Screen[i] == want[i];
            Check(healed && mend.Failures == 0 && glass.BadCommands == 0 && (mend.BytesSent - sentFrom) / (double)(mm - since) < 0.6, "damage the screen never told about is repaired within about ten minutes, for " + ((mend.BytesSent - sentFrom) / (double)(mm - since)).ToString("0.00") + " KB/s");
            foreach (string kind in new[] { "gen31", "partial" })
            {
                long hm = 0; var kept = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Fault = kind, FaultAtWrite = 1400, FaultCount = 3 }; var quick = new Sender(kept, 100, delegate { return hm; }, delegate (int n) { hm += n; }, delegate { }) { Thrifty = true }; var pic2 = new ushort[Proto.W * Proto.H];
                for (int i = 0; i < 1200; i++) { for (int j = 0; j < 400; j++) pic2[(i * 397 + j * 131) % pic2.Length] = (ushort)(i * 13 + j + 1); hm += 50; if (quick.Step(pic2)) quick.Renew(); } for (int i = 0; i < 1400; i++) { hm += 50; quick.Step(pic2); quick.Renew(); }
                bool same = true; for (int i = 0; i < pic2.Length; i++) same &= kept.Screen[i] == pic2[i]; Check(kept.LimitChanges == 1 && quick.Heals == 1 && quick.Failures == 0 && kept.Opens == 1 && quick.LastHealMs < 700 && same && kept.BadCommands == 0, kind + " on a port that stays open: healed in " + quick.LastHealMs + " ms without a new connection, the picture is right");
            }
            foreach (int spell in new[] { 4000, 2600, 1300 })
            {
                long hm = 0; var deaf = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Timed = true, Spell = spell }; var lines = new List<string>(); var s3 = new Sender(deaf, 100, delegate { return hm; }, delegate (int n) { hm += n; }, lines.Add) { Thrifty = true }; var pic3 = new ushort[Proto.W * Proto.H];
                for (int i = 0; i < 2500; i++) { for (int j = 0; j < 300; j++) pic3[(i * 397 + j * 131) % pic3.Length] = (ushort)(i * 13 + j + 1); hm += 40; if (s3.Step(pic3)) s3.Renew(); } bool spelled = s3.Spells; deaf.Spell = 0;
                for (int i = 0; i < 1500; i++) { hm += 40; s3.Step(pic3); s3.Renew(); } bool same = true; for (int i = 0; i < pic3.Length; i++) same &= deaf.Screen[i] == pic3[i];
                Check(spelled && !s3.Spells && s3.StepChecks > 20 && s3.StepLost == 0 && s3.Failures == 0 && deaf.Opens == 1 && same && deaf.BadCommands == 0 && deaf.Brightness == 0 && lines.Count < 12, "a frozen screen that takes " + spell + " bytes per opening: the picture goes on, " + deaf.Agains + " quick openings, no reset, right in the end, " + lines.Count + " lines in the log");
            }
            {
                // The screen loses its place: a command that never arrived, and one it only believed to have heard. Both must be noticed and put right without anyone doing anything.
                foreach (int way in new[] { 0, 1, 2 })      // 0: a lost command without the repeating, so the check has to find it. 1: with it, right even before anything is noticed. 2: it waits for a whole picture
                {
                    bool begs = way == 2; Sender.Repeat = way > 0;
                    long sm = 0; var odd = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Timed = true, Spell = 4000 }; var said = new List<string>(); var s6 = new Sender(odd, 100, delegate { return sm; }, delegate (int n) { sm += n; }, said.Add) { Thrifty = true }; var pic6 = new ushort[Proto.W * Proto.H]; for (int i = 0; i < pic6.Length; i++) pic6[i] = (ushort)(i * 7 + 3);
                    for (int i = 0; i < 1500; i++) { sm += 50; pic6[i % pic6.Length] = (ushort)(i + 1); if (s6.Step(pic6)) s6.Renew(); } long lost0 = s6.StepLost; if (begs) odd.Beg(); else odd.Deafen = 1; odd.Orientation = 2; long oddAt = sm, right = -1;
                    for (int i = 0; i < 1200 && right < 0; i++) { sm += 50; if (s6.Step(pic6)) s6.Renew(); bool good = odd.Orientation == 0 && !odd.Pending; for (int k = 0; k < pic6.Length && good; k++) good = odd.Screen[k] == pic6[k]; if (good && (way == 1 || s6.StepLost > 0)) right = sm - oddAt; } Sender.Repeat = true;
                    Check(lost0 == 0 && (way == 1 || s6.StepLost > 0) && s6.StepLost < 4 && right > 0 && right < 30000 && s6.Failures == 0, "a screen out of step (" + (begs ? "it waits for pixels that never come" : way == 1 ? "a command got lost, pieces are repeated" : "a command got lost") + ") is right again after " + right / 1000.0 + " s, turned back as well");
                }
                {
                    // Five minutes in which the line is slow although nothing is wrong: the check may ask once a minute, not each second, and afterwards all is quiet.
                    long sm = 0; var slow = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Timed = true, Spell = 4000 }; var said = new List<string>(); var s7 = new Sender(slow, 100, delegate { return sm; }, delegate (int n) { sm += n; }, said.Add) { Thrifty = true }; var pic7 = new ushort[Proto.W * Proto.H]; for (int i = 0; i < pic7.Length; i++) pic7[i] = (ushort)(i * 5 + 1);
                    for (int i = 0; i < 1500; i++) { sm += 50; pic7[i % pic7.Length] = (ushort)(i + 2); if (s7.Step(pic7)) s7.Renew(); } long lost0 = s7.StepLost; slow.Drag = true;
                    for (int i = 0; i < 6000; i++) { sm += 50; pic7[i % pic7.Length] = (ushort)(i + 3); if (s7.Step(pic7)) s7.Renew(); } long during = s7.StepLost; slow.Drag = false;
                    for (int i = 0; i < 2400; i++) { sm += 50; if (s7.Step(pic7)) s7.Renew(); } bool same = slow.Orientation == 0 && !slow.Pending; for (int i = 0; i < pic7.Length; i++) same &= slow.Screen[i] == pic7[i];
                    int honest = said.FindAll(x => x.Contains("does not tell")).Count, claims = said.FindAll(x => x.Contains("It is in step again")).Count;
                    Check(lost0 == 0 && during >= 1 && during <= 6 && s7.StepLost == during && honest >= 1 && claims == 0 && same && s7.Failures == 0, "a slow line is not taken for a screen out of step: " + during + " looks in five minutes, no false claim, the picture stays right");
                }
                {
                    // A minute in a game after a dropout, with numbers that change every second: a burst a second, not a little in each of the twenty turns, and the picture is right in the end.
                    long hm9 = 0; var calm9 = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Spell = 3500 }; var s9 = new Sender(calm9, 100, delegate { return hm9; }, delegate (int n) { hm9 += n; }, delegate { }) { Thrifty = true, Heavy = true, Calm = true }; s9.BeCareful(300000); var pic9 = new ushort[Proto.W * Proto.H]; var none9 = new bool[pic9.Length]; for (int i = 0; i < pic9.Length; i++) pic9[i] = (ushort)(i * 11 + 5);
                    while (s9.NeedsAll && hm9 < 90000) { hm9 += 50; s9.Step(pic9); } int busy = 0, turns9 = 0; bool hush = true; long worst9 = 0;
                    for (int i = 0; i < 1200; i++) { hm9 += 50; if (i % 20 == 0) for (int k = 0; k < 3500; k++) pic9[(i * 160 + k) % pic9.Length] = (ushort)(i * 31 + k); hush &= i < 60 || s9.Hush; long seen = calm9.WritesSeen; long t9 = s9.BytesSent; if (s9.Numbers(pic9, none9, 6, 2600)) s9.Renew(); turns9++; if (calm9.WritesSeen != seen) busy++; worst9 = Math.Max(worst9, s9.BytesSent - t9); }
                    for (int i = 0; i < 2400; i++) { hm9 += 50; if (s9.Numbers(pic9, none9, 6, 2600)) s9.Renew(); } bool same = true; for (int i = 0; i < pic9.Length; i++) same &= calm9.Screen[i] == pic9[i];
                    Check(hush && busy < 80 && worst9 < 40000 && same && s9.Failures == 0, "after a dropout in a game the numbers go out in one burst a second: " + busy + " of " + turns9 + " turns used the port, at most " + worst9 / 1000 + " KB, the picture is right " + hush + " " + same);
                }
                {
                    long tileTime=0;
                    var tilePanel=new SimPanel { KeepOpen=true, KeepPartialOnReopen=true, Spell=3500 };
                    var send=new Sender(tilePanel,100,delegate{return tileTime;},delegate(int tileDelay){tileTime+=tileDelay;},delegate{}) {Thrifty=true, Heavy=true, Calm=true};
                    send.BeCareful(1200000);
                    var image=new ushort[Proto.W*Proto.H]; var mask=new bool[image.Length];
                    for(int i=0;i<image.Length;i++) image[i]=(ushort)(i*11+5);
                    while(send.NeedsAll && tileTime<90000) { tileTime+=50; send.Step(image); }
                    while(send.Mended==0 && tileTime<200000) { tileTime+=50; if(send.Numbers(image,mask,1,2600)) send.Renew(); }
                    long start=tileTime; int updates=0;
                    tilePanel.Screen[0]^=65535;
                    while(tilePanel.Screen[0]!=image[0] && tileTime-start<360000) {
                        tileTime+=50;
                        if(tileTime-start>=updates*1000) {updates++; for(int j=16000;j<17000;j++) image[j]++;}
                        if(send.Numbers(image,mask,1,2600)) send.Renew();
                    }
                    Check(send.Hush && send.Mended>=601 && tilePanel.Screen[0]==image[0] && send.Failures==0 && tilePanel.BadCommands==0 && tileTime-start<360000, "silent damage in a still area repaired during game stats in "+(tileTime-start)+" ms, tiles "+send.Mended);
                }
                {
                    long tileTime=0;
                    var tilePanel=new SimPanel { KeepOpen=true, KeepPartialOnReopen=true, Spell=3500 };
                    var send=new Sender(tilePanel,100,delegate{return tileTime;},delegate(int tileDelay){tileTime+=tileDelay;},delegate{}) {Thrifty=true, Heavy=true, Calm=true};
                    send.BeCareful(1200000);
                    var image=new ushort[Proto.W*Proto.H]; var mask=new bool[image.Length];
                    for(int i=0;i<image.Length;i++) image[i]=(ushort)(i*11+5);
                    while(send.NeedsAll && tileTime<90000) { tileTime+=50; send.Step(image); }
                    
                    long start=tileTime; int updates=0;
                    tilePanel.Screen[0]^=65535;
                    while(tilePanel.Screen[0]!=image[0] && tileTime-start<360000) {
                        tileTime+=50;
                        if(tileTime-start>=updates*1000) {updates++; for(int j=16000;j<19500;j++) image[j]++;}
                        if(send.Numbers(image,mask,1,2600)) send.Renew();
                    }
                    Check(send.Hush && tilePanel.Screen[0]==image[0] && send.Failures==0 && tilePanel.BadCommands==0 && tileTime-start<250000, "busy stats from startup leave room for verification in "+(tileTime-start)+" ms");
                }
                // The sudden "not functioning" asks for the reset at once, but only while the screen listens in short spells, and it is forgotten when the picture is back.
                foreach (int sp in new[] { 4000, 0 })
                {
                    long gm = 0; var hurt = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Timed = true, Spell = sp }; var s8 = new Sender(hurt, 100, delegate { return gm; }, delegate (int n) { gm += n; }, delegate { }) { Thrifty = true }; var pic8 = new ushort[Proto.W * Proto.H];
                    for (int i = 0; i < 200; i++) { gm += 50; pic8[i] = (ushort)(i + 1); if (s8.Step(pic8)) s8.Renew(); } bool before = s8.Gone; hurt.Fault = "gen31"; hurt.FaultCount = 100000; hurt.FaultAtWrite = hurt.WritesSeen; for (int i = 0; i < 100 && s8.Failures == 0; i++) { gm += 50; pic8[i] ^= 0x55; s8.Step(pic8); } bool then = s8.Gone; int rows = s8.Row; hurt.FaultCount = 0; for (int i = 0; i < 3000; i++) { gm += 50; if (s8.Step(pic8)) s8.Renew(); }
                    Check(!before && then == (sp > 0) && rows == 1 && !s8.Gone && s8.Connected, sp > 0 ? "a screen that suddenly stops working for Windows is reset after the first failure" : "a normal screen gets its usual tries first");
                }
                // A new page: only what differs, everything that differs, and far less than before.
                {
                    var look7 = new Look(); long tm = 0; using (var f7 = new Face(look7)) { var one = new ushort[Proto.W * Proto.H]; var two = new ushort[one.Length]; var mid = new ushort[one.Length]; int worst = 0, wrong = 0, old7 = 0, seen = 0;
                        for (int p = 0; p < Face.Pages; p++)
                        {
                            f7.Draw(Reading.Demo(), p, one); f7.Release(p); f7.Burn(null, p, one); int next = (p + 1) % Face.Pages; f7.Draw(Reading.Demo(), next, two); f7.Release(next); f7.Burn(null, next, two); Array.Copy(two, mid, two.Length); f7.Bare(next, mid);
                            var sim7 = new SimPanel { KeepOpen = true }; var s7 = new Sender(sim7, 100, delegate { return tm; }, delegate (int n) { tm += n; }, delegate { }); s7.Step(one); long b7 = s7.BytesSent; s7.Step(mid, null, int.MaxValue, true); for (int i = 0; i < mid.Length; i++) if (sim7.Screen[i] != mid[i]) wrong++;
                            s7.Step(two, null, int.MaxValue, true); worst = Math.Max(worst, (int)(s7.BytesSent - b7)); for (int i = 0; i < two.Length; i++) if (sim7.Screen[i] != two[i]) wrong++;
                            // In between, no letter of the old page may be left: bright spots are only allowed where the new page has them too.
                            for (int i = 0; i < mid.Length; i++) { if (((one[i] >> 5) & 63) > 40) old7++; if (((mid[i] >> 5) & 63) > 40) seen++; }
                        }
                        Check(wrong == 0 && old7 > 5000 && seen == 0 && worst < Proto.W * Proto.H * 2, "a new page: the old numbers are gone before the new ones come, nothing is forgotten, at most " + worst / 1000 + " KB, less than one whole picture"); }
                }
                long hm = 0; var deaf = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Spell = 4000 }; var s4 = new Sender(deaf, 100, delegate { return hm; }, delegate (int n) { hm += n; }, delegate { }) { Thrifty = true }; var pic4 = new ushort[Proto.W * Proto.H];
                for (int i = 0; i < 3000; i++) { hm += 50; pic4[i % pic4.Length] = (ushort)(i + 1); if (s4.Step(pic4)) s4.Renew(); } bool spelled = s4.Spells;
                for (int i = 0; i < pic4.Length; i++) pic4[i] = (ushort)(i * 7 + 3); while (!s4.Step(pic4)) hm += 50; for (int i = 0; i < pic4.Length; i += 97) deaf.Screen[i] ^= 0x1234;      // a new page, and the screen misread many pieces of it
                s4.Recheck(); long from = hm, took = -1; while (took < 0 && hm - from < 60000) { hm += 50; if (s4.Step(pic4)) s4.Renew(); bool same = true; for (int i = 0; i < pic4.Length && same; i++) same = deaf.Screen[i] == pic4[i]; if (same) took = hm - from; else pic4[0]++; }
                {
                    long at = 0, whole = -1; var slow = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Spell = 4000 }; var s5 = new Sender(slow, 100, delegate { return at; }, delegate (int n) { at += n; }, delegate { }) { Thrifty = true }; s5.BeCareful(300000); while (whole < 0 && at < 90000) { at += 50; if (s5.Step(pic4) && !s5.NeedsAll) whole = at; }
                    while (s5.Careful && at < 90000) { at += 50; for (int i = 0; i < 300; i++) pic4[20000 + i]++; s5.Step(pic4); s5.Renew(); s5.Relax(); } bool same = true; for (int i = 0; i < pic4.Length; i++) same &= slow.Screen[i] == pic4[i]; Check(whole > 0 && whole < 8000 && at < 15000 && same, "a frozen screen has its whole picture " + whole / 1000.0 + " s after a restart, and the flames after " + at / 1000.0 + " s");
                }
                {
                    foreach (int sp in new[] { 1300, 1800, 2500, 3500, 4000 }) foreach (int gulp in new[] { 64, 128 }) foreach (bool again in sp == 3500 ? new[] { false, true } : new[] { true })
            {
                Sender.Repeat = again; long at = 0; var dull = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Spell = sp, Swallow = gulp }; var s10 = new Sender(dull, 100, delegate { return at; }, delegate (int n) { at += n; }, delegate { }) { Thrifty = true }; var p10 = new ushort[Proto.W * Proto.H]; var dice = new Random(5);
                for (int i = 0; i < p10.Length; i++) p10[i] = (ushort)(i * 11 + 0x7965); for (int i = 0; i < 40; i++) { at += 50; s10.Step(p10); } dull.Orientation = 2; long turned = at, upright = -1;
                for (int i = 0; i < 1500; i++) { at += 50; int x = dice.Next(Proto.W - 30), y = dice.Next(40, Proto.H - 30), w = dice.Next(1, 24), h = dice.Next(1, 20); for (int yy = 0; yy < h; yy++) for (int xx = 0; xx < w; xx++) p10[(y + yy) * Proto.W + x + xx] = (ushort)dice.Next(65536); s10.Step(p10); if (upright < 0 && dull.Orientation == 0) upright = at - turned; }
                for (int i = 0; i < 60; i++) { at += 50; for (int k = 0; k < 3200; k++) p10[k] = (ushort)(i * 31 + k); s10.Step(p10); }      // the last pieces go out again at the next stop, so the top is left out of the count
                int wrong = 0; for (int i = 12800; i < p10.Length; i++) if (dull.Screen[i] != p10[i]) wrong++; Sender.Repeat = true;
                string told = "spells of " + sp + ", " + gulp + " bytes lost before each stop: " + wrong + " points wrong, " + dull.BadCommands + " misread commands, upright after " + upright + " ms, " + s10.Repeated + " pieces again, failures " + s10.Failures;
                if (again) Check((wrong == 0 && dull.BadCommands <= 1 || sp < 1800) && upright >= 0 && upright < 12000 && s10.Failures == 0, told); else Console.WriteLine("      without repeating, " + told);
            }
            int cutOff = 0; for (int stop = 3; stop < 60; stop++) { long at = 0; Sender s6 = null; var half = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Spell = 4000 }; int left = -1; s6 = new Sender(half, 100, delegate { return at; }, delegate (int n) { at += n; }, delegate { }) { Thrifty = true }; s6.Wait = delegate { if (left > 0 && --left == 0) s6.Halt = true; }; while (at < 9000) { at += 50; pic4[at % 9000]++; s6.Step(pic4); } left = stop; for (int i = 0; i < pic4.Length; i++) pic4[i] += 5; s6.Step(pic4); if (half.Pending || s6.Failures > 0) cutOff++; } Check(cutOff == 0, "stopping never leaves a piece half sent, cut off: " + cutOff + " of 57");
                }
                Check(spelled && took > 0 && took < 25000 && s4.Failures == 0, "pieces the screen misread in a new picture are right again after " + took / 1000.0 + " s");
            }
            string rf = Path.Combine(Path.GetTempPath(), "FirePanelReset" + Process.GetCurrentProcess().Id + "b.txt"); try { for (int i = 0; i < 6; i++) Program.MayReset(rf, t.AddMinutes(i * 4)); var last = t.AddMinutes(20); Check(ScreenReset.Wait(rf, last.AddSeconds(100), false) == 200 && ScreenReset.Lately(rf, last) == 6 && ScreenReset.Lately(rf, last.AddMinutes(20)) == 3 && ScreenReset.Wait(rf, last.AddSeconds(59), true) == 1 && ScreenReset.Wait(rf, last.AddSeconds(60), true) == 0, "when resets do not last: every five minutes under load, every minute once the PC is calm");
                    ScreenReset.Fast = true; try { File.Delete(rf); bool fast = ScreenReset.May(rf, t); for (int i = 1; i < 30; i++) fast &= !ScreenReset.May(rf, t.AddSeconds(i * 26 - 1)) && ScreenReset.May(rf, t.AddSeconds(i * 26)); fast &= ScreenReset.Wait(rf, t.AddSeconds(29 * 26 + 26)) == 34 && ScreenReset.May(rf, t.AddSeconds(29 * 26 + 60)) && ScreenReset.Wait(rf, t.AddMinutes(48)) == 0; Check(fast, "on WinUSB a frozen screen is reset again after 26 s, and less often only after thirty times"); } finally { ScreenReset.Fast = false; File.Delete(rf); for (int i = 0; i < 6; i++) Program.MayReset(rf, t.AddMinutes(i * 4)); } ScreenReset.Worked(rf, last.AddSeconds(40)); bool again = ScreenReset.Wait(rf, last.AddSeconds(119), false) == 1 && ScreenReset.Wait(rf, last.AddSeconds(120), false) == 0; File.WriteAllLines(rf, new[] { t.AddMinutes(-3).ToString("o"), t.AddMinutes(-2).ToString("o"), t.ToString("o") }); ScreenReset.Worked(rf, t.AddSeconds(30)); again &= ScreenReset.Wait(rf, t.AddSeconds(59), false) == 1 && ScreenReset.Wait(rf, t.AddSeconds(60), false) == 0; File.WriteAllLines(rf, Array.ConvertAll(new[] { last.AddMinutes(-20), last.AddMinutes(-16), last.AddMinutes(-12), last.AddMinutes(-8), last.AddMinutes(-4), last }, delegate (DateTime x) { return x.ToString("o"); })); ScreenReset.Worked(rf, last.AddSeconds(-40)); Check(again && ScreenReset.Wait(rf, last.AddSeconds(100), false) == 200, "a reset that brought the picture back may come again after a minute, also in a game, and after two when it was often"); File.Delete(rf + ".ok");
                    foreach (bool heavy in new[] { true, false }) { long at = 0, whole = -1; var hard = new SimPanel { KeepOpen = true, KeepPartialOnReopen = true, Spell = 4000 }; var s8 = new Sender(hard, 100, delegate { return at; }, delegate (int n) { at += n; }, delegate { }) { Thrifty = true, Heavy = heavy, Calm = heavy }; s8.BeCareful(300000); var pic8 = new ushort[Proto.W * Proto.H]; for (int i = 0; i < pic8.Length; i++) pic8[i] = (ushort)(i * 3 + 1);
                        while (whole < 0 && at < 90000) { at += 50; if (s8.Step(pic8) && !s8.NeedsAll) whole = at; } bool same = true; for (int i = 0; i < pic8.Length; i++) same &= hard.Screen[i] == pic8[i]; Check(whole > 0 && whole < 20000 && (!heavy || whole > 7000) && same && s8.Failures == 0 && (heavy ? hard.Hasty >= Sender.Patient : hard.Hasty == 2), (heavy ? "in a game" : "on the desktop") + " the picture is back " + whole / 1000.0 + " s after a reset"); } } finally { try { File.Delete(rf); } catch (Exception) { } }
            Check(Sitter.Wanted(0) && Sitter.Wanted(3) && !Sitter.Wanted(-1) && !Sitter.Wanted(1) && !Sitter.Wanted(6) && !Sitter.Wanted(7) && !Sitter.Wanted(9) && !Sitter.Wanted(unchecked((int)0xE0434352)), "only an end in good order stays an end");
            foreach (int code in new[] { unchecked((int)0x8007001F), unchecked((int)0x80070079), unchecked((int)0x80131620), unchecked((int)0x800703E3) })
            {
                long at = 0; var shut = new Sender(new ShutPanel { Code = code }, 100, delegate { return at; }, delegate (int n) { at += n; }, delegate { }); while (at < 40000 && shut.Row < 4) { shut.Step(pic); at += 50; } bool dead = code == unchecked((int)0x8007001F) || code == unchecked((int)0x80070079);
                Check(dead ? shut.Row == 4 && at < 20000 : shut.Row == 0, "a port that refuses to open with 0x" + code.ToString("X8") + (dead ? " counts as a freeze, noticed after " + at / 1000.0 + " s" : " does not count as a freeze"));
            }
        }

        static void Places_()
        {
            string file = Path.Combine(Path.GetTempPath(), "FirePanelTown" + Process.GetCurrentProcess().Id + ".ini"); var asked = new List<string>(); Spot pc = null;
            Func<string, string> net = u => { lock (asked) asked.Add(u); if (u.Contains("/points/")) return "{\"observationStations\": \"https://api.weather.gov/gridpoints/OKX/33,35/stations\"}"; if (u.EndsWith("/stations")) return "{\"stationIdentifier\": \"KNYC\"},{\"stationIdentifier\": \"KLGA\"}"; if (u.Contains("KNYC")) return "{\"timestamp\": \"" + DateTime.UtcNow.ToString("o") + "\", \"textDescription\": \"Light Snow\"}"; return "{\"current\":{\"temperature_2m\":" + (u.Contains("latitude=48.86") ? "50" : "20") + ",\"weather_code\":3,\"is_day\":1,\"wind_speed_10m\":3,\"wind_gusts_10m\":5}}"; };
            Func<string, bool> did = part => { lock (asked) return asked.Exists(x => x.Contains(part)); };
            try
            {
                bool lost, found, paris, back, off, set; using (var w = new Weather("", "", file, net, () => pc, 20))
                {
                    lost = Soon(() => w.Where.StartsWith("Windows does not share")) && w.Latest == null && !did("http"); pc = Spot.Of("40.71,-74.01", ""); Places.Save(file, Places.Auto);
                    found = Soon(() => w.Latest != null && w.Latest.Word == "Snowing") && w.Where.StartsWith("Automatic") && did("latitude=40.71&longitude=-74.01"); lock (asked) asked.Clear(); Places.Save(file, "48.86,2.35|Paris, France");
                    paris = Soon(() => w.Latest != null && w.Latest.F == 50) && w.Latest.Word == "Cloudy" && w.Where == "For Paris, France." && !did("weather.gov"); Places.Save(file, "rubbish"); back = Soon(() => w.Latest != null && w.Latest.F == 20); w.Ended();
                }
                File.Delete(file); lock (asked) asked.Clear(); using (var w = new Weather("off", "", file, net, () => pc, 20)) { off = Soon(() => w.Where == "Weather is switched off.") && !did("http"); w.Ended(); } Places.Save(file, Places.Off); lock (asked) asked.Clear(); int looks0 = 0; using (var w = new Weather("40.71,-74.01", "KNYC", file, net, () => { looks0++; return pc; }, 20)) { off &= Soon(() => w.Where == "Weather is switched off."); Thread.Sleep(150); off &= !did("http") && looks0 == 0 && w.Latest == null; Check(off && w.Latest == null && Stats.Find("wxnext").Value(new Reading(), null, new Look()) == "--" && Stats.Find("wxrain").Value(new Reading(), null, new Look()) == "--", "weather off: no location, no request and no forecast"); w.Ended(); } File.Delete(file); using (var w = new Weather("40.71,-74.01", "KNYC", file, net, () => null, 20)) set = Soon(() => w.Latest != null) && !did("/points/") && did("KNYC");
                bool gone1, far, stays; pc = Spot.Of("40.71,-74.01", ""); Places.Save(file, Places.Auto); var ahead = Steady.Ahead; try { using (var w = new Weather("", "", file, net, () => pc, 20)) { Soon(() => w.Latest != null); pc = null; Steady.Ahead += TimeSpan.FromHours(2); Thread.Sleep(300); stays = w.Where.StartsWith("Automatic") && w.Latest != null; Steady.Ahead += TimeSpan.FromHours(5); far = Soon(() => w.Latest == null) && w.Where.StartsWith("Windows does not share"); pc = Spot.Of("40.71,-74.01", ""); Steady.Ahead += TimeSpan.FromMinutes(2); Soon(() => w.Latest != null); pc = null; Places.Denied = true; Steady.Ahead += TimeSpan.FromMinutes(11); gone1 = Soon(() => w.Latest == null); Places.Denied = false; pc = Spot.Of("40.71,-74.01", ""); Steady.Ahead += TimeSpan.FromMinutes(2); gone1 &= Soon(() => w.Latest != null); pc = null; Places.Save(file, Places.Off); gone1 &= Soon(() => w.Where == "Weather is switched off."); lock (asked) asked.Clear(); Places.Save(file, Places.Auto); gone1 &= Soon(() => w.Where.StartsWith("Windows does not share")) && !did("http"); w.Ended(); } } finally { Places.Denied = false; Steady.Ahead = ahead; pc = null; File.Delete(file); }
                Check(stays && far && gone1, "a laptop does not show the weather of where it was yesterday, or after location was switched off" + (stays && far && gone1 ? "" : " " + stays + far + gone1));
                Check(lost && found && paris && back && off && set, "weather follows this PC, a picked city or settings.ini, anywhere in the world" + (lost && found && paris && back && off && set ? "" : " " + lost + found + paris + back + off + set));
            }
            finally { try { File.Delete(file); } catch (Exception) { } }
            var l = Places.Found("{\"results\":[{\"id\":1,\"name\":\"Springfield\",\"latitude\":39.8,\"longitude\":-89.64,\"country\":\"United States\",\"admin1\":\"Illinois\"},{\"id\":2,\"name\":\"Sydney\",\"latitude\":-33.87,\"longitude\":151.21,\"country\":\"Australia\"},{\"id\":3,\"name\":\"Nowhere\"}],\"generationtime_ms\":0.5}");
            Check(l.Count == 2 && l[0].ToString() == "Springfield, Illinois, United States" && l[1].Text == "-33.87,151.21|Sydney, Australia" && Places.Found("{\"generationtime_ms\":0.2}").Count == 0 && Places.Found("<html>").Count == 0 && Spot.Of("95,10", "") == null && Spot.Of("10,200", "") == null && Spot.Of("NaN,3", "") == null && Spot.Of("a,b", "") == null, "city search: right names and places, damaged answers are refused");
            string busy = file + ".busy"; int broken = 0; bool ended = false; var reader = new Thread(delegate () { while (!ended) { string s = Places.Read(busy); if (s != null && s != "" && !s.EndsWith("!")) broken++; } }) { IsBackground = true }; Places.Save(busy, "0!"); reader.Start(); bool saved = true; try { for (int i = 0; i < 200; i++) Places.Save(busy, new string((char)(65 + i % 26), 1000) + "!"); } catch (Exception) { saved = false; } ended = true; reader.Join(); try { File.Delete(busy); } catch (Exception) { }
            Check(saved && broken == 0, "saving works 200 times while another program keeps reading, and nothing is ever read half");
            bool was = Look.Metric; try { Look.Metric = true; bool c = new Look(new Dictionary<string, string>()).Is("weather_celsius"); Look.Metric = false; Check(c && !new Look(new Dictionary<string, string>()).Is("weather_celsius"), "outside temperature starts in Celsius or Fahrenheit, as the country uses it"); } finally { Look.Metric = was; }
        }

        static void OtherPcs()
        {
            Func<string, bool, bool, bool, Sensors.Net1> n = (name, up, card, way) => new Sensors.Net1 { Name = name, Up = up, Real = name != "Loopback", Card = card, Way = way };
            var home = new[] { n("Loopback", true, false, false), n("Ethernet", true, true, true), n("Wi-Fi", false, true, false) }; var laptop = new[] { n("Loopback", true, false, false), n("Ethernet", false, true, false), n("Virtual", true, true, false), n("My VPN", true, false, true), n("Wi-Fi", true, true, true) };
            Check(Sensors.PickNet("ethernet", home) == "Ethernet" && Sensors.PickNet("Ethernet", laptop) == "Wi-Fi" && Sensors.PickNet("", laptop) == "Wi-Fi" && Sensors.PickNet("Virtual", laptop) == "Virtual" && Sensors.PickNet("", new[] { laptop[3] }) == "My VPN" && Sensors.PickNet("x", new[] { laptop[0], laptop[1] }) == null && Sensors.PickNet("", new[] { new Sensors.Net1 { Name = "one", Up = true, Real = true, Way = true, Card = true }, new Sensors.Net1 { Name = "two", Up = true, Real = true, Card = true, Best = true } }) == "two", "the network in use is found, by cable or Wi-Fi");
            string lu = "luid_0x00000000_0x0000AB12", other = "luid_0x00000000_0x0000FF00", e3 = "pid_4_" + lu + "_phys_0_eng_0_engtype_3D", e4 = "pid_9_" + lu + "_phys_0_eng_0_engtype_3D", e5 = "pid_9_" + lu + "_phys_0_eng_1_engtype_Copy", x3 = "pid_4_" + other + "_phys_0_eng_0_engtype_3D"; Func<string, double> val = id => id == e3 ? 30 : id == e4 ? 25 : id == e5 ? 12 : 99; Func<string[], string[], double?> load = (now, was) => AnyGpu.Busiest(lu, now, was, val);
            Check(load(new[] { e3, e4, e5, x3 }, new[] { e3, e4, e5, x3 }) == 55 && load(new[] { x3 }, new[] { x3 }) == 0 && load(new[] { e3, x3 }, new[] { x3 }) == null && load(new[] { x3 }, new[] { e3, x3 }) == null && load(new[] { e3, e5 }, new[] { e5 }) == 12, "the load of an AMD or Intel card is only 0 when nobody uses it, not while nothing is known yet");
            Check(string.Join("", Sensors.Letters("0 C: D:")) == "CD" && string.Join("", Sensors.Letters("12 z:")) == "Z" && Sensors.Letters("3").Length == 0 && Sensors.Letters("_Total").Length == 0, "a disk with two drive letters shows both");
        }

        static void Working()
        {
            var h = new HardWork(); Func<double?, double?, Reading> r = delegate (double? w, double? l) { return new Reading { GpuWatts = w, GpuLoad = l }; };
            bool ok = !h.Now(false, null, 0) && !h.Now(false, r(30, 95), 1000) && h.Now(true, r(30, 20), 2000) && h.Now(false, r(230, 89), 3000) && h.Now(false, r(100, 50), 30000) && h.Now(false, r(40, 10), 49000) && !h.Now(false, r(40, 10), 50000)
                && !h.Now(false, r(100, 50), 51000) && h.Now(false, r(null, 90), 52000) && !h.Now(false, r(null, null), 72000);
            Check(ok, "the flames stay calm while the graphics card works hard, and for 20 seconds after");
        }

        // Changing numbers: old value, a blend, new value. Each step is complete, nothing else is touched, and it ends exactly right.
        // A screen that was cut off in the middle of a piece, and a fresh copy of the app that knows nothing of it.
        internal static string Repaired(int waits)
        {
            var sim = new SimPanel { KeepPartialOnReopen = true, Timed = true }; sim.Open(); if (waits > 0) { sim.Beg(); sim.Write(new byte[Proto.W * Proto.H * 2 - waits]); } sim.Close(); long t = 0; var s = new Sender(sim, 100, delegate { return t; }, delegate (int n) { t += n; }, delegate { }) { Thrifty = true };
            var pic = new ushort[Proto.W * Proto.H]; var dice = new Random(5); for (int i = 0; i < pic.Length; i++) pic[i] = (ushort)dice.Next(65536); for (int i = 0; i < 900; i++) { t += 50; if (s.Step(pic)) s.Renew(); }
            int wrong = 0; for (int i = 0; i < pic.Length; i++) if (sim.Screen[i] != pic[i]) wrong++; string bad = (wrong > 0 ? " " + wrong + " wrong points" : "") + (sim.BadCommands > 0 ? " " + sim.BadCommands + " misread commands" : "") + (!sim.Awake ? " not awake" : "") + (sim.Orientation != Proto.PortraitCommand()[6] - 100 ? " wrong way up" : ""); return bad == "" ? "" : " [waiting for " + waits + ":" + bad + "]";
        }
        static void Numbers()
        {
            var r = new Rig(); r.S.Step(r.Frame); var mask = new bool[r.Frame.Length]; for (int i = 0; i < mask.Length; i++) mask[i] = i % Proto.W < 62;
            var old = (ushort[])r.Sim.Screen.Clone(); Action<int, int, int, int, int> put = delegate (int x, int y, int w, int h, int c) { for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) r.Frame[j * Proto.W + i] = (ushort)c; };
            put(200, 100, 20, 30, 0xFFFF); put(200, 300, 20, 30, 0x07E0); for (int i = 0; i < 62; i++) r.Frame[i] ^= 0xFFFF;
            r.S.Halt = true; long before = r.S.Writes; r.S.Numbers(r.Frame, mask, 3, 2600); bool halted = r.S.Writes == before; r.S.Halt = false; bool whole = true, between = true; int turns = 0;
            var seen = (ushort[])r.Sim.Screen.Clone();
            for (; turns < 20 && (turns < 1 || r.S.Fading > 0 || !Same(seen, r.Sim.Screen)); turns++)
            {
                seen = (ushort[])r.Sim.Screen.Clone(); r.S.Numbers(r.Frame, mask, 3, 2600); r.T += 50;
                foreach (int y0 in new[] { 100, 300 }) { int changed = 0, moved = 0; for (int j = y0; j < y0 + 30; j++) for (int i = 200; i < 220; i++) { int k = j * Proto.W + i; if (seen[k] != r.Sim.Screen[k]) changed++; if (seen[k] != r.Frame[k]) moved++; int a = (old[k] >> 5) & 63, b = (r.Frame[k] >> 5) & 63, c = (r.Sim.Screen[k] >> 5) & 63; if (c < Math.Min(a, b) || c > Math.Max(a, b)) between = false; } if (changed > 0 && changed < moved * 0.8) whole = false; }
            }
            int wrong = 0; for (int i = 0; i < old.Length; i++) if (r.Sim.Screen[i] != (mask[i] ? old[i] : r.Frame[i])) wrong++;
            Check(halted && whole && between && turns >= 3 && turns < 20, "numbers change as a whole and fade over"); Check(wrong == 0 && r.Sim.BadCommands == 0, "faded numbers end exactly right and touch nothing else");
            Sender.DarkText = false; Func<int, int> green = c => (c >> 5) & 63; bool clean = Sender.Turn(0xFFFF, 0, 1, 3) == 0 && Sender.Turn(0xFFFF, 0, 2, 3) == 0 && green(Sender.Turn(0, 0xFFFF, 1, 3)) >= 46 && green(Sender.Turn(0, 0xFFFF, 2, 3)) >= 54 && Sender.Turn(0, 0xFFFF, 3, 3) == 0xFFFF && Sender.Turn(0xFFFF, 0, 1, 1) == 0 && Sender.Turn(0x8410, 0x8410, 1, 3) == 0x8410; Check(clean, "the old number goes at once and the new one is bright from its first step"); Check(Face.UnitsStay(), "a new value never moves its unit");
            // The two big temperatures, drawn as they are on the screen: the old digits dim in their full shape, then the new ones brighten. Never both at once, all digits together, and a newer value waits its turn.
            Look plainLook = new Look(new Dictionary<string, string>()); string badBig = ""; foreach (int turned in new[] { 0, 2 })
            {
                plainLook["turn"] = turned.ToString(); using (var bf = new Face(plainLook, 100))
                {
                    var big = new Rig(); big.S.Tall = plainLook.Upright; var rd = Reading.Demo(); rd.CpuTemp = rd.GpuTemp = 58; bf.Draw(rd, 0, false, big.Frame); var no = bf.FireArea(0); big.S.Solo = bf.Tubes(0); big.S.Step(big.Frame); int most = 0; bool flowed = false;
                    foreach (int to in new[] { 59, 63, 74, 71, 40, 49, 100, 9, 88 })
                    {
                        var was = (ushort[])big.Sim.Screen.Clone(); rd.CpuTemp = to; bf.Draw(rd, 0, false, big.Frame); int n = 0; bool soft = false;
                        for (; n < 40; n++)
                        {
                            big.S.Numbers(big.Frame, no, 3, 3600); big.T += 50; flowed |= big.S.Flowing; soft |= big.S.Flowing; int olds = 0, news = 0, low = 99, top = 0; if (big.S.Flowing) for (int i = 0; i < was.Length; i++) { if (no[i]) continue; int o = (was[i] >> 5) & 63, f = (big.Frame[i] >> 5) & 63, s = (big.Sim.Screen[i] >> 5) & 63; if (o > 61 && f < 3) { low = Math.Min(low, s); top = Math.Max(top, s); } if (o > 50 && f < 8 && s > 20) olds++; if (f > 40 && o < 8 && s > 20) news++; }
                            if (top - low > 2 && low < 99 && to != 88 && to != 100 && to != 9) badBig += " uneven at " + to; if (olds > 0 && news > 0 && to != 88) /* from one digit to two the small unit moves over by itself */ badBig += " both at " + to; bool same = true; for (int i = 0; i < was.Length && same; i++) same = no[i] || big.Sim.Screen[i] == big.Frame[i]; if (same && big.S.Fading == 0) break;
                        }
                        most = Math.Max(most, n); if (n >= 40) badBig += " not done at " + to; if (!soft) badBig += " not soft at " + to;
                    }
                    if (!flowed) badBig += " never flowed"; if (most > 14) badBig += " slow " + most; if (big.Sim.BadCommands > 0) badBig += " bad commands";
                    rd.CpuTemp = 58; bf.Draw(rd, 0, false, big.Frame); big.S.Numbers(big.Frame, no, 3, 3600); big.T += 50; big.S.Numbers(big.Frame, no, 3, 3600); rd.CpuTemp = 61; bf.Draw(rd, 0, false, big.Frame); for (int n = 0; n < 40; n++) { big.S.Numbers(big.Frame, no, 3, 3600); big.T += 50; } for (int i = 0; i < big.Frame.Length; i++) if (!no[i] && big.Sim.Screen[i] != big.Frame[i]) { badBig += " wrong after a newer value"; break; }
                }
            }
            Check(badBig == "", "the big temperatures keep their full shape while they change, evenly bright, never two over each other" + badBig);
            Sender.Direct = true; try
            {
                long dt = 0; var ds = new SimPanel(); var d1 = new Sender(ds, 100, delegate { return dt; }, delegate (int n) { dt += n; }, delegate { }) { Thrifty = true }; var dp = new ushort[Proto.W * Proto.H]; while (dt < 60000 && (!d1.Connected || d1.NeedsAll)) { dt += 50; d1.Step(dp); } bool well = d1.Connected && !d1.Gone;
                ds.Fault = "gen31"; ds.FaultCount = 1; ds.FaultAtWrite = ds.WritesSeen; for (int i = 0; i < 100 && d1.Failures == 0; i++) { dt += 50; dp[i] ^= 0x55; d1.Step(dp); } bool once = d1.Gone && d1.Row == 1; for (int i = 0; i < 1500; i++) { dt += 50; d1.Step(dp); } Check(well && once && !d1.Gone && d1.Connected, "on WinUSB a screen that stops working is reset after the first failure, and all is well after it came back");
            }
            finally { Sender.Direct = false; }
            string lost = ""; Sender.Direct = true; try { foreach (int waits in new[] { 0, 500, 2016, 40000, 300000 }) lost += Repaired(waits); } finally { Sender.Direct = false; } Check(lost == "", "after a repair a fresh start gives a clean picture, whatever the screen was still waiting for" + lost);
            Sender.Direct = Sender.Swift = true; try
            {
                // The PC switches the port off forty times, each time at another moment, and the helper switches it on again.
                long qt = 0; var qs = new SimPanel { KeepPartialOnReopen = true, Timed = true }; var q = new Sender(qs, 100, delegate { return qt; }, delegate (int n) { qt += n; }, delegate { }) { Thrifty = true }; var qp = new ushort[Proto.W * Proto.H]; var qd = new Random(9); for (int i = 0; i < qp.Length; i++) qp[i] = (ushort)qd.Next(65536); while (qt < 60000 && (!q.Connected || q.NeedsAll)) { qt += 50; q.Step(qp); }
                int healed = 0; long slowest = 0, swiftest = 0; bool rested = false; for (int k = 0; k < 40; k++)
                {
                    for (int j = 0; j < 40; j++) for (int i = 0; i < 90; i++) qp[(k * 11 % 400 + j) * Proto.W + 20 + k * 5 + i] = (ushort)qd.Next(65536); long fails = q.Failures; qs.Fault = k % 4 == 0 ? "gen31" : k % 4 == 1 ? "partial" : k % 4 == 2 ? "block" : "away"; qs.FaultCount = 1; qs.FaultAtWrite = (int)qs.WritesSeen + k % 9; for (int i = 0; i < 60 && q.Failures == fails; i++) { qt += 50; q.Step(qp); }
                    bool blink = q.Blink(); if (q.Failures == fails || blink == q.Gone || blink != (k % 4 == 3)) continue; long off = qt; if (!blink) q.Cycled = true; qt += 230; qs.PortCycle(); q.Soon(); for (int i = 0; i < 20 && !q.Connected; i++) { q.Step(qp); qt += 50; } if (q.Connected && !q.Gone && q.Row == 0) healed++; slowest = Math.Max(slowest, qt - off); if (!blink) swiftest = Math.Max(swiftest, qt - off); rested |= q.Careful || q.FireResting; for (int i = 0; i < 80; i++) { qt += 50; q.Step(qp); }
                }
                for (int i = 0; i < 900; i++) { qt += 50; if (q.Step(qp)) q.Renew(); } int off0 = 0; for (int i = 0; i < qp.Length; i++) if (qs.Screen[i] != qp[i]) off0++; Check(healed == 40 && slowest <= 700 && swiftest <= 300 && !rested && q.Drops == 0 && off0 == 0 && qs.BadCommands == 0, "when the PC switches the port off, the picture goes on within a second, forty times out of forty (" + healed + ", slowest " + slowest + " ms, with the helper " + swiftest + " ms, " + off0 + " wrong points, " + qs.BadCommands + " misread)");
                    // Repeated quick repairs turn the flames down, one alone does not, and they come back step by step.
                    Action hit = delegate { for (int i = 0; i < 3000; i++) qp[20000 + i] = (ushort)qd.Next(65536); long f = q.Failures; qs.Fault = "gen31"; qs.FaultCount = 1; qs.FaultAtWrite = (int)qs.WritesSeen + 1; for (int i = 0; i < 60 && q.Failures == f; i++) { qt += 50; q.Step(qp); } if (!q.Blink()) q.Cycled = true; qt += 230; qs.PortCycle(); q.Soon(); for (int i = 0; i < 20 && !q.Connected; i++) { q.Step(qp); qt += 50; } };
                    int c0 = q.LimitFire(80), off1 = q.LimitFire(0); long b1 = q.BytesSent; q.RoomForFire(); for (int i = 0; i < 4000; i++) { if (q.RoomForFire()) q.BytesSent += 1500; qt += 5; } double rate = (q.BytesSent - b1) / 20000.0;
                    for (int i = 0; i < 130 && q.LimitFire(80) == 30; i++) qt += 1000; int c1 = q.LimitFire(80); for (int i = 0; i < 1500; i++) { qt += 1000; q.LimitFire(80); } int c2 = q.LimitFire(80); bool free2 = q.RoomForFire(); long f0 = q.Failures; hit(); int c3 = q.LimitFire(80); qt += 30000; hit(); int c4 = q.LimitFire(80); long struck = q.Failures - f0; qt += 400000; for (int i = 0; i < 3; i++) q.LimitFire(80); hit(); int c5 = q.LimitFire(80);
                    Check(c0 == 30 && off1 == 0 && rate > 50 && rate < 65 && c1 == 35 && c2 == 80 && free2 && c3 == 80 && struck == 2 && c4 == 30 && c5 == 35 && q.Connected && q.Drops == 0, "after two quick repairs within a minute the flames use less of the USB port and come back step by step (" + c0 + ", " + (int)Math.Round(rate) + " KB/s, " + c1 + ", " + c2 + ", " + c3 + ", " + struck + ", " + c4 + ", " + c5 + ")");
                // Closing a held write takes two seconds. The screen kept its picture, so it goes on at once. And when it was the cable after all, the empty screen is filled again by the pass that follows.
                foreach (bool empty in new[] { false, true })
                {
                    qs.Fault = "gen31"; qs.FaultCount = 1; qs.FaultAtWrite = (int)qs.WritesSeen; long knew = q.Failures; for (int i = 0; i < 60 && q.Failures == knew; i++) { qp[9000 + i] ^= 0x55; qt += 50; q.Step(qp); }
                    bool broke = q.Failures > knew; q.Cycled = true; qt += empty ? 3000 : 2550; if (empty) qs.PowerCycle(); else qs.PortCycle(); q.Soon(); for (int i = 0; i < 20 && !q.Connected; i++) { q.Step(qp); qt += 50; } bool atOnce = q.Connected && !q.NeedsAll;
                    for (int i = 0; i < 900; i++) { qt += 50; if (q.Step(qp)) q.Renew(); } int bad2 = 0; for (int i = 0; i < qp.Length; i++) if (qs.Screen[i] != qp[i]) bad2++;
                    Check(broke && atOnce && bad2 == 0 && qs.Awake && qs.Orientation >= 0 && qs.Brightness >= 0, "a repair that took " + (empty ? "3 s with an empty screen" : "2.5 s") + " goes on at once and ends with the right picture (" + bad2 + " wrong points)");
                }
                // A dropout every four seconds, so no pass over the picture is ever finished. A piece near the bottom that is wrong must be put right all the same.
                {
                    int spotAt = 470 * Proto.W + 300; for (int i = 0; i < 900; i++) { qt += 50; if (q.Step(qp)) q.Renew(); } qs.Screen[spotAt] ^= 0xFFFF; long wrongAt = qt; int hits = 0; bool right = false;
                    while (!right && qt - wrongAt < 60000)
                    {
                        long had3 = q.Failures; qs.Fault = "gen31"; qs.FaultCount = 1; qs.FaultAtWrite = qs.WritesSeen; for (int i = 0; i < 60 && q.Failures == had3; i++) { qp[9000 + i] ^= 0x55; qt += 50; q.Step(qp); }
                        q.Cycled = true; qt += 230; qs.PortCycle(); q.Soon(); hits++; for (int i = 0; i < 80 && !right; i++) { qt += 50; if (q.Step(qp)) q.Renew(); right = qs.Screen[spotAt] == qp[spotAt]; }
                    }
                    for (int i = 0; i < 900; i++) { qt += 50; if (q.Step(qp)) q.Renew(); } int left3 = 0; for (int i = 0; i < qp.Length; i++) if (qs.Screen[i] != qp[i]) left3++;
                    Check(right && hits >= 2 && qt - wrongAt < 85000 && left3 == 0 && qs.BadCommands == 0, "with a dropout every four seconds the bottom of the picture is put right too (after " + hits + " dropouts, " + left3 + " wrong points at the end)");
                }
                // Embers rise behind changing numbers, on both ways to stand, with a dropout now and then: they leave no trace, never touch a letter, and the numbers come out as without them.
                foreach (int stand in new[] { 0, 2 })
                {
                    var el = new Look(); el.Put("turn", stand); string badGlow = ""; int seen5 = 0, drops5 = 0, top5 = 0, near5 = 0; using (var ef = new Face(el))
                    {
                        long et = 0; var es = new SimPanel { KeepPartialOnReopen = true, Timed = true }; var e5 = new Sender(es, 100, delegate { return et; }, delegate (int n) { et += n; }, delegate { }) { Thrifty = true, Tall = el.Upright }; var ep = new ushort[Proto.W * Proto.H]; var er = Reading.Demo(); var rnd5 = new Random(4);
                        var em = new Embers(el.Upright ? 320 : 480, el.Upright ? 480 : 320, 40, 7); var dots5 = new Dot[60]; var sp = new Spark[40]; for (int i = 0; i < sp.Length; i++) sp[i] = new Spark(); ef.Draw(er, 0, ep); ef.Burn(null, 0, ep); var ground5 = ef.GroundOf(0); e5.Ground = ground5; int lamps5 = 0; long dark5 = 0;
                        while (et < 60000 && (!e5.Connected || e5.NeedsAll)) { et += 50; e5.Step(ep); }
                        for (int n = 0; n < 1400 && badGlow == ""; n++)
                        {
                            et += 50; if (n % 400 == 0) er.CpuName = n % 800 == 0 ? "" : "Intel Core i9-12900KF";      // with a name the title stands a little higher
                            if (n % 20 == 0) { er.CpuTemp = 40 + rnd5.Next(50); er.GpuTemp = 30 + rnd5.Next(50); er.CpuLoad = rnd5.Next(100); er.GpuWatts = rnd5.Next(300); er.RamUsed = rnd5.Next(320) / 10.0; ef.Draw(er, 0, ep); }
                            var area5 = ef.FireArea(0); ef.Burn(null, 0, ep); ef.Sparks(dots5, em.Fill(n * 0.05, dots5), 0, ep, sp); bool on = n % 300 < 270; e5.SparksAway(ep, area5, !on);
                            if (n % 170 == 90) { es.Fault = n % 340 == 90 ? "gen31" : "partial"; es.FaultCount = 1; es.FaultAtWrite = es.WritesSeen + 1 + n % 5; }
                            bool ok5 = e5.Connected && !e5.NeedsAll ? e5.Numbers(ep, area5, 3, 3600) : e5.Step(ep, area5, 1800); var lit5 = ef.Lamps(0, ep, 1); e5.Lit = lit5.Mask; lamps5 = lit5.Pieces; if (ok5 && on) e5.Glow(lit5, 0.05, 7, 44000, e5.Flowing ? 0 : 3400); if (ok5 && on) e5.Sparks(sp, ep, area5, e5.Flowing ? 2 : n % 2 == 0 ? 4 : 40); if (ok5) e5.Fire(ep, low5(ef.FireArea(0), e5.Sparked), 50); if (e5.Gone) { drops5++; e5.Cycled = true; et += 230; es.PortCycle(); e5.Soon(); continue; } if (!e5.Connected) continue;
                            seen5 = Math.Max(seen5, e5.SparksShown); if (e5.Fading == 0 && n % 20 == 19 && n % 400 > 30) for (int i = 0; i < ep.Length; i++)
                            {
                                if (e5.Sparked[i]) { if (!area5[i] && ep[i] != ground5[i]) badGlow = " on a letter"; if (i / Proto.W < 100) top5++; for (int b = -3; b <= 3 && !area5[i]; b++) for (int a = -3; a <= 3; a++) { int k = i + b * Proto.W + a; if (k < 0 || k >= ep.Length || area5[k] || ep[k] == ground5[k] || Math.Abs(k % Proto.W - i % Proto.W) > 3) continue; if (a * a + b * b < 2) badGlow = " an ember beside a letter"; near5++; b = 3; break; } continue; }
                                // Only orange glows: a white or cream letter has much more blue. And a glowing point never gets darker than readable.
                                if (lit5.Mask[i]) { int r5 = ep[i] >> 11, b5 = ep[i] & 31; if (area5[i] || b5 * 2 > r5 + 2) { badGlow = " glow on a wrong point at " + i % Proto.W + "," + i / Proto.W + " color " + ep[i].ToString("X4") + " fire " + area5[i]; break; } if (es.Screen[i] != ep[i]) dark5++; continue; }
                                if (!area5[i] && es.Screen[i] != ep[i]) { badGlow = " a trace at " + i % Proto.W + "," + i / Proto.W + " turn " + n; break; }
                            }
                            if (!on && n % 300 == 299 && e5.SparksShown > 0) badGlow = " did not go";
                        }
                        if (lamps5 < 60 || dark5 < 1000 || e5.GlowPieces < 500) badGlow += " no glow " + lamps5 + " " + dark5 + " " + e5.GlowPieces; e5.Lit = null; ef.Burn(null, 0, ep); for (int n = 0; n < 700; n++) { et += 50; if (!e5.Connected || e5.NeedsAll) e5.Step(ep, ef.FireArea(0), 1800); else { e5.SparksAway(ep, ef.FireArea(0), true); e5.Numbers(ep, ef.FireArea(0), 3, 3600); e5.Fire(ep, ef.FireArea(0), 50); e5.Renew(); } } int left5 = 0, card5 = 0, far5 = 0; string where5 = ""; for (int i = 0; i < ep.Length; i++) if (es.Screen[i] != ep[i] && (!ef.FireArea(0)[i] || 2 * Math.Abs((es.Screen[i] >> 11) - (ep[i] >> 11)) + Math.Abs(((es.Screen[i] >> 5) & 63) - ((ep[i] >> 5) & 63)) + Math.Abs((es.Screen[i] & 31) - (ep[i] & 31)) >= 7)) { left5++; if (!ef.FireArea(0)[i]) card5++; int d5 = Math.Abs(((es.Screen[i] >> 5) & 63) - ((ep[i] >> 5) & 63)); if (d5 > far5) { far5 = d5; where5 = i % Proto.W + "," + i / Proto.W + " screen " + es.Screen[i].ToString("X4") + " frame " + ep[i].ToString("X4"); } } if (left5 > 0) badGlow += " " + left5 + " points left, cards " + card5 + ", largest " + far5 + " at " + where5 + " connected " + e5.Connected + " all " + e5.NeedsAll + " resting " + e5.FireResting + " careful " + e5.Careful; if (es.BadCommands > 0) badGlow += " misread";
                    }
                    Check(badGlow == "" && seen5 >= 5 && drops5 >= 6 && near5 > 20, "embers rise right behind the numbers, borders and titles glow, and no trace is left, " + (stand == 0 ? "wide" : "upright") + " (up to " + seen5 + " at once, " + drops5 + " dropouts, " + near5 + " points close to a letter)" + badGlow);
                }
                // The breathing is judged in motion: every border and title is looked at in every turn for a minute. 0.20.2 was only checked in still pictures and looked glitchy.
                foreach (int kind in new[] { 0, 1, 2 })
                {
                    var bl = new Look(); if (kind == 1) bl.Put("turn", 2); bool inGame = kind == 2; string bad = ""; double shade7 = 0; var sums7 = new double[99]; double jump = 0, apart7 = 0, low7 = 1e9, high7 = 0; int names7 = 0, borders7 = 0, turns7 = 0, many7 = 0, worst7 = 0; using (var bf = new Face(bl))
                    {
                        long bt = 0; var bs = new SimPanel { Timed = true }; var b7 = new Sender(bs, 100, delegate { return bt; }, delegate (int n) { bt += n; }, delegate { }) { Thrifty = true, Tall = bl.Upright }; var bp = new ushort[Proto.W * Proto.H]; var br = Reading.Demo(); var rnd7 = new Random(9); bf.Draw(br, 0, bp); bf.Burn(null, 0, bp); b7.Ground = bf.GroundOf(0); while (bt < 60000 && (!b7.Connected || b7.NeedsAll)) { bt += 50; b7.Step(bp); }
                        double[] was7 = null, turnAt = null; int[] way = null, back7 = null;
                        for (int n = 0; n < 1300; n++)
                        {
                            bt += 50; if (n % 20 == 0) { br.CpuTemp = 40 + rnd7.Next(50); br.GpuTemp = 30 + rnd7.Next(50); br.CpuLoad = rnd7.Next(100); br.GpuWatts = rnd7.Next(300); bf.Draw(br, 0, bp); } bf.Burn(null, 0, bp); var area7 = bf.FireArea(0); b7.Numbers(bp, area7, 3, 3600); var set7 = bf.Lamps(0, bp, 1, inGame); b7.Lit = set7.Mask; b7.Glow(set7, 0.05, inGame ? 13 : 8, inGame ? 28000 : 54000, b7.Flowing ? 0 : 3000); if (n < 400) continue;
                            names7 = borders7 = 0; foreach (var o7 in set7.All) if (o7.Title) names7++; else if (!o7.Still) borders7++; many7 = set7.All.Count; if (was7 == null) { was7 = new double[many7]; turnAt = new double[many7]; way = new int[many7]; back7 = new int[many7]; } double least7 = 1, most7 = 0;
                            for (int k = 0; k < many7; k++)
                            {
                                var one = set7.All[k]; double sum7 = 0, lo = 0, hi = 0; foreach (var l in one.Parts) for (int q7 = 0; q7 < l.At.Length; q7++) { int c = bs.Screen[l.At[q7]], a = Face.Tone(one, l, q7, 0, 1), z = Face.Tone(one, l, q7, 1, 1); sum7 += 2 * (c >> 11) + (c >> 5 & 63); lo += 2 * (a >> 11) + (a >> 5 & 63); hi += 2 * (z >> 11) + (z >> 5 & 63); }
                                double v = (sum7 - lo) / (hi - lo); if (!one.Still) { least7 = Math.Min(least7, v); most7 = Math.Max(most7, v); } if (!one.Still) { low7 = Math.Min(low7, v); high7 = Math.Max(high7, v); if (turns7 > 0) shade7 = Math.Max(shade7, Math.Abs(sum7 - sums7[k]) / 2 / one.Points); } sums7[k] = sum7; if (turns7 > 0 && !one.Still) jump = Math.Max(jump, Math.Abs(v - was7[k]));
                                if (turns7 == 0) turnAt[k] = v; else if (way[k] >= 0 && v < turnAt[k] - 0.06) { way[k] = -1; back7[k]++; turnAt[k] = v; } else if (way[k] <= 0 && v > turnAt[k] + 0.06) { way[k] = 1; back7[k]++; turnAt[k] = v; } else if (way[k] >= 0 && v > turnAt[k] || way[k] <= 0 && v < turnAt[k]) turnAt[k] = v; was7[k] = v;
                            }
                            apart7 = Math.Max(apart7, most7 - least7); turns7++;
                        }
                        foreach (int b in back7) worst7 = Math.Max(worst7, b); int fair = (int)(turns7 * 0.05 / (inGame ? 13 : 8) * 2) + 3; if (worst7 > fair) bad += " flickers"; if (jump > 0.15) bad += " jumps"; if (apart7 > 0.5) bad += " not together"; if (low7 > 0.2 || high7 < 0.8 || low7 < -0.1 || high7 > 1.1) bad += " wrong range"; if (b7.Failures > 0 || bs.BadCommands > 0) bad += " trouble";
                    }
                    Check(bad == "" && names7 == borders7 - 4 && borders7 == bl.BoxesShown(0).Length, "borders and titles breathe together without a jump, " + (kind == 0 ? "wide" : kind == 1 ? "upright" : "in a game") + ": largest step " + jump.ToString("0.00") + ", that is " + shade7.ToString("0.0") + " of 63 shades, at most " + apart7.ToString("0.00") + " apart, from " + low7.ToString("0.00") + " to " + high7.ToString("0.00") + ", " + worst7 + " turning points in " + turns7 * 0.05 + " s, " + names7 + " titles, " + borders7 + " of " + bl.BoxesShown(0).Length + " borders" + bad);
                }
                // Large embers keep their light until they are over the upper edge, small ones are out before it, and there are as many of the one as of the other.
                foreach (int wide5 in new[] { 480, 320 })
                {
                    int high5 = 800 - wide5; var e6 = new Embers(wide5, high5, 36, 7); var d6 = new Dot[60]; var least = new float[36]; var end = new float[36]; string odd = ""; int over = 0; for (int i = 0; i < 36; i++) least[i] = 999; for (int n = 0; n < 24000; n++) { int c6 = e6.Fill(n * 0.02, d6); for (int i = 0; i < c6; i++) { if (d6[i].Heat < 40) continue; if (d6[i].Y < least[i]) least[i] = d6[i].Y; if (d6[i].Size > 1.5f && d6[i].Y > -8 && d6[i].Y < 10) { over++; if (d6[i].Heat < 120) odd = " a large one gets dark before it is out of sight"; } } }
                    int gone6 = 0, burnt = 0; for (int i = 0; i < 36; i++) if (least[i] < -8) gone6++; else if (least[i] > 10) burnt++; Check(odd == "" && gone6 == 18 && burnt == 18 && over > 100, "of 36 embers " + gone6 + " large ones leave at the top still glowing and " + burnt + " small ones burn out before, " + wide5 + " wide" + odd);
                }
                // The cable was out for half a minute: the screen comes back empty, so the old picture must not be trusted.
                qs.Fault = "away"; qs.FaultCount = 1; qs.FaultAtWrite = qs.WritesSeen; long had = q.Failures; for (int i = 0; i < 60 && q.Failures == had; i++) { qp[7000 + i] ^= 0x55; qt += 50; q.Step(qp); } bool cut = q.Failures > had; qt += 30000; qs.PowerCycle(); q.Soon(); for (int i = 0; i < 400 && (!q.Connected || q.NeedsAll); i++) { q.Step(qp); qt += 50; }
                int stale = 0; for (int i = 0; i < qp.Length; i++) if (qs.Screen[i] != qp[i]) stale++; Check(cut && q.Connected && stale == 0, "after half a minute without the cable the whole picture is sent again (" + stale + " wrong points)");
                // Twenty dropouts in a row, each about a second after the last, while the screen takes its picture in between: the quick repair goes on. When almost nothing gets through in between, it gives up after five.
                foreach (bool working in new[] { true, false })
                {
                    var burst = new Comeback(); int drops4 = 0; bool more = true; for (int k = 0; k < 20 && more; k++)
                    {
                        for (int i = 0; i < (working ? 20 : 2); i++) { burst.Watch(q, qt); if (working) for (int j = 0; j < 3000; j++) qp[60 * Proto.W + (k * 3000 + i * 500 + j) % 60000] = (ushort)qd.Next(65536); else qp[8000 + i] ^= 0x55; if (q.Step(qp, null, 6000) && working) q.Renew(); qt += 50; }
                        long had4 = q.Failures; qs.Fault = "gen31"; qs.FaultCount = 1; qs.FaultAtWrite = qs.WritesSeen; for (int i = 0; i < 60 && q.Failures == had4; i++) { qp[9000 + i] ^= 0x55; qt += 50; q.Step(qp); }
                        burst.Watch(q, qt); more = burst.More; if (!more) break; burst.Used(); drops4++; q.Cycled = true; qt += 230; qs.PortCycle(); burst.Back(qt); q.Soon(); for (int i = 0; i < 20 && !q.Connected; i++) { q.Step(qp); qt += 50; }
                    }
                    Check(working ? more && drops4 == 20 : !more && drops4 == 5, working ? "twenty quick dropouts in a row are all repaired without a restart (" + drops4 + ")" : "a screen that takes next to nothing between dropouts gets the stronger repair after five tries (" + drops4 + ")");
                    if (!q.Connected) { qs.PortCycle(); q.Soon(); } for (int i = 0; i < 900; i++) { qt += 50; if (q.Step(qp)) q.Renew(); }
                }
                // It opens but takes nothing: tried quickly a few times, then calmly.
                var quick = new Comeback(); qs.Fault = "away"; qs.FaultCount = int.MaxValue; qs.FaultAtWrite = 0; had = q.Failures; for (long end = qt + 60000; qt < end; qt += 20) { quick.Watch(q, qt); quick.Now(q, qt); qp[7000] ^= 0x55; q.Step(qp); } long many = q.Failures - had;
                qs.FaultCount = 0; for (int i = 0; i < 1500; i++) { quick.Watch(q, qt); quick.Now(q, qt); q.Step(qp); qt += 50; } Check(many >= 5 && many <= 40 && q.Connected && quick.More, "a screen that opens but takes nothing is not tried without end (" + many + " times in a minute), and works again afterwards");
            }
            finally { Sender.Direct = Sender.Swift = false; }
            string words = Path.Combine(Path.GetTempPath(), "FirePanelWords" + Process.GetCurrentProcess().Id); try
            {
                var lw = new LastWords { Folder = words }; for (int i = 0; i < 50; i++) { lw.Add(new byte[512]); lw.Good(); } lw.Add(new byte[6]); lw.Failed(); bool quiet = lw.Saved == 0; for (int i = 0; i < 300; i++) { var b = new byte[512]; b[0] = (byte)i; lw.Add(b); lw.Good(); } lw.Add(new byte[] { 7, 8 }); lw.Failed(); lw.Add(new byte[6]); lw.Failed();
                var fs = Directory.GetFiles(words); bool told = false; if (fs.Length == 1) using (var f = new BinaryReader(File.OpenRead(fs[0]))) { long good = f.ReadInt64(); int n = f.ReadInt32(), sum = 0; byte[] end = null; bool okEnd = true; for (int i = 0; i < n; i++) { f.ReadInt32(); int len = f.ReadInt32(); okEnd = f.ReadByte() == 1; end = f.ReadBytes(len); sum += len; } told = good == 300 && !okEnd && end.Length == 2 && end[1] == 8 && sum <= LastWords.Most && sum > 30000; }
                Check(quiet && told, "the last pieces before a freeze are kept, once per freeze");
            }
            finally { try { Directory.Delete(words, true); } catch (Exception) { } }
            // Everything changes again and again, also in the middle of a fade, with a failure on the way.
            for (int n = 0; n < 40; n++) { if (n % 3 == 0) put(100 + n * 3, 40 + n * 9, 24, 40, r.Rnd.Next(65536)); r.S.Numbers(r.Frame, mask, 3, 2600); r.T += 50; }
            for (int n = 0; n < 60; n++) { r.S.Numbers(r.Frame, mask, 3, 2600); r.T += 50; } wrong = 0; for (int i = 0; i < old.Length; i++) if (r.Sim.Screen[i] != (mask[i] ? old[i] : r.Frame[i])) wrong++;
            Check(wrong == 0 && r.S.Fading == 0 && r.Sim.BadCommands == 0, "numbers that change during a fade still end right");
        }

        static bool[] low5(bool[] area, bool[] without) { var o = (bool[])area.Clone(); for (int i = 0; i < o.Length; i++) if (without[i]) o[i] = false; return o; }
        static void Remote()
        {
            string name = @"Local\FirePanelRemoteTest" + Process.GetCurrentProcess().Id; var pic = new ushort[Proto.W * Proto.H]; var got = new ushort[pic.Length]; for (int i = 0; i < pic.Length; i++) pic[i] = (ushort)(i * 7);
            using (var display = new RemoteLink(name)) using (var remote = new RemoteLink(name))
            {
                bool quiet = display.Picked() == -1 && !remote.DisplayRunning; remote.Pick(3); bool once = display.Picked() == 3 && display.Picked() == -1; remote.Pick(9); bool odd = display.Picked() == -1;
                remote.Here(); display.Publish(pic, 3, true); remote.Picture(got); Check(quiet && once && odd, "the page changes once per press and never by itself"); Check(remote.DisplayRunning && remote.Connected && remote.Page == 3 && Same(pic, got), "the remote shows the same picture as the display");
                bool calm = !display.RestartAsked() && remote.RestartTaken; remote.AskRestart(); bool open = !remote.RestartTaken, one = display.RestartAsked() && !display.RestartAsked() && remote.RestartTaken; remote.AskRestart(); using (var next = new RemoteLink(name)) Check(calm && open && one && !next.RestartAsked(), "a restart is asked for once per press, and the next copy does not do it again");
                string here = Path.GetTempPath(); bool unknown = !remote.Elsewhere(here); display.Folder = here; bool same = !remote.Elsewhere(here) && !remote.Elsewhere(here.TrimEnd('\\').ToUpperInvariant()), other = remote.Elsewhere(Path.Combine(here, "another copy"));
                Check(unknown && same && other, "the remote of a second copy knows that the screen belongs to another folder");
                display.Leaving(); Check(!remote.DisplayRunning && !remote.Elsewhere(Path.Combine(here, "another copy")), "the remote notices when the display stops");
            }
        }
        public static int Run()
        {
            {
                bool okGuard=true;
                for(int len=0;len<=2050;len+=2){
                    byte[] sample=new byte[len];for(int k=0;k<len;k++)sample[k]=137;
                    int changes=Sender.ProtectBitmap(sample);
                    okGuard &= changes==(len+52)/64 && Sender.ProtectBitmap(sample)==0;
                    for(int k=0;k<len;k++) okGuard &= sample[k]==((k%64)==11?129:137);
                }
                for(int value=0;value<256;value++){
                    var probe=new byte[12];probe[11]=(byte)value;Sender.ProtectBitmap(probe);
                    okGuard &= probe[11]==(value==137?129:value);
                }
                Check(okGuard,"Rev A pixel filter is packet aligned, idempotent, exact on every other byte");
            }
            Flames(); Working(); Presses(); Resets(); Refill(); CarefulMode(); Relaxing(); Repairs(); Numbers(); Remote();
            Block();
            var c = Proto.Command(319, 479, 319, 479, 197);
            Check(c[0] == 79 && c[1] == 221 && c[2] == 244 && c[3] == 253 && c[4] == 223 && c[5] == 197, "command packing at the far corner");

            var r = new Rig(); bool all = true;
            for (int i = 0; i < 300; i++) all &= r.Tick(1000) && Same(r.Sim.Screen, r.Frame);
            Check(all && r.Sim.BadCommands == 0 && r.S.Failures == 0, "300 updates arrive exactly, no failures");
            Check(r.Sim.Awake && r.Sim.Orientation == 0 && r.Sim.Brightness == 0, "wake, orientation and brightness set");

            int good = 0, tried = 0; long worst = 0;
            foreach (string kind in new[] { "gen31", "partial" })
                for (int at = 1; at <= 420; at += (at < 12 ? 1 : 17))
                {
                    tried++; r = new Rig(); r.Sim.Fault = kind; r.Sim.FaultAtWrite = at;
                    for (int i = 0; i < 60; i++) r.Tick(250);
                    bool ok = r.S.Failures == 1 && r.S.Recoveries == 1 && Same(r.Sim.Screen, r.Frame) && r.Sim.Awake && r.Sim.Orientation == 0 && r.Sim.Brightness == 0; worst = Math.Max(worst, r.S.LastRecoveryMs);
                    if (ok) good++; else Check(false, kind + " at write " + at);
                }
            Check(good == tried && worst >= 3000 && worst <= 7000, good + " of " + tried + " different write failures all recover, slowest " + worst + " ms plus drawing time");

            r = new Rig(); r.Sim.KeepPartialOnReopen = true; r.Sim.Fault = "partial"; r.Sim.FaultAtWrite = 330;
            for (int i = 0; i < 40; i++) r.Tick(250);
            Check(Same(r.Sim.Screen, r.Frame) && r.Sim.Awake && r.Sim.Orientation == 0 && r.Sim.Brightness == 0, "panel that still waits for the rest of a block is repaired, settings included");

            foreach (string kind in new[] { "gone", "busy" })
            {
                r = new Rig(); r.Sim.Fault = kind; r.Sim.FaultAtWrite = 400; r.Sim.FaultCount = 5;
                for (int i = 0; i < 400; i++) r.Tick(250);
                Check(r.S.Recoveries == 1 && Same(r.Sim.Screen, r.Frame), kind + " for five attempts, then back");
            }

            r = new Rig(); r.Sim.Fault = "block"; r.Sim.FaultAtWrite = 400;
            for (int i = 0; i < 3600; i++) r.Tick(1000);
            long tries = r.S.Failures;
            Check(!r.S.Connected && tries > 300 && tries < 420, "blocked for an hour: " + tries + " attempts, none rushed");
            Check(r.Notes.FindAll(delegate (string s) { return s.StartsWith("ATTENTION"); }).Count == 1, "blocked panel is reported once");
            r.Sim.PowerCycle();
            Check(r.Until(1000, 65000) && Same(r.Sim.Screen, r.Frame), "comes back within about a minute of power returning");

            r = new Rig(); r.Sim.Fault = "partial"; r.Sim.FaultAtWrite = 400;
            while (r.S.Reconnects == 0) r.Tick(250);
            long again = r.T + 2600; while (r.T < again) r.Tick(250);
            bool early = r.S.Recoveries == 0; r.Sim.Fault = "partial"; r.Sim.FaultCount = 1; r.Sim.FaultAtWrite = r.Sim.WritesSeen + 200; for (int i = 0; i < 60; i++) r.Tick(250);
            Check(early && r.S.Failures == 2 && r.S.Reconnects == 2 && r.S.Recoveries == 1 && Same(r.Sim.Screen, r.Frame), "failure during the second full picture recovers too, and counts once");
            r = new Rig(); r.S.Halt = true; Check(!r.Tick(10) && r.Sim.Bitmaps == 0, "a stop request ends drawing between two blocks");
            Feed();

            // Fire: readings stay exact, every fire tile keeps moving, and trouble makes it rest.
            r = new Rig(); var mask = new bool[r.Frame.Length]; for (int i = 0; i < mask.Length; i++) mask[i] = i % Proto.W < 60 || (i / Proto.W) % 100 < 12;
            r.S.Step(r.Frame, mask); bool exact = true;
            for (int n = 0; n < 60; n++)
            {
                for (int i = 0; i < mask.Length; i++) if (mask[i]) r.Frame[i] = (ushort)r.Rnd.Next(65536);
                r.Frame[5 * Proto.W * 10 + 200] = (ushort)n; r.S.Step(r.Frame, mask); r.S.Fire(r.Frame, mask, 50); r.T += 100;
                for (int i = 0; i < mask.Length; i++) if (!mask[i] && r.Sim.Screen[i] != r.Frame[i]) exact = false;
            }
            Check(exact && r.S.FireTiles > 1000 && r.Sim.BadCommands == 0, "fire never disturbs the readings");
            r.Sim.Fault = "gen31"; r.Sim.FaultAtWrite = r.Sim.WritesSeen + 9; r.Sim.FaultCount = 1;
            for (int i = 0; i < mask.Length; i++) if (mask[i]) r.Frame[i] ^= 0x7BEF;
            r.S.Fire(r.Frame, mask, 50); for (int n = 0; n < 140; n++) { r.S.Step(r.Frame, mask); r.T += 100; }
            Check(r.S.Recoveries == 1 && r.S.FireResting && Same(r.Sim.Screen, r.Frame), "failure while drawing fire recovers, and the fire rests");
            r.T += 60000; Check(!r.S.FireResting, "fire returns after a minute");

            using (var f = new Face(false))
            {
                // Every page with ordinary, missing and absurdly wide readings: nothing touches an edge or another text.
                string bad = null; int texts = 0; var o = new ushort[Proto.W * Proto.H];
                for (int kind = 0; kind < 4; kind++) for (int page = 0; page < Face.Pages; page++)
                    {
                        f.Placed = new List<System.Drawing.RectangleF>(); f.Draw(kind == 0 ? Reading.Demo() : kind == 1 ? new Reading { Time = new DateTime(2026, 9, 30, 23, 58, 0) } : Wide(kind == 3), page, false, o);
                        for (int i = 0; i < f.Placed.Count; i++)
                        {
                            var t = f.Placed[i]; texts++; bool inside = false;
                            foreach (var b in Face.BoxesOf(page)) if (t.Left >= b.Left + 9 && t.Right <= b.Right - 9 && t.Top >= b.Top + 4 && t.Bottom <= b.Bottom - 4) inside = true;
                            if (!inside) bad = "page " + page + " kind " + kind + " text " + i + " leaves its box " + t;
                            for (int j = 0; j < i; j++) { var q = f.Placed[j]; q.Inflate(1.5f, 1.5f); if (q.IntersectsWith(t)) bad = "page " + page + " kind " + kind + " texts " + j + " and " + i + " touch"; }
                        }
                    }
                Check(Face.LowestContrast() >= 6, "every text colour is at least 6 times as bright as its box (lowest " + Face.LowestContrast().ToString("0.0") + ")");
                Check(bad == null, texts + " pieces of text fit their boxes" + (bad == null ? "" : ": " + bad));
            }

            {
                Func<Reading, string> both = r1 => Stats.NameNow("fps", r1) + " " + Stats.Find("fps").Value(r1, null, null) + ", " + Stats.NameNow("lat", r1) + " " + Stats.Find("lat").Value(r1, null, null);
                string play = both(new Reading { Fps = 72, Hz = 240, PcLag = 58, Ping = 9 }), desk = both(new Reading { Hz = 240, Ping = 9 }), loading = both(new Reading { Fps = 30, Hz = 240, Ping = 9 }), none = both(new Reading());
                Check(play == "FPS 72, LAT 58 ms" && desk == "Hz 240, PING 9 ms" && loading == "FPS 30, PING 9 ms" && none == "FPS --, PING --", "name and unit always change together with the number: " + play + " / " + desk + " / " + loading);
                var l1 = new Reading(); SharedSensors.Apply("lat|Frames|Game|57.6\nfps|Frames|Game|71.8\n", l1, ""); var l2 = new Reading(); SharedSensors.Apply("lat|Frames|Game|0\nlat|Frames|Game|5000\nlat|Frames|Game|x\n", l2, ""); Check(l1.PcLag == 57.6 && l1.Fps == 71.8 && !l2.PcLag.HasValue, "the latency of a game is taken over, impossible ones are not");
                var a1 = new Look(); a1["box"] = "112233"; a1["flame_color"] = "00FF00"; string had = a1.Text(); a1.Put("plain", true); bool kept = !a1.Is("flames") && a1["box"] == "15171B" && a1["corner"] == "10"; a1["box"] = "445566"; a1["corner"] = "3"; a1.Theme(2); var a2 = new Look(); a2.Take(a1.Text()); kept &= a2.Same(a1) && a2.Plain && a2["corner"] == "3"; a1.Theme(0); kept &= a1["box"] == "15171B"; a2.Put("plain", false); kept &= a2["box"] == "112233" && a2.Is("flames") && a2["flame_color"] == "00FF00" && a2["corner"] == "10"; a2.Put("plain", true); kept &= a2["corner"] == "3"; Check(kept, "the plain style keeps its own colors, and the other style keeps its own");
                using (var f = new Face(a2, 100)) { var p1 = new ushort[Proto.W * Proto.H]; var p2 = new ushort[p1.Length]; a2.PaintFlames(100); f.Draw(Reading.Demo(), 0, p1); f.Release(0); f.Burn(null, 0, p1); f.Draw(Reading.Demo(), 0, p2); f.Release(0); f.Burn(null, 0, p2); Check(Same(p1, p2), "the plain style stands completely still"); }
            }
            // Border 0, the black background and the embers in the remote, asked for by the owner on 30 December 2026.
            {
                string bad = ""; int most = 0; foreach (int turn in new[] { 0, 1, 2, 3 }) for (int page = 0; page < Face.Pages; page++)
                {
                    var l = new Look(); l.Put("turn", turn); l.Put("border", 0); l["box"] = "3C2814"; l.Put("flame_inside", 0); l.PaintFlames(100); var p = new ushort[Proto.W * Proto.H]; using (var f = new Face(l))
                    {
                        string where = " page " + page + " turn " + turn; f.Draw(Reading.Demo(), page, p); f.Release(page); f.Burn(null, page, p); var g = f.GroundOf(page); var a = f.FireArea(page); int open = 0, words = 0; foreach (var one in g) if (one != 0) { bad += where + ": something is left of a box"; break; } foreach (var e in f.Edges(page)) if (e != 0) { bad += where + ": a border still throws its dark edge"; break; }
                        for (int i = 0; i < p.Length; i++) { if (a[i]) open++; if (p[i] != 0) words++; if (a[i] && p[i] != 0) { bad += where + ": the background is not black"; break; } } int strip = Face.StripH * (l.Upright ? 320 : 480); if (open < strip * 0.45 || open > strip || words < 2000) bad += where + ": " + open + " open, " + words + " written"; most = Math.Max(most, open);
                    }
                }
                Check(bad == "" && FireLoop.GlassGround == 0, "with border 0 every box is gone and the flames have the whole width, up to " + most + " points" + bad); bad = "";
                foreach (string box in new[] { "000000", "100703", "15171B", "030A12", "3C2814", "FFFFFF" }) foreach (int bright in new[] { 100, 63 }) { var l = new Look(); l["box"] = box; l.PaintFlames(bright); using (var f = new Face(l, bright)) { ushort flat = Face.Rgb565(Face.Dimmed(l.Col("box"), bright).ToArgb()); int high = Face.At(l.Box(0, "cpu").X + 100, l.Box(0, "cpu").Y + 40, 0); if (f.GroundOf(0)[high] != flat || FireLoop.GlassGround != flat) bad += " " + box + " at " + bright; } }
                Check(bad == "" && new Look()["box"] == "000000", "the inside of the boxes has one color, above the flames and behind them, and normally it is black" + bad); bad = "";
                {
                    var a = new Look(); a.Put("border", 24); a.Put("borders", false); var b = new Look(); b.Take(a.Text()); if (b.Line != 0 || b.Num("border") != 24 || !b.NoBoxes) bad += " it is not kept"; b.Put("plain", true); if (b.Line != 10 || b.NoBoxes) bad += " it changes the plain style"; b.Put("plain", false); b.Put("borders", true); if (b.Line != 24 || b.NoBoxes) bad += " the thickness is lost"; b["borders"] = "x"; if (!b.Is("borders")) bad += " a damaged value is taken";
                    foreach (string box in new[] { "000000", "3C2814" }) foreach (int inside in new[] { 100, 40, 0 }) { var l = new Look(); l["box"] = box; l.Put("flame_inside", inside); l.Put("borders", false); l.PaintFlames(100); using (var f = new Face(l)) { var p = new ushort[Proto.W * Proto.H]; f.Draw(new Reading { Time = DateTime.Now }, 0, p); f.Release(0); f.Burn(null, 0, p); foreach (var e in f.Edges(0)) if (e != 0) { bad += " a dark edge is left"; break; } var g = f.GroundOf(0); int others = 0; ushort full = Face.Rgb565(l.Col("box").ToArgb()); foreach (var v in g) if (FireLoop.Bright(v) > FireLoop.Bright(full)) others++; if (others > 0) bad += " " + others + " points of a line"; if (box == "3C2814" && l.NoBoxes || box == "000000" && l.NoBoxes != (inside == 100)) bad += " wrong boxes at " + box + " " + inside; } }
                    Check(bad == "", "the borders can be switched off alone, and their thickness is kept" + bad); bad = "";
                }
                new Look().PaintFlames(100); foreach (int turn in new[] { 0, 2 }) foreach (int border in new[] { 0, 18 })
                {
                    var l = new Look(); l.Put("turn", turn); l.Put("border", border); using (var f = new Face(l)) { var p = new ushort[Proto.W * Proto.H]; var q = new ushort[p.Length]; var dots = new Dot[60]; var sp = new Spark[35]; for (int i = 0; i < sp.Length; i++) sp[i] = new Spark(); var em = new Embers(l.W, 800 - l.W, 35, 7); f.Draw(Reading.Demo(), 0, p); f.Release(0); int seen = 0, hurt = 0; var low = f.Low(0); var g = f.GroundOf(0);
                        for (int n = 0; n < 200; n++) { f.Burn(null, 0, p); f.Sparks(dots, em.Fill(n * 0.31, dots), 0, p, sp); Face.With(sp, p, q); for (int i = 0; i < p.Length; i++) if (p[i] != q[i]) { if (low[i]) hurt++; else { seen++; if (p[i] != g[i] && p[i] != 0) hurt++; } } } if (seen < 4000 || hurt > 0) bad += " turn " + turn + " border " + border + ": " + seen + " seen, " + hurt + " on letters"; }
                }
                Check(bad == "", "the picture for the remote has the floating embers, and none lies on a letter" + bad); bad = "";
                foreach (var size in new[] { new[] { 1280, 720 }, new[] { 600, 1024 } }) foreach (int border in new[] { 0, 18 }) { var l = new Look(); l.Put("border", border); using (var f = new Face(l, 100, size[0], size[1])) { var o = f.Open(0); int gaps = 0; if (o != null) foreach (bool x in o) if (x) gaps++; if (border == 0 ? o != null : gaps < size[0] * size[1] / 60 || gaps > size[0] * size[1] / 4) bad += " " + size[0] + "x" + size[1] + " border " + border + ": " + gaps; if (border == 0) foreach (int one in f.Bare(0)) if ((one & 0xFFFFFF) != 0) { bad += " a box on a monitor"; break; } } }
                Check(bad == "", "monitors know what lies between the boxes, and without a border there are none" + bad);
            }
            if (!Split) { Looks(); Cards(); Backs(); Others(); Pcs(); }
            foreach (bool flip in new[] { false, true })
                using (var f = new Face(flip))
                {
                    var p = new ushort[Proto.W * Proto.H]; var pic = new ushort[p.Length]; for (int i = 0; i < pic.Length; i++) pic[i] = (ushort)((i * 7 + 1) & 255);
                    bool ok = true;
                    for (int page = 0; page < Face.Pages; page++)
                    {
                        f.Draw(Reading.Demo(), page, flip, p); var text = (ushort[])p.Clone(); f.Burn(pic, page, flip, p); var m = f.FireArea(page); var see = f.Glass(page); int fireCount = 0;
                        for (int y = 0; y < Face.H; y++) for (int x = 0; x < Face.W; x++) { int i = Face.At(x, y, flip); if (m[i]) { fireCount++; if (!see[i] && p[i] != FireLoop.Shade(pic[y * Face.W + x], x, y, y >= Face.H - Face.StripH && f.Edges(page)[y * Face.W + x] == 100 ? 150 : 256, false)) ok = false; } else if (p[i] != text[i]) ok = false; }
                        ok &= fireCount > 24000 && fireCount < 80000; f.Draw(new Reading { Time = DateTime.Now }, page, flip, p);
                    }
                    Check(ok, "all pages draw, also with every reading missing, flip " + flip);
                }
            Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED"); return failed == 0 ? 0 : 1;
        }
    }
}





