// Tests for SmallScreens.cs without any screen: each pretended one reads the bytes the way its family does and puts the pixels on its own glass.
// "Fire Panel Remote.exe" --smalltest FILE. Opens no port. The expected bytes come from Codex' separate notes, not from the code under test.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;

namespace PanelApp
{
    static class SmallTest
    {
        sealed class Dev
        {
            public string Id, Family; public int W, H, Reply = 1; public ushort[] Glass; public readonly List<string> Trouble = new List<string>(); public readonly List<Rectangle> Rects = new List<Rectangle>(); public long Got, CutAt = -1, FailAt = -1; public int Opens, Greets, AfterCut; public int Plugs; public bool Mad, There = true; readonly List<byte> buf = new List<byte>(); public readonly Queue<byte> Answer = new Queue<byte>(); int left, lo = -1; Rectangle box; int spot;
            public Dev(string id, string family, int w, int h) { Id = id; Family = family; W = w; H = h; Glass = new ushort[w * h]; }
            public void Replug() { lock (this) { Plugs++; buf.Clear(); Answer.Clear(); left = 0; lo = -1; Array.Clear(Glass, 0, Glass.Length); There = true; } }
            void Bad(string s) { if (Trouble.Count < 5) Trouble.Add(s + " " + BitConverter.ToString(buf.ToArray())); buf.Clear(); }
            void Say(params byte[] d) { Greets++; foreach (byte b in Mad ? new byte[] { 9, 8, 7 } : d) Answer.Enqueue(b); }
            void Box(int x, int y, int ex, int ey) { if (x > ex || y > ey || ex >= W || ey >= H) { Bad("a box outside"); return; } box = new Rectangle(x, y, ex - x + 1, ey - y + 1); Rects.Add(box); left = box.Width * box.Height; spot = 0; buf.Clear(); }
            public void Eat(byte b)
            {
                Got++; if (left > 0) { if (lo < 0) { lo = b; return; } int c = Family == "B" ? lo << 8 | b : b << 8 | lo; lo = -1; Glass[(box.Y + spot / box.Width) * W + box.X + spot % box.Width] = (ushort)c; spot++; left--; return; }
                buf.Add(b); int n = buf.Count;
                if (Family == "A")
                {
                    if (n == 6 && buf.All(x => x == 69)) { if (Mad || Reply > 0) Say(Enumerable.Repeat((byte)Reply, 6).ToArray()); else Greets++; buf.Clear(); return; } if (n < 6) return; int cmd = buf[5]; if (cmd == 121) { if (n < 16) return; if (buf[6] != 100 || (buf[7] << 8 | buf[8]) != W || (buf[9] << 8 | buf[10]) != H) Bad("wrong size"); buf.Clear(); return; }
                    if (cmd == 109 || cmd == 110 || buf.All(x => x == 0)) { buf.Clear(); return; } if (cmd == 197) Box(buf[0] << 2 | buf[1] >> 6, (buf[1] & 63) << 4 | buf[2] >> 4, (buf[2] & 15) << 6 | buf[3] >> 2, (buf[3] & 3) << 8 | buf[4]); else Bad("unknown");
                }
                else if (Family == "B")
                {
                    if (n < 10) return; if (buf[9] != buf[0]) { Bad("no frame"); return; } if (buf[0] == 0xCA) { Say(0xCA, 72, 69, 76, 76, 79, 10, 0x11, 0, 0xCA); buf.Clear(); } else if (buf[0] == 0xCB || buf[0] == 0xCE) buf.Clear(); else if (buf[0] == 0xCC) Box(buf[1] << 8 | buf[2], buf[3] << 8 | buf[4], buf[5] << 8 | buf[6], buf[7] << 8 | buf[8]); else Bad("unknown");
                }
                else
                {
                    int want = buf[0] == 0xC2 ? 2 : buf[0] == 2 ? 3 : buf[0] == 3 ? 5 : buf[0] == 5 ? 10 : 0; if (want == 0) { Bad("unknown"); return; } if (n < want) return; if (b != 10) { Bad("no end"); return; } if (want == 2) { var a = new byte[19]; a[0] = 0xC2; "V1.0.3  ".Select(c => (byte)c).ToArray().CopyTo(a, 1); a[18] = 10; Say(a); } if (want == 10) Box(buf[1] | buf[2] << 8, buf[3] | buf[4] << 8, buf[5] | buf[6] << 8, buf[7] | buf[8] << 8); else buf.Clear();
                }
            }
        }
        sealed class Line : IWire
        {
            readonly Dev d; readonly int plug; bool broken; public Line(Dev d) { this.d = d; plug = d.Plugs; d.Opens++; }
            public int Write(byte[] b, int at, int n) { lock (d) { if (broken || !d.There || plug != d.Plugs) { d.AfterCut += broken ? 1 : 0; broken = true; return 0; } for (int i = 0; i < n; i++) { if (d.CutAt >= 0 && d.Got >= d.CutAt) { d.CutAt = -1; broken = true; return i; } if (d.FailAt >= 0 && d.Got >= d.FailAt) { d.FailAt = -1; broken = true; throw new IOException("a pretended fault"); } d.Eat(b[at + i]); } return n; } }
            public int Read(byte[] b, int n, int ms) { lock (d) { int i = 0; while (i < n && d.Answer.Count > 0) b[i++] = d.Answer.Dequeue(); return i; } }
            public void Cancel() { } public void Close() { }
        }

