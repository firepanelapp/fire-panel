// Self-tests for what was found in the review of 29 December 2026 (Antigravity's message 20, and what was found beside it).
//   PanelApp.exe --selftest audit
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace PanelApp
{
    static class AuditTests
    {
        static bool Soon(Func<bool> f, int ms = 3000) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(10); } return f(); }
        static int Handles() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); using (var p = Process.GetCurrentProcess()) return p.HandleCount; }

        public static void Run(Action<bool, string> check)
        {
            string home = Path.Combine(Path.GetTempPath(), "firepanel-audit-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(home);
            try { Hanging(check); Helper(check); Port(check); Stalled(check); Files(check, home); Sky(check, home); Drives(check); Letters(check); Windows(check); } finally { try { Directory.Delete(home, true); } catch (Exception) { } }
        }

        // A driver that hangs again and again over days.
        static void Hanging(Action<bool, string> check)
        {
            int before = Strays.Count; bool ok = true; string how = "";
            for (int round = 0; round < 2; round++) using (var let = new ManualResetEvent(false))
            {
                var l = new List<Apart<string>>(); for (int i = 0; i < 3; i++) { var a = new Apart<string>("hanging", () => { let.WaitOne(); return "x"; }); a.Get(5); l.Add(a); }
                foreach (var a in l) { ok &= !a.End(); ok &= !a.End(); } how += " " + (Strays.Count - before); ok &= Strays.Count - before == 3; let.Set(); ok &= Soon(() => Strays.Count == before); foreach (var a in l) ok &= a.End(); how += "," + (Strays.Count - before);
            }
            check(ok, "a driver that hung three times and came back may hang again another day (left behind:" + how + ")");
            int h0 = Handles(); for (int i = 0; i < 150; i++) using (var a = new Apart<string>("short", () => "x")) ok &= a.Get(2000) == "x"; int h1 = Handles(); check(ok && h1 - h0 < 30, "opening the readings 150 times keeps no handles (" + h0 + ", then " + h1 + ")");
        }

        // The program that switches the port on again answers too late, ends at the wrong moment, or was never started.
        static void Helper(Action<bool, string> check)
        {
            string place = SwiftPort.Place; var launch = SwiftPort.Launch; int started = 0; SwiftPort.Forget(); SwiftPort.Place = @"Local\FirePanelAudit" + Guid.NewGuid().ToString("N").Substring(0, 8); SwiftPort.Launch = () => started++;
            try
            {
                SwiftPort.Start(); bool first = started == 1 && !SwiftPort.Ready && !SwiftPort.Ask();
                using (var ask = EventWaitHandle.OpenExisting(SwiftPort.Place + "Ask")) using (var done = EventWaitHandle.OpenExisting(SwiftPort.Place + "Done")) using (var here = EventWaitHandle.OpenExisting(SwiftPort.Place + "Here"))
                {
                    here.Set(); bool good = SwiftPort.Ready && SwiftPort.Ask() && ask.WaitOne(0) && !SwiftPort.Done; done.Set(); good &= SwiftPort.Done && SwiftPort.Ready && !SwiftPort.Done; check(first && good, "the port helper: asked, answered, and nothing left over");
                    SwiftPort.Ask(); ask.WaitOne(0); SwiftPort.Lost(); bool off = !SwiftPort.Ready && started == 2; done.Set(); check(off && SwiftPort.Ready && SwiftPort.Ask() && ask.WaitOne(0), "an answer that comes too late counts: the helper is used again");
                    SwiftPort.Lost(); SwiftPort.Forget(); done.Set(); SwiftPort.Start(); check(SwiftPort.Ready, "also when Fire Panel was started anew in between");
                    here.Reset(); done.Reset(); SwiftPort.Care(1000000); int had = started; int early = 0; SwiftPort.Forget(); started = 0; SwiftPort.Start(); started = 0; for (long t = 0; t < 59000; t += 50) SwiftPort.Care(t); early = started; for (long t = 59000; t < 4 * 3600000L; t += 1000) SwiftPort.Care(t); int many = started;
                    here.Set(); SwiftPort.Care(20000000); here.Reset(); started = 0; SwiftPort.Care(20059000); int soon = started; SwiftPort.Care(20061000); check(early == 0 && many >= 8 && many <= 14 && soon == 0 && started == 1, "a helper that is missing is started again after a minute, then ever more seldom (" + many + " times in four hours)");
                }
            }
            finally { SwiftPort.Forget(); SwiftPort.Place = place; SwiftPort.Launch = launch; }
        }

        static void Port(Action<bool, string> check)
        {
            var p = new RawPort(); string said = ""; RawPort.Stuck += 3; try { p.Open(@"\\?\firepanel-nothing"); } catch (TimeoutException e) { said = e.Message; } catch (Exception e) { said = "wrong " + e.GetType().Name; } finally { RawPort.Stuck -= 3; } bool full = said.StartsWith("Earlier openings");
            int h0 = Handles(), failed = 0; for (int i = 0; i < 150; i++) try { new RawPort().Open(@"\\?\firepanel-nothing"); } catch (IOException) { failed++; } int h1 = Handles(); check(full && failed == 150 && h1 - h0 < 30 && RawPort.Closing == 0 && RawPort.Stuck == 0 && !p.Usable, "a port that cannot be opened keeps nothing (" + h0 + " handles, then " + h1 + "), and hanging openings do not pile up");
        }

        // A receiver that stops listening in the middle of a write, like the screen in a freeze. Windows gives the write back, the port is closed at once and the next one works.
        static void Stalled(Action<bool, string> check)
        {
            string name = "firepanel-audit-" + Guid.NewGuid().ToString("N").Substring(0, 8); string first = "", after = "", closed = ""; long took = 0, shut = 0; int got = 0; var data = new byte[3000]; for (int i = 0; i < data.Length; i++) data[i] = (byte)(i % 251);
            using (var end = new NamedPipeServerStream(name, PipeDirection.InOut, 2, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 64, 64)) using (var second = new NamedPipeServerStream(name, PipeDirection.InOut, 2, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 64, 64))
            {
                var p = new RawPort { Limit = 120 }; p.Open(@"pipe\" + name); var w = Stopwatch.StartNew(); try { p.Write(data); } catch (Exception e) { first = e.GetType().Name + " " + (e.HResult & 0xffff); } took = w.ElapsedMilliseconds; bool usable = p.Usable; w.Restart(); p.Close(); shut = w.ElapsedMilliseconds; closed = RawPort.Closing + " " + p.Usable; try { p.Write(data); } catch (InvalidOperationException) { after = "closed"; }
                var q = new RawPort { Limit = 1000 }; q.Open(@"pipe\" + name); bool same = true; var reader = new Thread(() => { foreach (var s in new[] { end, second }) { var b = new byte[4000]; try { if (!s.IsConnected) s.WaitForConnection(); } catch (IOException) { continue; } int n; while (got < data.Length && (n = s.Read(b, 0, b.Length)) > 0) for (int i = 0; i < n; i++) same &= b[i] == data[got++]; if (got == data.Length) return; got = 0; same = true; } }) { IsBackground = true }; reader.Start(); q.Write(data); reader.Join(3000); q.Close();
                check(first == "IOException 121" && usable && took < 1000 && shut < 500 && closed == "0 False" && after == "closed" && got == data.Length && same && RawPort.Closing == 0, "a write that stalls is given up after " + took + " ms, closed in " + shut + " ms, and the next connection gets every byte (" + first + ", " + got + ")");
            }
        }

        static void Files(Action<bool, string> check, string home)
        {
            string f = Path.Combine(home, "small.txt"); File.WriteAllText(f, "old"); string read = "";
            for (int turn = 0; turn < 2; turn++)
            {
                using (var held = new ManualResetEvent(false))
                {
                    var t = new Thread(() => { using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { held.Set(); Thread.Sleep(90); } }); t.Start(); held.WaitOne(); if (turn == 0) Stamina.Sure(f, "new"); else read = string.Join("", Stamina.Lines(f)); t.Join();
                }
            }
            var w = Stopwatch.StartNew(); bool missing = false; try { Stamina.Lines(Path.Combine(home, "none.txt")); } catch (FileNotFoundException) { missing = true; } check(read == "new" && missing && w.ElapsedMilliseconds < 200, "a file that a virus scanner holds for a moment is written and read all the same");
            string page = Path.Combine(home, "page.txt"); RemoteLink.Save(page, 3); bool over = false; int wrong = 0, looks = 0; var writer = new Thread(() => { for (int i = 0; i < 60; i++) RemoteLink.Save(page, 3); over = true; }); writer.Start(); while (!Volatile.Read(ref over)) { looks++; if (RemoteLink.Load(page) != 3) wrong++; Thread.Sleep(1); } writer.Join(); check(wrong == 0 && looks > 5, "the page is never misread while it is being written (" + looks + " looks, " + wrong + " wrong)");
            // the same without any pause, for a second: every read has to find the file and its content
            string busy = Path.Combine(home, "look-test.ini"); Stamina.Sure(busy, "a=1"); bool enough = false; int reads = 0, lost = 0, put = 0; var again = new Thread(() => { while (!Volatile.Read(ref enough)) try { Stamina.Write(busy, "a=1", new UTF8Encoding(false), put++ % 2 == 0 ? ".new" : ".part"); } catch (Exception) { } }); again.Start(); w.Restart(); while (w.ElapsedMilliseconds < 1500) { reads++; try { if (!Stamina.There(busy) || Look.Take_(busy) != "a=1" || Stamina.Lines(busy)[0] != "a=1") lost++; } catch (Exception) { lost++; } } Volatile.Write(ref enough, true); again.Join(); check(lost == 0 && reads > 20, "a file that is replaced all the time is found and read every time (" + reads + " reads, " + put + " writes, " + lost + " lost)");
            // the note about this PC is written while something else wants to know about this PC
            long now = 62000; var clock = Pc.Clock; Pc.Clock = () => now; long waited = 0; try
            {
                Pc.Start(home, true, null); string own = Path.Combine(home, Pc.FileName); File.WriteAllText(own, "x=1"); using (var held = new FileStream(own, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                { var t = new Thread(() => Pc.Take(Reading.Demo())); t.Start(); Thread.Sleep(60); while (t.IsAlive) { w.Restart(); Pc.Text(", "); waited = Math.Max(waited, w.ElapsedMilliseconds); Thread.Sleep(5); } }
            }
            finally { Pc.End(); Pc.Clock = clock; } check(waited < 100, "the picture does not wait while a note is written to a busy drive (longest " + waited + " ms)");
            var big = new StringBuilder(); for (int i = 0; i < 12000; i++) big.Append("2026-12-29 01:00:00.000  line number " + i + " with some more words to make it long\r\n"); File.WriteAllText(Path.Combine(home, "panel.log"), big.ToString()); string text = Report.Text(home, "0.0.0"); check(text.Contains("line number 11999 ") && text.Contains("line number 11650 ") && !text.Contains("line number 11000 "), "the report takes only the end of a long log");
        }

        static void Sky(Action<bool, string> check, string home)
        {
            // the internet is not there yet for the first question about the airport
            string file = Path.Combine(home, "place.ini"); var asked = new List<string>(); int down = 1;
            Func<string, string> net = u => { lock (asked) asked.Add(u); if (u.Contains("/points/")) { if (Interlocked.Decrement(ref down) >= 0) throw new WebException("not yet"); return "{\"observationStations\": \"https://api.weather.gov/gridpoints/X/1,1/stations\"}"; } if (u.EndsWith("/stations")) return "{\"stationIdentifier\": \"KNYC\"}"; if (u.Contains("open-meteo")) return "{\"current\":{\"temperature_2m\":50,\"weather_code\":0,\"is_day\":1,\"wind_speed_10m\":1,\"wind_gusts_10m\":1}}"; return "{}"; };
            Func<string, int> count = s => { lock (asked) return asked.FindAll(x => x.Contains(s)).Count; };
            try { using (var w = new Weather("40.71,-74.01", "", file, net, () => null, 20)) { bool a = Soon(() => w.Latest != null) && count("/points/") == 1 && count("KNYC") == 0; Steady.Ahead = TimeSpan.FromMinutes(11); bool b = Soon(() => count("KNYC") > 0) && count("/points/") == 2; Steady.Ahead = TimeSpan.FromMinutes(22); bool c = Soon(() => count("open-meteo") == 3) && count("/points/") == 2; check(a && b && c, "the nearest airport is asked for again when the internet was not ready"); w.Ended(); } } finally { Steady.Ahead = TimeSpan.Zero; }

            // a service that says "too many requests" several times, on two connections
            var server = new TcpListener(IPAddress.Loopback, 0); server.Start(); int port = ((IPEndPoint)server.LocalEndpoint).Port; bool stop = false;
            var serve = new Thread(() => { while (!Volatile.Read(ref stop)) try { var c = server.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(delegate { try { using (c) using (var s = c.GetStream()) using (var r = new StreamReader(s, Encoding.ASCII)) while (true) { string line = r.ReadLine(), one = line; if (line == null) return; while (!string.IsNullOrEmpty(one)) one = r.ReadLine(); string body = line.Contains("good") ? "fine" : new string('x', 60000), head = "HTTP/1.1 " + (line.Contains("good") ? "200 OK" : line.Contains("none") ? "404 Not Found" : "429 Too Many Requests") + "\r\nContent-Length: " + body.Length + "\r\n\r\n"; var b = Encoding.ASCII.GetBytes(head + body); s.Write(b, 0, b.Length); } } catch (Exception) { } }); } catch (Exception) { } }) { IsBackground = true }; serve.Start();
            try
            {
                string at = "http://127.0.0.1:" + port + "/"; ServicePointManager.FindServicePoint(new Uri(at)).ConnectionLimit = 2; int refused = 0; var w = Stopwatch.StartNew(); for (int i = 0; i < 5; i++) try { Weather.Get(at + "busy"); } catch (WebException) { refused++; }
                bool nothing = Weather.Get(at + "none") == null, fine = Weather.Get(at + "good") == "fine"; check(refused == 5 && nothing && fine && w.ElapsedMilliseconds < 5000, "refusals of the weather service do not block the next questions (" + w.ElapsedMilliseconds + " ms)");
            }
            finally { Volatile.Write(ref stop, true); server.Stop(); }
        }

        // Some Windows builds for gamers come without the letters Fire Panel uses. Then others take their place, and with them there nothing changes.
        static void Letters(Action<bool, string> check)
        {
            var look = new Look(new Dictionary<string, string>()); var r = Reading.Demo(); bool ok = true; int other = 0; Func<int, int[]> draw = p => { var o = new int[480 * 320]; using (var f = new Face(look, 100, 480, 320)) f.Sheet(r, p, o); return o; };
            try { for (int p = 0; p < Face.Pages; p++) { Face.MissingFont = ""; var a = draw(p); Face.MissingFont = "Bahnschrift"; var b = draw(p); Face.MissingFont = ""; var c = draw(p); int lit = 0, diff = 0; for (int i = 0; i < a.Length; i++) { if (a[i] != c[i]) ok = false; if (a[i] != b[i]) diff++; if ((b[i] & 255) > 150) lit++; } if (diff > 200 && lit > 500) other++; } } finally { Face.MissingFont = ""; }
            check(ok && other >= Face.Pages - 1, "without the usual letters every page is drawn with others, and with them it is the same as before (" + other + " of " + Face.Pages + " pages)");
        }

        // Our own large window is known by its mark, without asking which program is in front.
        static void Windows(Action<bool, string> check)
        {
            bool plain = true, marked = false, kept = false, gone = false; var t = new Thread(() => { using (var w = new System.Windows.Forms.Form { FormBorderStyle = System.Windows.Forms.FormBorderStyle.None, StartPosition = System.Windows.Forms.FormStartPosition.Manual, Bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds, ShowInTaskbar = false }) { var h = w.Handle; plain = Games.Ours(h); Games.Mark(h); marked = Games.Ours(h); var m = System.Windows.Forms.Message.Create(h, 0x10, IntPtr.Zero, IntPtr.Zero); Games.Unmark(ref m); kept = Games.Ours(h); m.Msg = 0x82; Games.Unmark(ref m); gone = !Games.Ours(h); } }); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(); check(!plain && marked && kept && gone && !Games.Ours(IntPtr.Zero), "a window that fills the monitor is ours only when it carries our mark, and the mark goes with the window");      // it is never shown
            string file = Path.Combine(Path.GetTempPath(), "firepanel-none.ini"); int h0 = Handles(); for (int i = 0; i < 60; i++) { var w = new Weather("off", "", file, u => "", () => null, 5); w.Ended(); w.Dispose(); } int h1 = Handles(); check(h1 - h0 < 15, "looking at the weather 60 times keeps no handles (" + h0 + ", then " + h1 + ")");
        }

        static void Drives(Action<bool, string> check)
        {
            check(Sensors.Place("0,11") == 11 && Sensors.Place("1,0") > Sensors.Place("0,63") && Sensors.Place("_Total") < 0 && Sensors.Place("0,_Total") < 0 && Sensors.Place("7") < 0 && Sensors.Place("") < 0, "names of processor threads that are not of the usual kind are left out, the others stay");
            string ping = Sensors.PingHost, place = Sensors.PlaceFile; bool nv = Sensors.NoNvidia; Sensors.NoNvidia = true; Sensors.PingHost = ""; Sensors.PlaceFile = null;
            try
            {
                Func<List<Drive>> look = () => { using (var s = new Sensors("nothing of that name")) { Thread.Sleep(1100); s.Read(); Thread.Sleep(300); return s.Read().Drives; } };
                var all = look(); Sensors.BadCounter = "no C"; var some = look(); var c = some.Find(d => d.Letter == "C"); check(some.Count == all.Count && c != null && c.FreeGb > 0 && !c.ReadMb.HasValue && some[0].Letter == all[0].Letter, "a drive that Windows' counters do not know is still there (" + some.Count + " of " + all.Count + ")");
            }
            finally { Sensors.BadCounter = ""; Sensors.NoNvidia = nv; Sensors.PingHost = ping; Sensors.PlaceFile = place; }
        }
    }
}
