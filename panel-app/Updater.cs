// New versions. Switched off as long as there is no website: Feed and Key are empty then, and nothing is ever asked or loaded.
// Once a day the display asks for a newer one. The person decides: be asked first (the usual way), let them come by themselves, or never look.
// A new version is only taken when it is signed with the key of the maker, and it goes back to the old one by itself when it does not run.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace PanelApp
{
    public sealed class Offer { public Version Version; public string Text = "", News = "", Page = ""; public readonly List<Item> Files = new List<Item>(); public sealed class Item { public string Name, Url, Hash; public int Size; } }

    // The steps of an update, one at a time. Used by the display, and by the program for windows and monitors when there is no display.
    public static class Renewal
    {
        static long askAt = 600000, loadAt, healAt; static bool sooner; static volatile bool loading; static volatile string update; public static Action<string, string> Start = Run;
        static void Run(string file, string args) { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true })) { } }
        // For tests.
        internal static bool Busy { get { return loading; } } internal static void Again() { askAt = 600000; loadAt = healAt = 0; sooner = false; update = null; Start = Run; Open = RemoteOpen; }
        internal static Func<bool> Open = RemoteOpen;
        static bool RemoteOpen() { Mutex m; try { if (!Mutex.TryOpenExisting(@"Local\FirePanelRemoteWindow", out m)) return false; m.Dispose(); return true; } catch (Exception) { return true; } }
        // ms: how long this program runs. failing: it had trouble starting, so it asks sooner, and a fault can be mended before it stops again. True: a new version goes in place now.
        public static bool Step(string home, Version now, long ms, bool game, bool failing, string more, Action<string> log)
        {
            if (!Updater.On) return false; if (Updater.Pending(home)) { if (game || ms < healAt) return false; healAt = ms + 1800000; return Updater.Heal(home); }      // first the way back, nothing else
            if (failing && !sooner) { sooner = true; askAt = Math.Min(askAt, 60000); }
            if (ms >= askAt && !game && Updater.Mode(home) != "off") { askAt = ms + 86400000; loading = true; ThreadPool.QueueUserWorkItem(delegate { bool there = false; try { Updater.Know(home, Updater.Daily(home, now, out there)); } catch (Exception e) { askAt = ms + 3600000; log("The website for updates did not answer well: " + e.Message); } finally { loading = false; } if (there) Updater.Tell(home, DateTime.UtcNow); }); return false; }
            if (loading) return false; bool remote = Open();
            string from = update, todo = Updater.Turn(home, now, game, remote, from == null ? "" : Path.GetFileName(from)); if (todo == "") return false; string v = Ini.Get(Ini.Read(Path.Combine(home, Updater.KnownFile)), "version");
            try
            {
                if (todo == "ask") { Updater.Asked(home, v); Start(Path.Combine(home, "Fire Panel Remote.exe"), "--offer"); }
                else if (todo == "put") { update = null; /* the version that is known to run on this PC does it, so it can always go back */ Start(Path.Combine(home, "PanelApp.exe"), "--put-in \"" + home.TrimEnd((char)92) + "\" \"" + from + "\"" + more); return true; }
                // What the website has now may be newer than what was agreed to. Then it is asked about again instead.
                else if (ms >= loadAt) { loading = true; loadAt = ms + 1800000; ThreadPool.QueueUserWorkItem(delegate { try { var o = Updater.Newer(home, now); if (o != null && o.Version.ToString() == v && o.Page == "") update = Updater.Get(home, o); else Updater.Know(home, o); } catch (Exception e) { log("The new version could not be loaded, next try in half an hour: " + e.Message); } finally { loading = false; } }); }
            }
            catch (Exception e) { log("The update could not begin: " + e.Message); } return false;
        }
    }

    public static class Updater
    {
        public static string Feed = "", Key = "";
        // How many PCs use Fire Panel: once a day one tiny file is loaded from GitHub, and GitHub counts how often that happened. The first time it is another file, for new installations.
        // Nothing else is told, the answer is thrown away, and an update never depends on it. Whoever chose not to look for new versions, or switched only the counting off, is not counted.
        public static string Tally = ""; public const string FirstFile = "counted-first-day.txt", DayFile = "counted-every-day.txt"; public static Action<string> Knock = Ring;
        public static Func<string, int, byte[]> Load = Web;
        public static readonly string[] Names = { "PanelApp.exe", "Fire Panel.exe", "Fire Panel Remote.exe" };
        const string OfferFile = "offer.txt", StateFile = "update.ini"; public static bool On { get { return Feed != "" && Key != ""; } }

        // Three small files, each with one writer: updates.ini is what the person chose (the remote), offer.ini what the website has (the display), update.ini what became of it (the update itself).
        public const string ChoiceFile = "updates.ini", KnownFile = "offer.ini"; public static readonly string[] Modes = { "ask", "auto", "off" };
        public static string Mode(string home) { string m = Ini.Get(Ini.Read(Path.Combine(home, ChoiceFile)), "mode"); return Array.IndexOf(Modes, m) < 0 ? "ask" : m; }
        public static bool Counts(string home) { return Ini.Get(Ini.Read(Path.Combine(home, ChoiceFile)), "count") != "off"; }
        // Name and value by turns, all in one go. False: nothing was changed. Choices that cannot be read right now are never written over.
        public static bool Choose(string home, params string[] what) { string f = Path.Combine(home, ChoiceFile); var d = new Dictionary<string, string>(); if (!Note.Take(f, d)) return false; for (int i = 0; i + 1 < what.Length; i += 2) if (what[i + 1] != null) d[what[i]] = what[i + 1]; return Ini.Write(f, d); }
        public static void Know(string home, Offer o) { string f = Path.Combine(home, KnownFile); var d = Ini.Read(f); string v = o == null ? "" : o.Version.ToString(); if (Ini.Get(d, "version") == v && o != null && Ini.Get(d, "news") == o.News && Ini.Get(d, "page") == o.Page || o == null && d.Count == 0) return; string asked = Ini.Get(d, "asked"); d.Clear(); d["version"] = v; if (asked != "") d["asked"] = asked; if (o != null) { d["news"] = o.News; d["page"] = o.Page; } Ini.Write(f, d); }
        public static void Asked(string home, string version) { string f = Path.Combine(home, KnownFile); var d = Ini.Read(f); d["asked"] = version; Ini.Write(f, d); }
        // The newer version that waits, or null.
        public static Dictionary<string, string> Waiting(string home, Version now) { if (!On) return null; var d = Ini.Read(Path.Combine(home, KnownFile)); Version v; string s = Ini.Get(d, "version"); return !Version.TryParse(s, out v) || Full(v) <= Full(now) || Ini.Get(Ini.Read(Path.Combine(home, StateFile)), "bad") == s ? null : d; }
        // 0.21.0 and 0.21.0.0 are the same version. Windows itself would call the second one newer, and it would be offered for ever.
        internal static Version Full(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision)); }
        // What to do now: "" nothing, "ask" the person once for each version, "load" it, or "put" it in place. Never during a game, and never while the remote is open.
        public static string Turn(string home, Version now, bool game, bool remote, string loaded)
        {
            var d = Waiting(home, now); if (d == null || game) return ""; string v = Ini.Get(d, "version"), mode = Mode(home); bool yes = Ini.Get(Ini.Read(Path.Combine(home, ChoiceFile)), "yes") == v, page = Ini.Get(d, "page") != "";
            if (!page && (yes || mode == "auto")) return loaded != v ? "load" : remote ? "" : "put"; return mode == "off" || Ini.Get(d, "asked") == v || remote ? "" : "ask";
        }

        static byte[] Web(string url, int most)
        {
            var q = Request(url, 30000); using (var a = (HttpWebResponse)q.GetResponse()) return Body(a, most);
        }
        static HttpWebRequest Request(string url, int ms) { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; var q = (HttpWebRequest)WebRequest.Create(url); q.Timeout = q.ReadWriteTimeout = ms; q.UserAgent = "FirePanel"; q.AllowAutoRedirect = false; return q; }
        static byte[] Body(HttpWebResponse a, int most)
        {
            using (var s = a.GetResponseStream()) using (var m = new MemoryStream()) { if (a.StatusCode != HttpStatusCode.OK) throw new IOException("The website answered " + (int)a.StatusCode); var b = new byte[65536]; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { m.Write(b, 0, n); if (m.Length > most) throw new IOException("too large"); } return m.ToArray(); }
        }
        // GitHub sends on to the place where it keeps its files. Nobody else may, and after half a minute it is over in any case.
        static void Ring(string url)
        {
            var q = Request(url, 10000); bool late = false; using (new Timer(delegate { late = true; try { q.Abort(); } catch (Exception) { } }, null, 30000, Timeout.Infinite))
                for (int hop = 0; hop < 4 && !late; hop++) using (var a = (HttpWebResponse)q.GetResponse())
                {
                    int code = (int)a.StatusCode; if (code < 300 || code > 399) { Body(a, 4096); return; }
                    Uri to; if (!Uri.TryCreate(q.RequestUri, a.Headers["Location"] ?? "", out to) || !Trusted(to)) throw new IOException("sent on to a strange place"); q = Request(to.AbsoluteUri, 10000);
                }
            throw new IOException("sent on too often, or too slow");
        }
        internal static bool Trusted(Uri u) { return u.Scheme == "https" && u.IsDefaultPort && u.UserInfo == "" && (u.Host == "github.com" || u.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal)); }
        static string Hex(byte[] b) { var s = new StringBuilder(); foreach (byte x in b) s.Append(x.ToString("X2")); return s.ToString(); }
        static string HashOf(byte[] b) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(b)); }

        // The offer is a small text: version=, one file= line for each program, and sign= as the last line, which covers everything above it.
        public static Offer Parse(string text, string key)
        {
            text = text.Replace("\r", "").TrimEnd('\n'); int cut = text.LastIndexOf("\nsign="); if (cut < 0) throw new InvalidDataException("not signed"); string body = text.Substring(0, cut + 1); byte[] sign = Convert.FromBase64String(text.Substring(cut + 6));
            using (var r = new RSACryptoServiceProvider(new CspParameters(24)) { PersistKeyInCsp = false }) { r.FromXmlString(key); if (r.KeySize < 2048 || !r.VerifyData(Encoding.UTF8.GetBytes(body), "SHA256", sign)) throw new InvalidDataException("the signature is wrong"); }
            var o = new Offer { Text = text }; foreach (string l in body.Split('\n'))
            {
                if (l.StartsWith("version=")) { if (o.Version != null) throw new InvalidDataException("two versions"); o.Version = new Version(l.Substring(8)); if (o.Version.Build < 0) throw new InvalidDataException("version"); }
                else if (l.StartsWith("file=")) { var p = l.Substring(5).Split('|'); int size; if (p.Length != 4 || Array.IndexOf(Names, p[0]) < 0 || o.Files.Exists(x => x.Name == p[0]) || !p[1].StartsWith("https://", StringComparison.Ordinal) || p[2].Length != 64 || !int.TryParse(p[3], out size) || size < 1 || size > 100000000) throw new InvalidDataException("file line"); o.Files.Add(new Offer.Item { Name = p[0], Url = p[1], Hash = p[2].ToUpperInvariant(), Size = size }); }
                else if (l.StartsWith("news=")) { if (l.Length > 405) throw new InvalidDataException("news"); var b = new StringBuilder(); foreach (char c in l.Substring(5)) b.Append(char.IsControl(c) ? (char)32 : c); o.News = b.ToString().Trim(); }
                // A version that also needs new helpers cannot be put in place by itself. It only says where its installer is.
                else if (l.StartsWith("page=")) { Uri u; if (l.Length > 305 || !Uri.TryCreate(l.Substring(5), UriKind.Absolute, out u) || u.Scheme != "https") throw new InvalidDataException("page"); o.Page = u.AbsoluteUri; }
            }
            if (o.Version == null || o.Files.Count != (o.Page == "" ? Names.Length : 0)) throw new InvalidDataException("incomplete"); return o;
        }
        static bool Whole(string folder, Offer o) { try { foreach (var f in o.Files) { var b = File.ReadAllBytes(Path.Combine(folder, f.Name)); if (b.Length != f.Size || HashOf(b) != f.Hash) return false; } return true; } catch (Exception) { return false; } }

        // Only asks. Null: there is no newer version, or it did not run on this PC before.
        public static Offer Newer(string home, Version now)
        {
            if (!On) return null; if (!Feed.StartsWith("https://", StringComparison.Ordinal)) throw new InvalidDataException("the address is not safe"); var o = Parse(Encoding.UTF8.GetString(Load(Feed, 65536)), Key); var state = Ini.Read(Path.Combine(home, StateFile)); return Full(o.Version) <= Full(now) || Ini.Get(state, "bad") == o.Version.ToString() ? null : o;
        }
        // Somebody may have chosen not to look. As long as that cannot be read, nothing is asked or counted, and it is tried again later.
        static bool Wanted(string home, bool count = false) { var choice = new Dictionary<string, string>(); if (!Note.Take(Path.Combine(home, ChoiceFile), choice)) throw new IOException("the choice about new versions is held by another program"); return Ini.Get(choice, "mode") != "off" && !(count && Ini.Get(choice, "count") == "off"); }
        public static Offer Daily(string home, Version now, out bool answered) { answered = false; if (!On || !Wanted(home)) return null; var o = Newer(home, now); answered = true; return o; }
        // The choice is read right before, it may have changed in the meantime. Whatever goes wrong here changes nothing for the person.
        public static void Tell(string home, DateTime day)
        {
            try { if (!On || Tally == "" || !Wanted(home, true)) return; string file = Count(home, day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)); if (file != "") Knock(Tally + file); } catch (Exception) { }
        }
        // The day this PC was counted last stands in a small file of its own, so it can never get in the way of an update. It is written before anything is loaded, by one program at a time.
        // When in doubt, a PC is rather counted too little than twice, so a damaged note never makes a new installation. The answer: which of the two files to load, or "" when it was counted today, or that cannot be written down.
        public const string CountFile = "count.ini";
        static string Count(string home, string today)
        {
            try
            {
                string f = Path.Combine(home, CountFile); bool before = File.Exists(f); using (var s = new FileStream(f, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    var b = new byte[16]; string was = Encoding.ASCII.GetString(b, 0, s.Read(b, 0, b.Length)).Trim(); if (was == today) return "";
                    b = Encoding.ASCII.GetBytes(today + "\r\n"); s.Position = 0; s.Write(b, 0, b.Length); s.SetLength(b.Length); s.Flush(true); return before ? DayFile : FirstFile;
                }
            }
            catch (Exception) { return ""; }
        }
        // Loads it completely. Nothing that runs is touched here.
        public static string Fetch(string home, Version now) { var o = Newer(home, now); return o == null || o.Page != "" ? null : Get(home, o); }
        public static string Get(string home, Offer o)
        {
            string folder = Path.Combine(Path.Combine(home, "updates"), o.Version.ToString()); Directory.CreateDirectory(folder); if (!Whole(folder, o)) foreach (var f in o.Files) { var b = Load(f.Url, f.Size); if (b.Length != f.Size || HashOf(b) != f.Hash) throw new InvalidDataException(f.Name + " arrived damaged"); File.WriteAllBytes(Path.Combine(folder, f.Name), b); }
            File.WriteAllText(Path.Combine(folder, OfferFile), o.Text); return folder;
        }

        // Only what an update renamed: the name of a program, perhaps ".previous", a number, ".old".
        internal static bool Left(string file, string program) { return System.Text.RegularExpressions.Regex.IsMatch(file, "^" + System.Text.RegularExpressions.Regex.Escape(program) + @"(\.previous)?\.\d{15,20}\.old$"); }
        static void Sweep(string home) { foreach (string n in Names) try { foreach (string f in Directory.GetFiles(home, n + ".*.old")) if (Left(Path.GetFileName(f), n)) try { File.Delete(f); } catch (Exception) { } } catch (Exception) { } }

        // An update that was cut off, by a power cut for example, must never leave a missing or mixed set of programs. So the whole old set is copied first (updates\back), then a note is
        // written, and only then anything changes. As long as the note is there, the old set comes back: at the next sign-in, or as soon as any part of Fire Panel runs.
        internal const string PendingFile = "update.pending"; const string Launcher = "PanelApp.exe"; internal static Func<string, bool> AtSignIn = Once;
        static string Back(string home) { return Path.Combine(Path.Combine(home, "updates"), "back"); }
        // Null takes it back. True only when Windows really kept it. Windows does not run a line of more than 260 letters.
        static bool Once(string command)
        {
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce")) { if (command == null) { k.DeleteValue("Fire Panel update", false); return true; } if (command.Length > 259) return false; k.SetValue("Fire Panel update", command); return (k.GetValue("Fire Panel update") as string) == command; } } catch (Exception) { return false; }
        }
        static bool Arm(string home) { return AtSignIn("\"" + Path.Combine(Back(home), Launcher) + "\" --put-back"); }
        // Setup, a removal and an update never work on the same files at the same time. Setup holds the same name.
        const string Lock = @"Global\FirePanelSetupUser";
        internal static int Alone(string own, Func<int> what) { try { bool first; using (new Mutex(true, Lock + own, out first)) return first ? what() : 5; } catch (UnauthorizedAccessException) { return 5; } }

        // The note: the version, what was shown when the update began ("usb", "wall" or "usb+wall"), a number for this one try, and what the old programs have to be.
        internal sealed class Note
        {
            public string Version = "", Parts = "", Id = ""; public readonly Dictionary<string, string> Hash = new Dictionary<string, string>();
            public string Text() { var b = new StringBuilder("version=" + Version + "\r\nparts=" + Parts + "\r\nid=" + Id + "\r\n"); foreach (string n in Names) b.Append(n + "=" + Hash[n] + "\r\n"); return b.Append("end=1\r\n").ToString(); }
            // Null: there is none, or it says nothing any more. "unsure" is true when something holds it, so nobody knows. Then nothing may be changed.
            public static Note Read(string home) { bool unsure; return Read(home, out unsure); }
            public static Note Read(string home, out bool unsure)
            {
                unsure = false; string f = Path.Combine(home, PendingFile); var d = new Dictionary<string, string>(); if (!Take(f, d)) { unsure = true; return null; }
                if (Ini.Get(d, "end") != "1") return null; var o = new Note { Version = Ini.Get(d, "version"), Parts = Ini.Get(d, "parts"), Id = Ini.Get(d, "id") }; foreach (string n in Names) { string h = Ini.Get(d, n); if (h.Length != 64) return null; o.Hash[n] = h; }
                var state = new Dictionary<string, string>(); if (!Take(Path.Combine(home, StateFile), state)) { unsure = true; return null; } return Ini.Get(state, "done") == o.Id ? null : o;      // that update ended well, only its note could not be deleted
            }
            // False: the file is there but something holds it. A file that is not there is simply empty.
            internal static bool Take(string file, Dictionary<string, string> to) { try { foreach (string l in Stamina.Lines(file)) { int i = l.IndexOf((char)61); if (i > 0) to[l.Substring(0, i)] = l.Substring(i + 1); } return true; } catch (FileNotFoundException) { return true; } catch (DirectoryNotFoundException) { return true; } catch (Exception) { return false; } }
        }
        // A note that counts, or one that cannot be read right now.
        internal static bool Pending(string home) { bool unsure; return Note.Read(home, out unsure) != null || unsure; }
        // True when the note is there and nobody is at work.
        internal static bool Unfinished(string home) { Mutex m; try { if (Note.Read(home) == null) return false; if (Mutex.TryOpenExisting(Lock, out m)) { m.Dispose(); return false; } return true; } catch (Exception) { return false; } }
        // When a way back failed, for example because a program is held by something, the running parts wait six hours before they try again. The next sign-in always tries.
        internal static bool Heal(string home) { try { string x = Path.Combine(Back(home), Launcher); if (!Unfinished(home)) return false; if (!File.Exists(x)) { /* without the kept copies there is no way back: the note goes, so later versions are not blocked for ever */ if (Over(home, Thread.Sleep)) Problems.Note(home, "update", "An update was cut off, and the version kept for it is missing.", "If something does not run, run Fire Panel Setup again.", false); return false; } if ( Math.Abs(DateTime.UtcNow.Ticks - Ini.Long(Ini.Read(Path.Combine(home, StateFile)), "failed")) < TimeSpan.TicksPerHour * 6) return false; Renewal.Start(x, "--put-back"); return true; } catch (Exception) { return false; } }
        static string HashFile(string file) { return HashOf(File.ReadAllBytes(file)); }
        // Right down to the drive, and looked at again.
        static void Copy(string from, string to, string hash) { var b = File.ReadAllBytes(from); if (HashOf(b) != hash) throw new IOException(Path.GetFileName(from) + " is not what it should be"); using (var f = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(b, 0, b.Length); f.Flush(true); } if (HashFile(to) != hash) throw new IOException(Path.GetFileName(to) + " could not be written"); }
        static bool Try(Action a, Action<int> wait) { for (int i = 0; ; i++) try { a(); return true; } catch (IOException) { if (i >= 20) return false; wait(250); } catch (UnauthorizedAccessException) { if (i >= 20) return false; wait(250); } }
        static bool Remember(string home, Dictionary<string, string> state, Action<int> wait) { return Try(delegate { if (!Ini.Write(Path.Combine(home, StateFile), state)) throw new IOException(); }, wait); }
        // The old one is renamed and the new one takes its name, with nothing in between.
        static void Swap(string fresh, string at) { string old = at + "." + DateTime.UtcNow.Ticks + ".old"; if (File.Exists(at)) File.Move(at, old); else old = null; File.Move(fresh, at); if (old != null) try { File.Delete(old); } catch (Exception) { } }
        // The note goes. If it cannot be deleted it is made worthless. Only then nothing is left to do at the next sign-in.
        static bool Over(string home, Action<int> wait) { string f = Path.Combine(home, PendingFile); if (!Try(() => File.Delete(f), wait) && !Try(() => File.WriteAllText(f, "settled\r\n"), wait)) return false; AtSignIn(null); return true; }
        static void Clean(string home) { foreach (string n in Names) try { File.Delete(Path.Combine(home, n + ".new")); } catch (Exception) { } }
        // Every program is again what it was before. Only true when that was looked at, file by file, against the note.
        static bool Restore(string home, Note note, Action<int> wait)
        {
            bool all = true; foreach (string n in Names) { string h = note.Hash[n], from = Path.Combine(Back(home), n), at = Path.Combine(home, n); all &= Try(delegate { if (File.Exists(at) && HashFile(at) == h) return; Copy(from, at + ".new", h); Swap(at + ".new", at); if (HashFile(at) != h) throw new IOException("result"); }, wait); } return all;
        }
        static Version Installed(string home) { Version most = null; foreach (string n in Names) try { var v = System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(home, n)).Version; if (most == null || v > most) most = v; } catch (Exception) { } return most; }

        // Puts a loaded version in place of the running one. stop and start are the ways to end and begin what shows Fire Panel, runs tells whether the version on the drive is alive.
        // Between stop and start nothing else may start it. True: the new version runs. False: the old one is back, or nothing was changed.
        public static bool PutIn(string home, string folder, Action<string> log, Func<bool> stop, Action start, Func<bool> runs, Action<int> wait, string parts = "usb")
        {
            if (Pending(home)) { PutBack(home, log, stop, start, wait); return false; }
            var o = Parse(File.ReadAllText(Path.Combine(folder, OfferFile)), Key); string v = o.Version.ToString(); if (o.Page != "" || o.Files.Count != Names.Length) { log("This version needs its installer and was not put in place."); return false; }
            var state = new Dictionary<string, string>(); if (!Note.Take(Path.Combine(home, StateFile), state)) { log("The update waits, because its notes are held by another program."); return false; } var has = Installed(home); if (Path.GetFileName(folder.TrimEnd((char)92)) != v || has != null && Full(o.Version) <= Full(has) || Ini.Get(state, "bad") == v) { log("Version " + v + " is not newer, or did not run here before. Nothing was changed."); return false; }
            foreach (string n in Names) if (!File.Exists(Path.Combine(home, n))) { log("The update was not begun, because " + n + " is missing. Run Fire Panel Setup again."); return false; }
            Sweep(home); if (!Whole(folder, o)) { log("The new version is damaged and was not used."); return false; }
            var note = new Note { Version = v, Parts = parts, Id = Guid.NewGuid().ToString("N") }; Func<bool> fresh = () => { foreach (var f in o.Files) if (HashFile(Path.Combine(home, f.Name + ".new")) != f.Hash) return false; return true; }; bool stopped = false;
            try
            {
                // What went wrong has to be written down later, so that is tried first.
                state["try"] = v; if (!Remember(home, state, wait)) throw new IOException("nothing can be noted in this folder"); Directory.CreateDirectory(Back(home));
                foreach (string n in Names) { string at = Path.Combine(home, n); note.Hash[n] = HashFile(at); Copy(at, Path.Combine(Back(home), n), note.Hash[n]); } foreach (var f in o.Files) Copy(Path.Combine(folder, f.Name), Path.Combine(home, f.Name + ".new"), f.Hash);
                stopped = true; if (!stop()) throw new IOException("Fire Panel did not stop"); if (!fresh()) throw new IOException("a file was changed in the meantime"); if (!Arm(home)) throw new IOException("Windows did not take the note for the next sign-in");
                Stamina.Write(Path.Combine(home, PendingFile), note.Text(), new UTF8Encoding(false)); if (Note.Read(home) == null) throw new IOException("the note cannot be read");
            }
            catch (Exception e) { Over(home, wait); Clean(home); if (stopped) start(); log("The update waits: " + e.Message + "."); return false; }
            bool ok = false; try
            {
                foreach (string n in Names) { string at = Path.Combine(home, n); Swap(at + ".new", at); }
                foreach (var f in o.Files) if (HashFile(Path.Combine(home, f.Name)) != f.Hash) throw new IOException("a file is not what it should be");
                start(); int good = 0, none = 0; for (int i = 0; i < 150 && good < 60 && none < 75; i++) { wait(1000); if (runs()) { good++; none = 0; } else { good = 0; none++; } } ok = good >= 60;
            }
            catch (Exception e) { log("The update failed: " + e.Message); }
            if (ok) { state["last"] = v; state["done"] = note.Id; foreach (string k in new[] { "try", "cut", "cutid", "failed" }) state.Remove(k); Remember(home, state, wait); if (!Over(home, wait)) log("The note of the update could not be cleared."); log("Updated to version " + o.Version + "."); return true; }
            state["bad"] = v; state.Remove("try"); if (!Remember(home, state, wait)) log("It could not be noted that this version did not run."); Undo(home, note, "Version " + o.Version + " did not run on this PC.", log, stop, start, wait); return false;
        }
        static bool Undo(string home, Note note, string what, Action<string> log, Func<bool> stop, Action start, Action<int> wait)
        {
            Arm(home); bool still = stop() || stop(), whole = Restore(home, note, wait); Clean(home); if (whole) whole = Over(home, wait);
            var state = Ini.Read(Path.Combine(home, StateFile)); if (whole) state.Remove("failed"); else state["failed"] = DateTime.UtcNow.Ticks.ToString(); Remember(home, state, wait); start();
            if (whole) log(what + " The version before it is back." + (still ? "" : " It takes over after the next restart of the PC.")); else log(what + " The version before it could not be put back completely. This is tried again at the next sign-in.");
            Problems.Note(home, "update", what, whole ? "The version before it was put back." : "The version before it is put back at the next sign-in. If that does not help, run Fire Panel Setup again.", whole); return whole;
        }
        // After an update that was cut off. True: nothing was left to do, or the whole old version is back. The same version gets one more chance, not more.
        public static bool PutBack(string home, Action<string> log, Func<bool> stop, Action start, Action<int> wait)
        {
            bool unsure = false; Note note = null; Try(delegate { note = Note.Read(home, out unsure); if (unsure) throw new IOException(); }, wait); if (unsure) { log("The note of an update is held by another program. Nothing was changed."); Arm(home); return false; }
            // Without the kept copies there is no way back, and nothing to stop Fire Panel for.
            if (note == null || !File.Exists(Path.Combine(Back(home), Launcher))) { if (File.Exists(Path.Combine(home, PendingFile))) log("The note of an update says nothing any more. If something does not run, use Fire Panel Setup."); Over(home, wait); return true; }
            var state = Ini.Read(Path.Combine(home, StateFile)); if (Ini.Get(state, "cutid") != note.Id) { if (Ini.Get(state, "cut") == note.Version) state["bad"] = note.Version; state["cut"] = note.Version; state["cutid"] = note.Id; Remember(home, state, wait); }
            return Undo(home, note, "The update to version " + note.Version + " was cut off.", log, stop, start, wait);
        }
    }

    // Whether the pictures still move on. One that fails now and then does not matter, half a minute of nothing else does.
    // But not in the first ten minutes of a program: a fault that a new start does not cure must not make it start again all the time. ms counts from its start.
    // The same for one monitor alone, so that a bad one is made anew and the others go on. Only the painter records results. A delayed UI check must not replace a recovered form.
    sealed class DrawHealth
    {
        long first = -1, last;
        public volatile bool Repair;
        public void Record(int result, long ms)
        {
            if (result > 0 || ms - last > 5000) { first = -1; Repair = false; }
            if (result >= 0) return;
            if (first < 0) first = ms;
            last = ms; Repair = ms - first >= 30000;
        }
        internal static int Missing(bool noForeground, bool inaccessible)
        {
            return noForeground && inaccessible ? 0 : -1;
        }
    }

    sealed class Moving { long since = -1, last; public void Went(bool well, long ms) { if (well) since = -1; else { if (since < 0 || ms - last > 5000) since = ms; last = ms; } } /* a fault from before a pause, such as a game in front, does not count on */ public bool Still(long ms) { return since < 0 || ms < 600000 || ms - last > 5000 || ms - since < 30000; } }

    // The sign of life for an update: which program runs, which version it is, and that its pictures go on. Written by the loop that draws, not by a guard beside it.
    // Every later version has to keep this exactly as it is, because the version before it reads it.
    static class Alive
    {
        const int Size = 32; static System.IO.MemoryMappedFiles.MemoryMappedFile map; static System.IO.MemoryMappedFiles.MemoryMappedViewAccessor view; static long next; static int count;
        internal static string Usb(string own) { return @"Local\FirePanelAlive" + own; } internal const string Wall = @"Local\FirePanelWallAlive";
        internal static void Beat(string name)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp(); if (now < next) return; next = now + System.Diagnostics.Stopwatch.Frequency / 2;
            try { if (view == null) { map = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateOrOpen(name, Size); view = map.CreateViewAccessor(0, Size); var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version; int me; using (var p = System.Diagnostics.Process.GetCurrentProcess()) me = p.Id; view.Write(0, 0); view.Write(8, v.Major); view.Write(12, v.Minor); view.Write(16, v.Build); view.Write(20, v.Revision); view.Write(0, me); } view.Write(4, ++count); } catch (Exception) { }
        }
        internal struct Sign { public int Id, Count; public Version Version; }
        internal static bool Read(string name, out Sign s)
        {
            s = new Sign(); try { using (var m = System.IO.MemoryMappedFiles.MemoryMappedFile.OpenExisting(name)) using (var v = m.CreateViewAccessor(0, Size)) { s.Id = v.ReadInt32(0); s.Count = v.ReadInt32(4); s.Version = new Version(v.ReadInt32(8), v.ReadInt32(12), v.ReadInt32(16), v.ReadInt32(20)); return s.Id != 0; } } catch (Exception) { return false; }
        }
        // Watches one program: true while the wanted version goes on, in one and the same process, with a sign in the last ten seconds.
        internal sealed class Watch
        {
            readonly string name; int id, count = -1; System.Diagnostics.Stopwatch since; public Watch(string name) { this.name = name; }
            public bool Good(Version want) { Sign s; if (!Read(name, out s) || want == null || !s.Version.Equals(want)) { since = null; id = 0; return false; } bool same = s.Id == id; if (!same || s.Count != count) since = System.Diagnostics.Stopwatch.StartNew(); id = s.Id; count = s.Count; return same && since.ElapsedMilliseconds < 10000; }
        }
    }
}