        static ushort Short(int c) { return (ushort)((c >> 19 & 31) << 11 | (c >> 10 & 63) << 5 | (c >> 3 & 31)); }
        // The pixels on the glass, compared with the picture turned by the drawing functions of Windows.
        static bool Same(Dev d, int[] pic, int w, int h, int turn)
        {
            using (var b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                var l = b.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.WriteOnly, b.PixelFormat); System.Runtime.InteropServices.Marshal.Copy(pic, 0, l.Scan0, w * h); b.UnlockBits(l); b.RotateFlip(turn == 90 ? RotateFlipType.Rotate90FlipNone : turn == 180 ? RotateFlipType.Rotate180FlipNone : turn == 270 ? RotateFlipType.Rotate270FlipNone : RotateFlipType.RotateNoneFlipNone); if (b.Width != d.W || b.Height != d.H) return false;
                var o = new int[d.W * d.H]; l = b.LockBits(new Rectangle(0, 0, d.W, d.H), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat); System.Runtime.InteropServices.Marshal.Copy(l.Scan0, o, 0, o.Length); b.UnlockBits(l); lock (d) for (int i = 0; i < o.Length; i++) { int x = Short(o[i]) ^ d.Glass[i]; if (x != 0 && !(d.Family == "A" && x == 0x800)) return false; } return true;      // the one bit that is changed on purpose, see ProtectBitmap
            }
        }
        static bool Until(int ms, Func<bool> f) { var w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(5); } return f(); }
        static int[] Noise(int w, int h, int seed) { var r = new Random(seed); var p = new int[w * h]; for (int i = 0; i < p.Length; i++) p[i] = r.Next(0x1000000); return p; }

        public static readonly string[] Parts = { "names", "show0", "show1", "show2", "show3", "show4", "cut0", "cut1", "cut2", "cut3", "wrong", "draw" };
        // One part, or all of them one after the other. Every result is written at once.
        public static int Run(string file, string part)
        {
            var o = new List<string>(); int bad = 0; Action<bool, string> check = (ok, what) => { o.Add((ok ? "PASS " : "FAIL ") + what); if (!ok) bad++; File.WriteAllLines(file, o.ToArray()); }; Func<string, bool> on = x => part == "" || part == x; var says = new List<string>(); Action<string> say = s => { lock (says) says.Add(s); };
            try
            {
                Func<string, string, bool> speaks = (n, s) => { var j = SmallScreens.Judge(n, s); return j != null && j.Make != null; }; const string t = "VID_1A86&PID_5722", w = "VID_1A86&PID_FE0C";
                if (on("names")) {
                check(speaks(t, "USB35INCHIPS") && speaks(t, "2017-2-25") && speaks(w, "AB001") && speaks(w, "AD001"), "the four proven kinds are known");
                check(SmallScreens.Judge(t, "USB35INCHIPSV2") == null && SmallScreens.Judge(t, "usb35inchipsv2") == null, "the main USB screen is never taken here");
                check(SmallScreens.Judge("VID_1A86&PID_7523", "USB35INCHIPS") == null && SmallScreens.Judge("VID_1A87&PID_5722", "USB35INCHIPS") == null && SmallScreens.Judge(t, "") == null && SmallScreens.Judge(t, "5&2ab&0&3") == null, "other devices are nothing for it");
                check(!speaks(t, "OTHER") && !speaks(t, "2017-2-250") && !speaks(t, "2017-2-2") && !speaks(w, "AB") && !speaks(w, "XB001") && !speaks("VID_454D&PID_4E41", "1") && !speaks("VID_1A86&PID_CA21", "USB7INCH") && !speaks("VID_1CBE&PID_0088", "1"), "unproven screens are only named");
                Func<Tongue, string> head = g => BitConverter.ToString(g.Head(5, 18, 6, 19)).Replace('-', ' ');
                check(head(new OldTuring()) == "01 41 20 18 13 C5" && head(new XuanFang()) == "CC 00 05 00 12 00 06 00 13 CC" && head(new WeAct(320, 480)) == "05 05 00 12 00 06 00 13 00 0A", "the box of a piece is written as noted");
                check(BitConverter.ToString(new WeAct(320, 480).Head(255, 0, 256, 1)) == "05-FF-00-00-00-00-01-01-00-0A", "also beyond 255"); }

                var kinds = new[] { new { N = t, S = "USB35INCHIPS", F = "A", W = 320, H = 480, R = 0 }, new { N = t, S = "USB35INCHIPS", F = "A", W = 480, H = 800, R = 2 }, new { N = t, S = "2017-2-25", F = "B", W = 320, H = 480, R = 1 }, new { N = w, S = "AB001", F = "W", W = 320, H = 480, R = 1 }, new { N = w, S = "AD001", F = "W", W = 80, H = 160, R = 1 } };
                Dev dev = null; string name = null; SmallScreens.Open = p => { if (p != "COM7") throw new IOException("wrong port"); return new Line(dev); };
                SmallScreens.Pretend = () => { var l = new List<SmallScreen>(); if (dev != null && dev.There) { var q = dev.Id.Split('\\'); var s = SmallScreens.Judge(q[1], q[2]); s.Port = s.Path = "COM7"; s.Arrived = dev.Plugs + 1; l.Add(s); } return l; };
                Func<string, int, SmallView> show = (id, turn) => new SmallView(id, turn, say) { Pauses = new[] { 10, 10, 20 }, Every = 20 }.Start();
                for (int kk = 0; kk < kinds.Length; kk++)
                {
                    if (!on("show" + kk)) continue; var k = kinds[kk]; name = SmallScreens.Judge(k.N, k.S).Name + " " + k.W + " x " + k.H; bool right = true, few = true, dark = true; string why = "";
                    foreach (int turn in new[] { 0, 90, 180, 270 })
                    {
                        dev = new Dev(@"USB\" + k.N + @"\" + k.S, k.F, k.W, k.H) { Reply = k.R }; var v = show(dev.Id, turn); int pw = turn % 180 == 0 ? k.W : k.H, ph = turn % 180 == 0 ? k.H : k.W; var pic = Noise(pw, ph, turn + 1);
                        if (!Until(3000, () => v.Ready)) { right = false; why += " not ready at " + turn; v.Free(); continue; } v.Give(pic, pic, pw, ph, true); if (!Until(6000, () => Same(dev, pic, pw, ph, turn))) { right = false; why += " picture at " + turn; }
                        Thread.Sleep(120); long before = v.Bytes; pic = (int[])pic.Clone(); pic[pw * 20 + 20] ^= 0xFFFFFF; v.Give(pic, pic, pw, ph, true); if (!Until(3000, () => Same(dev, pic, pw, ph, turn)) || v.Bytes - before > 48 * 16 * 2) few = false; if (dev.Trouble.Count > 0) { right = false; why += " " + dev.Trouble[0]; }
                        Thread.Sleep(80); v.Free(); if (dev.Glass.Any(x => x != 0)) dark = false;
                    }
                    check(right, name + ": the picture arrives, turned all four ways" + why); check(few, name + ": a small change sends little"); check(dark, name + ": dark when it is turned off");
                }

                // Numbers before flames: everything changes, but only one spot of the still picture does.
                if (on("wrong")) {
                    var k = kinds[3]; dev = new Dev(@"USB\" + k.N + @"\" + k.S, k.F, k.W, k.H); var v = show(dev.Id, 0); Until(3000, () => v.Ready); var still = Noise(320, 480, 5); v.Give(still, still, 320, 480, true); Until(6000, () => Same(dev, still, 320, 480, 0)); Thread.Sleep(100); int from = dev.Rects.Count; var s2 = (int[])still.Clone(); s2[320 * 400 + 100] ^= 0xFFFFFF; var flames = Noise(320, 480, 6); v.Give(s2, flames, 320, 480, true); Until(6000, () => Same(dev, flames, 320, 480, 0));
                    check(dev.Rects.Count > from + 1 && dev.Rects[from].Contains(100, 400), "the numbers go out before the flames"); v.Free();
                }
                // Cut off in the middle of pixels, at many places, with and without the plug being pulled.
                var four = new[] { kinds[0], kinds[2], kinds[3], kinds[4] }; for (int kk = 0; kk < 4; kk++)
                {
                    if (!on("cut" + kk)) continue; var k = four[kk];
                    bool good = true; string why = ""; int stale = 0; foreach (bool pulled in new[] { false, true }) foreach (int off in new[] { 1, 2, 63, 64, 65, 511, 1000, 2047 })
                        {
                            dev = new Dev(@"USB\" + k.N + @"\" + k.S, k.F, k.W, k.H) { Reply = k.R }; var v = show(dev.Id, 0); if (!Until(3000, () => v.Ready)) { good = false; why += " not ready"; v.Free(); continue; } var pic = Noise(k.W, k.H, off); lock (dev) dev.CutAt = dev.Got + (k.F == "A" ? 6 : 10) + off; v.Give(pic, pic, k.W, k.H, true); Until(2000, () => dev.CutAt < 0); if (pulled) { lock (dev) dev.There = false; Thread.Sleep(60); dev.Replug(); }
                            if (!Until(6000, () => Same(dev, pic, k.W, k.H, 0))) { good = false; why += " " + (pulled ? "pulled" : "cut") + " at " + off + (dev.Trouble.Count > 0 ? " " + dev.Trouble[0] : ""); } stale += dev.AfterCut; v.Free();
                        }
                    check(good && stale == 0, SmallScreens.Judge(k.N, k.S).Name + " " + k.W + ": whole again after 16 cuts" + why + (stale > 0 ? ", " + stale + " writes on a dead line" : ""));
                }
                // Cut inside a command, or a write that fails without saying how much went out: hands off until it is plugged in anew.
                if (on("wrong")) foreach (var k in new[] { kinds[0], kinds[2], kinds[3] }) foreach (int way in new[] { 0, 1 })
                    {
                        dev = new Dev(@"USB\" + k.N + @"\" + k.S, k.F, k.W, k.H); var v = show(dev.Id, 0); Until(3000, () => v.Ready); Thread.Sleep(60); var pic = Noise(k.W, k.H, 9); lock (dev) if (way == 0) dev.CutAt = dev.Got + 3; else dev.FailAt = dev.Got + 700; v.Give(pic, pic, k.W, k.H, true); Until(2000, () => dev.CutAt < 0 && dev.FailAt < 0); Thread.Sleep(30); long got = dev.Got; int opens = dev.Opens; Thread.Sleep(200); bool still = dev.Got == got && dev.Opens == opens; lock (dev) dev.There = false; Thread.Sleep(60); dev.Replug();
                        check(still && Until(6000, () => Same(dev, pic, k.W, k.H, 0)), SmallScreens.Judge(k.N, k.S).Name + (way == 0 ? ": cut inside a command" : ": a write that failed") + ", left alone until it is plugged in anew"); v.Free();
                    }
                // Unplugged and plugged in again so fast that nobody saw it away: the new one owes nothing.
                if (on("wrong"))
                {
                    var k = kinds[3]; dev = new Dev(@"USB\" + k.N + @"\" + k.S, k.F, k.W, k.H); var v = show(dev.Id, 0); Until(3000, () => v.Ready); var pic = Noise(320, 480, 11); lock (dev) dev.CutAt = dev.Got + 500; v.Give(pic, pic, 320, 480, true); Until(2000, () => dev.CutAt < 0); dev.Replug(); check(Until(6000, () => Same(dev, pic, 320, 480, 0)) && dev.Trouble.Count == 0, "a very fast replug gets no leftovers" + (dev.Trouble.Count > 0 ? " " + dev.Trouble[0] : "")); v.Free();
                }
                // Windows does not find it for a moment, but it never left: that is no new beginning. And one without a time of arrival is not spoken to.
                if (on("wrong"))
                {
                    var k = kinds[3]; dev = new Dev(@"USB\" + k.N + @"\" + k.S, k.F, k.W, k.H); var was = SmallScreens.Pretend; var v = show(dev.Id, 0); Until(3000, () => v.Ready); var pic = Noise(320, 480, 14); lock (dev) dev.FailAt = dev.Got + 700; v.Give(pic, pic, 320, 480, true); Until(2000, () => dev.FailAt < 0); Thread.Sleep(30); int opens = dev.Opens;
                    SmallScreens.Pretend = () => new List<SmallScreen>(); Thread.Sleep(60); SmallScreens.Pretend = () => { throw new IOException("a pretended fault"); }; Thread.Sleep(60); SmallScreens.Pretend = was; Thread.Sleep(250); check(dev.Opens == opens, "not found for a moment is not taken for plugged in anew"); v.Free();
                    dev = new Dev(@"USB\" + k.N + @"\" + k.S, k.F, k.W, k.H); SmallScreens.Pretend = () => was().Select(x => { x.Arrived = 0; return x; }).ToList(); v = show(dev.Id, 0); Thread.Sleep(150); check(dev.Opens == 0, "one without a time of arrival is not opened"); SmallScreens.Pretend = was; v.Free();
                }
                // Two devices with the same name: neither. Turned off: it leaves at once and nobody waits for it.
                if (on("wrong"))
                {
                    var k = kinds[3]; dev = new Dev(@"USB\" + k.N + @"\" + k.S, k.F, k.W, k.H); var was = SmallScreens.Pretend; SmallScreens.Pretend = () => was().Concat(was()).ToList(); var v = show(dev.Id, 0); Thread.Sleep(120); check(dev.Opens == 0, "two of the very same name are left alone"); SmallScreens.Pretend = was; Until(3000, () => v.Ready); var pic = Noise(320, 480, 12); v.Give(pic, pic, 320, 480, true); var leave = Stopwatch.StartNew(); v.Leave(); long ms = leave.ElapsedMilliseconds; bool over = Until(3000, () => v.Ended); long got = dev.Got; Thread.Sleep(80); check(ms < 50 && over && dev.Got == got, "it leaves without holding anybody up (" + ms + " ms), and is silent afterwards"); v.Free();
                }
                // Something else answers: it gets no picture, and after three tries nothing at all until it is plugged in again.
                if (on("wrong")) foreach (var k in new[] { kinds[0], kinds[2], kinds[3] })
                {
                    dev = new Dev(@"USB\" + k.N + @"\" + k.S, k.F, k.W, k.H) { Mad = true }; var v = show(dev.Id, 0); Until(2000, () => dev.Greets >= 3); Thread.Sleep(200); int greets = dev.Greets; bool quiet = !v.Ready && dev.Rects.Count == 0 && greets == 3; lock (dev) { dev.Mad = false; dev.There = false; } Thread.Sleep(80); dev.Replug(); check(quiet && Until(3000, () => v.Ready), SmallScreens.Judge(k.N, k.S).Name + ": a wrong answer gets no picture, plugged in anew it works (" + greets + " tries)"); v.Free();
                }
                // Another screen took over the port, or the wanted one is a different one: not one byte.
                if (on("wrong")) {
                    dev = new Dev(@"USB\" + w + @"\AB002", "W", 320, 480); var v = show(@"USB\" + w + @"\AB001", 0); Thread.Sleep(150); check(dev.Opens == 0 && dev.Got == 0, "another screen of the same kind is not touched"); v.Free();
                    int asked = 0; dev = new Dev(@"USB\" + w + @"\AB001", "W", 320, 480); var was = SmallScreens.Pretend; SmallScreens.Pretend = () => ++asked % 2 == 1 ? was() : new List<SmallScreen>(); v = show(dev.Id, 0); Thread.Sleep(150); check(dev.Opens > 0 && dev.Got == 0, "when the port changed hands while it was opened, nothing is sent"); v.Free(); SmallScreens.Pretend = was;
                }
                // The list in the file.
                if (on("names")) {
                    string id = @"USB\" + w + @"\AB001"; var s = Screens.Read("small=90|" + id.ToLowerInvariant().Replace("ab001", "AB001") + "\nsmall=45|" + id + "2\nsmall=0|COM3\nsmall=0|USB\\VID_1A86&PID_7523\\X\nsmall=0|USB\\VID_1A86&PID_5722\\USB35INCHIPSV2\nsmall=|\nsmall=180\nmonitor=a\n"); check(s.Small.Count == 1 && s.Small[id] == 90 && s.Any && Screens.Read(s.Text()).Same(s), "a small screen is remembered, nonsense is not");
                    var a = new Screens(); var b = a.Copy(); b.Small[id] = 0; var c = a.Copy(); c.Window = true; var m = Screens.Merge(a, b, c); check(m.Window && m.Small.Count == 1, "it is merged with what changed meanwhile"); var d = m.Copy(); d.Small.Remove(id); check(Screens.Merge(m, d, m).Small.Count == 0 && !new Screens().Any, "and can be turned off again"); d = m.Copy(); d.Small[id] = 270; check(Screens.Merge(m, d, m).Small[id] == 270 && !m.Same(d), "a new direction is a change");
                }
                // The real drawing in all the sizes these screens have.
                if (on("draw")) foreach (var z in new[] { new Size(320, 480), new Size(480, 320), new Size(480, 800), new Size(600, 1024), new Size(80, 160), new Size(160, 80) })
                {
                    string why = ""; try { using (var c = new Canvas()) { c.Size(new Look(new Dictionary<string, string>()), z.Width, z.Height, new DateTime(2026, 12, 30, 12, 0, 0)); for (int p = 0; p < Face.Pages; p++) c.Fill(Reading.Demo(), p, null, 3); c.Fill(Reading.Demo(), 0, null, 3); if (c.Now.Distinct().Take(9).Count() < 9) why = " empty"; using (var b = c.Picture()) b.Save(file + "." + z.Width + "x" + z.Height + ".png"); } } catch (Exception e) { why = " " + e.GetType().Name + ": " + e.Message; } check(why == "", "the pages can be drawn in " + z.Width + " x " + z.Height + why);
                why = ""; try { foreach (int border in new[] { 18, 0 }) using (var c = new Canvas()) { var l = new Look(new Dictionary<string, string>()); l.Put("border", border); c.Size(l, z.Width, z.Height, new DateTime(2026, 12, 30, 12, 0, 0)); c.Fill(Reading.Demo(), 0, null, 3); int least = 99, most = 0; for (int n = 0; n < 120; n++) { Buffer.BlockCopy(c.Now, c.Top * c.W * 4, c.Out, c.Top * c.W * 4, (c.H - c.Top) * c.W * 4); c.Embers.Burn(5 + n * 0.21, c.Now, c.Out); least = Math.Min(least, c.Embers.Shown); most = Math.Max(most, c.Embers.Shown); var free = new bool[c.Out.Length]; foreach (var r in c.Embers.Touched) for (int y = r.Top; y < r.Bottom; y++) for (int x = r.Left; x < r.Right; x++) free[y * c.W + x] = true; for (int i = 0; i < c.Top * c.W; i++) if (c.Out[i] != c.Now[i] && (!free[i] || (c.Now[i] & 0xFFFFFF) != 0)) { why = " something is left behind or lies on a letter"; break; } } if (most < 6) why += " only " + most + " embers"; } } catch (Exception e) { why = " " + e.GetType().Name + ": " + e.Message; } check(why == "", "the floating embers are on a screen of " + z.Width + " x " + z.Height + " too, and leave nothing behind" + why);
                // What a window shows after many small steps must be the drawn picture, point for point.
                why = ""; try { using (var c = new Canvas()) using (var b = new Bitmap(z.Width, z.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb)) { c.Size(new Look(new Dictionary<string, string>()), z.Width, z.Height, new DateTime(2026, 12, 30, 12, 0, 0)); c.Fill(Reading.Demo(), 0, null, 3); using (var g = Graphics.FromImage(b)) { for (int n = 0; n < 60; n++) { if (n > 0) c.Embers.Burn(5 + n * 0.21, c.Now, c.Out); var dc = g.GetHdc(); try { if (!c.Put(dc, n == 0 ? 0 : c.Top)) why = " a part was not put"; } finally { g.ReleaseHdc(dc); } } } int off = 0; for (int y = 0; y < z.Height; y++) for (int x = 0; x < z.Width; x++) if ((b.GetPixel(x, y).ToArgb() & 0xFFFFFF) != (c.Out[y * c.W + x] & 0xFFFFFF)) off++; if (off > 0) why += " " + off + " points differ"; } } catch (Exception e) { why = " " + e.GetType().Name + ": " + e.Message; } check(why == "", "a window of " + z.Width + " x " + z.Height + " shows the embers where they were drawn" + why);
                }
            }
            catch (Exception e) { check(false, "stopped: " + e); }
            finally { SmallScreens.Pretend = null; SmallScreens.Open = p => new SerialWire(p); }
            foreach (string s in says.Distinct().Take(12)) o.Add("said: " + s); o.Add((o.Count(x => x.StartsWith("PASS"))) + " passed, " + bad + " failed"); File.WriteAllLines(file, o.ToArray()); return bad == 0 ? 0 : 5;
        }
    }
}
