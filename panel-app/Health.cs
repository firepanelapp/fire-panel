// The card "Health" in the settings of the remote: what went wrong, in plain words, and a report for whoever helps.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace PanelApp
{
    sealed partial class RemoteForm
    {
        static string VersionNow { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
        string madeReport; long worryAt = -100000; string worry;
        void Looking() { Pc.Start(lookHome, false, null); Guard.Read(lookHome, VersionNow); }
        void HealthCard()
        {
            var all = Problems.All(lookHome); var open = all.Where(p => !p.Over).ToList(); var over = all.Where(p => p.Over).ToList(); Head("Health");
            if (open.Count == 0) Note(over.Count == 0 ? "No problems were found on this PC." : "Everything is fine now. The last problem, on " + over[0].Last.ToString("MMMM d", System.Globalization.CultureInfo.InvariantCulture) + ", was solved by itself: " + over[0].Words);
            else foreach (var p in open.Take(2)) Note(p.Words + " " + p.Done); if (open.Count > 2) Note("And " + (open.Count - 2) + " more. The report has all of them.");
            Button(madeReport == null ? "Make a problem report" : "Show the report", 14, 360, delegate { if (madeReport != null) { if (!Testing) try { Process.Start("explorer.exe", "/select,\"" + madeReport + "\""); } catch (Exception) { } return; } try { string folder = Path.Combine(lookHome, "reports"); Directory.CreateDirectory(folder); madeReport = Report.Make(lookHome, VersionNow, folder); } catch (Exception e) { trouble = "Could not write the report: " + e.Message; Status(); return; } Rebuild(); }); at += 40;
            Note(madeReport == null ? "A text file for whoever helps you, without your Windows name, place or network addresses. Read it before you share it. Nothing is sent by itself." : "The report is ready. Read it first, and send it only if you want to.");
        }
        // New versions: what waits, and what should happen with them. Not shown as long as there is no website for them.
        bool agreed; string lookNote; volatile bool lookingNow; public static Func<string, bool> Question = null;
        void UpdateCard()
        {
            if (!Updater.On) return; Head("New versions"); var d = Updater.Waiting(lookHome, Assembly.GetExecutingAssembly().GetName().Version); if (d != null)
            {
                string v = Ini.Get(d, "version"), page = Ini.Get(d, "page"); Note("Version " + v + " is ready. " + Ini.Get(d, "news"));
                Button(page != "" ? "Open the download page" : "Update now", 14, 360, delegate { if (page != "") { Open(page); return; } if (Dirty) { trouble = "Press Apply or Undo first, then update."; Status(); trouble = null; return; } if (!Ask("Update to version " + v + " now?\n\nThis window closes, and your screen goes dark for about a minute. Your settings stay as they are. If the new version does not run on this PC, the old one comes back by itself.")) return; if (Updater.Choose(lookHome, "yes", v)) { agreed = true; if (!Testing) Close(); } else { trouble = "Could not write to the folder of Fire Panel."; Status(); } }); at += 40;
            }
            else { Note("You have version " + VersionNow + "." + (lookNote == null ? "" : " " + lookNote)); Button("Look for a newer one now", 14, 360, LookNow); at += 40; }
            int now = Array.IndexOf(Updater.Modes, newMode ?? Updater.Mode(lookHome)); Choice("When there is one", new List<object> { "Ask me first", "Install it by itself", "Don\u0027t look" }, now, i => { Remember(); newMode = Updater.Modes[i] == Updater.Mode(lookHome) ? null : Updater.Modes[i]; Status(); }).Name = "updates";
            Note("Fire Panel asks its website once a day. It sends nothing about you or your PC.");
            var count = Add(new Flip { Text = "Help count how many PCs use it", On = (newCount ?? (Updater.Counts(lookHome) ? "on" : "off")) == "on", Name = "count" }, 14, 360, 30); count.Changed += delegate { Remember(); newCount = count.On == Updater.Counts(lookHome) ? null : count.On ? "on" : "off"; Status(); }; at += 31;
            Note("Once a day a tiny file is loaded from GitHub, which counts it. We see only the total. With \u201cDon\u0027t look\u201d nothing is counted.");
        }
        void LookNow()
        {
            if (lookingNow) return; lookingNow = true; lookNote = "Looking..."; Later(); System.Threading.ThreadPool.QueueUserWorkItem(delegate { string said; try { var o = Updater.Newer(lookHome, Assembly.GetExecutingAssembly().GetName().Version); Updater.Know(lookHome, o); said = o == null ? "This is the newest one." : null; } catch (Exception) { said = "The website did not answer. Try again later."; } lookNote = said; lookingNow = false; try { Later(); } catch (Exception) { } });
        }
        bool Ask(string t) { return Testing ? Question == null || Question(t) : MessageBox.Show(this, t, "Fire Panel", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes; }
        static void Open(string page) { if (page.StartsWith("https://", StringComparison.Ordinal)) try { using (Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })) { } } catch (Exception) { } }

        // Started by the display once for each new version: a small notice of Windows. Windows itself holds it back during a full-screen game. Nothing happens unless it is clicked.
        public static int Offering(string home)
        {
            var d = Updater.Waiting(home, Assembly.GetExecutingAssembly().GetName().Version); if (d == null) return 0; string v = Ini.Get(d, "version"), news = Ini.Get(d, "news"), page = Ini.Get(d, "page");
            using (var icon = new NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath), Text = "Fire Panel", Visible = true }) using (var end = new Timer { Interval = 60000 })
            {
                bool open = false; Action clicked = delegate
                {
                    if (open) return; open = true; end.Stop(); bool yes = MessageBox.Show("Fire Panel version " + v + " is ready." + (news == "" ? "" : "\n\n" + news) + (page != "" ? "\n\nThis one comes with a new installer. Open the download page?" : "\n\nUpdate now? Your screen goes dark for about a minute. Your settings stay as they are. If the new version does not run on this PC, the old one comes back by itself."), "Fire Panel", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                    if (yes) { if (page != "") Open(page); else Updater.Choose(home, "yes", v); } Application.ExitThread();
                };
                icon.BalloonTipClicked += delegate { clicked(); }; icon.MouseClick += delegate { clicked(); }; end.Tick += delegate { Application.ExitThread(); }; icon.ShowBalloonTip(20000, "Fire Panel " + v + " is ready", (news == "" ? "A new version." : news.Length > 120 ? news.Substring(0, 117) + "..." : news) + " Click here to choose.", ToolTipIcon.None); end.Start(); Application.Run(); icon.Visible = false;
            }
            return 0;
        }
        // Part of the tour: the card with a website that only exists in this test.
        static void Updates(RemoteForm form, Action<bool, string> check, Action<string> photo)
        {
            string home = form.lookHome; try
            {
                Updater.Feed = "https://example.org/offer.txt"; Updater.Key = "test"; form.Rebuild(); check(form.Find<Pick>("updates").Index == 0, "new versions are asked about first, unless something else is chosen"); var o = new Offer { Version = new Version("99.0.0"), News = "Works on more screens." }; Updater.Know(home, o); form.Rebuild(); photo("5e-update");
                Question = t => false; form.Press("Update now"); check(!form.agreed && Updater.Turn(home, Assembly.GetExecutingAssembly().GetName().Version, false, false, "") == "ask", "without a yes nothing is loaded"); Question = null; form.Press("Update now"); check(form.agreed && Updater.Turn(home, Assembly.GetExecutingAssembly().GetName().Version, false, false, "") == "load", "a yes in the remote starts the update"); form.agreed = false;
                form.Find<Pick>("updates").Choose(2); check(form.Dirty && Updater.Mode(home) == "ask", "the choice about new versions waits for Apply"); form.Undo(); check(!form.Dirty, "and can be undone"); form.Find<Pick>("updates").Choose(1); check(form.Apply() && Updater.Mode(home) == "auto" && !form.Dirty, "and Apply saves it"); var flip = form.Find<Flip>("count"); check(flip.On, "a PC is counted unless somebody switches it off"); form.InvokeOnClick(flip, EventArgs.Empty); check(form.Dirty && Updater.Counts(home), "that waits for Apply too"); form.Undo(); check(!form.Dirty && form.Find<Flip>("count").On, "can be undone too"); form.InvokeOnClick(form.Find<Flip>("count"), EventArgs.Empty); check(form.Apply() && !Updater.Counts(home) && Updater.Mode(home) == "auto" && !form.Dirty && !form.Find<Flip>("count").On, "and switched off for good, while new versions still come"); photo("5f-count");
            }
            finally { Question = null; Updater.Feed = Updater.Key = ""; form.agreed = false; foreach (string f in new[] { Updater.ChoiceFile, Updater.KnownFile }) try { File.Delete(Path.Combine(home, f)); } catch (Exception) { } form.Rebuild(); }
        }
        // For the line under the picture: what is wrong with the screen right now, if anything.
        string Worry()
        {
            long now = clock.ElapsedMilliseconds; if (now - worryAt > 5000) { worryAt = now; var p = Problems.All(lookHome).FirstOrDefault(x => !x.Over && x.Kind.StartsWith("screen")); worry = p == null ? null : p.Words + " " + p.Done; } return worry;
        }
    }
}
