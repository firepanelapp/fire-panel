// Small USB screens of other makers, beside the one model that Panel.cs looks after. They are no monitors for Windows: each family has its own language on a serial port.
// Everything here belongs to "Fire Panel Remote.exe --wall", so nothing it does can disturb the USB screen of Panel.cs, whose code is not used for writing here.
// Experimental: none of these has been seen on a real screen yet, only on pretended ones (SmallTest.cs).
// What each family expects was learned from what public programs send (turing-smart-screen-python and WeAct's SystemMonitor). None of their source is in here.
// Rules: a port is opened only when maker number, model number and serial number fit and the owner turned that very screen on. The makers' number 1A86 is on many other
// devices, and those must never get a byte. Nothing here resets a screen, writes to its storage or touches its firmware. A family that is not proven is only named.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace PanelApp
{
    // Write: how many bytes were taken, fewer than asked means it stopped there. An exception means nobody knows how many. Read: how many came before the time was over.
    public interface IWire { int Write(byte[] d, int at, int n); int Read(byte[] d, int n, int ms); void Cancel(); void Close(); }

    public sealed class SerialWire : IWire
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(IntPtr h, byte[] d, int n, out int done, IntPtr over);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(IntPtr h, byte[] d, int n, out int done, IntPtr over);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetCommState(IntPtr h, byte[] dcb);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetCommState(IntPtr h, byte[] dcb);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool BuildCommDCBW(string how, byte[] dcb);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetCommTimeouts(IntPtr h, int[] t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool PurgeComm(IntPtr h, int what);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CancelIoEx(IntPtr h, IntPtr over);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
        IntPtr port; readonly object gate = new object();
        static IOException Error(string what, int code) { return new IOException(what + ": " + new System.ComponentModel.Win32Exception(code).Message, unchecked((int)(0x80070000 | (uint)code))); }
        public SerialWire(string name)
        {
            var h = CreateFileW(name, 0xC0000000, 0, IntPtr.Zero, 3, 0, IntPtr.Zero); if (h == new IntPtr(-1)) throw Error("Opening", Marshal.GetLastWin32Error());
            var dcb = new byte[28]; dcb[0] = 28; bool ok = GetCommState(h, dcb) && BuildCommDCBW("baud=115200 parity=N data=8 stop=1 to=off xon=off odsr=off octs=on dtr=on rts=hs idsr=off", dcb) && SetCommState(h, dcb) && SetCommTimeouts(h, new[] { 0, 0, 100, 0, 2000 });
            if (!ok) { int c = Marshal.GetLastWin32Error(); CloseHandle(h); throw Error("Setting up the port", c); } PurgeComm(h, 0xF); port = h;
        }
        public int Write(byte[] d, int at, int n) { var b = new byte[n]; Buffer.BlockCopy(d, at, b, 0, n); int done; if (!WriteFile(port, b, n, out done, IntPtr.Zero)) throw Error("Writing", Marshal.GetLastWin32Error()); return done; }
        public int Read(byte[] d, int n, int ms)
        {
            var w = Stopwatch.StartNew(); int have = 0; while (have < n && w.ElapsedMilliseconds < ms) { var b = new byte[n - have]; int got; if (!ReadFile(port, b, b.Length, out got, IntPtr.Zero)) throw Error("Reading", Marshal.GetLastWin32Error()); Buffer.BlockCopy(b, 0, d, have, got); have += got; } return have;
        }
        // From another thread, when a call does not come back.
        public void Cancel() { lock (gate) if (port != IntPtr.Zero) CancelIoEx(port, IntPtr.Zero); }
        public void Close() { IntPtr h; lock (gate) { h = port; port = IntPtr.Zero; } if (h != IntPtr.Zero) CloseHandle(h); }
    }

    // The language of one family.
    public abstract class Tongue
    {
        public int W = 320, H = 480;
        public int Band = 16, Most = 64, Gap, Rest;      // rows in one piece, its largest width, so many unchanged columns of 16 may lie inside it, and a pause after it in ms
        public bool BigEnd;
        // Asks who is there and sets it up. Throws when the answer is not one that is known: then no picture is sent.
        public abstract void Greet(IWire w);
        public abstract byte[] Head(int x, int y, int ex, int ey);      // the corners belong to the piece
        public virtual void Guard(byte[] pixels) { }
        protected static void Put(IWire w, params byte[] d) { if (w.Write(d, 0, d.Length) != d.Length) throw new IOException("It stopped listening."); }
    }

    // The older sister of the screen in Panel.cs. It is known by its own serial number, so its size is known too when it says nothing.
    sealed class OldTuring : Tongue
    {
        public override void Greet(IWire w)
        {
            Put(w, 69, 69, 69, 69, 69, 69); var a = new byte[6]; int n = w.Read(a, 6, 700);
            if (n > 0) { if (n != 6 || a.Any(x => x != a[0]) || a[0] < 1 || a[0] > 3) throw new IOException("It gave an unknown answer."); W = a[0] == 1 ? 320 : a[0] == 2 ? 480 : 600; H = a[0] == 1 ? 480 : a[0] == 2 ? 800 : 1024; }
            Put(w, Proto.Command(0, 0, 0, 0, Proto.CmdWake)); Put(w, Proto.BrightnessCommand(100)); var b = new byte[16]; b[5] = Proto.CmdOrientation; b[6] = 100; b[7] = (byte)(W >> 8); b[8] = (byte)W; b[9] = (byte)(H >> 8); b[10] = (byte)H; Put(w, b);
        }
        public override byte[] Head(int x, int y, int ex, int ey) { return Proto.Command(x, y, ex, ey, Proto.CmdBitmap); }
        public override void Guard(byte[] pixels) { Sender.ProtectBitmap(pixels); }      // the same firmware family, so the same byte that can hang it
    }

    sealed class XuanFang : Tongue
    {
        public XuanFang() { BigEnd = true; Band = 48; Most = 320; Gap = 20; Rest = 50; }      // it needs a pause after every piece, so few large ones
        static byte[] Pack(byte what, params byte[] load) { var b = new byte[10]; b[0] = b[9] = what; load.CopyTo(b, 1); return b; }
        public override void Greet(IWire w)
        {
            Put(w, Pack(0xCA, 72, 69, 76, 76, 79)); var a = new byte[10]; int n = w.Read(a, 10, 1000); int kind = a[7];
            if (n != 10 || a[0] != 0xCA || a[9] != 0xCA || a[1] != 72 || a[2] != 69 || a[3] != 76 || a[4] != 76 || a[5] != 79 || a[6] != 10 || kind != 1 && kind != 2 && kind != 0x11 && kind != 0x12) throw new IOException(n == 0 ? "It does not answer." : "It gave an unknown answer.");
            Put(w, Pack(0xCB, 0)); if (kind >= 0x10) Put(w, Pack(0xCE, 255));      // the first ones only know on (0) and off, the later ones 0 to 255
        }
        public override byte[] Head(int x, int y, int ex, int ey) { return Pack(0xCC, (byte)(x >> 8), (byte)x, (byte)(y >> 8), (byte)y, (byte)(ex >> 8), (byte)ex, (byte)(ey >> 8), (byte)ey); }
    }

    sealed class WeAct : Tongue
    {
        public WeAct(int w, int h) { W = w; H = h; Most = 128; Gap = 1; }
        public override void Greet(IWire w)
        {
            Put(w, 0xC2, 10); var a = new byte[19]; int n = w.Read(a, 19, 1000); if (n != 19 || !System.Text.RegularExpressions.Regex.IsMatch(Encoding.ASCII.GetString(a, 1, 8), @"\AV[0-9]+(\.[0-9]+)+[ \x00]*\z")) throw new IOException(n == 0 ? "It does not answer." : "It gave an unknown answer.");
            Put(w, 2, 0, 10); Put(w, 3, 255, 0xE8, 3, 10);
        }
        public override byte[] Head(int x, int y, int ex, int ey) { return new byte[] { 5, (byte)x, (byte)(x >> 8), (byte)y, (byte)(y >> 8), (byte)ex, (byte)(ex >> 8), (byte)ey, (byte)(ey >> 8), 10 }; }
    }

    public sealed class SmallScreen { public string Id, Name, Port; /* COM7, only to show it */ public string Path; /* the way in that belongs to this very device */ public long Arrived; /* when it was plugged in */ public Func<Tongue> Make; /* null: known by name only */ }

    public static class SmallScreens
    {
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Child(out uint child, uint node, uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Sibling(out uint next, uint node, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node, StringBuilder id, int size, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int count, ref Guid cls, string id, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid cls, string id, [Out] char[] list, int size, int flags);
        [StructLayout(LayoutKind.Sequential)] struct Property { public Guid Group; public uint Id; }
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(uint node, ref Property what, out uint type, byte[] data, ref int size, uint flags);
        static long ArrivalOf(uint node) { var p = new Property { Group = new Guid("83da6326-97a6-4088-9453-a1923f573b29"), Id = 102 }; uint type; var d = new byte[8]; int n = 8; return CM_Get_DevNode_PropertyW(node, ref p, out type, d, ref n, 0) == 0 && n == 8 ? BitConverter.ToInt64(d, 0) : 0; }
        // Only when there is exactly one.
        static string PathOf(string id)
        {
            var cls = new Guid("86e0d1e0-8089-11d0-9ce4-08003e301f73"); int n; if (CM_Get_Device_Interface_List_SizeW(out n, ref cls, id, 0) != 0 || n < 2 || n > 4096) return null; var all = new char[n]; if (CM_Get_Device_Interface_ListW(ref cls, id, all, n, 0) != 0) return null; var l = new string(all).Split(new[] { (char)0 }, StringSplitOptions.RemoveEmptyEntries); return l.Length == 1 ? l[0] : null;
        }
        const string Enum = @"SYSTEM\CurrentControlSet\Enum\";
        static readonly string[] Numbers = { "VID_1A86&PID_5722", "VID_1A86&PID_FE0C", "VID_1A86&PID_CA21", "VID_454D&PID_4E41", "VID_1CBE&PID_0028", "VID_1CBE&PID_0046", "VID_1CBE&PID_0050", "VID_1CBE&PID_0080", "VID_1CBE&PID_0088", "VID_1CBE&PID_0092", "VID_1CBE&PID_0123" };
        public static Func<List<SmallScreen>> Pretend; public static Func<string, IWire> Open = name => new SerialWire(name);

        // What a device is, told only by its numbers. Null: nothing for this file, and never touched.
        public static SmallScreen Judge(string numbers, string serial)
        {
            if (string.IsNullOrEmpty(serial) || serial.Length > 80 || serial.IndexOf('&') >= 0 || !Numbers.Contains(numbers, StringComparer.OrdinalIgnoreCase)) return null;      // with & in it Windows made it up, because the device has none
            var s = new SmallScreen { Id = @"USB\" + numbers.ToUpperInvariant() + @"\" + serial }; Func<string, bool> same = x => string.Equals(serial, x, StringComparison.OrdinalIgnoreCase), starts = x => serial.Length > x.Length && serial.StartsWith(x, StringComparison.OrdinalIgnoreCase);
            switch (numbers.ToUpperInvariant())
            {
                case "VID_1A86&PID_5722":
                    if (same("USB35INCHIPSV2")) return null;      // that one belongs to Panel.cs
                    if (same("USB35INCHIPS")) { s.Name = "Turing 3.5 inch, older model"; s.Make = () => new OldTuring(); } else if (same("2017-2-25")) { s.Name = "XuanFang 3.5 inch"; s.Make = () => new XuanFang(); } else s.Name = "Small USB screen"; break;
                case "VID_1A86&PID_FE0C":
                    if (starts("AB")) { s.Name = "WeAct 3.5 inch"; s.Make = () => new WeAct(320, 480); } else if (starts("AD")) { s.Name = "WeAct 0.96 inch"; s.Make = () => new WeAct(80, 160); } else s.Name = "WeAct screen"; break;
                case "VID_1A86&PID_CA21": s.Name = "Turing 2.1, 5 or 8.8 inch"; break;
                case "VID_454D&PID_4E41": s.Name = "Kipye 3.5 inch"; break;
                default: s.Name = "Turing screen, newer USB model"; break;
            }
            return s;
        }
        static bool Works(uint node) { uint status, problem; return CM_Get_DevNode_Status(out status, out problem, node, 0) == 0 && problem == 0 && (status & 8) != 0; }
        static string PortOf(string id)
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(Enum + id)) { if (k == null || !string.Equals(k.GetValue("Service") as string, "usbser", StringComparison.OrdinalIgnoreCase)) return null; using (var p = k.OpenSubKey("Device Parameters")) { string name = p == null ? null : p.GetValue("PortName") as string; int n; return name != null && name.StartsWith("COM", StringComparison.Ordinal) && int.TryParse(name.Substring(3), out n) && n > 0 ? name : null; } } } catch (Exception) { return null; }
        }
        public static List<SmallScreen> All()
        {
            if (Pretend != null) return Pretend(); var l = new List<SmallScreen>();
            foreach (string n in Numbers) try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(Enum + @"USB\" + n)) if (k != null) foreach (string serial in k.GetSubKeyNames())
                            {
                                var s = Judge(n, serial); uint node; if (s == null || CM_Locate_DevNodeW(out node, s.Id, 0) != 0 || !Works(node)) continue; s.Arrived = ArrivalOf(node); uint c; string part = s.Id; s.Port = PortOf(s.Id); int parts = s.Port == null ? 0 : 1;
                                // Some have several parts, and the port is one of them.
                                if (s.Port == null && CM_Get_Child(out c, node, 0) == 0) for (int i = 0; i < 8; i++) { var b = new StringBuilder(260); string found = CM_Get_Device_IDW(c, b, 260, 0) == 0 && Works(c) ? PortOf(b.ToString()) : null; if (found != null) { parts++; s.Port = found; part = b.ToString(); } if (CM_Get_Sibling(out c, c, 0) != 0) break; }
                                s.Path = parts == 1 ? PathOf(part) : null; if (s.Path == null) s.Port = null;      // two ports in one device: nobody knows which one is the picture
                                l.Add(s);
                            }
                }
                catch (Exception) { }
            return l;
        }
        // Only a screen that is there right now, that this file can speak to, and with exactly this name.
        public static SmallScreen Find(string id) { var l = All().Where(s => s.Make != null && s.Path != null && string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)).ToList(); return l.Count == 1 ? l[0] : null; }
        // The name of a kind this file can speak to, written the one right way. Null for anything else, so no other text in the file starts anything.
        public static string Known(string id) { var p = (id ?? "").Split((char)92); var s = p.Length == 3 && p[0].Equals("USB", StringComparison.OrdinalIgnoreCase) ? Judge(p[1], p[2]) : null; return s == null || s.Make == null ? null : s.Id; }
        // For a screen that is remembered but not plugged in.
        public static string NameOf(string id) { var p = (id ?? "").Split('\\'); var s = p.Length == 3 ? Judge(p[1], p[2]) : null; return s == null ? "Small USB screen" : s.Name + (s.Name.StartsWith("WeAct") && p[2].Length > 4 ? " ..." + p[2].Substring(p[2].Length - 4) : ""); }      // two of the same kind can be told apart
    }

    // One small screen. The painter of the wall draws, a thread of its own sends, so a slow or stuck screen never holds up anything else.
    sealed class SmallView
    {
        public readonly string Key; public readonly int Turn; readonly Action<string> say; readonly Canvas canvas = new Canvas(); readonly object busy = new object(), swap = new object(); readonly AutoResetEvent fresh = new AutoResetEvent(false); readonly ManualResetEvent stop = new ManualResetEvent(false); readonly Thread pump;
        volatile bool ready, want, gone, cut, ended, dark; long restUntil; bool faulty; volatile int sw, sh, no, stillNo; int[] still, all; int pw, ph, page = -1, mark = -1, lit = -1; long nextRead; volatile IWire wire;
        public bool Ready { get { return ready; } } public long Pieces, Bytes; public int Greeted; public int[] Pauses = { 1000, 2000, 5000, 15000, 60000 }; public int Every = 2000;
        public SmallView(string id, int turn, Action<string> say) { Key = id; Turn = turn; this.say = say; pump = new Thread(Run) { IsBackground = true, Name = "small screen", Priority = ThreadPriority.BelowNormal }; }
        public SmallView Start() { pump.Start(); return this; }

        // Called by the drawing thread. Flames are only drawn when the screen has taken the last picture, the numbers once a second in any case.
        public int Step(long ms, Reading r, Look look, int wanted, FireLoop fire)
        {
            // A fault in drawing for this one is no reason to stop the others.
            if (ms < restUntil) return 0; try { return Draw(ms, r, look, wanted, fire); } catch (Exception e) { restUntil = ms + 5000; if (!faulty) { faulty = true; say("Small screen: it could not be drawn (" + e.GetType().Name + ")."); } return 0; }
        }
        int Draw(long ms, Reading r, Look look, int wanted, FireLoop fire)
        {
            lock (busy)
            {
                if (gone || !ready) return 0; int cw = Turn % 180 == 0 ? sw : sh, ch = Turn % 180 == 0 ? sh : sw, light = look.BrightnessAt(DateTime.Now); bool full = wanted != page || ms >= nextRead; double t = ms / 1000.0 * look.Num("flame_speed") / 107.0;
                if (canvas.W != cw || canvas.H != ch || mark != look.Mark || lit != light) { canvas.Size(look, cw, ch, DateTime.Now); mark = look.Mark; lit = light; full = true; }
                if (full) { nextRead = ms + 1000; page = wanted; canvas.Fill(r, page, fire, t); } else if (want && canvas.Moves && fire != null) canvas.Burn(fire, t); else return 0;
                Give(canvas.Now, canvas.Out, cw, ch, full); return 1;
            }
        }
        internal void Give(int[] now, int[] show, int w, int h, bool full)
        {
            lock (swap) { if (all == null || pw != w || ph != h) { all = new int[w * h]; still = new int[w * h]; pw = w; ph = h; full = true; } if (full) { Buffer.BlockCopy(now, 0, still, 0, still.Length * 4); stillNo++; } Buffer.BlockCopy(show, 0, all, 0, all.Length * 4); no++; want = false; } fresh.Set();
        }

        // What is known of the screen at the other end. owed: bytes of pixels it still waits for, on the connection it has had since "arrived". unsure: a command was cut or a write failed,
        // so nobody knows what it would make of the next byte. Then nothing is sent until it has been plugged in anew.
        int owed, silent; bool unsure; long arrived; static void Halt(string why) { throw new IOException(why); }
        void Run()
        {
            try {
                // Keep the same connection history (unsure, silent, owed, arrived) across failures.
                while (!gone) {
                    try { Loop(); }
                    catch (Exception e) {
                        ready = false;
                        if (gone) break;
                        try { say("Small screen worker: " + e.GetType().Name + ". Retry in 15 seconds."); } catch (Exception) { }
                        stop.WaitOne(15000);
                    }
                }
            } finally { ready = false; ended = true; }
        }
        void Loop()
        {
            int tries = 0; bool told = false, away = false; while (!gone)
            {
                SmallScreen s = null; try { s = SmallScreens.Find(Key); } catch (Exception) { }
                if (s == null) { if (!away) { away = true; if (told) say("Small screen: it is not there any more."); } stop.WaitOne(Every); continue; } if (s.Arrived <= 0) { stop.WaitOne(Every); continue; }
                // Only a new time of arrival clears what went wrong. That it could not be found for a moment proves nothing.
                if (s.Arrived != arrived) { owed = silent = tries = 0; unsure = false; arrived = s.Arrived; } away = false;
                if (silent >= 3 || unsure) { stop.WaitOne(Every); continue; }      // it has to be plugged in anew before it is spoken to again
                var w = Stopwatch.StartNew(); try { Session(s, ref told); } catch (Exception e) { if (!gone && (tries < 2 || silent == 3 || unsure)) say("Small screen (" + s.Name + "): " + e.Message + (silent == 3 || unsure ? " It is left alone until it is plugged in again." : "")); }
                finally { ready = false; var x = wire; wire = null; if (x != null) x.Close(); }
                if (w.ElapsedMilliseconds > 60000) tries = 0; if (!gone) stop.WaitOne(Pauses[Math.Min(tries++, Pauses.Length - 1)]);
            }
        }
        void Session(SmallScreen s, ref bool told)
        {
            var x = SmallScreens.Open(s.Path); wire = x; var again = SmallScreens.Find(Key); if (gone) return; if (again == null || again.Path != s.Path || again.Arrived != s.Arrived) throw new IOException("It moved while it was being opened.");      // the port may belong to something else by now, so nothing was sent yet
            // A picture that was cut off: the rest is filled up with black, or the screen would take the greeting for pixels.
            // Only on the same connection, and never more than what the port did not take, so none of it can be read as a command.
            while (owed > 0) { int c = Math.Min(2048, owed), n = Out(x, new byte[c], 0, c); owed -= n; if (gone) return; if (n != c) { silent++; Halt("It does not take the rest of the last picture."); } }
            var tongue = s.Make(); silent++; tongue.Greet(new Careful(this, x)); silent = 0; if (gone) return; Greeted++; int W = sw = tongue.W, H = sh = tongue.H; ready = want = true; if (!told) { told = true; say("Small screen (" + s.Name + "): connected, " + W + " x " + H + "."); }
            ushort[] frame = new ushort[W * H], quiet = new ushort[W * H], shown = null, seen = null; int had = -1, hadStill = -1, cursor = 0; var around = Stopwatch.StartNew();
            while (!gone)
            {
                if (around.ElapsedMilliseconds >= Every) { around.Restart(); var here = SmallScreens.Find(Key); if (here == null || here.Path != s.Path || here.Arrived != s.Arrived) throw new IOException("It was unplugged."); }      // with a picture that stands still no write would tell
                if (!Take(W, H, frame, quiet, ref had, ref hadStill)) { fresh.WaitOne(Math.Min(200, Every)); continue; } want = true;
                if (shown == null) { shown = new ushort[W * H]; seen = new ushort[W * H]; for (int i = 0; i < shown.Length; i++) { shown[i] = (ushort)~frame[i]; seen[i] = (ushort)~quiet[i]; } }      // nothing is on the screen yet
                Pass(x, tongue, frame, quiet, shown, seen, hadStill, ref cursor);
            }
            // Turned off: a dark screen, but not at any price.
            dark = true; ready = false; var end = Stopwatch.StartNew(); Array.Clear(frame, 0, frame.Length); for (int y = 0; shown != null && y < H && !cut && end.ElapsedMilliseconds < 1500; y += tongue.Band) for (int l = 0; l < W; l += tongue.Most) Send(x, tongue, frame, l, y, Math.Min(tongue.Most, W - l), Math.Min(tongue.Band, H - y));
        }
        // The newest picture, turned the way the screen hangs. False when there is none that is new.
        bool Take(int W, int H, ushort[] frame, ushort[] quiet, ref int had, ref int hadStill)
        {
            lock (swap)
            {
                if (all == null || no == had || pw != (Turn % 180 == 0 ? W : H) || ph != (Turn % 180 == 0 ? H : W)) return false; bool both = stillNo != hadStill; had = no; hadStill = stillNo;
                for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int p = From(x, y, W, H, Turn), i = y * W + x; frame[i] = Short(all[p]); if (both) quiet[i] = Short(still[p]); } return true;
            }
        }
        // Where in the drawn picture the point x, y of the screen comes from. 90: the picture is turned to the right.
        internal static int From(int x, int y, int W, int H, int turn) { return turn == 90 ? (W - 1 - x) * H + y : turn == 180 ? (H - 1 - y) * W + W - 1 - x : turn == 270 ? x * H + H - 1 - y : y * W + x; }
        static ushort Short(int c) { return (ushort)((c >> 8 & 0xF800) | (c >> 5 & 0x7E0) | (c >> 3 & 0x1F)); }

        // First everything that stands still, so numbers are never late, then the flames, from where the last round stopped.
        void Pass(IWire x, Tongue g, ushort[] frame, ushort[] quiet, ushort[] shown, ushort[] seen, int hadStill, ref int cursor)
        {
            int W = g.W, H = g.H, bands = (H + g.Band - 1) / g.Band, cols = (W + 15) / 16;
            for (int round = 0; round < 2; round++) for (int i = 0; i < bands; i++)
                {
                    if (gone) return; int b = round == 0 ? i : (cursor + i) % bands, y = b * g.Band, h = Math.Min(g.Band, H - y);
                    for (int c = 0; c < cols; c++)
                    {
                        if (!Differs(round, frame, quiet, shown, seen, W, c, y, h)) continue; int to = c; for (int k = c + 1; k < cols && Math.Min((k + 1) * 16, W) - c * 16 <= g.Most && k - to <= g.Gap + 1; k++) if (Differs(round, frame, quiet, shown, seen, W, k, y, h)) to = k;
                        int l = c * 16, w = Math.Min((to + 1) * 16, W) - l; Send(x, g, frame, l, y, w, h); for (int j = y; j < y + h; j++) { Array.Copy(frame, j * W + l, shown, j * W + l, w); Array.Copy(quiet, j * W + l, seen, j * W + l, w); } c = to;
                    }
                    if (round == 1 && stillNo != hadStill) { cursor = (b + 1) % bands; return; }
                }
            cursor = 0;
        }
        static bool Differs(int round, ushort[] frame, ushort[] quiet, ushort[] shown, ushort[] seen, int W, int col, int y, int h)
        {
            ushort[] a = round == 0 ? quiet : frame, b = round == 0 ? seen : shown; int l = col * 16, r = Math.Min(l + 16, W); for (int j = y; j < y + h; j++) for (int p = j * W + l; p < j * W + r; p++) if (a[p] != b[p]) return true; return false;
        }
        // Every byte goes through here. After "leave" only the piece that is on its way is finished, then the dark picture follows. After "cut" not even that.
        int Out(IWire x, byte[] d, int at, int n) { if (cut) Halt("It is turned off."); try { return x.Write(d, at, n); } catch (Exception) { unsure = true; throw; } }
        sealed class Careful : IWire
        {
            readonly SmallView v; readonly IWire x; public Careful(SmallView v, IWire x) { this.v = v; this.x = x; }
            public int Write(byte[] d, int at, int n) { if (v.gone) Halt("It is turned off."); int k = v.Out(x, d, at, n); if (k != n) v.unsure = true; return k; } public int Read(byte[] d, int n, int ms) { return x.Read(d, n, ms); } public void Cancel() { x.Cancel(); } public void Close() { x.Close(); }
        }
        void Send(IWire x, Tongue g, ushort[] frame, int l, int y, int w, int h)
        {
            var d = new byte[w * h * 2]; int k = 0; for (int j = y; j < y + h; j++) for (int p = j * g.W + l; p < j * g.W + l + w; p++) { byte lo = (byte)frame[p], hi = (byte)(frame[p] >> 8); d[k++] = g.BigEnd ? hi : lo; d[k++] = g.BigEnd ? lo : hi; } g.Guard(d);
            var head = g.Head(l, y, l + w - 1, y + h - 1); int took = Out(x, head, 0, head.Length); if (took != head.Length) { if (took > 0) unsure = true; Halt("It stopped listening."); } owed = d.Length;
            for (int at = 0; at < d.Length; ) { int c = Math.Min(2048, d.Length - at), n = Out(x, d, at, c); owed -= n; at += n; Bytes += n; if (n != c) Halt("It stopped listening."); } Pieces++; if (g.Rest > 0) Thread.Sleep(g.Rest);
        }
        // Tells it to leave and does not wait. Until Ended nobody else may open this screen.
        readonly Stopwatch leaving = new Stopwatch(); public bool Ended { get { return ended || !pump.IsAlive; } }
        public void Leave() { if (gone) return; gone = true; leaving.Start(); stop.Set(); fresh.Set(); lock (busy) canvas.Dispose(); }
        public void Hurry() { if (Ended || leaving.ElapsedMilliseconds < 2500) return; cut = true; var x = wire; if (x != null) x.Cancel(); }
        bool disposedEvents;
        public void DisposeEvents()
        {
            lock (busy) {
                if (!gone || !Ended || disposedEvents) return;
                disposedEvents = true; fresh.Dispose(); stop.Dispose();
            }
        }
        public void Free() { Leave(); var w = Stopwatch.StartNew(); while (!Ended && w.ElapsedMilliseconds < 3500) { Hurry(); Thread.Sleep(5); } DisposeEvents(); }
    }
}
