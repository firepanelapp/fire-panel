// What the display and the remote share: the page that was picked, and a copy of the picture.
// It is a small block of memory. Nothing goes over the network, and the USB screen is never touched from here.
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace PanelApp
{
    // Switches the screen off and on in Windows, as if its cable was pulled. Only the installed helper may do that (task "Fire Panel Reset").
    // Three times quickly (30 seconds apart). When that did not last, the connection itself is bad, as after long heavy graphics load on 28 December 2026: then it tries
    // every three to five minutes while the PC works hard, and every minute once it is calm again.
    public static class ScreenReset
    {
        public const int Pause = 180, Short = 30, Quick = 3;
        // On WinUSB a reset takes about four seconds and nearly always brings the picture back, and nothing else does. On 29 December 2026 the pauses above, made for the serial driver,
        // kept the screen frozen for two to five minutes four times in one game. So there it may come again after 26 s, and only when it is needed very often less.
        public static bool Fast; static int Soon(int many) { return many < 30 ? 26 : 60; }      // the helper itself refuses for 20 s after its last line
        static System.Collections.Generic.List<DateTime> Times(string file, DateTime now)
        {
            var l = new System.Collections.Generic.List<DateTime>(); DateTime t; if (Stamina.There(file)) foreach (var x in Stamina.Lines(file)) if (DateTime.TryParse(x, null, System.Globalization.DateTimeStyles.RoundtripKind, out t) && t <= now && (now - t).TotalMinutes < 60) l.Add(t); l.Sort(); return l;
        }
        // Seconds since the last one. Very many when there was none.
        public static int Lately(string file, DateTime now) { try { return Times(file, now).FindAll(delegate (DateTime x) { return (now - x).TotalMinutes < 30; }).Count; } catch (Exception) { return 0; } }
        // Twice or more within ten minutes: then less is sent for a while.
        public static bool Often(string file, DateTime now) { try { return Times(file, now).FindAll(delegate (DateTime x) { return (now - x).TotalMinutes < 10; }).Count >= 2; } catch (Exception) { return false; } }
        // The last one brought the picture back for a while. Then it is worth doing again soon: only when resets do not help at all the long pauses make sense.
        public static void Worked(string file, DateTime now) { try { File.WriteAllText(file + ".ok", now.ToString("o")); } catch (Exception) { } }
        static bool Helped(string file, DateTime last) { DateTime t; try { return File.Exists(file + ".ok") && DateTime.TryParse(File.ReadAllText(file + ".ok"), null, System.Globalization.DateTimeStyles.RoundtripKind, out t) && t > last; } catch (Exception) { return false; } }
        public static double Ago(string file, DateTime now) { try { var l = Times(file, now); return l.Count == 0 ? 1e9 : (now - l[l.Count - 1]).TotalSeconds; } catch (Exception) { return 1e9; } }
        // How many seconds until the next one is allowed. 0: now.
        public static int Wait(string file, DateTime now) { return Wait(file, now, false); }
        public static int Wait(string file, DateTime now, bool calm)
        {
            try { var l = Times(file, now); if (l.Count == 0) return 0; if (Fast) { double rest = Soon(l.FindAll(delegate (DateTime x) { return (now - x).TotalMinutes < 30; }).Count) - (now - l[l.Count - 1]).TotalSeconds; return rest <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling(rest)); } int late = 0, many = 0; foreach (var t in l) { if ((now - t).TotalMinutes < 10) late++; if ((now - t).TotalMinutes < 30) many++; } double left = (late < Quick && many < 6 ? Short : calm ? 60 : Helped(file, l[l.Count - 1]) ? (many >= 6 ? 120 : 60) : many >= 6 ? 300 : Pause) - (now - l[l.Count - 1]).TotalSeconds; return left <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling(left)); } catch (Exception) { return Fast ? 26 : Pause; }
        }
        public static bool May(string file, DateTime now) { return May(file, now, false); }
        public static bool May(string file, DateTime now, bool calm) { try { if (Wait(file, now, calm) > 0) return false; var l = Times(file, now); l.Add(now); Stamina.Sure(file, string.Join("\r\n", l.ConvertAll(delegate (DateTime t) { return t.ToString("o"); }).ToArray()) + "\r\n"); return true; } catch (Exception) { return false; } }
        public static bool Run(string file) { return Run(file, false); }
        public static bool Run(string file, bool calm)
        {
            if (!May(file, DateTime.UtcNow, calm)) return false;
            try { using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"Fire Panel Reset\"") { UseShellExecute = false, CreateNoWindow = true })) return p.WaitForExit(1200) && p.ExitCode == 0; } catch (Exception) { return false; }
        }
    }

    // When a screen that was lost is tried again at once, and when not. Five quick returns in a row at most: only two seconds of good work in one piece, or 16 KB that the screen took, make the count start again. On 29 December 2026 three bursts in a game ended in a restart of Fire Panel with six to fifteen dark seconds, although each quick return had worked and 50 to 150 KB went through in between (found by Antigravity).
    // Otherwise a screen that opens but takes nothing would be tried ten times a second for ever, and the slower but stronger repair would never get its turn.
    public sealed class Comeback
    {
        long up = -1, seen = -1, back = -100000, next, took; int row; public bool More { get { return row < 5; } } public void Used() { row++; } public void GiveUp() { row = 5; }
        public void Watch(Sender s, long t)
        {
            bool good = s.Connected && !s.Gone; if (!good || s.Failures != seen) { if (s.Failures != seen) took = s.BytesSent; seen = s.Failures; up = good ? t : -1; } else if (up < 0) up = t; if (up >= 0 && (t - up > 2000 || s.BytesSent - took >= 16384)) row = 0;
            if (s.Blink() && !s.Gone && More) { Used(); back = t; }
        }
        public void Back(long t) { back = t; } public long Since(long t) { return t - back; }
        public bool Now(Sender s, long t) { if (s.Connected || Since(t) >= 1500) return false; if (t >= next) { next = t + 100; s.Soon(); } return true; }
    }

    // Asks the port helper (PortHelper.cs, runs with admin rights) to switch the port of the screen on again.
    public static class SwiftPort
    {
        static System.Threading.EventWaitHandle ask, done, here; static bool late; static long nextStart = 60000; static int starts;
        public static string Place = @"Local\FirePanelPort"; public static Action Launch = Task;      // both are changed in tests only
        public static void Forget() { foreach (var h in new[] { ask, done, here }) if (h != null) h.Dispose(); ask = done = here = null; late = false; nextStart = 60000; starts = 0; }
        public static void Start()
        {
            try
            {
                if (ask == null) ask = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, Place + "Ask"); if (done == null) done = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, Place + "Done");
                if (here == null) here = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.ManualReset, Place + "Here"); late = !here.WaitOne(0);
            }
            catch (Exception) { return; } Launch();
        }
        static void Task()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"Fire Panel Port\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(5000); } catch (Exception) { } });
        }
        // An answer that comes later than Fire Panel waited is an answer too: the helper is there and is used again. Until version 0.19.4 it was never asked again after that.
        public static bool Ready { get { try { if (here == null) return false; if (here.WaitOne(0)) { late = false; return true; } if (late && done.WaitOne(0)) { late = false; here.Set(); return true; } return false; } catch (Exception) { return false; } } }
        // The helper may have ended at the wrong moment, or Windows was too busy to start it. Then it is started again: after one minute, two, four, at last every half hour.
        public static void Care(long now) { if (Ready) { starts = 0; nextStart = now + 60000; return; } if (now < nextStart) return; starts = Math.Min(starts + 1, 5); nextStart = now + Math.Min(1800000, 60000L << starts); Start(); }
        public static bool Ask() { if (!Ready) return false; done.Reset(); ask.Set(); return true; }
        public static bool Done { get { return done != null && done.WaitOne(0); } }
        public static void Lost() { if (here != null) here.Reset(); Start(); }      // it did not answer
    }

    public sealed class RemoteLink : IDisposable
    {
        public const string Name = @"Local\FirePanelRemote";
        const int Magic = 0x4C525046, Head = 64, Size = Head + Proto.W * Proto.H * 2;
        // 0 magic, 4 picked page, 8 pick counter, 16 remote alive, 24 display alive, 32 page on the display, 36 screen connected, 40 orientation, 44 mark of the settings in use, 48 restarts asked for, 52 restarts taken, 56 the folder of the settings in use, as a number
        readonly MemoryMappedFile map; readonly MemoryMappedViewAccessor view; readonly byte[] raw = new byte[Proto.W * Proto.H * 2]; int seen, restarts;
        [DllImport("kernel32.dll", EntryPoint = "GetTickCount64")] static extern ulong Ticks();

        public RemoteLink(string name)
        {
            map = MemoryMappedFile.CreateOrOpen(name, Size); view = map.CreateViewAccessor(0, Size);
            view.Write(0, Magic); seen = view.ReadInt32(8); restarts = view.ReadInt32(48);
        }

        bool Fresh(int at, ulong within) { ulong t = view.ReadUInt64(at); return t != 0 && Ticks() - t < within; }

        // Used by the display.
        public int Picked()      // -1 when nothing new was picked
        {
            int n = view.ReadInt32(8); if (n == seen) return -1;
            seen = n; int p = view.ReadInt32(4); return p >= 0 && p <= TeamOptions.Page ? p : -1;
        }
        public void Publish(ushort[] frame, int page, bool connected) { Publish(frame, page, connected, 0, 0); }
        public void Publish(ushort[] frame, int page, bool connected, int turn, int mark)
        {
            view.Write(40, turn); view.Write(44, mark);
            view.Write(32, page); view.Write(36, connected ? 1 : 0); view.Write(24, Ticks());
            if (!Fresh(16, 3000)) return;         // no remote is open, so the picture is not copied
            Buffer.BlockCopy(frame, 0, raw, 0, raw.Length); Marshal.Copy(raw, 0, IntPtr.Add(view.SafeMemoryMappedViewHandle.DangerousGetHandle(), Head), raw.Length);
        }
        public void Leaving() { view.Write(24, 0UL); }
        // A second copy of Fire Panel in another folder has settings of its own, and they never reach this screen. Its remote says so. (Happened to the owner twice on 31 December 2026.)
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetLongPathNameW(string name, System.Text.StringBuilder into, int size);
        static int Number(string folder)
        {
            string f = Path.GetFullPath(folder).TrimEnd('\\'); var b = new System.Text.StringBuilder(2000); int n = GetLongPathNameW(f, b, b.Capacity); if (n > 0 && n < b.Capacity) f = b.ToString();
            unchecked { uint h = 2166136261; foreach (char x in f.ToUpperInvariant()) h = (h ^ x) * 16777619; return h == 0 ? 1 : (int)h; }
        }
        public string Folder { set { int n = 0; try { n = Number(value); } catch (Exception) { } view.Write(56, n); } }
        public bool Elsewhere(string folder) { int n = view.ReadInt32(56); if (n == 0 || !DisplayRunning) return false; try { return Number(folder) != n; } catch (Exception) { return false; } }
        public bool RestartAsked() { int n = view.ReadInt32(48); if (n == restarts) return false; restarts = n; view.Write(52, n); return true; }

        // Used by the remote.
        public void Pick(int page) { view.Write(4, page); System.Threading.Thread.MemoryBarrier(); view.Write(8, view.ReadInt32(8) + 1); }
        public void AskRestart() { view.Write(48, view.ReadInt32(48) + 1); }
        public bool RestartTaken { get { return view.ReadInt32(48) == view.ReadInt32(52); } }
        public void Here() { view.Write(16, Ticks()); }
        public bool DisplayRunning { get { return Fresh(24, 5000); } }
        public bool Connected { get { return view.ReadInt32(36) == 1; } }
        public int Turn { get { return Math.Max(0, Math.Min(3, view.ReadInt32(40))); } }
        public int Mark { get { return view.ReadInt32(44); } }
        public int Page { get { return Math.Max(0, Math.Min(TeamOptions.Page, view.ReadInt32(32))); } }
        public void Picture(ushort[] into)
        {
            Marshal.Copy(IntPtr.Add(view.SafeMemoryMappedViewHandle.DangerousGetHandle(), Head), raw, 0, raw.Length); Buffer.BlockCopy(raw, 0, into, 0, raw.Length);
        }

        public void Dispose() { view.Dispose(); map.Dispose(); }

        // The picked page is kept in a small file, so it is still the same after a restart.
        public static int Load(string file) { int p; try { return int.TryParse(string.Join("", Stamina.Lines(file)).Trim(), out p) && p >= 0 && p <= TeamOptions.Page ? p : 0; } catch (Exception) { return 0; } }
        public static void Save(string file, int page) { try { Stamina.Sure(file, page.ToString()); } catch (Exception) { } }
    }
}
