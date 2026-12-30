// A tiny second program that sits next to Fire Panel and does nothing but watch it.
// When Fire Panel crashes, is ended, or shows no sign of life for 30 seconds, it is started again at once, instead of at the next minute of the startup task.
// It only ever opens Fire Panel's own process. It ends with it when Fire Panel ends in good order (exit code 0), and when Windows closes.
//   PanelApp.exe --sitter PID [--rehearse | --wall]
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace PanelApp
{
    public static class Sitter
    {
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
        [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, int code);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int metric);
        static bool Closing { get { return GetSystemMetrics(0x2000) != 0; } }

        static string PulseName(string own, bool wall) { return wall ? @"Local\FirePanelWallPulse" : @"Global\FirePanelPulse" + own; }
        public static EventWaitHandle Pulse(string own, bool wall) { try { return new EventWaitHandle(false, EventResetMode.AutoReset, PulseName(own, wall)); } catch (Exception) { return null; } }

        // Ends this program at once. 0 means "in good order", so nobody starts it again.
        public static void End(int code) { TerminateProcess(GetCurrentProcess(), code); }

        // After a crash Windows would first collect a report for seconds. Fire Panel notes what happened itself and ends at once.
        public static void QuickCrash(Action<string> log)
        {
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
            {
                // Without memory for this thread the note is left out. Ending at once matters more.
                try { var t = new Thread(delegate () { try { if (e.ExceptionObject is OutOfMemoryException) Guard.End(); log("Fire Panel had an error and starts again: " + e.ExceptionObject); } catch (Exception) { } }) { IsBackground = true }; t.Start(); t.Join(1500); } catch (Exception) { } End(7);
            };
        }

        // Used by Fire Panel itself. Null when it could not be started.
        public static Process Start(string home, string own, bool wall)
        {
            try { string x = Path.Combine(home, "PanelApp.exe"); if (!File.Exists(x)) return null; return Process.Start(new ProcessStartInfo(x, "--sitter " + Process.GetCurrentProcess().Id + (wall ? " --wall" : own != "" ? " --rehearse" : "")) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = home }); }
            catch (Exception) { return null; }
        }

        static bool Running(string own, bool wall) { Mutex m; try { if (!Mutex.TryOpenExisting(wall ? Games.WallMutex : @"Global\FirePanelSender" + own, out m)) return false; m.Dispose(); return true; } catch (UnauthorizedAccessException) { return true; } catch (Exception) { return false; } }
        static bool Soon(string own, bool wall, int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { if (Running(own, wall)) return true; Thread.Sleep(100); } return Running(own, wall); }
        static bool Resetting() { var l = Process.GetProcessesByName("FirePanelReset"); foreach (var p in l) p.Dispose(); return l.Length > 0; }

        // Exit codes that mean the end was wanted: 0 in good order, 3 it was running already, 5 a trial is over.
        public static bool Wanted(int code) { return code == 0 || code == 3 || code == 5; }

        public static int Run(int pid, string home, string own, bool wall, Action<string> log)
        {
            Stamina.On(ProcessPriorityClass.High, 8); string who = wall ? "Fire Panel on the monitor" : "Fire Panel"; var life = Stopwatch.StartNew(); IntPtr h = OpenProcess(0x101001, false, pid); int code = -1;       // wait, ask for the exit code, end
            if (h != IntPtr.Zero)
            {
                using (var pulse = Pulse(own, wall))
                {
                    int missed = 0; long last = life.ElapsedMilliseconds;
                    while (WaitForSingleObject(h, 1000) != 0)
                    {
                        // Seconds in which this program itself stood still (the PC slept or was very busy) do not count.
                        long now = life.ElapsedMilliseconds; bool even = now - last < 3000; last = now; if (pulse == null) continue;
                        if (pulse.WaitOne(0)) missed = 0; else if (even) missed++; if (missed < 30) continue;
                        if (Closing) return 0; log(who + " showed no sign of life for 30 s. It is ended and started again."); TerminateProcess(h, 8); missed = -60;
                    }
                }
                if (!GetExitCodeProcess(h, out code)) code = -1;
            }
            if (Wanted(code) || Closing) return 0;
            // Right after a start it waits a little longer, so a lasting fault does not make it go round in circles.
            Thread.Sleep(life.ElapsedMilliseconds < 20000 ? 8000 : 200);
            if (!wall && own == "")
            {
                // Is the screen being switched off and on right now? Then that helper starts Fire Panel when it is done.
                var t = Stopwatch.StartNew(); bool seen = false; while (t.ElapsedMilliseconds < 180000 && (Resetting() ? seen = true : !seen && ScreenReset.Ago(Path.Combine(home, "reset.txt"), DateTime.UtcNow) < 6)) Thread.Sleep(250);
                if (seen && Soon(own, wall, 4000)) return 0;
            }
            if (Closing || Running(own, wall)) return 0;
            log(who + " ended by itself (code " + code + "). It is started again.");
            if (!wall && own == "")
            {
                try { using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"Fire Panel\"") { UseShellExecute = false, CreateNoWindow = true })) p.WaitForExit(3000); } catch (Exception) { }
                if (Soon(own, wall, 3000) || Closing) return 0;
            }
            try { using (Process.Start(new ProcessStartInfo(Path.Combine(home, wall ? "Fire Panel Remote.exe" : "Fire Panel.exe"), wall ? "--wall" : own != "" ? "--panel --rehearse" : "--panel") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = home })) { } } catch (Exception e) { log("It could not be started: " + e.Message); return 2; }
            return 0;
        }
    }

    // Is the screen gone from Windows, or there but not working? After eight seconds of that a software replug is worth a try.
    // Once per loss when it is really gone, because then most likely somebody pulled the cable.
    public sealed class Lost
    {
        long since = -1; bool seen, asked;
        // plugged: 0 working, 1 there but not working, 2 gone
        public bool Now(bool connected, int plugged, long ms)
        {
            if (connected) { seen = true; asked = false; since = -1; return false; } if (plugged == 0) { since = -1; return false; }
            if (since < 0) since = ms; if (ms - since < 8000) return false; if (plugged == 2 && (!seen || asked)) return false; since = ms; if (plugged == 2) asked = true; return true;
        }
        public void Restart() { since = -1; }
        // A start or a return gets two minutes of quiet. A screen that is there but mute does not come back by waiting, so there twelve seconds are enough.
        public static bool Settled(bool mute, long ms, long until) { return ms >= until - (mute ? 108000 : 0); }
    }
}
