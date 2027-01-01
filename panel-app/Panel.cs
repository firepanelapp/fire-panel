// Talking to the panel: protocol, links (real and simulated) and the reconnecting sender.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PanelApp
{
    // Native panel is 320 wide, 480 tall, RGB565 little endian.
    public static class Proto
    {
        public const int W = 320, H = 480;
        public const byte CmdBrightness = 110, CmdWake = 109, CmdOff = 108, CmdOrientation = 121, CmdBitmap = 197;
        public const int BlockW = 64, BlockH = 16;   // at most 2048 bytes of pixels per write

        public static byte[] Command(int x, int y, int ex, int ey, byte cmd)
        {
            return new byte[] {
                (byte)(x >> 2),
                (byte)(((x & 3) << 6) | (y >> 4)),
                (byte)(((y & 15) << 4) | (ex >> 6)),
                (byte)(((ex & 63) << 2) | (ey >> 8)),
                (byte)(ey & 255),
                cmd };
        }

        // Portrait orientation. The app rotates the picture itself, so the panel mode never varies.
        public static byte[] PortraitCommand()
        {
            var b = new byte[16];
            b[5] = CmdOrientation;
            b[6] = 100;
            b[7] = W >> 8; b[8] = W & 255;
            b[9] = H >> 8; b[10] = H & 255;
            return b;
        }

        // 0 is brightest on this panel, 255 is darkest.
        public static byte[] BrightnessCommand(int percent)
        {
            int level = 255 - (int)Math.Round(Math.Max(0, Math.Min(100, percent)) * 2.55);
            return Command(level, 0, 0, 0, CmdBrightness);
        }

        public static byte[] Pixels(ushort[] frame, int x, int y, int w, int h)
        {
            var data = new byte[w * h * 2];
            int k = 0;
            for (int j = 0; j < h; j++)
            {
                int p = (y + j) * W + x;
                for (int i = 0; i < w; i++) { ushort c = frame[p + i]; data[k++] = (byte)c; data[k++] = (byte)(c >> 8); }
            }
            return data;
        }
    }

    public interface ILink
    {
        void Open();                 // throws when the panel cannot be opened
        void Write(byte[] data);     // throws IOException or TimeoutException when a write fails
        void Close();                // never throws
    }
    // A link that stays open after a failed write, so the same piece can be sent again at once.
    // LastMs: how long the last good write took, 0 when that says nothing.
    public interface IKeeps { bool Usable { get; } bool Waiting { get; } void Clear(); bool Again(int limit); void SetLimit(int limit); double LastMs { get; } }

    // The real panel. Only ever opens this exact device, and never while another sender is running.
    public sealed class SerialLink : ILink, IKeeps
    {
        const string Device = @"USB\VID_1A86&PID_5722\USB35INCHIPSV2";
        const string Key = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\" + Device;
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
        RawPort port;

        // The way in when Windows' WinUSB driver holds the screen. The number is Fire Panel's own and is written by FirePanelDriver.exe.
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int count, ref Guid cls, string id, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid cls, string id, [Out] char[] list, int size, int flags);
        static string UsbPath()
        {
            var cls = new Guid("b0a35f0e-6a3b-4c0f-9d5a-51f1e9a8c3d7"); int n; if (CM_Get_Device_Interface_List_SizeW(out n, ref cls, Device, 0) != 0 || n < 2 || n > 4096) return null;
            var all = new char[n]; if (CM_Get_Device_Interface_ListW(ref cls, Device, all, n, 0) != 0) return null; string s = new string(all); int end = s.IndexOf('\0'); return end > 4 ? s.Substring(0, end) : null;
        }

        // Windows' WinUSB driver holds the screen, also while it is being reset and cannot be opened.
        internal static bool Direct { get { return string.Equals(Registry.GetValue(Key, "Service", null) as string, "WINUSB", StringComparison.OrdinalIgnoreCase); } }
        internal static readonly LastWords Last = new LastWords();
        internal static string FindPort()
        {
            uint node, status, problem;
            if (CM_Locate_DevNodeW(out node, Device, 0) != 0) return null;
            if (CM_Get_DevNode_Status(out status, out problem, node, 0) != 0 || problem != 0 || (status & 8) == 0) return null;
            string service = Registry.GetValue(Key, "Service", null) as string; if (string.Equals(service, "WINUSB", StringComparison.OrdinalIgnoreCase)) return UsbPath();
            if (!string.Equals(service, "usbser", StringComparison.OrdinalIgnoreCase)) return null;
            var name = Registry.GetValue(Key + @"\Device Parameters", "PortName", null) as string;
            int n;
            if (name == null || !name.StartsWith("COM") || !int.TryParse(name.Substring(3), out n) || n < 1) return null;
            return name;
        }

        internal static bool Rival(string program, bool direct) { return !(direct && program == "UsbMonitor"); }
        internal static void OnlyUs()
        {
            // The program that came with the screen starts with Windows on most PCs. It only knows the serial driver and cannot reach a screen on WinUSB, so there nobody has to step back for it.
            bool direct = Direct;
            // One look at all programs instead of one for each name: this happens in the middle of every repair.
            var running = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (var o in Process.GetProcesses()) { try { running.Add(o.ProcessName); } catch (InvalidOperationException) { } o.Dispose(); }
            foreach (var n in new[] { "UsbMonitor", "TurzxRecovery", "TurzxPower", "PanelSession", "PanelPort", "FirePanelReset" })
            {
                if (Rival(n, direct) && running.Contains(n)) throw new UnauthorizedAccessException(n + " is running, so the panel is left to it.");
            }
        }

        public void Open()
        {
            // A screen that hangs is left alone until it has been replugged by software, because every further call into it hangs too. Now and then one try is made anyway.
            OnlyUs(); if (Hung && !Waiting) hungAt = Stopwatch.GetTimestamp(); var name = FindPort();      // refused because the reset helper runs: that was no try
            if (name == null) Aborted = 0;
            if (name == null) throw new IOException("Panel not found.");
            try { Take(name); }
            catch (IOException e)
            {
                // Right after a replug Windows can cut the opening short (0x800703E3). On 27 December 2026 a second try 0.6 s later worked.
                if (Marshal.GetHRForException(e) != unchecked((int)0x800703E3)) { Aborted = 0; throw; }
                int rounds = Aborted + 1; Aborted = 0; Close(); System.Threading.Thread.Sleep(600);
                OnlyUs(); if (FindPort() != name) throw new IOException("The panel moved while it was being opened.");
                try { Take(name); } catch (IOException again) { if (Marshal.GetHRForException(again) == unchecked((int)0x800703E3)) Aborted = rounds; throw; }
            }
            Aborted = 0;
            if (FindPort() != name) throw new IOException("The panel moved while it was being opened.");
        }

        // How many rounds of two tries in a row were cut short. After six the app ends, and its startup task starts a fresh copy within a minute.
        public static volatile int Aborted;
        void Take(string name)
        {
            var p = new RawPort(); try { p.Open(name); } catch (TimeoutException) { Hang_(); throw; } port = p; Hung = false;
        }
        // The driver does not come back from a call: the screen hangs, and only a replug helps.
        public static volatile bool Hung; static long hungAt; public static void Freed() { Hung = false; } static void Hang_() { if (!Hung) hungAt = Stopwatch.GetTimestamp(); Hung = true; }
        public bool Waiting { get { return Hung && (RawPort.Closing > 0 || Stopwatch.GetTimestamp() - hungAt < 90 * Stopwatch.Frequency); } }
        public bool Usable { get { var p = port; return p != null && p.Usable; } }
        public void Clear() { var p = port; if (p != null) p.Clear(); }
        // Lets go of the port and takes it again at once, about two milliseconds. Together with giving up the stuck write this makes a frozen screen listen again.
        long askedAt; bool fine; [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms); [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        void TimerFor(int limit)
        {
            if(limit < 50 && !fine) fine=timeBeginPeriod(1)==0;
            else if(limit >= 50 && fine) {timeEndPeriod(1); fine=false;}
        }
        // A healthy handle must not be discarded just to change the next write timeout.
        public void SetLimit(int limit)
        {
            var p=port;
            if(p==null || !p.Usable) return;
            p.Limit=limit;
            TimerFor(limit);
        }
        public bool Again(int limit)
        {
            var p = port; if (p == null || !p.Usable) return false; string name = FindPort(); if (name == null) return false;
            if (Stopwatch.GetTimestamp() - askedAt > Stopwatch.Frequency) { try { OnlyUs(); } catch (UnauthorizedAccessException) { return false; } askedAt = Stopwatch.GetTimestamp(); }
            TimerFor(limit);      // otherwise Windows rounds two milliseconds up to sixteen
            port = null; p.Close(); long t = Stopwatch.GetTimestamp(); while (RawPort.Closing > 0) { long gone = Stopwatch.GetTimestamp() - t; if (gone > 2 * Stopwatch.Frequency) { Hang_(); return false; } System.Threading.Thread.Sleep(gone * 200 < Stopwatch.Frequency ? 0 : 1); }
            var q = new RawPort { Limit = limit }; try { q.Open(name); } catch (TimeoutException) { Hang_(); return false; } catch (IOException) { return false; } port = q; return true;
        }

        // Only rehearsals hang here. On the real port every call has its own time limit (Raw.cs).
        static long inCall; static void Enter(int more) { System.Threading.Interlocked.Exchange(ref inCall, Stopwatch.GetTimestamp() + more * Stopwatch.Frequency); } static void Leave() { System.Threading.Interlocked.Exchange(ref inCall, 0); }
        public static double StuckFor { get { long t = System.Threading.Interlocked.Read(ref inCall); return t == 0 ? 0 : (Stopwatch.GetTimestamp() - t) / (double)Stopwatch.Frequency; } }
        public static void Hang() { Enter(0); System.Threading.Thread.Sleep(-1); }      // rehearsals only

        // 0 the screen works, 1 it is there but not working, 2 it is gone.
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent,uint child,uint flags);
        // A port can reappear under Windows' failed enumeration ID, even on a fresh process.
        // Only consider the last verified hub/port. A missing cable doesn't qualify.
        public static bool FailedEnumeration(string file)
        {
            try {
                var lines=File.ReadAllLines(file); int port;
                if(lines.Length<2 || !int.TryParse(lines[1],out port) || port<1 || port>255) return false;
                var parts=lines[0].Split('#'); uint hub;
                if(parts.Length!=4 || !parts[0].Equals(@"\\?\USB",StringComparison.OrdinalIgnoreCase) ||
                    CM_Locate_DevNodeW(out hub,@"USB\"+parts[1]+@"\"+parts[2],0)!=0) return false;
                foreach(var pid in new[]{"0002","0004"}) {
                    string prefix=@"USB\VID_0000&PID_"+pid;
                    using(var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\"+prefix)) {
                        if(key==null) continue;
                        foreach(var id in key.GetSubKeyNames()){
                            uint child,parent,status,problem;
                            if(id.EndsWith("&"+port,StringComparison.Ordinal) &&
                                CM_Locate_DevNodeW(out child,prefix+@"\"+id,0)==0 &&
                                CM_Get_Parent(out parent,child,0)==0 && parent==hub &&
                                CM_Get_DevNode_Status(out status,out problem,child,0)==0 && problem==43) return true;
                        }
                    }
                }
            } catch(Exception) {}
            return false;
        }
        public static int Plugged() { uint node, status, problem; if (CM_Locate_DevNodeW(out node, Device, 0) != 0) return 2; return CM_Get_DevNode_Status(out status, out problem, node, 0) == 0 && problem == 0 && (status & 8) != 0 ? 0 : 1; }

        public double LastMs { get; private set; }
        public void Write(byte[] data) { long t = Stopwatch.GetTimestamp(); LastMs = 0; try { if(port==null) throw new IOException("Serial link closed during recovery."); Last.Add(data); try { port.Write(data); } catch (Exception) { Last.Failed(); throw; } Last.Good(); LastMs = (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency; } catch (TimeoutException) { if (!port.Usable) Hang_(); throw; } }

        public void Close()
        {
            TimerFor(250); var p = port; port = null;
            if (p == null) return;
            try { p.Close(); } catch (Exception) { }
        }
    }

    // Remembers the last pieces that were sent, and writes them to a file when the screen suddenly takes no more. So freezes can be compared: is it something in the data?
    // The file holds pixels and drawing commands only. For each piece: how many milliseconds ago, its length, 1 when it went through, the bytes.
    public sealed class LastWords
    {
        public const int Most = 32768, Files = 30; public string Folder; public long Good_, Saved; sealed class Piece { public long At; public byte[] Data; public bool Ok; }
        readonly System.Collections.Generic.Queue<Piece> all = new System.Collections.Generic.Queue<Piece>(); Piece last; int held;
        public void Add(byte[] d) { if (Folder == null) return; last = new Piece { At = Stopwatch.GetTimestamp(), Data = (byte[])d.Clone() }; all.Enqueue(last); held += d.Length; while (held > Most && all.Count > 1) held -= all.Dequeue().Data.Length; }
        public void Good() { if (last != null) { last.Ok = true; Good_++; } }
        // Only the first failure after at least a hundred good pieces says something.
        public void Failed()
        {
            if (Folder == null || last == null) return; bool worth = Good_ >= 100; long good = Good_; Good_ = 0; if (!worth) { all.Clear(); held = 0; return; }
            try
            {
                Directory.CreateDirectory(Folder); var old = Directory.GetFiles(Folder, "freeze-*.bin"); Array.Sort(old, StringComparer.Ordinal); for (int i = 0; i <= old.Length - Files; i++) File.Delete(old[i]);
                using (var f = new BinaryWriter(File.Create(Path.Combine(Folder, "freeze-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".bin")))) { f.Write(good); f.Write(all.Count); foreach (var x in all) { f.Write((int)((last.At - x.At) * 1000 / Stopwatch.Frequency)); f.Write(x.Data.Length); f.Write((byte)(x.Ok ? 1 : 0)); f.Write(x.Data); } } Saved++;
            }
            catch (Exception) { } all.Clear(); held = 0;
        }
    }

    public struct Rect { public int X, Y, W, H; }

    // Sends only what changed, and recovers from failures by itself.
    public sealed partial class Sender
    {
        static readonly int[] Backoff = { 500, 1000, 2000, 5000, 10000 };
        readonly ILink link;
        readonly Func<long> now;
        readonly Action<int> sleep;
        readonly Action<string> log;
        readonly int brightness;
        ushort[] shown;              // what the panel is known to show, or null
        bool open;
        int failures;                // consecutive failures without a complete picture
        long nextTry, connectedAt, secondRedrawAt = -1, failedAt = -1;
        bool blockedNoted;

        public long BytesSent, Writes, Failures, Reconnects, Recoveries;   // a recovery counts once the second full picture has been sent
        public long Drops;           // how often a working connection was lost
        // Quick repairs in a row: after the second within a minute the flames use much less of the USB port, and come back step by step. (154 failed writes in 19 minutes of one game, 31 December 2026.)
        int fireCap = 85; long lastSwift = -1, raiseAt, credit, creditAt, creditBytes;
        public int LimitFire(int wanted)
        {
            if (fireCap < 85 && open && failedAt < 0 && now() >= raiseAt) { fireCap += 5; raiseAt = now() + 120000; if (fireCap >= 85) log("The USB screen has been calm for a while. The flames have their normal share again."); }
            return Math.Min(wanted, fireCap);
        }
        // While limited, everything that was sent counts: 60 bytes a millisecond at 30%. Numbers and repairs went first, the flames get the rest. The debt is kept small, so a big repair never stops them for long.
        public bool RoomForFire()
        {
            if (fireCap >= 85) return true; long t = now(); credit = Math.Max(-30000, Math.Min(3000, credit + (t - creditAt) * fireCap * 2 - (BytesSent - creditBytes))); creditAt = t; creditBytes = BytesSent; return credit > 0;
        }
        void CalmFire()
        {
            if (lastSwift >= 0 && failedAt - lastSwift <= 60000) { if (fireCap > 30) { log("Two dropouts within a minute. The flames use much less of the USB port for a while."); fireCap = 30; } }
            lastSwift = failedAt; raiseAt = failedAt + 120000; credit = 0; creditAt = failedAt; creditBytes = BytesSent;
        }
        public int Row;              // failures on an open port in a row, without a complete picture in between
        int owed;                    // pixel bytes of a block that may not have arrived completely
        public volatile bool Halt;   // set to stop between two blocks
        public bool Connected { get { return open; } }
        public long LastRecoveryMs = -1;

        public Sender(ILink link, int brightness, Func<long> now, Action<int> sleep, Action<string> log)
        { this.link = link; this.brightness = brightness; this.now = now; this.sleep = sleep; this.log = log; }

        // The backlight is set once when connecting and never changed after that. On 28 December 2026 the panel dropped out twice within about two seconds of a new backlight value,
        // on a calm desktop where it otherwise ran for hours. So the owner's brightness setting dims the picture itself (Face and FireLoop.Paint).
        public long SlowestWrite;
        // Careful mode, measured on the real panel on 28 December 2026 with the graphics card at 230 W: whole pictures at 60 KB/s lost the connection
        // after 20 to 65 KB and ended in a freeze, numbers alone at 7 KB/s ran for minutes. So after a dropout only little is sent for a while:
        // the picture that is already there stays, the numbers go on, and the rest is renewed slowly. The flames rest until the time is over.
        public bool Thrifty; public static int CarefulRate = 10000; public bool Done = true;
        // With a calm graphics card 45 seconds are enough: there the full flames have run for hours.
        public void Relax() { if (Careful && open && complete && now() - carefulFrom >= (Brisk ? 5000 : 45000)) { carefulUntil = fireRestUntil = now(); log("All calm. The flames move again."); } }
        long carefulUntil = -1, carefulFrom, bucketAt, troubleAt = -1; int carefulRow, renewAt = -1, fullAt; double bucket; ushort[] kept, still; Rect cut; bool hasCut, complete;
        const int Parts = 600;
        static Rect Part(int n) { return new Rect { X = n % 5 * 64, Y = n / 5 * 4, W = 64, H = 4 }; }
        public bool Careful { get { return now() < carefulUntil; } }
        public void BeCareful(int ms) { if (!Careful) bucket = 0; bucket = Math.Max(bucket, -4000); bucketAt = carefulFrom = now(); carefulUntil = Math.Max(carefulUntil, now() + ms); fireRestUntil = Math.Max(fireRestUntil, carefulUntil); }
        // Heavy: a game is running. Otherwise a screen that listens in short spells gets its whole picture at once (3 s instead of 70), because every stop is healed anyway.
        public volatile bool Heavy; bool Brisk { get { return Spells && !Heavy; } }
        // After a dropout in a game, while the screen listens in short spells. Every freeze on 28 December 2026 after 8:47 PM began with giving up a stuck write: the USB driver did not come back from that.
        // Whoever writes a little in every turn needs that about twenty times a second. So all of it goes out in one burst a second, and little is asked of the driver in between.
        public bool Hush { get { return Heavy && Spells && Careful; } } long hushNext; bool hushed;
        // Keep complete numbers together. A recovered link accepts about 28ms of pixels.
        // Leave a margin before the next timeout; a command already started must finish.
        long turnHeals, turnBytes;
        bool batch;
        bool EndBurst() {
            if(!batch || !Hush) return false;
            if(Heals==turnHeals) return BytesSent-turnBytes>=4608;
            return Heals-turnHeals>=2 || now()-healedAt>=20 || BytesSent-turnBytes>=4608;
        }
        // In a game too the picture has to come back soon: on 28 December 2026 at 8:47 PM it took 69 s after the reset, and the next freeze came 15 s later. While the screen listens in short spells
        // every stop is healed, so a missing picture goes three times as fast (about ten seconds), still well under what the flames use in a game. Afterwards it is careful as before.
        bool Room() { if (!Careful || Brisk) return true; bool soon = shown == null && Spells; long t = now(); bucket = Math.Min(soon ? 1600 : Hush ? 16000 : 700, bucket + (t - bucketAt) * (soon ? 3 : Hush ? 1.6 : 1) * CarefulRate / 1000.0); bucketAt = t; return bucket > 0; }

        // Goes over the whole picture once more, slowly, in case the panel misread something around a dropout. Sends what should already be there.
        public void Renew() { Renew(false); }
        // After a quick repair the screen is still told to be awake and how bright, in case it did lose something, but at most once a minute, because the flames wait for that.
        bool settingsDue; long settingsAt = -60000;
        // Where the pass over the picture goes on after a dropout. Until version 0.19.7 it began at the top each time, and with several dropouts a minute the bottom had to wait up to 80 s (found by Codex).
        // It is still a whole pass of all pieces after the last dropout, only the order differs.
        int sweepFrom;
        bool Settings()
        {
            if (!settingsDue || Halt || now() - connectedAt < 1000 || now() - settingsAt < 60000 || !Room()) return false;
            try { Cmd(Proto.Command(0, 0, 0, 0, Proto.CmdWake)); sleep(100); Cmd(Proto.PortraitCommand()); sleep(20); Cmd(Proto.BrightnessCommand(brightness)); sleep(20); settingsDue = false; settingsAt = now(); } catch (Exception e) { Fail("telling the screen its settings again", e); }
            return true;
        }
        bool swiftPass;      // after the port was switched on again the pass is quick, in case the screen did lose something
        void Renew(bool reserved)
        {
            if (!open || shown == null || failures > 0) return; if (Row > 0 && now() - connectedAt > 20000) Row = 0;
            if (Hush && (hushed || EndBurst())) return; if (!InStep()) return; if (Settings()) return;
            // One last pass when a burst of changes settles. A silent loss of a small
            // bitmap header cannot reliably be inferred from timing a two-byte write.
            if (Heals>0 && !Heavy && !Halt && now()-lastChange>2500 && checkIdle && now()-lastIdle>30000) {
                checkIdle=false; lastIdle=now(); recheck=true; renewAt=1; renewFrom=now();
            } if (renewAt < 0) { Mend(); return; } if (now() - connectedAt < (swiftPass ? 300 : 3000) || now() < renewFrom) return; long before = BytesSent;
            try
            {
                if (renewAt == 0) { if (Halt || !Room()) return; Cmd(Proto.Command(0, 0, 0, 0, Proto.CmdWake)); sleep(100); if (Halt) return; Cmd(Proto.PortraitCommand()); sleep(20); if (Halt) return; Cmd(Proto.BrightnessCommand(brightness)); sleep(20); }
                if (renewAt == 1 && recheck && !Halt) Cmd(Proto.PortraitCommand());
                int firstTile=renewAt;
                while (renewAt < Parts && !EndBurst() && (!reserved || renewAt-firstTile<3) && BytesSent - before < (Hush ? 6000 : Calm && !swiftPass ? 500 : 1500) && Room()) { if (Halt) return; Send(shown, Part((renewAt + sweepFrom) % Parts)); renewAt++; }
                if (renewAt >= Parts && !Halt) Send(shown, Part(sweepFrom));      // a pass without the settings begins at 1
            }
            catch (Exception e) { Fail("renewing the picture", e); return; }
            if (renewAt >= Parts) { renewAt = -1; swiftPass = false; if (recheck) { recheck = false; log("The new picture was gone over once more."); return; } Recoveries++; log("The whole picture has been renewed slowly after the dropout."); }
        }

        // In quiet times one small piece a second is sent again, the same pixels that should be there already. If the screen ever lost or misread something
        // without telling, it is right again within ten minutes at the latest. Costs half a kilobyte a second.
        public static int MendEvery = 1000; long mendNext; int mendAt; public long Mended;
        // The flames are drawn again all the time, but boxes and background only when they change. If the frozen screen misread a piece of a whole new picture, it stayed
        // wrong until Mend() came by, up to ten minutes. So such a picture is gone over once more right away, about ten seconds, and Mend() goes five times as fast.
        long lastChange, lastIdle=-30001; bool checkIdle; bool recheck; public void Recheck() { Recheck(false); } void Recheck(bool fresh) { if (!Spells && !fresh || !complete) return; recheck = true; renewAt = 1; renewFrom = now() + 300; }
        void Mend()
        {
            // While throttled, keep a single 512-byte check alive inside the existing budget so lost commands can still be detected.
            if (!complete || Halt || now() - connectedAt < 3000 || now() < mendNext || (Careful && (!Spells || !Room()))) return;
            mendNext = now() + (Spells && !Careful ? MendEvery / 5 : MendEvery);
            for (int k=0; k < (Hush ? 2 : 1); k++) {
                if (k>0 && (Halt || EndBurst() || !Room())) break;
                try { Send(shown, Part(mendAt)); } catch (Exception e) { Fail("refreshing a piece of the picture", e); return; }
                mendAt = (mendAt + 1) % Parts; Mended++;
            }
        }

        string unfinished = "";
        void Put(byte[] data) { bucket -= data.Length; long t = now(); try { link.Write(data); } catch (Exception) { unfinished = " Unfinished: " + data.Length + " bytes, " + (open && shown == null ? "startup or full redraw" : "update") + ", after " + BytesSent + " good ones."; throw; } SlowestWrite = Math.Max(SlowestWrite, now() - t); Writes++; BytesSent += data.Length; }

        // Returns true when the panel is up to date with this frame. Pixels marked as fire are skipped unless
        // the whole picture is being drawn, because Fire() looks after them.
        public bool Step(ushort[] frame) { return Step(frame, null); }
        public bool Step(ushort[] frame, bool[] fire) { return Step(frame, fire, int.MaxValue); }
        // atMost spreads new readings over a few turns, so the flames never stop for them. A whole picture is never cut short.
        public bool Step(ushort[] frame, bool[] fire, int atMost) { return Step(frame, fire, atMost, false); }
        // tight: cut closely around what differs, for a new page. Emptying the boxes and then filling them so needs no more data than one pass did before (234 and 248 KB on average).
        public bool Step(ushort[] frame, bool[] fire, int atMost, bool tight)
        {
            NoFades();
            if (!open)
            {
                if (now() < nextTry) return false; var keeper = link as IKeeps; if (keeper != null && keeper.Waiting) return false;
                bool opened = false;
                try
                {
                    link.Open(); opened = true;
                    open = true;
                    shown = null;
                    // A block that was cut off leaves the panel waiting for the rest of its pixels. It would take the next commands for pixels,
                    // and then pixels for commands. On 28 December 2026 the panel hung for good right after such a reconnect. So the block is filled up with black first.
                    // The helper has just switched the port on again. The screen had power all the time and kept its settings, so the pauses that a fresh screen needs are left out: they were 200 of the 514 ms
                    // that half of all repairs took on 29 December 2026. The way up is told anyway, without a pause, as before every pass over the picture. The other settings follow in Renew().
                    bool quickBack = Direct && Swift && Cycled && kept != null && failedAt >= 0 && now() - failedAt <= 3500;
                    if (owed > 0) { int rest = owed; owed = 0; while (rest > 0) { Cmd(new byte[Math.Min(512, rest)]); rest -= 512; } if (!quickBack) sleep(60); }
                    // After a freeze a fresh copy of the app does not know what was cut off, and on 29 December 2026 at 2:12 AM the picture stayed wrong after such a repair without one failure.
                    // So the screen is asked first, by its speed: while it still waits for pixels it gets black, and only then the settings.
                    if (Direct) { int quick = 0, fed = 0; for (; quick < 4 && fed < Proto.W * Proto.H * 2 + 8192; fed += 512) quick = SlowZeros() ? 0 : quick + 1; if (fed > 2048) log("The screen was still waiting for pixels when it was connected. It got " + fed / 1024 + " KB of black first."); if (!quickBack) sleep(20); }
                    if (quickBack) { Cmd(Proto.PortraitCommand()); settingsDue = true; }
                    else
                    {
                        Cmd(Proto.Command(0, 0, 0, 0, Proto.CmdWake)); sleep(100);
                        Cmd(Proto.PortraitCommand()); sleep(20);
                        Cmd(Proto.BrightnessCommand(brightness)); sleep(20); settingsDue = false; settingsAt = now();
                    }
                }
                catch (Exception e) { Fail("connecting", e, opened); return false; }
            }
            // Away for longer than a repair of the port takes: perhaps the cable was out, and then the screen is empty. So everything is sent again.
            if (Direct && kept != null && failedAt >= 0 && now() - failedAt > (Cycled ? 3500 : 2500)) { kept = null; hasCut = false; log("The screen was away for " + (now() - failedAt) + " ms. The whole picture is sent again."); }
            if (Thrifty && kept != null)
            {
                // Only the port was interrupted. The picture is still on the panel, except for the piece that was cut off.
                shown = kept; try { if (hasCut) Send(shown, cut); } catch (Exception e) { Fail("going on after a dropout", e); return false; }
                kept = null; complete = true; failures = 0; Gone = false; connectedAt = now(); renewAt = 0; blockedNoted = false; Reconnects++; LastRecoveryMs = now() - failedAt; failedAt = -1; if (Direct && Swift) { Row = 0; log("The port is on again. Going on " + LastRecoveryMs + " ms after the failure."); Recheck(true); swiftPass = true; return true; }
                log("Going on " + LastRecoveryMs + " ms after the failure. Little is sent for " + (carefulUntil - now()) / 1000 + " s, and the flames rest."); return true;
            }
            if (Thrifty && Careful && shown == null && !Brisk)
            {
                // A whole picture in small portions over about half a minute. It is a still, so no part shows other flames than the next.
                if (still == null) { still = (ushort[])frame.Clone(); fullAt = 0; }
                try { while (fullAt < Parts && Room()) { if (Halt) return false; Raw(still, Part(fullAt)); fullAt++; } } catch (Exception e) { Fail("drawing the picture slowly", e); return false; }
                if (fullAt < Parts) return false; shown = still; still = null; complete = true; Finished(); return true;
            }
            // A failed write can leave the panel part-way through a block, so draw everything
            // a second time shortly after reconnecting. That clears any leftover garbage.
            bool second = secondRedrawAt >= 0 && now() >= secondRedrawAt;
            if (second) { secondRedrawAt = -1; shown = null; }
            bool full = shown == null;
            if (full) { shown = new ushort[Proto.W * Proto.H]; complete = false; } Done = false;
            Rect at = new Rect(); long sentBefore = BytesSent;
            try
            {
                // The first picture after a failure may have been read out of step, and with it the settings. So they are sent again too. (Found by Codex.)
                if (second) { if (Halt) return false; Cmd(Proto.Command(0, 0, 0, 0, Proto.CmdWake)); sleep(100); if (Halt) return false; Cmd(Proto.PortraitCommand()); sleep(20); if (Halt) return false; Cmd(Proto.BrightnessCommand(brightness)); sleep(20); }
                foreach (var r in tight && !full ? Tight(shown, frame, fire) : Changes(shown, frame, full, fire)) { if (Halt) return false; if (!full && (BytesSent - sentBefore >= atMost || !Room())) return true; at = r; Send(frame, r); if (!Spells && (Calm || now() < gentleUntil)) sleep((r.W * r.H * 18 + 1023) / 1024); }
            }
            catch (Exception e) { Fail("drawing block " + at.X + "," + at.Y + " " + at.W + "x" + at.H, e); return false; }

            Done = true; complete = true; still = null; if (second) Recoveries++;
            if (second) log("Second full picture sent.  That clears any leftovers from the failure.");
            Finished(); return true;
        }

        void Finished()
        {
            if (failures > 0 || connectedAt == 0)
            {
                connectedAt = now();
                if (failedAt >= 0)
                {
                    LastRecoveryMs = now() - failedAt; Reconnects++;
                    log("Reconnected. Full picture sent " + LastRecoveryMs + " ms after the failure.");
                    if (Thrifty) renewAt = 0; else secondRedrawAt = now() + 3000;
                }
                else { log("Connected. Full picture sent."); Recheck(Direct); }
                failures = 0; Row = 0; Gone = false; failedAt = -1; blockedNoted = false;
            }
        }

        // New readings. Each number changes as a whole and fades from the old value to the new one, so no line is seen wiping over it.
        // A number is a group of changed spots close together. Its steps are never cut in half: a step goes out completely in one turn.
        // At most about perTurn bytes go out in a turn, so the flames keep moving. The numbers that waited longest go first.
        // The two big temperatures: every digit that changes dims as a whole, in its full size and shape, and at the darkest moment the new one takes its place and brightens the same way.
        // So the owner never sees two numbers over each other, chopped pieces with straight edges, or digits that get thinner (their words about the three ways tried before, 28 and 29 December 2026).
        public const int BigFrom = 40;      // so many pixels high, only the two temperatures are
        static int Beside(int perTurn) { return perTurn > 3000 ? 2400 : 1400; }      // what the other numbers may use meanwhile
        // All big digits that change at the same moment fade together, also those of the other temperature. Every digit keeps its full, crisp shape: it dims a little as a whole, the new one
        // takes its place at once, and brightens. No step in between with both half there: that makes dark patches inside. It never gets dark: at first it went down to almost black, and the owner saw "darkness within the number". What the owner did not like (28 and 29 December 2026): one number finished before the other began, painted from left to right
        // (a straight line passed over), digits that shrink, and digits softened, moved and painted in scattered thin lines (fuzzy inside). So a step paints one digit at a time, by turns from
        // both sides of the screen, once from its middle outwards and once from its sides inwards, and nothing travels anywhere.
        void Together(List<Fade> fresh, ushort[] frame, bool[] fire)
        {
            var tall = new List<Fade>(); foreach (var f in fresh) if (f.Big) { Flow(f, frame, fire); if (f.Big) tall.Add(f); } if (tall.Count == 0) return;
            var digits = new List<Fade>(); foreach (var f in tall) digits.AddRange(Digits(f)); digits.Sort((a, b) => Tall ? a.Box.X.CompareTo(b.Box.X) : a.Box.Y.CompareTo(b.Box.Y));
            int n = digits.Count, whole = 0; var points = new List<int>(); foreach (var d in digits) { Rect[] some; whole += Cut(new List<int>(d.At), 8, out some); points.AddRange(d.At); } points.Sort();
            // As many steps as the line can paint in a third of a second. In games it rests in between, so there are fewer.
            bool gentle = !Spells && (Calm && NumberRest || this.now() < gentleUntil); int rounds = whole <= 3300 ? gentle ? 8 : 10 : whole <= 7000 ? gentle ? 6 : 7 : gentle ? 4 : 6, budget = whole <= 7000 || gentle ? 6900 : 7800; double floor = Dimmest; int down = (rounds - 1) / 2;
            var all = new Fade { Big = true, Boxes = new Rect[n], Box = digits[0].Box, Steps = rounds * n, At = points.ToArray() }; all.From = new ushort[points.Count]; all.To = new ushort[points.Count]; for (int i = 0; i < points.Count; i++) { all.From[i] = shown[points[i]]; all.To[i] = frame[points[i]]; } for (int d = 0; d < n; d++) all.Boxes[d] = digits[d].Box;
            all.Ways = new ushort[all.Steps][]; all.Spots = new int[all.Steps][]; all.Parts = new Rect[all.Steps][]; var size = new int[all.Steps]; var now = (ushort[])shown.Clone();
            for (int s = 0; s < all.Steps; s++)
            {
                int k = s / n + 1, m = s % n, d = m % 2 == 0 ? m / 2 : n - 1 - m / 2; bool old = k <= down; double light = k >= rounds ? 1 : floor + (1 - floor) * (old ? 1 - k / (double)down : (k - down) / (double)(rounds - down)); var one = digits[d]; var at = new List<int>(); var what = new List<ushort>();
                for (int i = 0; i < one.At.Length; i++) { int p = one.At[i]; ushort v = k >= rounds ? one.To[i] : (ushort)Between(behindNow[p], old ? one.From[i] : one.To[i], light); if (v == now[p]) continue; now[p] = v; at.Add(p); what.Add(v); }
                Rect[] made; size[s] = Cut(at, 8, out made); all.Parts[s] = Inside(made, one.Box, k % 2 == 1); all.Spots[s] = at.ToArray(); all.Ways[s] = what.ToArray();
            }
            // A turn ends with a whole round where that fits, so all digits are equally bright then.
            var ends = new List<int>(); int block = whole <= 7000 ? n : 1, used = 0; for (int s = 0; s < all.Steps; s += block) { int next = 0; for (int i = s; i < s + block; i++) next += size[i]; if (used > 0 && used + next > budget) { ends.Add(s); used = 0; } used += next; all.Bytes = Math.Max(all.Bytes, used); } ends.Add(all.Steps); all.Ends = ends.ToArray();
            int place = fresh.IndexOf(tall[0]); fresh[place] = all; foreach (var f in tall) fresh.Remove(f);
        }
        const double Dimmest = 0.88;      // at 0.6 the owner still saw the numbers "fade dark" (29 December 2026)
         ushort[] behindNow;
        // The pieces of a digit from its middle to its sides, or the other way round.
        static Rect[] Inside(Rect[] all, Rect box, bool outwards)
        {
            var l = new List<Rect>(all); int middle = box.Y * 2 + box.H; l.Sort((a, b) => { int p = Math.Abs(a.Y * 2 + a.H - middle), q = Math.Abs(b.Y * 2 + b.H - middle); if (p != q) return outwards ? p.CompareTo(q) : q.CompareTo(p); return a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X); }); return l.ToArray();
        }
        // The digits of a number, taken apart where nothing is between them along the line of text.
        List<Fade> Digits(Fade f)
        {
            var used = new bool[Proto.H + 1]; foreach (int i in f.At) used[Tall ? i % Proto.W : i / Proto.W] = true; var made = new List<Fade>();
            for (int a = 0; a < used.Length; a++)
            {
                if (!used[a]) continue; int b = a; while (used[b]) b++; var at = new List<int>(); var from = new List<ushort>(); var to = new List<ushort>(); int x0 = Proto.W, x1 = 0;
                for (int n = 0; n < f.At.Length; n++) { int i = f.At[n], p = Tall ? i % Proto.W : i / Proto.W; if (p < a || p >= b) continue; at.Add(i); from.Add(f.From[n]); to.Add(f.To[n]); x0 = Math.Min(x0, i % Proto.W); x1 = Math.Max(x1, i % Proto.W); }
                int y0 = at[0] / Proto.W; made.Add(new Fade { At = at.ToArray(), From = from.ToArray(), To = to.ToArray(), Box = new Rect { X = x0, Y = y0, W = x1 - x0 + 1, H = at[at.Count - 1] / Proto.W - y0 + 1 } }); a = b;
            }
            return made;
        }
        sealed class Fade { public int[] At; public ushort[] From, To; public Rect[] Blocks; public Rect[][] Parts; public ushort[][] Ways; public bool Big; public Rect Box; public Rect[] Boxes; public int[][] Spots; public int[] Ends; public int Turn; public int Step, Steps, Bytes, Per = 1; public long Born; }      // Per: so many steps go out in one turn
        readonly List<Fade> fades = new List<Fade>(); readonly bool[] taken = new bool[Proto.W * Proto.H]; readonly ushort[] mix = new ushort[Proto.W * Proto.H];
        const int Spot = 4, SpotsX = Proto.W / Spot, SpotsY = Proto.H / Spot; readonly long[] startedAt = new long[SpotsX * SpotsY];
        public long NumberSteps, NumberMs, SlowestNumber, FadesDone, FadeMs, SlowestFade; public int Fading { get { return fades.Count; } } public bool Flowing { get { foreach (var f in fades) if (f.Big) return true; return false; } }

        // The small numbers: the old one goes at once, and the new one is there in the same step at three quarters of its light and becomes full. So the two never lie over each other,
        // and the number is never dark in between (it was until 0.18.0, and the owner did not like it). Parts both have in common stay lit all the time. Dark letters on light boxes work the other way round.
        public static bool DarkText;
        internal static ushort Turn(int a, int b, int k, int n) { return (ushort)(Part(a >> 11, b >> 11, k, n) << 11 | Part(a >> 5 & 63, b >> 5 & 63, k, n) << 5 | Part(a & 31, b & 31, k, n)); }
        static int Part(int a, int b, int k, int n)
        {
            if (a == b || k >= n || (b < a) != DarkText) return b; return a + (int)Math.Round((b - a) * (0.75 + 0.25 * (k - 1) / (n - 1)));
        }
        static ushort Blend(int a, int b, int k, int n)
        {
            int r = ((a >> 11) * (n - k) + (b >> 11) * k + n / 2) / n, g = (((a >> 5) & 63) * (n - k) + ((b >> 5) & 63) * k + n / 2) / n, l = ((a & 31) * (n - k) + (b & 31) * k + n / 2) / n;
            return (ushort)((r << 11) | (g << 5) | l);
        }

        // The flames stop at one moment. Everything where flames can be is sent once from that moment, a few tiles at a time, so no patches of other moments stay between them.
        int settleAt = -1; bool[] settleIn; public bool Settling { get { return settleAt >= 0; } } public void Settle(bool[] where) { settleAt = 0; settleIn = where; } public long Settled;
        bool SettleSome(ushort[] frame)
        {
            for (int sent = 0; settleAt >= 0 && settleAt < Parts && sent < (batch ? 3 : 1); )
            {
                var r = Part(settleAt); bool other = false; for (int y = r.Y; y < r.Y + r.H && !other; y++) for (int i = y * Proto.W + r.X, e = i + r.W; i < e; i++) if (settleIn[i] && shown[i] != frame[i]) { other = true; break; }
                if (other) { if (Halt || sent > 0 && !Room()) return true; try { Send(frame, r); } catch (Exception e) { Fail("settling the flames", e); return false; } sent++; Settled++; } settleAt++;
            }
            if (settleAt >= Parts) settleAt = -1; return true;
        }
        public bool Numbers(ushort[] frame, bool[] fire, int steps, int perTurn)
        {
            if (!open || shown == null || failures > 0) return false;
            batch=Hush; if (batch) { turnHeals=Heals; turnBytes=BytesSent; hushed = now() < hushNext; if (hushed) return true; hushNext = now() + 1000; steps = 1; perTurn = int.MaxValue; }
            // Limit the initial verification pass to three tiles before stats. Let the fire settle first.
            if (batch && Thrifty && !Settling) { if(renewAt<0) Mend(); else Renew(true); if (!open || failures > 0) return false; }
            if (settleAt >= 0) { NoFades(); if (!SettleSome(frame)) return false; if (batch && EndBurst()) return true; }
            if (!Room()) return true; int usual = perTurn; foreach (var f in fades) if (f.Big) perTurn = Math.Max(perTurn, f.Bytes + Beside(usual)); int left = perTurn; bool any = false;
            for (int n = 0; n < fades.Count; n++)
            {
                var f = fades[n]; if(any && EndBurst()) break; if (any && (f.Bytes > left || !Room())) continue;
                if (!Show(f)) return false;
                any = true; left -= f.Bytes; if (f.Step >= f.Steps) { foreach (int i in f.At) taken[i] = false; fades.RemoveAt(n--); long took = now() - f.Born; FadesDone++; FadeMs += took; SlowestFade = Math.Max(SlowestFade, took); }
            }
            if (any && (EndBurst() || left < 200 || !Room())) return true;
            var fresh = Groups(frame, fire); int total = 0; foreach (var f in fresh) total += f.Bytes; int big = steps < 2 ? 1 : 2; if (big > 1) Together(fresh, frame, fire);
            // When very much changes at once, fewer steps, so it never falls behind.
            steps = Math.Max(1, Math.Min(steps, 24000 / Math.Max(1, total)));
            // A number only starts when it can go on every turn until it is done. Otherwise it would stand half changed while others go first.
            int busy = 0; foreach (var f in fades) busy += f.Bytes;
            foreach (var f in fresh)
            {
                if(any && EndBurst()) break; if (any && !Room()) continue;
                // A newer value waits until the change that is under way at the same place is done.
                bool under = false; foreach (var o in fades) foreach (var q in o.Boxes ?? new[] { o.Box }) foreach (var b in f.Boxes ?? new[] { f.Box }) under |= b.X < q.X + q.W && q.X < b.X + b.W && b.Y < q.Y + q.H && q.Y < b.Y + b.H; if (under) continue; if (any && f.Bytes > left) continue;
                if (f.Big && big > 1 && busy == 0) { perTurn = Math.Max(perTurn, f.Bytes + Beside(usual)); left = perTurn; }
                if ((f.Big ? big : steps) > 1 && busy > 0 && busy + f.Bytes > perTurn) { if (f.Bytes > perTurn) break; continue; }
                if (!f.Big || big < 2) f.Steps = steps; f.Born = now(); busy += f.Bytes; foreach (int i in f.At) { taken[i] = true; startedAt[i / Proto.W / Spot * SpotsX + i % Proto.W / Spot] = now() + 1; }
                fades.Add(f); if (!Show(f)) return false;
                any = true; left -= f.Bytes; if (f.Step >= f.Steps) { foreach (int i in f.At) taken[i] = false; fades.Remove(f); }
            }
            return true;
        }

        bool Show(Fade f) { int until = f.Ends != null && f.Turn < f.Ends.Length ? f.Ends[f.Turn++] : f.Step + f.Per; while (f.Step < until && f.Step < f.Steps) if (!ShowOne(f)) return false; return true; }
        int rest;
        bool ShowOne(Fade f)
        {
            int k = f.Step + 1; long t = now();
            bool flows = f.Ways != null && f.Steps > 1; var blocks = flows ? f.Parts[k - 1] : f.Blocks;
            foreach (var r in blocks) for (int y = r.Y; y < r.Y + r.H; y++) Array.Copy(shown, y * Proto.W + r.X, mix, y * Proto.W + r.X, r.W);
            if (flows) { var on = f.Spots[k - 1]; var v = f.Ways[k - 1]; for (int n = 0; n < on.Length; n++) mix[on[n]] = v[n]; } else for (int n = 0; n < f.At.Length; n++) mix[f.At[n]] = Turn(f.From[n], f.To[n], k, f.Steps);
            foreach (var r in blocks)
            {
                if (Halt) return false;                         // between two blocks, never inside one
                try { Send(mix, r); } catch (Exception e) { Fail("drawing a number", e); return false; }
                if (!Spells && (Calm && NumberRest || now() < gentleUntil)) { rest += r.W * r.H * 18; if (!flows || rest >= 6 * 1024) { sleep((rest + 1023) / 1024); rest = 0; } }      // the pieces of a digit rest together
            }
            f.Step = k; NumberSteps++; NumberMs += now() - t; SlowestNumber = Math.Max(SlowestNumber, now() - t); return true;
        }

        void NoFades() { if (fades.Count == 0) return; fades.Clear(); Array.Clear(taken, 0, taken.Length); }

        // Changed spots that touch, or nearly touch along the line of text, belong to the same number.
        public bool[] Solo;      // the upright bars: they change on their own
        List<Fade> Groups(ushort[] frame, bool[] fire)
        {
            var spot = new bool[SpotsX * SpotsY]; var all = new List<Fade>(); var ages = new Dictionary<Fade, long>();
            for (int pass = Solo == null ? 1 : 0; pass < 2; pass++)
            {
            bool bars = pass == 0; for (int i = 0; i < frame.Length; i++) if (shown[i] != frame[i] && !fire[i] && !taken[i] && !Own(i) && (Solo == null || Solo[i] == bars)) spot[i / Proto.W / Spot * SpotsX + i % Proto.W / Spot] = true;
            var todo = new Queue<int>();
            for (int s = 0; s < spot.Length; s++)
            {
                if (!spot[s]) continue; spot[s] = false; todo.Enqueue(s); int first = s / SpotsX; long age = long.MaxValue; var at = new List<int>();
                while (todo.Count > 0)
                {
                    int c = todo.Dequeue(), cx = c % SpotsX, cy = c / SpotsX; age = Math.Min(age, startedAt[c]);
                    for (int y = cy * Spot; y < (cy + 1) * Spot; y++) for (int x = cx * Spot; x < (cx + 1) * Spot; x++) { int i = y * Proto.W + x; if (shown[i] != frame[i] && !fire[i] && !taken[i] && !Own(i) && (Solo == null || Solo[i] == bars)) at.Add(i); }
                    for (int dy = -2; dy <= 2; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = cx + dx, ny = cy + dy; if (nx < 0 || ny < 0 || nx >= SpotsX || ny >= SpotsY || ny - first > 24) continue;      // nothing wider than about 100 pixels
                        int n = ny * SpotsX + nx; if (spot[n]) { spot[n] = false; todo.Enqueue(n); }
                    }
                }
                at.Sort(); var f = new Fade { At = at.ToArray() }; f.From = new ushort[at.Count]; f.To = new ushort[at.Count]; for (int n = 0; n < at.Count; n++) { f.From[n] = shown[at[n]]; f.To[n] = frame[at[n]]; }
                Measured(f); all.Add(f); ages[f] = age;
            }
            }
            for (int a = 0; a < all.Count; a++) for (int b = a + 1; b < all.Count; b++) if (Join(all[a], all[b]))
            {
                long age = Math.Min(ages[all[a]], ages[all[b]]); var one = new Fade { At = new int[all[a].At.Length + all[b].At.Length] }; all[a].At.CopyTo(one.At, 0); all[b].At.CopyTo(one.At, all[a].At.Length); Array.Sort(one.At); one.From = new ushort[one.At.Length]; one.To = new ushort[one.At.Length];
                for (int n = 0; n < one.At.Length; n++) { one.From[n] = shown[one.At[n]]; one.To[n] = frame[one.At[n]]; } Measured(one); all.RemoveAt(b); all[a] = one; ages[one] = age; a = -1; break;
            }
            all.Sort(delegate (Fade a, Fade b) { int c = ages[a].CompareTo(ages[b]); return c != 0 ? c : a.At[0].CompareTo(b.At[0]); });
            return all;
        }

        // Digits of the same big number: side by side along the line of text, at about the same height.
        bool Join(Fade a, Fade b)
        {
            if (!a.Big || !b.Big) return false; Rect p = a.Box, q = b.Box; int gapX = Math.Max(q.X - (p.X + p.W), p.X - (q.X + q.W)), gapY = Math.Max(q.Y - (p.Y + p.H), p.Y - (q.Y + q.H));
            return Tall ? gapX < 20 && -gapY * 2 > Math.Min(p.H, q.H) && Math.Max(p.X + p.W, q.X + q.W) - Math.Min(p.X, q.X) < 140 : gapY < 20 && -gapX * 2 > Math.Min(p.W, q.W) && Math.Max(p.Y + p.H, q.Y + q.H) - Math.Min(p.Y, q.Y) < 140;
        }
        void Measured(Fade f)
        {
            int x0 = Proto.W, x1 = 0; foreach (int i in f.At) { int x = i % Proto.W; if (x < x0) x0 = x; if (x > x1) x1 = x; } int y0 = f.At[0] / Proto.W; f.Box = new Rect { X = x0, Y = y0, W = x1 - x0 + 1, H = f.At[f.At.Length - 1] / Proto.W - y0 + 1 };
            f.Bytes = Cut(new List<int>(f.At), int.MaxValue, out f.Blocks); f.Big = (Tall ? f.Box.H : f.Box.W) >= BigFrom && (Tall ? f.Box.W : f.Box.H) > 8;      // the upright bars are as high as a big digit but only 6 pixels wide (found by Antigravity)
        }
        public ushort[] Ground;      // the page without letters. Without it the color around the number is looked for
        int Plain(Fade f, ushort[] frame, int x0, int y0)
        {
            var many = new Dictionary<ushort, int>(); int ground = 0, most = 0; for (int y = f.Box.Y; y < f.Box.Y + f.Box.H; y++) for (int x = f.Box.X; x < f.Box.X + f.Box.W; x++) { ushort v = frame[y * Proto.W + x]; int n; many.TryGetValue(v, out n); many[v] = ++n; if (v == shown[y * Proto.W + x] && n > most) { most = n; ground = v; } }
            // The ground of a full digit can be rarer than its color, so the corners of the wider area decide between the two.
            int plain = 0; foreach (int i in new[] { y0 * Proto.W + f.Box.X + f.Box.W / 2, (f.Box.Y - 3 < 0 ? 0 : f.Box.Y - 3) * Proto.W + f.Box.X + f.Box.W / 2, Math.Min(Proto.H - 1, f.Box.Y + f.Box.H + 2) * Proto.W + f.Box.X + f.Box.W / 2, f.Box.Y * Proto.W + Math.Max(0, f.Box.X - 3), f.Box.Y * Proto.W + Math.Min(Proto.W - 1, f.Box.X + f.Box.W + 2) }) { int v = frame[i], n = 0; if (v != shown[i]) continue; for (int y = f.Box.Y - 2; y < f.Box.Y + f.Box.H + 2; y++) for (int x = f.Box.X - 2; x < f.Box.X + f.Box.W + 2; x++) if (y >= 0 && x >= 0 && y < Proto.H && x < Proto.W && frame[y * Proto.W + x] == v) n++; if (n > plain) { plain = n; ground = v; } } return ground;
        }
        // All steps of a big number. Only for letters on a plain ground. Where flames or lines are behind the number it fades like the small ones.
        static double Light(int k, int steps, double floor)
        {
            int half = steps / 2; double at = k <= half ? 1 - k / (double)half : (k - half) / (double)(steps - half); return k >= steps ? 1 : floor + (1 - floor) * at;
        }
        void Flow(Fade f, ushort[] frame, bool[] fire)
        {
            f.Big = false; int x0 = Math.Max(0, f.Box.X - 44), y0 = Math.Max(0, f.Box.Y - 44), w = Math.Min(Proto.W, f.Box.X + f.Box.W + 44) - x0, h = Math.Min(Proto.H, f.Box.Y + f.Box.H + 44) - y0;
            var behind = Ground; if (behind == null) { behind = new ushort[frame.Length]; int one = Plain(f, frame, x0, y0); for (int i = 0; i < behind.Length; i++) behind[i] = (ushort)one; } behindNow = behind;
            // Whole digits, not only the points that differ: everything that touches a changed point.
            var on = new bool[w * h]; var todo = new Queue<int>(); foreach (int i in f.At) { int q = (i / Proto.W - y0) * w + i % Proto.W - x0; on[q] = true; todo.Enqueue(q); }
            while (todo.Count > 0)
            {
                int q = todo.Dequeue(), qx = q % w, qy = q / w; for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                {
                    int x = qx + dx, y = qy + dy; if (x < 0 || y < 0 || x >= w || y >= h || on[y * w + x]) continue; int i = (y + y0) * Proto.W + x + x0; if ((shown[i] == behind[i] || Own(i)) && frame[i] == behind[i]) continue;
                    if (fire[i] || taken[i] || x == 0 || y == 0 || x == w - 1 || y == h - 1) return; on[y * w + x] = true; todo.Enqueue(y * w + x);      // it runs into something else
                }
            }
            var all = new List<int>(); for (int q = 0; q < on.Length; q++) if (on[q]) all.Add((q / w + y0) * Proto.W + q % w + x0); var from = new ushort[all.Count]; var to = new ushort[all.Count]; for (int n = 0; n < from.Length; n++) { from[n] = shown[all[n]]; to[n] = frame[all[n]]; }
            f.At = all.ToArray(); f.From = from; f.To = to; int left = Proto.W, right = 0; foreach (int i in f.At) { left = Math.Min(left, i % Proto.W); right = Math.Max(right, i % Proto.W); } f.Box = new Rect { X = left, Y = f.At[0] / Proto.W, W = right - left + 1, H = f.At[f.At.Length - 1] / Proto.W - f.At[0] / Proto.W + 1 };
            f.Big = true;
        }
        static int Between(int a, int b, double t) { return (int)Math.Round((a >> 11) + ((b >> 11) - (a >> 11)) * t) << 11 | (int)Math.Round((a >> 5 & 63) + ((b >> 5 & 63) - (a >> 5 & 63)) * t) << 5 | (int)Math.Round((a & 31) + ((b & 31) - (a & 31)) * t); }
        // Blocks of eight lines, each trimmed to what changes. Where nothing changes for more than so many pixels, a new block begins.
        static int Cut(List<int> at, int hole, out Rect[] made)
        {
            var blocks = new List<Rect>(); int bytes = 0, from = 0; var used = new bool[Proto.W];
            while (from < at.Count)
            {
                int y0 = at[from] / Proto.W, y1 = y0, x0 = Proto.W, x1 = 0, n = from; Array.Clear(used, 0, used.Length);
                for (; n < at.Count && at[n] / Proto.W < y0 + 8; n++) { int x = at[n] % Proto.W; used[x] = true; if (x < x0) x0 = x; if (x > x1) x1 = x; y1 = at[n] / Proto.W; }
                while ((x1 - x0 + 1) * (y1 - y0 + 1) > Proto.BlockW * Proto.BlockH) { y1--; }
                while (n > from && at[n - 1] / Proto.W > y1) n--;
                for (int x = x0; x <= x1; ) { int last = x; for (int q = x + 1; q <= x1 && q - last <= hole; q++) if (used[q]) last = q; blocks.Add(new Rect { X = x, Y = y0, W = last - x + 1, H = y1 - y0 + 1 }); bytes += (last - x + 1) * (y1 - y0 + 1) * 2 + 6; x = last + 1; while (x <= x1 && !used[x]) x++; }
                from = n;
            }
            made = blocks.ToArray(); return bytes;
        }

        // Called before each block, so the app can wait a moment when another program is about to talk to the panel.
        public Action Wait;
        void Send(ushort[] frame, Rect r)
        {
            if(frame!=shown && complete){lastChange=now();if(Spells)checkIdle=true;} Raw(frame, r); if (frame != shown) for (int j = 0; j < r.H; j++) Array.Copy(frame, (r.Y + j) * Proto.W + r.X, shown, (r.Y + j) * Proto.W + r.X, r.W);
        }
        void Raw(ushort[] frame, Rect r)
        {
            if (Wait != null) Wait();
            cut = r; hasCut = true; owed = r.W * r.H * 2; if (spelling && !Spells) Normal();
            if (!Spells) try { Block(frame, r); owed = 0; hasCut = false; return; } catch (IOException e) { if (!Free(e)) throw; }
            // Small pieces, because a frozen screen takes only a few kilobytes before the port has to be opened anew.
            int rows = Math.Max(1, 256 / r.W);
            for (int y = 0; y < r.H; y += rows)
            {
                var s = new Rect { X = r.X, Y = r.Y + y, W = r.W, H = Math.Min(rows, r.H - y) };
                for (int misses = 0; ; ) { owed = s.W * s.H * 2; try { Block(frame, s); bool lost = Spells && misses < 3 && Misheard(s.W * s.H * 2); Freed(); if (!lost) break; misses++; owed = 0; Resync("a piece was not taken as pixels"); } catch (IOException e) { if (!Free(e)) throw; } }
            }
            owed = 0; hasCut = false;
        }
        // Rev A USB35INCHIPSV2, 64-byte bulk OUT packets. Keep command writes separate.
        // See SoarerDash docs/firmware-hang.md. Change only one red bit at a susceptible pixel.
        // Filter before caching so a retry carries exactly the same protected payload.
        public long Guarded, CheckedPackets;
        public static int ProtectBitmap(byte[] data)
        {
            int count=0;
            for(int at=11;at<data.Length;at+=64) {
                if(data[at]!=137) continue;
                data[at]^=8;
                count++;
            }
            return count;
        }
        void Block(ushort[] frame, Rect r)
        {
            byte[] head = Proto.Command(r.X, r.Y, r.X + r.W - 1, r.Y + r.H - 1, Proto.CmdBitmap), pixels = Proto.Pixels(frame, r.X, r.Y, r.W, r.H);
            if(link is SerialLink){CheckedPackets+=(pixels.Length+63)/64; Guarded+=ProtectBitmap(pixels);}
            Put(head); Put(pixels);
            if (pixels.Length > 640) { last.Clear(); lastBytes = 0; return; }      // too much for one short spell; the slow round over the picture covers it
            last.Enqueue(new[] { head, pixels }); lastBytes += pixels.Length + 6; while (last.Count > 1 && lastBytes - last.Peek()[1].Length - 6 >= 256) lastBytes -= last.Dequeue()[1].Length + 6;
        }
        // What the USB side took just before the screen went deaf may never be read, and nobody says so: a piece without its end, or a small one missing altogether. The next command is then
        // read as pixels and pixels as commands. Seen live on 28 December 2026 at 10:26 PM: the screen waited for 66 KB that never came, and the owner saw garbled text.
        // So after a reopening the gap is always filled with black and the last few pieces go out again in the same order, but only at the first stop in a row: with very short spells
        // that would take the whole spell, and nothing new would ever get through. (Limits found by Codex.) The way up is told again every ten seconds, right after a reopening.
        // The memory was full in the middle of a turn, so nobody knows whether the last piece went out whole.
        public void Shaken() { if (!open || Halt) return; try { Resync("the memory was full for a moment"); } catch (Exception e) { Fail("going on after the memory was full", e); } }
        public static bool Repeat = true; readonly Queue<byte[][]> last = new Queue<byte[][]>(); int lastBytes, stalls; long wayAt = -100000; public long Repeated;
        void Again()
        {
            if (now() - wayAt >= 10000) { Put(Proto.PortraitCommand()); wayAt = now(); }
            foreach (var p in last.ToArray()) { owed = p[1].Length; Put(p[0]); Put(p[1]); owed = 0; Repeated++; }
        }
        // A setting. Sending it twice does no harm.
        void Cmd(byte[] d) { while (true) try { Put(d); Freed(); return; } catch (IOException e) { int o = owed; owed = 0; bool free = Free(e); owed = free ? o : Math.Max(o, owed); if (!free) throw; } }

        // Is the screen still in step? It cannot say so, but its speed tells, measured on 28 December 2026 in the evening: 512 bytes take 2.9 ms while it waits for pixels, and 1.3 ms
        // when it does not (zeros, which it ignores then). So a piece that goes too fast was not taken as pixels, and zeros that go too slowly were. In 4000 pieces and 940 stops
        // neither happened once, so this is a safety net: a screen out of step takes pixels for commands, and one of those turns the picture.
        const double PixelMs = 2.87 / 512, ZeroMs = 1.32 / 512; long stepNext, stepNoted = -100000; public long StepChecks, StepLost;
        double Took { get { var k = link as IKeeps; return k == null ? 0 : k.LastMs; } }
        bool Misheard(int bytes) { double ms = Took; return bytes >= 448 && ms > 0 && ms < bytes * PixelMs * 0.68; }
        bool SlowZeros() { Cmd(new byte[512]); return Took > 512 * ZeroMs * 1.75; }
        // Now and then half a kilobyte of zeros. Only when three in a row are slow the screen really waits for pixels: a single slow one is just a pause on the line.
        bool InStep()
        {
            if (!Spells || Halt || Took <= 0 || !complete || now() < stepNext) return true; stepNext = now() + (Hush ? 5000 : 1000);
            try { StepChecks++; if (SlowZeros() && SlowZeros() && SlowZeros()) Resync("it was waiting for pixels that never came"); return true; } catch (Exception e) { Fail("checking the step", e); return false; }
        }
        // Gives the screen what it still waits for, at most one whole picture, then sets the way up again and goes over everything once more.
        void Resync(string why)
        {
            StepLost++; int sent = 0, quick = 0; long from = now(); for (; quick < 2 && sent < Proto.W * Proto.H * 2 + 8192; sent += 512) quick = SlowZeros() ? 0 : quick + 1; Cmd(Proto.PortraitCommand());
            // Still slow after more than a whole picture: it cannot be waiting for that much, so the line itself is slow and the speed tells nothing now. Seen live on
            // 28 December 2026 at 8:31 PM. Going over the picture does no harm either way, but asking again each second would only stop the flames, so that rests for a minute.
            bool sure = quick >= 2; if (!sure) stepNext = now() + 60000;
            if (complete) { recheck = true; renewAt = 1; renewFrom = now() + 200; }
            if (now() - stepNoted > 60000) { stepNoted = now(); log((sure ? "The screen was out of step (" + why + "). It is in step again after " + sent / 1024 + " KB" : "The screen stayed slow for " + (now() - from) + " ms, so its speed does not tell whether it is in step (" + why + "?). This check rests for a minute") + ", and the picture is gone over once more. " + StepLost + " times so far."); }
        }

        // The self repair, measured on the frozen screen on 28 December 2026: it was not dead. After the port has been let go and taken again it listens for about 25 ms,
        // takes three to four kilobytes, and then stops until the next time. Giving up the stuck write alone does nothing, a new opening alone does nothing, both together
        // work every time. The stops come exactly every 32 ms, however much is sent, so something regular on the USB line sets them off. With limits of 2 and 5 ms a stop
        // costs 5 ms: 124 of the usual 157 KB/s (measured the same evening, 157 stops in 5 s). With 14 and 22 ms it was 41 KB/s and the numbers changed in visible pieces. So it runs on without a reset and without pulling the cable. When the screen is well again the failures stop by themselves.
        public long Heals; public long LastHealMs; readonly Queue<long> heals = new Queue<long>(); long renewFrom, stallAt = -1, healedAt = -100000, spellUntil = -1, spellFrom, spellHeals; bool spelling; IOException stall;
        public bool Spells { get { return now() < spellUntil; } }
        // How long a write may be stuck in a game before it is given up. On 28 December 2026 with Jedi: Survivor open the USB driver did not come back from giving up a write after 5 ms
        // (once in about 1200 times, and in the app with 2 and 10 ms every minute or two), but it did every time after 40 ms.
        public const int Patient = 40;
        bool Free(IOException why)
        {
            var k = link as IKeeps; if (k == null || !Thrifty) return false; if (Direct && (PortOff(why) || Missing(why))) return false;      // the PC has switched the port off, so no try can go through
            stalls++; if (stallAt < 0) { stallAt = now(); stall = why; }
            for (int n = 0; now() - stallAt < (Halt ? 400 : Direct ? 700 : 2500); n++)      // also when stopping: a piece left half sent keeps the screen waiting for its pixels, and the next start would be misread
            {
                if (n > 3) sleep(1); if (now() - stallAt > 300) sleep(now() - stallAt < 1000 ? 30 : 120); if (!k.Again(Heavy ? (n < 6 ? Patient : 100) : n < 4 ? 2 : n < 8 ? 14 : 100)) break;
                bool more = Repeat && stalls == 1 && n == 0; try { int fill = Repeat && stalls <= 2 ? Math.Max(owed, 640) : owed; while (fill > 0) { int c = Math.Min(512, fill); Put(new byte[c]); fill -= c; owed = Math.Max(0, owed - c); } if (more) Again(); return true; } catch (IOException e) { if (Direct && Missing(e)) break; }
            }
            stallAt = -1; return false;
        }
        void Freed()
        {
            stalls = 0; if (stallAt < 0) return; long t = stallAt, ms = now() - t; stallAt = -1; Heals++; LastHealMs = ms; heals.Enqueue(t); while (heals.Count > 0 && t - heals.Peek() > 60000) heals.Dequeue(); if (renewAt < 0 && !spelling && complete) { renewAt = 1; renewFrom = now() + 5000; }
            bool soon = now() - healedAt < 1500; healedAt = now();
            if (soon) { spellHeals++; spellUntil = now() + 3000; if (!spelling) { spelling = true; spellFrom = now(); spellHeals = 1; log("The screen listens only in short spells. The port is opened anew each time, so the picture goes on."); } return; }
            var keep = link as IKeeps; if (keep != null) keep.SetLimit(60);      // a single failure: back to patient limits
            // The first time the flames pause for a moment, the second time longer. From the third time in a minute only little is sent.
            if (heals.Count >= 3) BeCareful(60000); else { fireRestUntil = Math.Max(fireRestUntil, now() + (heals.Count == 1 ? 2000 : 15000)); gentleUntil = Math.Max(gentleUntil, now() + 30000); }
            log("Healed in " + ms + " ms (0x" + Marshal.GetHRForException(stall).ToString("X8") + "), " + heals.Count + " in the last minute." + unfinished); unfinished = "";
        }
        // Three seconds without a failure: the screen listens all the time again. Everything is drawn once more, in case a piece was misread.
        void Normal() { spelling = false; heals.Clear(); var k = link as IKeeps; if (k != null) k.SetLimit(250); renewAt = 1; renewFrom = now() + 2000; log("The screen listens normally again, after " + (now() - spellFrom) / 1000 + " s and " + spellHeals + " new openings."); }
        // Fire is drawn in tiles that are 16 wide and 64 tall on the mounted screen, so seams run upwards like flames do.
        // The tiles that look most out of date go first, and older ones gain priority. It stops when this turn's time is
        // used up. Returns true when the whole picture has arrived, so the caller can move on to the next one.
        public static int TileW = 16, TileH = 8, Patience = 400;
        readonly int Across = Proto.W / TileW, Down = Proto.H / TileH;
        readonly long[] tileAt = new long[(Proto.W / TileW) * (Proto.H / TileH)];
        readonly Queue<long> recent = new Queue<long>();     // recent failures
        long fireRestUntil;
        public long FireTiles;
        public double Throughput;    // bytes per second while busy, a slow average
        public bool FireResting { get { return now() < fireRestUntil; } }

        public bool Fire(ushort[] frame, bool[] fire, int budgetMs)
        {
            if (!open || shown == null || failures > 0 || now() < fireRestUntil) return true;
            long start = now(), before = BytesSent; var score = new double[tileAt.Length]; var box = new Rect[tileAt.Length];
            for (int n = 0; n < score.Length; n++)
            {
                int tx = n % Across * TileW, ty = n / Across * TileH, x0 = int.MaxValue, y0 = 0, x1 = -1, y1 = -1; long sum = 0;
                for (int y = ty; y < ty + TileH; y++)
                    for (int x = tx, i = y * Proto.W + tx; x < tx + TileW; x++, i++)
                    {
                        if (!fire[i]) continue;
                        int a = shown[i], b = frame[i]; if (a == b) continue;
                        int d = 2 * Math.Abs((a >> 11) - (b >> 11)) + Math.Abs(((a >> 5) & 63) - ((b >> 5) & 63)) + Math.Abs((a & 31) - (b & 31));
                        if (d < 7) continue;                  // too small to see
                        sum += d; if (x1 < 0) y0 = y; if (x < x0) x0 = x; if (x > x1) x1 = x; y1 = y;
                    }
                if (x1 < 0) continue;
                box[n] = new Rect { X = x0, Y = y0, W = x1 - x0 + 1, H = y1 - y0 + 1 };
                // Best improvement for the bytes spent, times how long it has waited.
                score[n] = (double)sum / (box[n].W * box[n].H * 2 + 90) * (Patience + Math.Min(5000, start - tileAt[n]));
            }
            while (now() - start < budgetMs && !Halt)
            {
                int best = -1; for (int n = 0; n < score.Length; n++) if (score[n] > 0 && (best < 0 || score[n] > score[best])) best = n;
                if (best < 0) return true;
                score[best] = 0; long t = now();
                try { Quilt(frame, box[best]); } catch (Exception e) { Fail("drawing fire", e); return false; }
                tileAt[best] = now(); FireTiles++;
                if (now() - t > 400) { fireRestUntil = now() + 10000; log("The panel is slow, so the fire rests for 10 s. Readings carry on."); return false; }
            }
            Measure(now() - start, BytesSent - before);
            return Array.TrueForAll(score, delegate (double s) { return s <= 0; });
        }

        // Makes the flames move many times a second. Only what visibly changed is sent, in small pieces, the clearest changes first.
        // What does not fit into this turn waits and gains priority, so nothing is left behind for long.
        // x0 to x1 is the open strip in panel memory.
        // CellX runs upwards on the mounted screen, CellY sideways. Fewer, larger pieces mean fewer commands a second.
        public static int CellX = 16, CellY = 16; readonly byte[] waited = new byte[(Proto.W / 4 + 1) * (Proto.H / 4)]; readonly List<Piece> pieces = new List<Piece>();
        struct Piece { public double Worth; public Rect Box; public int Id; }
        // Whole flames: the strip is divided anew each time, from bottom to top in one go, and only where hardly anything changes.
        // So a flame is not cut into squares of different age. CutCost: how many bytes it may cost to avoid a visible cut.
        public static bool Whole = true; public static double CutCost = 1, Hurry = 0.7; // Setup: what one more piece costs, in bytes. 156 (Codex) keeps the number of writes a second where it was, also with flames that change in many small steps.
        public static int Least = 8, Setup = 156; public static int Widest = 32;
        readonly int[] age = new int[Proto.H], rowL = new int[Proto.H], rowR = new int[Proto.H], from = new int[Proto.H + 1]; readonly long[] rowSum = new long[Proto.H], miss = new long[Proto.H]; readonly double[] best = new double[Proto.H + 1];
        // With the picture standing upright the flames rise along the panel instead of across it. Then rows and columns change places, and the rest stays the same.
        public bool[] Glass;      // where flames are seen through a box
        public bool Tall; int Along { get { return Tall ? Proto.W : Proto.H; } }
        bool WholeMoves(ushort[] frame, bool[] fire, int x0, int x1, int budgetMs)
        {
            long start = now(), before = BytesSent; pieces.Clear(); int all0 = Along, next = Tall ? Proto.W : 1; ushort ground = FireLoop.Ground;
            for (int y = 0; y < all0; y++)
            {
                int l = int.MaxValue, r = -1, most = 0; long sum = 0, all = 0;
                for (int x = x0, i = Tall ? x0 * Proto.W + y : y * Proto.W + x0; x < x1; x++, i += next)
                {
                    if (!fire[i]) continue; int p = shown[i], q = frame[i]; if (p == q) continue;
                    int d = 2 * Math.Abs((p >> 11) - (q >> 11)) + Math.Abs(((p >> 5) & 63) - ((q >> 5) & 63)) + Math.Abs((p & 31) - (q & 31)); if (d < Least) { if (q != (Glass != null && Glass[i] ? FireLoop.GlassGround : ground) || !Clean) continue; d = 8; }      // nothing may stay behind where it should be black
                    sum += d * d; all += d; if (d > most) most = d; if (x < l) l = x; r = x;
                }
                if (r < 0) age[y] = 0; else if (most < 20 && age[y] < 6) { age[y]++; r = -1; }      // faint changes can wait a moment
                rowL[y] = l; rowR[y] = r; rowSum[y] = r < 0 ? 0 : sum; miss[y] = r < 0 ? 0 : all;
            }
            // The cheapest way to divide the strip, counting the bytes to send and the cuts that would be seen.
            for (int e = 1; e <= all0; e++)
            {
                best[e] = double.MaxValue; int l = int.MaxValue, r = -1, first = -1, last = -1;
                for (int s = e - 1; s >= Math.Max(0, e - Widest); s--)
                {
                    if (rowR[s] >= 0) { if (rowL[s] < l) l = rowL[s]; if (rowR[s] > r) r = rowR[s]; first = s; if (last < 0) last = s; }
                    double c = best[s] + (r < 0 ? 0 : (r - l + 1) * (last - first + 1) * 2 + Setup) + (s > 0 ? CutCost * Math.Min(miss[s - 1], miss[s]) : 0);
                    if (c < best[e]) { best[e] = c; from[e] = s; }
                }
            }
            for (int e = all0; e > 0; e = from[e])
            {
                int l = int.MaxValue, r = -1, first = -1, last = -1, old = 0; long sum = 0;
                for (int y = from[e]; y < e; y++) if (rowR[y] >= 0) { l = Math.Min(l, rowL[y]); r = Math.Max(r, rowR[y]); if (first < 0) first = y; last = y; sum += rowSum[y]; old = Math.Max(old, age[y]); }
                if (r >= 0) { var box = new Rect { X = l, Y = first, W = r - l + 1, H = last - first + 1 }; pieces.Add(new Piece { Box = box, Worth = (double)sum / (box.W * box.H * 2 + Setup) * (1 + Hurry * old) }); }
            }
            pieces.Sort(delegate (Piece a, Piece b) { return b.Worth.CompareTo(a.Worth); });
            // First it is decided what goes out in this turn, so every piece knows which neighbours stay old.
            double room = budgetMs * (Throughput > 20000 ? Throughput : 150000) / 1000; Array.Clear(going, 0, going.Length); var turn = new List<Piece>();
            foreach (var one in pieces)
            {
                int bytes = one.Box.W * one.Box.H * 2 + 45; bool go = budgetMs > 0 && (turn.Count == 0 || bytes <= room);
                if (go) { room -= bytes; turn.Add(one); }
                for (int y = one.Box.Y; y < one.Box.Y + one.Box.H; y++) if (go) going[y] = true; else if (age[y] < 200) age[y]++;
            }
            foreach (var one in turn)
            {
                if (Halt) return false;
                if (now() - start >= budgetMs + 15) { for (int y = one.Box.Y; y < one.Box.Y + one.Box.H; y++) if (age[y] < 200) age[y]++; continue; }
                Soften(frame, fire, one.Box);
                // One flame goes out in a row, as blocks of at most 2048 bytes like everything else.
                int rows = Math.Max(1, Math.Min(Proto.BlockH, Proto.BlockW * Proto.BlockH / one.Box.W));
                for (int y = one.Box.Y, end = one.Box.Y + one.Box.H; y < end; y += rows)
                {
                    if (Halt) return false;                     // between two blocks, never inside one
                    long t = now(); int deep = Math.Min(rows, end - y); try { Send(mix, Tall ? new Rect { X = y, Y = one.Box.X, W = deep, H = one.Box.W } : new Rect { X = one.Box.X, Y = y, W = one.Box.W, H = deep }); } catch (Exception e) { Fail("drawing fire", e); return false; }
                    FireTiles++;
                    if (now() - t > 400) { fireRestUntil = now() + 10000; log("The panel is slow, so the fire rests for 10 s. Readings carry on."); return false; }
                }
                for (int y = one.Box.Y; y < one.Box.Y + one.Box.H; y++) age[y] = 0;
            }
            Measure(now() - start, BytesSent - before); return true;
        }

        // Where a new piece meets an older one, the difference is not left as a straight line: it runs out softly over the first few lines of the new piece.
        public static int Soft = 10, Dead = 6; public static bool Clean = true, Steep = true; readonly bool[] going = new bool[Proto.H];
        void Soften(ushort[] frame, bool[] fire, Rect b)
        {
            if (Tall) for (int x = b.X; x < b.X + b.W; x++) Array.Copy(frame, x * Proto.W + b.Y, mix, x * Proto.W + b.Y, b.H);
            else for (int y = b.Y; y < b.Y + b.H; y++) Array.Copy(frame, y * Proto.W + b.X, mix, y * Proto.W + b.X, b.W);
            for (int a = 0; a < b.W; a++) for (int c = 0; c < b.H; c++) { int i = Tall ? (b.X + a) * Proto.W + b.Y + c : (b.Y + c) * Proto.W + b.X + a; if (!fire[i]) mix[i] = shown[i]; }
            int deep = Math.Min(Soft, Math.Max(2, b.H * 2 / 3));
            for (int side = 0; side < 2; side++)
            {
                int beside = side == 0 ? b.Y - 1 : b.Y + b.H; if (Soft == 0 || beside < 0 || beside >= Along || going[beside]) continue;
                for (int x = b.X; x < b.X + b.W; x++)
                {
                    int o = Tall ? x * Proto.W + beside : beside * Proto.W + x; if (!fire[o] || shown[o] == frame[o]) continue;
                    int off = FireLoop.Bright(shown[o]) - FireLoop.Bright(frame[o]); if (off > -3 - Dead && off < 3 + Dead) continue; off -= off > 0 ? Dead : -Dead;      // very small differences are not worth a trace in the dark
                    for (int d = 0; d < deep && d < b.H; d++)
                    {
                        int line = side == 0 ? b.Y + d : b.Y + b.H - 1 - d, i = Tall ? x * Proto.W + line : line * Proto.W + x; if (!fire[i]) break; double k = 1 - (d + 1.0) / (deep + 1), more = off * (Steep ? k * k : k); if (more > -2 && more < 2) break; bool glass = Glass != null && Glass[i]; if (more > 0 && more < 10 && mix[i] == (glass ? FireLoop.GlassGround : FireLoop.Ground)) break;
                        mix[i] = FireLoop.OfBright(FireLoop.Bright(mix[i]) + more, i / Proto.W, i % Proto.W, glass);
                    }
                }
            }
        }

        public bool Moves(ushort[] frame, bool[] fire, int x0, int x1, int budgetMs)
        {
            if (Whole && open && shown != null && failures == 0 && now() >= fireRestUntil) return WholeMoves(frame, fire, x0, x1, budgetMs);
            if (!open || shown == null || failures > 0 || now() < fireRestUntil) return true;
            long start = now(), before = BytesSent; pieces.Clear(); int across = Proto.W / 4 + 1;
            for (int cy = 0; cy < Proto.H; cy += CellY)
                for (int cx = x0; cx < x1; cx += CellX)
                {
                    int l = int.MaxValue, r = -1, top = 0, low = -1, most = 0, xe = Math.Min(x1, cx + CellX), id = cy / CellY * across + (cx - x0) / CellX; long sum = 0;
                    for (int y = cy; y < Math.Min(Proto.H, cy + CellY); y++)
                        for (int x = cx, i = y * Proto.W + cx; x < xe; x++, i++)
                        {
                            if (!fire[i]) continue; int p = shown[i], q = frame[i]; if (p == q) continue;
                            int d = 2 * Math.Abs((p >> 11) - (q >> 11)) + Math.Abs(((p >> 5) & 63) - ((q >> 5) & 63)) + Math.Abs((p & 31) - (q & 31)); if (d < 8) continue;
                            sum += d * d; if (d > most) most = d; if (low < 0) top = y; low = y; if (x < l) l = x; if (x > r) r = x;
                        }
                    if (low < 0) { waited[id] = 0; continue; }
                    if (most < 20 && waited[id] < 6) { waited[id]++; continue; }      // faint changes can wait a moment
                    var box = new Rect { X = l, Y = top, W = r - l + 1, H = low - top + 1 };
                    pieces.Add(new Piece { Box = box, Id = id, Worth = (double)sum / (box.W * box.H * 2 + 24) * (1 + 0.7 * waited[id]) });
                }
            pieces.Sort(delegate (Piece a, Piece b) { return b.Worth.CompareTo(a.Worth); });
            foreach (var one in pieces)
            {
                if (Halt) return false;                         // between two blocks, never inside one
                if (now() - start >= budgetMs) { if (waited[one.Id] < 200) waited[one.Id]++; continue; }
                long t = now(); try { Send(frame, one.Box); } catch (Exception e) { Fail("drawing fire", e); return false; }
                waited[one.Id] = 0; FireTiles++;
                if (now() - t > 400) { fireRestUntil = now() + 10000; log("The panel is slow, so the fire rests for 10 s. Readings carry on."); return false; }
            }
            Measure(now() - start, BytesSent - before); return true;
        }

        public bool NeedsAll { get { return !open || shown == null || (secondRedrawAt >= 0 && now() >= secondRedrawAt); } }
        void Measure(long took, long sent)
        {
            if (took > 0 && sent > 3000) { double speed = sent * 1000.0 / took; Throughput = Throughput == 0 ? speed : Throughput * 0.97 + speed * 0.03; }
        }

        // A port that is not there yet, as right after signing in or waking, is no sign of trouble: the flames need no rest for it,
        // and for the first three minutes it is tried again at least every five seconds.
        long eagerUntil = 180000;
        // After a failed write the panel first gets three quiet seconds. Everything then goes out at under half speed for a minute,
        // and always while a game runs (Calm), because repeated failures came during the full speed repaint. 27 December 2026.
        // In games the numbers rested between their pieces and had fewer steps, to spare the USB port. On 29 December 2026 that did not help (about 20 dropouts in 18 minutes with 60 to 71 KB/s, 1 in 35 minutes on the desktop with 117), and it looked rough. False: the same change as on the desktop, and the flames give way.
        public bool NumberRest = true;
        public volatile bool Calm; long gentleUntil = -1; public bool Gentle { get { return Calm || now() < gentleUntil; } }
        // The screen is plugged in, but its port does not even open: that is a full freeze too, and only the software replug helps. On 28 December 2026 at 14:57 this went unnoticed,
        // because only failures on an open port were counted. A missing screen, or another program on the port, does not count.
        static bool Refused(Exception e) { if (!(e is IOException)) return false; int c = Marshal.GetHRForException(e); return c == unchecked((int)0x8007001F) || c == unchecked((int)0x80070079); }
        // On 28 December 2026 at 6:47 and 8:17 PM the screen, listening in short spells, suddenly answered "not functioning" (0x8007001F). Three more tries of six seconds each failed both times,
        // and only the reset helped. So then the reset comes at once: about 8 instead of 25 seconds without a picture.
        // On WinUSB there are no short spells: whoever takes nothing there hangs. On 28 December 2026 at 11:08 PM neither trying again nor clearing the pipe helped, only the reset did.
        public static bool Direct;
        // The port helper is ready. A port that was switched off is on again within a second, and the screen has kept its picture. So nothing has to calm down afterwards.
        static bool PortOff(Exception e) { if (e is TimeoutException) return true; int c = Marshal.GetHRForException(e); return c == unchecked((int)0x8007001F) || c == unchecked((int)0x80070079) || c == unchecked((int)0x80070016) || c == unchecked((int)0x8007048F); }      // not functioning (switched off), not known any more and not connected (just switched on again); a timeout: the driver holds a write to a port that is off, and lets go when it is switched on
        // The screen went away and is on its way back by itself, for example because Windows went over the port again. No helper is needed, only the next try has to come at once.
        static bool Missing(Exception e) { return Marshal.GetHRForException(e) == unchecked((int)0x800701B1); }      // 433, no such device: the old connection is dead, more tries on it are pointless (nine in 16 ms on 29 December 2026, found by Codex)
        static bool Away(Exception e) { int c = Marshal.GetHRForException(e); return c == unchecked((int)0x800703E3) || c == unchecked((int)0x800701B1); }
        bool blinked; public bool Blink() { bool b = blinked; blinked = false; return b; }
        // The port helper has answered, so most likely it switched the port on again and the screen kept its picture. It also answers when it could not do that: then the quick pass over the whole picture puts everything right. Closing a held write takes 2 s: on 29 December 2026 at 2:43 and 2:51 PM such a repair took 2.55 s,
        // just over the limit for a pulled cable, and the whole picture was sent again (7.2 s in all).
        public bool Cycled;
        public static bool Swift; public void Soon() { nextTry = now(); }
        public bool Gone { get; private set; }
        void Fail(string doing, Exception e) { Fail(doing, e, true); }
        void Fail(string doing, Exception e, bool opened)
        {
            Failures++; NoFades(); if (opened || Refused(e)) Row++; bool away = Direct && Swift && opened && Away(e); if (away) blinked = true; bool swift = away || Direct && Swift && opened && (Refused(e) || PortOff(e)); if (opened && (Spells && Marshal.GetHRForException(e) == unchecked((int)0x8007001F) || Direct && PortOff(e)) || opened && Direct && Row >= 2 && Refused(e)) Gone = true;
            // Calm down after trouble: half a minute without fire, or five minutes after three failures in ten minutes.
            if (opened) recent.Enqueue(now()); while (recent.Count > 0 && now() - recent.Peek() > 600000) recent.Dequeue();
            if (opened && !swift) fireRestUntil = Math.Max(fireRestUntil, now() + (recent.Count >= 3 && !Thrifty ? 300000 : 30000));
            if (failedAt < 0) { failedAt = now(); Cycled = false; if (opened && connectedAt > 0) { if (swift) CalmFire(); else Drops++; } }
            if (Thrifty && opened)
            {
                if (complete && shown != null) kept = shown; if (renewAt > 0) sweepFrom = (sweepFrom + renewAt - 1) % Parts; renewAt = -1; if (!swift) { if (now() - troubleAt > 900000) carefulRow = 0; troubleAt = now(); BeCareful(new[] { 60000, 120000, 300000 }[Math.Min(carefulRow++, 2)]); }
            }
            link.Close();
            open = false; shown = null; complete = false; secondRedrawAt = -1;
            int wait = Backoff[Math.Min(failures, Backoff.Length - 1)]; if (!opened && now() < eagerUntil) wait = Math.Min(wait, 5000); if (opened) { wait = Math.Max(wait, 3000); if (!swift) gentleUntil = now() + 60000; }
            failures++;
            nextTry = now() + wait;
            log("Failed while " + doing + ": " + e.GetType().Name + " 0x" + Marshal.GetHRForException(e).ToString("X8") + " " + e.Message.Trim() + " Retry " + failures + " in " + wait + " ms." + unfinished); unfinished = "";
            if (failures >= 6 && !blockedNoted)
            {
                blockedNoted = true;
                log("ATTENTION: the panel has refused " + failures + " attempts in a row. Still retrying every few seconds.");
            }
        }

        // Turns the screen off, but only when it is certainly between two blocks. After any doubt nothing more is sent.
        public bool Rest()
        {
            if (!open || shown == null || failures > 0) return false;
            try { Cmd(Proto.BrightnessCommand(0)); sleep(60); Cmd(Proto.Command(0, 0, 0, 0, Proto.CmdOff)); sleep(90); return true; } catch (Exception) { return false; }
        }
        public void Later(int ms) { nextTry = now() + ms; eagerUntil = now() + 180000; }

        public void Stop() { link.Close(); open = false; shown = null; kept = null; still = null; complete = false; renewAt = -1; }

        // Changed areas in bands of eight lines, cut wherever nothing changes for a few pixels. A piece more costs about as much as 70 bytes.
        public static IEnumerable<Rect> Tight(ushort[] old, ushort[] frame, bool[] skip)
        {
            const int Band = 8, Hole = 5; var top = new int[Proto.W]; var low = new int[Proto.W];
            for (int y = 0; y < Proto.H; y += Band)
            {
                for (int x = 0; x < Proto.W; x++) { top[x] = -1; for (int j = y; j < y + Band; j++) { int i = j * Proto.W + x; if (old[i] == frame[i] || skip != null && skip[i]) continue; if (top[x] < 0) top[x] = j; low[x] = j; } }
                for (int x = 0; x < Proto.W; )
                {
                    if (top[x] < 0) { x++; continue; } int last = x, y0 = top[x], y1 = low[x];
                    for (int n = x + 1; n < Proto.W && n - last <= Hole && n - x < Proto.BlockW; n++) if (top[n] >= 0) { last = n; y0 = Math.Min(y0, top[n]); y1 = Math.Max(y1, low[n]); }
                    yield return new Rect { X = x, Y = y0, W = last - x + 1, H = y1 - y0 + 1 }; x = last + 1;
                }
            }
        }

        // Changed areas as blocks of at most 64x16 pixels, each trimmed to the pixels that differ.
        public static IEnumerable<Rect> Changes(ushort[] old, ushort[] frame, bool everything, bool[] skip)
        {
            for (int y = 0; y < Proto.H; y += Proto.BlockH)
                for (int x = 0; x < Proto.W; x += Proto.BlockW)
                {
                    if (everything) { yield return new Rect { X = x, Y = y, W = Proto.BlockW, H = Proto.BlockH }; continue; }
                    int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
                    for (int j = y; j < y + Proto.BlockH; j++)
                        for (int i = x; i < x + Proto.BlockW; i++)
                            if (old[j * Proto.W + i] != frame[j * Proto.W + i] && (skip == null || !skip[j * Proto.W + i]))
                            { if (i < x0) x0 = i; if (i > x1) x1 = i; if (j < y0) y0 = j; if (j > y1) y1 = j; }
                    if (x1 >= 0) yield return new Rect { X = x0, Y = y0, W = x1 - x0 + 1, H = y1 - y0 + 1 };
                }
        }
    }

    // A pretend panel. It reads the same bytes and keeps its own picture, so tests compare real results.
    // Timed: it also tells how long a write would take, as measured on the real one. Drag: everything is slow, although it is in step. Deafen: so many commands are lost without a word.
    public sealed class SimPanel : ILink, IKeeps
    {
        public readonly ushort[] Screen = new ushort[Proto.W * Proto.H];
        public string Fault = "none";      // none, gen31, partial, block, gone, busy
        public long FaultAtWrite = -1;     // which write number triggers it
        public int FaultCount = 1;         // how many times gen31 or partial happens, or failed opens for gone and busy
        public bool KeepBlockOnReopen = true;
        public int BytesPerSecond;         // 0 is instant, otherwise writes take as long as on the real panel
        public long WritesSeen; public int Opens, BadCommands, Bitmaps, Fillers;
        public bool Pending { get { return need > 0; } } public bool Awake; public int Offs, WritesAfterOff; public int Brightness = -1, Orientation = -1;
        bool open, blocked; int absent;
        int rx, ry, rex, rey, need, got; byte[] pix;

        public void PortCycle() { blocked = false; }      // the port switched on again: the screen itself notices nothing
        public void PowerCycle() { blocked = false; need = got = 0; Awake = false; for (int i = 0; i < Screen.Length; i++) Screen[i] = 0; }

        public void Open()
        {
            if (absent > 0)
            {
                absent--;
                if (Fault == "busy") throw new UnauthorizedAccessException("Access to the port is denied.");
                throw new IOException("Panel not found.");
            }
            Opens++; open = true;
            if (!KeepPartialOnReopen) need = got = 0;
        }
        public bool KeepOpen; public bool Usable { get { return KeepOpen && open; } } public bool Waiting { get { return false; } } public void Clear() { }      // like the real port since 0.12
        // Listens for so many bytes after each new opening, as the real one did on 28 December 2026 when it was frozen.
        public void Beg() { rx = ry = 0; rex = Proto.W - 1; rey = Proto.H - 1; need = Proto.W * Proto.H * 2; got = 0; pix = new byte[need]; }      // it took something for the start of a whole picture
        public int Swallow; /* the last bytes before each stop are taken but never read */ public bool Timed, Drag; public int Deafen; public double LastMs { get; private set; } public int Spell, Agains, Hasty = 9999; int heard; public int LimitChanges; public void SetLimit(int limit){LimitChanges++;} public bool Again(int limit) { if (!Usable) return false; Hasty = Math.Min(Hasty, limit); Agains++; heard = 0; return true; }
        public bool KeepPartialOnReopen;   // true models a panel that still waits for the rest of a block

        public void Close() { open = false; }

        public void Write(byte[] d)
        {
            if (!open) throw new InvalidOperationException("The port is closed.");
            WritesSeen++;
            // December 27: a command joined with its pixels in one write came right before the real panel froze. Never again.
            if (need == 0 && d.Length > 6 && d[5] == Proto.CmdBitmap) BadCommands++;
            if (Spell > 0 && heard + d.Length > Spell) { int n = Math.Max(0, Spell - Swallow - heard) / 64 * 64; heard = Spell; if (n > 0) { var part = new byte[n]; Array.Copy(d, part, n); Take(part); } throw new IOException("The semaphore timeout period has expired", unchecked((int)0x80070079)); } int read = Spell > 0 ? Math.Max(0, Math.Min(d.Length, Spell - Swallow - heard)) : d.Length; heard += d.Length;
            if (blocked) throw new TimeoutException("The write timed out.");
            if (FaultAtWrite >= 0 && WritesSeen >= FaultAtWrite && FaultCount > 0)
            {
                if (Fault == "away") { FaultCount--; throw new IOException("A device which does not exist was specified.", unchecked((int)0x800701B1)); }
                if (Fault == "gen31") { FaultCount--; throw new IOException("A device attached to the system is not functioning.", unchecked((int)0x8007001F)); }
                if (Fault == "partial" && d.Length > 64) { FaultCount--; var part = new byte[64]; Array.Copy(d, part, 64); Take(part); throw new IOException("A device attached to the system is not functioning.", unchecked((int)0x8007001F)); }
                if (Fault == "block") { FaultCount = 0; blocked = true; throw new TimeoutException("The write timed out."); }
                if (Fault == "hang") { FaultCount = 0; SerialLink.Hang(); }
                if (Fault == "crash") { FaultCount = 0; new System.Threading.Thread(delegate () { throw new InvalidOperationException("rehearsed crash"); }).Start(); }
                if (Fault == "gone" || Fault == "busy") { absent = FaultCount; FaultCount = 0; throw new IOException("The port is closed."); }
            }
            if (BytesPerSecond > 0) { owed += d.Length * 1000.0 / BytesPerSecond; if (owed >= 3) { var w = Stopwatch.StartNew(); System.Threading.Thread.Sleep((int)owed); owed -= w.Elapsed.TotalMilliseconds; } }
            LastMs = Timed ? d.Length * (need > 0 || Drag ? 2.87 : 1.32) / 512 : 0; if (Deafen > 0 && need == 0 && d.Length == 6 && d[5] == Proto.CmdBitmap) { Deafen--; return; }
            if (read < d.Length) { read = read / 64 * 64; var some = new byte[read];      // USB hands over whole packets of 64 bytes, never half a command
                Array.Copy(d, some, read); d = some; }
            Take(d);
        }
        double owed;

        void Take(byte[] d)
        {
            int i = 0;
            while (i < d.Length)
            {
                if (need > 0)
                {
                    int n = Math.Min(need - got, d.Length - i);
                    Array.Copy(d, i, pix, got, n); got += n; i += n;
                    if (got == need) { Blit(); need = got = 0; }
                    continue;
                }
                bool empty = true; for (int z = i; z < d.Length && empty; z++) empty = d[z] == 0; if (empty) { Fillers++; return; }      // the black that fills up a cut-off block
                if (d.Length - i < 6) { BadCommands++; return; }
                int x = (d[i] << 2) | (d[i + 1] >> 6), y = ((d[i + 1] & 63) << 4) | (d[i + 2] >> 4);
                int ex = ((d[i + 2] & 15) << 6) | (d[i + 3] >> 2), ey = ((d[i + 3] & 3) << 8) | d[i + 4];
                byte c = d[i + 5];
                if (Offs > 0 && !Awake && c != Proto.CmdWake) WritesAfterOff++;
                if (c == Proto.CmdWake) { Awake = true; i += 6; }
                else if (c == Proto.CmdOff) { Awake = false; Offs++; i += 6; }
                else if (c == Proto.CmdBrightness) { Brightness = x; i += 6; }
                else if (c == Proto.CmdOrientation && d.Length - i >= 16) { Orientation = d[i + 6] - 100; i += 16; }
                else if (c == Proto.CmdBitmap && x <= ex && y <= ey && ex < Proto.W && ey < Proto.H)
                { rx = x; ry = y; rex = ex; rey = ey; need = (ex - x + 1) * (ey - y + 1) * 2; got = 0; pix = new byte[need]; i += 6; Bitmaps++; }
                else { BadCommands++; i += 6; }
            }
        }

        // Keeps a copy of everything the panel is told to draw, with the time, for the preview page.
        public BinaryWriter Tape; public Stopwatch TapeClock;
        void Blit()
        {
            if (Tape != null) { Tape.Write((int)TapeClock.ElapsedMilliseconds); Tape.Write((ushort)rx); Tape.Write((ushort)ry); Tape.Write((ushort)rex); Tape.Write((ushort)rey); Tape.Write(pix); }
            int k = 0;
            for (int y = ry; y <= rey; y++)
                for (int x = rx; x <= rex; x++, k += 2) Screen[y * Proto.W + x] = (ushort)(pix[k] | (pix[k + 1] << 8));
        }
    }
}



