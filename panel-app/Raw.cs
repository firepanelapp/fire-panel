// The port of the screen without .NET's SerialPort, because opening and closing that one asks the screen many questions. While the connection is bad each of them
// can take seconds, and on 28 December 2026 that turned short failures into minutes. Here no call can hold the app: each has a time limit,
// and after a failed write the port simply stays open and the same bytes can be tried again.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PanelApp
{
    public sealed class RawPort
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(IntPtr h, IntPtr data, int n, IntPtr done, IntPtr over);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetOverlappedResult(IntPtr h, IntPtr over, out int n, bool wait);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CancelIoEx(IntPtr h, IntPtr over);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateEventW(IntPtr sec, bool manual, bool state, IntPtr name);
        [DllImport("kernel32.dll")] static extern bool ResetEvent(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetCommTimeouts(IntPtr h, int[] t);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool EscapeCommFunction(IntPtr h, int what);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool ClearCommError(IntPtr h, out int errors, IntPtr stat);

        // The same screen behind Windows' own WinUSB driver. That one asks the screen nothing by itself, while usbser asks its notification endpoint every 32 ms,
        // and since 28 December 2026 the screen went deaf in exactly that rhythm. A name that starts with \\?\ is such a device, COM3 is the serial driver.
        [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_Initialize(IntPtr file, out IntPtr usb);
        [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_GetAssociatedInterface(IntPtr usb, byte index, out IntPtr more);
        [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_QueryInterfaceSettings(IntPtr usb, byte alternate, byte[] nine);
        [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_QueryPipe(IntPtr usb, byte alternate, byte index, int[] info);
        [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_WritePipe(IntPtr usb, byte pipe, IntPtr data, int n, IntPtr done, IntPtr over);
        [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_GetOverlappedResult(IntPtr usb, IntPtr over, out int n, bool wait);
        [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_SetPowerPolicy(IntPtr usb, int policy, int length, ref byte value);
        [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_Free(IntPtr usb);
        IntPtr usbMain = IntPtr.Zero, usbData = IntPtr.Zero; byte pipe; long toldAt;
        // How a freeze begins: the first error, after how long, and how many bytes still went out.
        void Tale(int code, double ms, int done, int of)
        {
            long t = Stopwatch.GetTimestamp(); if (usbMain == IntPtr.Zero || toldAt != 0 && t - toldAt < 5 * Stopwatch.Frequency) return; toldAt = t; Say("The write stopped: error " + code + " after " + ms.ToString("0.0") + " ms, " + done + " of " + of + " bytes went out.");
        }
        public static bool IsUsb(string name) { return name != null && name.StartsWith(@"\\?\", StringComparison.Ordinal); }
        // Finds the one pipe that takes data: bulk (2), away from the PC (top bit clear).
        static byte BulkOut(IntPtr usb)
        {
            var d = new byte[9]; if (!WinUsb_QueryInterfaceSettings(usb, 0, d)) return 0;
            for (byte i = 0; i < d[4]; i++) { var p = new int[3]; if (WinUsb_QueryPipe(usb, 0, i, p) && p[0] == 2) { byte id = (byte)(p[1] & 255); if ((id & 128) == 0) return id; } }
            return 0;
        }
        static int Usb(IntPtr file, out IntPtr main, out IntPtr data, out byte pipe)
        {
            data = IntPtr.Zero; pipe = 0; if (!WinUsb_Initialize(file, out main)) { main = IntPtr.Zero; return Marshal.GetLastWin32Error(); } byte off = 0; WinUsb_SetPowerPolicy(main, 0x81, 1, ref off);      // never let it fall asleep
            pipe = BulkOut(main); if (pipe != 0) return 0;
            for (byte i = 0; i < 4; i++) { IntPtr more; if (!WinUsb_GetAssociatedInterface(main, i, out more)) break; pipe = BulkOut(more); if (pipe != 0) { data = more; return 0; } WinUsb_Free(more); }
            WinUsb_Free(main); main = IntPtr.Zero; return 1168;
        }

        const int Room = 4096; IntPtr port = IntPtr.Zero, buffer, over, ready; volatile bool wedged; public volatile int Limit = 250; public static Action<string> Tell; public static int Closing; public static volatile bool Helper;      // Helper: the port helper is ready, so a write the driver holds is let go as soon as it has switched the port on again
        static void Say(string s) { var t = Tell; if (t != null) t(s); }
        static IOException Error(string what, int code) { return new IOException(what + ": " + new Win32Exception(code).Message, unchecked((int)(0x80070000 | (uint)code))); }

        // Runs a call that may hang on a thread of its own. False when it did not come back in time.
        static bool Within(int ms, Action a) { var t = new Thread(delegate () { a(); }) { IsBackground = true }; t.Start(); return t.Join(ms); }

        public void Open(string name)
        {
            // Each opening that never came back holds a thread. Three of those are enough, then only a new start helps.
            if (Closing > 0) throw new TimeoutException("The port is still being closed."); if (Thread.VolatileRead(ref Stuck) >= 3) throw new TimeoutException("Earlier openings are still held by the driver.");
            // What is needed for writing is made first. When the memory is full, nothing has been opened yet that nobody could close.
            IntPtr b = IntPtr.Zero, o = IntPtr.Zero, r = IntPtr.Zero; bool good = false;
            try { b = Marshal.AllocHGlobal(Room); o = Marshal.AllocHGlobal(64); r = CreateEventW(IntPtr.Zero, true, false, IntPtr.Zero); if (r == IntPtr.Zero) throw Error("Preparing", Marshal.GetLastWin32Error()); Take(name); buffer = b; over = o; ready = r; good = true; }
            finally { if (!good) { Marshal.FreeHGlobal(b); Marshal.FreeHGlobal(o); if (r != IntPtr.Zero) CloseHandle(r); } }
        }
        public static int Stuck;
        void Take(string name)
        {
            var w = Stopwatch.StartNew(); IntPtr h = IntPtr.Zero, main = IntPtr.Zero, bulk = IntPtr.Zero; byte way = 0; bool direct = IsUsb(name); int code = 0; bool late = false; object gate = new object(); long made = 0, set = 0, dtr = 0; bool ended = false;
            bool ok = Within(6000, delegate
            { try {
                IntPtr p = CreateFileW(direct ? name : @"\\.\" + name, 0xC0000000, 0, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero); int c = Marshal.GetLastWin32Error(); made = w.ElapsedMilliseconds; if (p == new IntPtr(-1)) { code = c; return; }
                if (direct) { c = Usb(p, out main, out bulk, out way); if (c != 0) { CloseHandle(p); code = c; return; } } else SetCommTimeouts(p, new[] { -1, 0, 0, 0, 900 }); set = w.ElapsedMilliseconds;  dtr = w.ElapsedMilliseconds;
                lock (gate) if (late) { if (bulk != IntPtr.Zero) WinUsb_Free(bulk); if (main != IntPtr.Zero) WinUsb_Free(main); CloseHandle(p); return; } else h = p;
            } finally { lock (gate) { ended = true; if (late) Interlocked.Decrement(ref Stuck); } } });
            lock (gate) if (h == IntPtr.Zero && !ended) { late = true; Interlocked.Increment(ref Stuck); }
            if (w.ElapsedMilliseconds > 300) Say("Opening took " + w.ElapsedMilliseconds + " ms (file " + made + ", limits " + set + ", signals " + dtr + ").");
            if (!ok && h == IntPtr.Zero) throw new TimeoutException("The port did not open within 6 s."); if (h == IntPtr.Zero) throw Error("Opening", code);
            port = h; usbMain = main; usbData = bulk; pipe = way; wedged = false;
        }

        // On resume USBHUB3 may still be enumerating this panel (event 177).
        // Reopening re-started that sequence. Only retry the idempotent wake,
        // never an image header, pixel data, brightness or a partial transfer.
        public void Write(byte[] d)
        {
            bool wake=d.Length==6 && d[0]==0 && d[1]==0 && d[2]==0 && d[3]==0 && d[4]==0 && d[5]==109;
            for(int retry=0;;retry++){
                try { WriteOnce(d); if(retry>0)Say("Wake accepted after "+retry+" retries on the same connection."); return; }
                catch(IOException e){
                    if(!wake || !Usable || retry>=7 || e.HResult!=unchecked((int)0x800703E3)) throw;
                    Thread.Sleep(50);
                }
            }
        }
        void WriteOnce(byte[] d)
        {
            if (port == IntPtr.Zero) throw new InvalidOperationException("The port is closed."); if (wedged) throw new TimeoutException("An earlier write is still held by the driver.");
            for (int at = 0; at < d.Length; )
            {
                int n = Math.Min(Room, d.Length - at); Marshal.Copy(d, at, buffer, n); for (int i = 0; i < 64; i++) Marshal.WriteByte(over, i, 0); Marshal.WriteIntPtr(over, 24, ready); ResetEvent(ready); int done = 0; bool mine = false; long began = Stopwatch.GetTimestamp();
                IntPtr u = usbData != IntPtr.Zero ? usbData : usbMain; if (!(u != IntPtr.Zero ? WinUsb_WritePipe(u, pipe, buffer, n, IntPtr.Zero, over) : WriteFile(port, buffer, n, IntPtr.Zero, over))) { int c = Marshal.GetLastWin32Error(); if (c != 997) { Tale(c, 0, 0, n); throw Error("Writing", c); } }
                if (WaitForSingleObject(ready, (uint)(Limit + n / 170)) != 0)
                {
                    mine = true; CancelIoEx(port, over); if (WaitForSingleObject(ready, u == IntPtr.Zero ? 1500u : Helper ? 100u : 300u) != 0) { wedged = true; throw new TimeoutException("The driver holds the write."); }
                }
                if (!(u != IntPtr.Zero ? WinUsb_GetOverlappedResult(u, over, out done, false) : GetOverlappedResult(port, over, out done, false))) { int c = Marshal.GetLastWin32Error(); Tale(mine ? 121 : c, (Stopwatch.GetTimestamp() - began) * 1000.0 / Stopwatch.Frequency, done, n); throw Error("Writing", mine ? 121 : c); } if (done != n) throw new TimeoutException("Only " + done + " of " + n + " bytes went out."); at += n;
            }
        }
        // After a failure on a port that stays open.
        public void Clear() { IntPtr h = port; if (h != IntPtr.Zero && usbMain == IntPtr.Zero && !wedged && !Within(500, delegate { int e; ClearCommError(h, out e, IntPtr.Zero); })) wedged = true; }
        public bool Usable { get { return port != IntPtr.Zero && !wedged; } }

        // A write that the driver holds ends about 2.35 s after it was given to the driver, whatever is done here: cancelled (0 of 65 ended sooner), left alone, or with the port switched off and on first
        // (both tried on the real screen on 30 December 2026). Windows counts that time itself. So such a repair takes about 2.3 s, all others 0.25 s, and there is no use in trying those ways again.
        internal static int Patience(bool held, bool usb, bool helper) { return held && usb && helper ? 40 : 1500; }
        public void Close()
        {
            IntPtr h = port; port = IntPtr.Zero; if (h == IntPtr.Zero) return; IntPtr b = buffer, o = over, r = ready, m = usbMain, u = usbData; usbMain = usbData = IntPtr.Zero; bool pending = wedged; Interlocked.Increment(ref Closing); var w = Stopwatch.StartNew();
            // Nothing can be opened before the closing has ended, however long that takes. But with the helper there is no use in waiting here: the held write ends when the port is
            // switched on again, and the helper is only asked after this. On 29 December 2026 at 11:23 AM waiting made such a repair take 2.3 s instead of 0.5 s (found by Codex).
            Action shut = delegate { CancelIoEx(h, IntPtr.Zero); if (u != IntPtr.Zero) WinUsb_Free(u); if (m != IntPtr.Zero) WinUsb_Free(m); CloseHandle(h); bool held = pending && WaitForSingleObject(r, 60000) != 0;      // the driver may still use the memory of a write it holds: then it is never given back
                if (!held) { Marshal.FreeHGlobal(b); Marshal.FreeHGlobal(o); CloseHandle(r); } Interlocked.Decrement(ref Closing); if (w.ElapsedMilliseconds > 300) Say("Closing took " + w.ElapsedMilliseconds + " ms" + (held ? ", the driver still holds a write." : ".")); };
            // Without memory for a new thread one that is there already does it. It must be done, or the port stays taken.
            try { Within(Patience(pending, m != IntPtr.Zero, Helper), shut); } catch (Exception) { try { ThreadPool.QueueUserWorkItem(delegate { shut(); }); } catch (Exception) { shut(); } }
        }
    }

    // --probe SECONDS: draws a still picture with the live numbers at different speeds over the raw port and notes every failure, and how soon the next write works.
    static class Probe
    {
        public static int[] Speeds = { 8, 40, 90 };
        public static int Run(string name, int seconds, Func<bool> go, Action<string> log, Func<ushort[]> picture)
        {
            RawPort.Tell = log; var port = new RawPort(); var clock = Stopwatch.StartNew(); long brokeAt = -1; int owed = 0, part = 0, fails = 0, good = 0; bool open = false; long bytes = 0; string phase = ""; int[] speeds = Speeds; int since = 0; long opens = 0;
            while (clock.Elapsed.TotalSeconds < seconds && go())
            {
                int k = (int)Math.Min(speeds.Length - 1, clock.Elapsed.TotalSeconds * speeds.Length / seconds); string now = speeds[k] + " KB/s (" + (k + 1) + ")"; if (now != phase) { if (phase != "") log("Probe " + phase + ": " + good + " pieces good, " + fails + " failures, " + bytes / 1000 + " KB"); phase = now; good = fails = 0; bytes = 0; }
                try
                {
                    if (!open) { opens++; port.Open(name); open = true; if (owed > 0) { port.Write(new byte[owed]); owed = 0; } port.Write(Proto.Command(0, 0, 0, 0, Proto.CmdWake)); Thread.Sleep(100); port.Write(Proto.PortraitCommand()); Thread.Sleep(20); port.Write(Proto.BrightnessCommand(100)); Thread.Sleep(20); }
                    if (owed > 0) { port.Write(new byte[owed]); owed = 0; Thread.Sleep(20); }
                    var f = picture(); int x = part % 5 * 64, y = part / 5 * 4; Gap.Wait(); owed = 512; port.Write(Proto.Command(x, y, x + 63, y + 3, Proto.CmdBitmap)); port.Write(Proto.Pixels(f, x, y, 64, 4)); owed = 0; part = (part + 1) % 600; good++; bytes += 518;
                    if (brokeAt >= 0) { log("  works again after " + (clock.ElapsedMilliseconds - brokeAt) + " ms, " + since + " tries, opened " + opens + " times"); brokeAt = -1; since = 0; }
                    Thread.Sleep(Math.Max(1, 518 / speeds[k]));
                }
                catch (Exception e)
                {
                    fails++; since++; if (brokeAt < 0) { brokeAt = clock.ElapsedMilliseconds; log("  failed at " + clock.ElapsedMilliseconds + " ms: 0x" + Marshal.GetHRForException(e).ToString("X8") + " " + e.Message); } else if (since < 4 || since % 20 == 0) log("  try " + since + ": 0x" + Marshal.GetHRForException(e).ToString("X8") + " " + e.Message);
                    if (open && port.Usable && since < 12) { port.Clear(); Thread.Sleep(since < 4 ? 60 : 250); } else { port.Close(); open = false; since = Math.Max(since, 1); Thread.Sleep(1000); }
                }
            }
            log("Probe " + phase + ": " + good + " pieces good, " + fails + " failures, " + bytes / 1000 + " KB"); port.Close(); return 0;
        }
    }
}
