// Two comforts of the remote: restarting a screen that froze or looks wrong, and opening where it was closed.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PanelApp
{
    // What the owner is told while the screen restarts. It only looks at the clock and at what the display says about itself.
    public sealed class RestartWatch
    {
        long began = -1, over = -1; bool away; string end;
        public bool Busy { get { return began >= 0 && over < 0; } }
        public void Begin(long now) { began = now; over = -1; away = false; end = null; }
        // Null: nothing to tell. The last word stays for 12 seconds, a warning for a minute.
        public string Tell(long now, bool live, bool connected)
        {
            if (began < 0) return null; long t = now - began;
            if (over < 0)
            {
                if (!live || !connected) away = true;
                if (away && live && connected && t > 3000) { over = now + 12000; end = "Your screen is back. The flames follow within a minute."; }
                else if (!away && t > 30000) { over = now + 60000; end = "The restart did not begin. Wait three minutes and try again."; }
                else if (t > 180000) { over = now + 60000; end = "It did not come back by itself. Unplug the screen, wait five seconds, plug it in again."; }
                else return "Restarting your screen\u2026 This can take up to two minutes.";
            }
            if (now > over) { began = -1; return null; } return end;
        }
    }

    // Where the window was. A place that is no longer on any monitor is not used.
    public static class WindowSpot
    {
        public static string Text(Rectangle r, bool big) { return r.X + "," + r.Y + "," + r.Width + "," + r.Height + "," + (big ? 1 : 0); }
        public static bool Read(string text, Rectangle[] monitors, Size least, out Rectangle r, out bool big)
        {
            r = Rectangle.Empty; big = false; var p = (text ?? "").Trim().Split(','); var n = new int[5]; if (p.Length != 5) return false; for (int i = 0; i < 5; i++) if (!int.TryParse(p[i], out n[i]) || Math.Abs((long)n[i]) > 30000) return false;
            var want = new Rectangle(n[0], n[1], n[2], n[3]); if (want.Width < least.Width || want.Height < least.Height) return false;
            var on = monitors.OrderByDescending(m => { var c = Rectangle.Intersect(m, want); return (long)c.Width * c.Height; }).First(); if (!on.IntersectsWith(want)) return false;
            want.Width = Math.Min(want.Width, on.Width); want.Height = Math.Min(want.Height, on.Height); want.X = Math.Max(on.X, Math.Min(on.Right - want.Width, want.X)); want.Y = Math.Max(on.Y, Math.Min(on.Bottom - want.Height, want.Y)); r = want; big = n[4] == 1; return true;
        }
    }

    sealed partial class RemoteForm
    {
        readonly RestartWatch restart = new RestartWatch(); string restartNote; long silentSince = -1;
        string SpotFile { get { return Path.Combine(lookHome, "remote.ini"); } }
        void Recall()
        {
            try { Rectangle r; bool big; if (!File.Exists(SpotFile) || !WindowSpot.Read(File.ReadAllText(SpotFile), Screen.AllScreens.Select(x => x.WorkingArea).ToArray(), MinimumSize, out r, out big)) return; StartPosition = FormStartPosition.Manual; Bounds = r; if (big) WindowState = FormWindowState.Maximized; } catch (Exception) { }
        }
        void Recollect()
        {
            if (Testing) return; bool big = WindowState == FormWindowState.Maximized; var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            // With Settings open the window is wider. It opens without it, so the normal size around the same middle is kept.
            if (editing && !big) { int w = (int)(960 * s) + Width - ClientSize.Width, h = (int)(680 * s) + Height - ClientSize.Height; r = new Rectangle(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h); }
            try { File.WriteAllText(SpotFile, WindowSpot.Text(r, big)); } catch (Exception) { }
        }

        void RestartScreen()
        {
            if (restart.Busy) return; string file = Path.Combine(lookHome, "reset.txt"); ScreenReset.Fast = SerialLink.Direct; int wait = ScreenReset.Wait(file, DateTime.UtcNow);
            if (!Testing)
            {
                if (wait > 0) { MessageBox.Show(this, "The screen was restarted a moment ago.\n\nPlease try again in " + (wait > 90 ? "about " + (wait + 30) / 60 + " minutes." : wait + " seconds."), "Fire Panel Remote", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                if (MessageBox.Show(this, "Restart the screen now?\n\nIt goes dark for a moment and comes back by itself. Your settings stay as they are.", "Fire Panel Remote", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            // The display lets go of the screen first. Only when it is not there to ask, the helper is started from here.
            restart.Begin(clock.ElapsedMilliseconds); if (live) link.AskRestart(); else if (!Testing) System.Threading.ThreadPool.QueueUserWorkItem(delegate { ScreenReset.Run(file); }); Beat();
        }
        void Watch()
        {
            long now = clock.ElapsedMilliseconds; restartNote = restart.Tell(now, live, live && link.Connected); if (live && !link.Connected) { if (silentSince < 0) silentSince = now; } else silentSince = -1;
        }
        // A short break is repaired by the display itself within seconds, so the advice only comes after 20.
        string Silent { get { return silentSince >= 0 && clock.ElapsedMilliseconds - silentSince > 20000 ? "The screen is not answering. Try Settings, More, Restart the USB screen." : "The screen is not answering. Fire Panel keeps trying."; } }

        static void CheckComforts(Action<bool, string> check)
        {
            var w = new RestartWatch(); w.Begin(0); bool ok = w.Tell(1000, true, true).StartsWith("Restarting") && w.Tell(4000, false, false).StartsWith("Restarting") && w.Tell(9000, true, false).StartsWith("Restarting") && w.Tell(12000, true, true).StartsWith("Your screen is back") && !w.Busy && w.Tell(25000, true, true) == null;
            w.Begin(0); ok &= w.Tell(31000, true, true).StartsWith("The restart did not begin"); w.Begin(0); w.Tell(5000, false, false); ok &= w.Tell(170000, false, false).StartsWith("Restarting") && w.Tell(181000, false, false).StartsWith("It did not come back") && w.Tell(250000, false, false) == null; check(ok, "restarting the screen: every outcome is told, and the note goes away");
            var one = new[] { new Rectangle(0, 0, 1920, 1040) }; var least = new Size(560, 400); Rectangle r; bool big; ok = WindowSpot.Read(WindowSpot.Text(new Rectangle(100, 80, 960, 700), true), one, least, out r, out big) && big && r == new Rectangle(100, 80, 960, 700);
            ok &= WindowSpot.Read("1500,900,960,700,0", one, least, out r, out big) && !big && r == new Rectangle(960, 340, 960, 700) && !WindowSpot.Read("2500,100,960,700,0", one, least, out r, out big) && !WindowSpot.Read("0,0,10,10,0", one, least, out r, out big) && !WindowSpot.Read("rubbish", one, least, out r, out big) && !WindowSpot.Read("", one, least, out r, out big); check(ok, "the window opens where it was, and never outside the monitors");
        }
    }
}