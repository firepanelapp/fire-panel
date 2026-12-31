// Tries every way through the setup with a pretend Windows: no program is started, no task, registry entry or driver is changed. All files are in a folder of its own under TEMP.
//   Trial.exe                 the checks
//   Trial.exe --part first    trouble at every step of a first installation. Also: update, remove, anyway
//   Trial.exe --look FOLDER   pictures of the window in its different states, drawn outside the screen
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

sealed class PretendPc : Pc
{
    public string Folder; public bool admin, plain, connected = true, near; public bool blind; public bool old, cpu = true, declined; public string service = "usbser"; public string[] guids; public int switchFails; public bool broken;
    public readonly Dictionary<string, string> Tasks = new Dictionary<string, string>(); public readonly HashSet<string> Off = new HashSet<string>(); public readonly Dictionary<string, string> Notes = new Dictionary<string, string>(); public readonly List<string> Did = new List<string>();
    public bool Running; public int Switches, Starts, Clashes; public string FailOn, Refuse; string Main { get { return "Fire Panel" + (Setup.Test == "" ? "" : " " + Setup.Test); } }
    public string FetchMode;
    public int Fetches, StartsDriver;
    public bool Locked;
    public override void FetchDriver(Stream output)
    {
        Fetches++;
        if (FetchMode=="offline") throw new IOException("offline");
        if (FetchMode=="timeout") throw new TimeoutException();
        using (var input=new MemoryStream(new byte[]{1,2,3}))
            Pc.CopyDriver(input,output,FetchMode=="oversize" ? 6 : FetchMode=="short" ? 4 : -1,FetchMode=="overflow" ? 2 : 4);
    }
    public bool legacy, sensorMissing, frameMissing;
    public override bool LegacyInstall(string folder) { return legacy; }
    public override bool Admin { get { return admin; } }
    public override bool Plain { get { return plain; } }
    public bool wall; public int walls; public override bool WallOn { get { return wall; } } public override void Start(string exe, string args) { if (args == "--wall") walls++; }
    public bool raised; public override bool RaisedByHand { get { return raised; } } public readonly Dictionary<string,string> SignIn = new Dictionary<string,string>(); public bool sawAgain; public override void AtSignIn(string name, string command) { if (command == null) SignIn.Remove(name); else SignIn[name] = command; if (name == Setup.AgainName && command != null) sawAgain = command.EndsWith("--again"); }
    public override string Programs { get { return Path.Combine(Folder, "Program Files"); } }
    public override bool Pretend { get { return true; } }
    public Version there; public override Version VersionOf(string program) { return there; }
    // The worst case: a minute passes between any two steps, so a startup task that is on has started Fire Panel again.
    void Minute() { if (Tasks.ContainsKey(Main) && !Off.Contains(Main) && !keptOut) Running = true; }
    static string Between(string s, string a, string b) { int i = s.IndexOf(a); if (i < 0) return null; i += a.Length; int j = s.IndexOf(b, i); return j < 0 ? null : s.Substring(i, j - i); }
    public override Tuple<int, string> Run(string exe, string args, int wait)
    {
        Step(); Minute(); string p = Path.GetFileName(exe); if (Refuse != null && args.Contains(Refuse)) return Tuple.Create(1, "ERROR: Access is denied."); if (FailOn != null && (p + " " + args).Contains(FailOn)) throw new IOException("pretend trouble"); Did.Add(p + " " + args);
        if (p.StartsWith("PawnIO_setup-")) {
            StartsDriver++;
            try { using (File.Open(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)) {} }
            catch (IOException) { Locked=true; }
            return Tuple.Create(0,"");
        }
        if ((p == "SensorHelper.exe" && sensorMissing) || (p == "FrameHelper.exe" && frameMissing)) return Tuple.Create(1,"unavailable");
        if (p == "SensorHelper.exe" || p == "FrameHelper.exe" || p == "uninstall.exe") return Tuple.Create(0, ""); if (p == "PortHelper.exe") return Tuple.Create(connected ? 0 : 2, "looked"); if (p == "FirePanelReset.exe" && args == "--check") return Tuple.Create(0, "looked");
        if (p != "schtasks.exe") throw new Exception("The setup wanted to start " + exe); string n = Between(args, "/tn \"", "\"");
        if (args.StartsWith("/query /fo")) return Tuple.Create(0, string.Join("\r\n", Tasks.Keys.Select(k => "\"\\" + k + "\",\"N/A\",\"Ready\"").ToArray()) + "\r\n\"\\Other\",\"N/A\",\"Ready\"");
        if (args.StartsWith("/create")) { Tasks[n] = File.ReadAllText(Between(args, "/xml \"", "\"")); Off.Remove(n); return Tuple.Create(0, ""); }
        if (!Tasks.ContainsKey(n)) return Tuple.Create(1, "ERROR: The system cannot find the file specified.");
        if (args.Contains("/query") && args.Contains("/xml")) return Tuple.Create(0, Off.Contains(n) ? Tasks[n].Replace("<Enabled>true</Enabled>", "<Enabled>false</Enabled>") : Tasks[n]); if (args.Contains("/delete")) { Tasks.Remove(n); Off.Remove(n); }
        if (args.Contains("/disable")) Off.Add(n); if (args.Contains("/enable")) Off.Remove(n); if (args.Contains("/run") && !Off.Contains(n) && n == Main) { Running = true; Starts++; } return Tuple.Create(0, "");
    }
    // The part with admin rights, in this same program.
    public override int Raise(string exe, string args)
    {
        if (declined) throw new Win32Exception(1223); admin = true; try { if (args.Contains("--unadmin")) return Setup.Unmachine(args.Contains("--driver"), args.Contains("--anyway")); Setup.Weak = args.Contains("--plain"); return Setup.Machine(Between(args, "--admin ", " "), args.Contains("--usb"), args.Contains("--driver")); } finally { admin = false; Setup.Weak = false; }
    }
    public override void AskToStop() { Step(); Running = false; Did.Add("stop"); }
    public bool resetting, second; public override bool ResetDone() { Step(); return !resetting; }
    public override bool TaskThere(string name) { Step(); return Tasks.ContainsKey(name); }
    sealed class Held : IDisposable { public Action Let; public void Dispose() { Let(); } }
    bool keptOut; public override IDisposable KeepOut() { keptOut = true; return new Held { Let = () => keptOut = false }; }
    public override IDisposable Alone() { return second ? null : new Held { Let = () => { } }; }
    public bool other, ancient; public int Held1; public override IDisposable First() { if (other || Held1 > 0) return null; Held1++; return new Held { Let = () => Held1-- }; } public override bool TooOld { get { return ancient; } }
    // Every question to Windows counts as a step. At step StopAt it fails: once, or from then on, as when the PC goes off.
    public int Steps, StopAt = -1; public bool Dead; void Step() { Steps++; if (StopAt >= 0 && (Steps == StopAt || Dead && Steps >= StopAt)) throw new IOException("pretend trouble at step " + StopAt); }
    public override bool OldApp { get { return old; } }
    public override bool UsbHere { get { return connected; } }
    public override bool UsbNear { get { return near; } }
    public override string UsbService { get { Step(); if (blind) throw new System.Security.SecurityException("pretend"); return service; } }
    public override object UsbMarks { get { Step(); return guids; } }
    public override bool DriverHere { get { return cpu; } }
    public override void Peek() { Step(); Minute(); }
    public const string Way = "{B0A35F0E-6A3B-4C0F-9D5A-51F1E9A8C3D7}";
    public override int Switch(bool back)
    {
        Step(); Minute(); Switches++; Did.Add(back ? "switch back" : "switch"); if (Running) { Clashes++; return 5; } if (!connected || switchFails > 0) { switchFails--; if (broken) { service = "WINUSB"; guids = null; } return 2; }
        service = back ? "usbser" : "WINUSB"; guids = back ? null : new[] { Way }; return 0;
    }
    public override bool OriginalSerial { get { return service == "usbser" && guids == null; } }
    public override string Mark(string name) { Step(); string v; return Notes.TryGetValue(name, out v) ? v : null; }
    public override void SetMark(string name, string value) { Step(); if (!admin) throw new UnauthorizedAccessException(); if (value == null) Notes.Remove(name); else Notes[name] = value; }
}

static class Trial
{
    static int good, bad; static string root; static int number; const string T = "Fire Panel Rehearsal";
    static void Is(string what, bool ok) { if (ok) good++; else { bad++; Console.WriteLine("FAIL " + what); } }
    static PretendPc New() { Setup.Notes.Clear(); var p = new PretendPc { Folder = Path.Combine(root, "pc" + number++) }; Directory.CreateDirectory(p.Programs); Setup.Os = p; Setup.Test = "Rehearsal"; Setup.To = Path.Combine(p.Folder, "app"); return p; }
    static string Install(PretendPc p, bool usb) { return Setup.Install(usb, false, true, delegate { }); }
    static string Remove(bool settings, bool anyway) { return Setup.Remove(settings, false, anyway, delegate { }); }
    static void Folders()
    {
        var now = typeof(Setup).Assembly.GetName().Version; var p = New(); Install(p, true); string f = Path.Combine(Setup.To, "Fire Panel.exe"); File.WriteAllText(f, "the newer one"); p.SignIn["Fire Panel Setup"] = "kept"; int did = p.Did.Count; p.there = new Version(now.Major, now.Minor, now.Build + 1, 0); string t = Install(p, true);
        Is("an older setup changes nothing: " + t, t.Contains("newer than this setup") && File.ReadAllText(f) == "the newer one" && p.Did.Count == did && p.SignIn["Fire Panel Setup"] == "kept"); p.there = now; t = Install(p, true); Is("the same version repairs: " + t, File.ReadAllText(f) != "the newer one"); p.there = new Version(0, 1, 0, 0); File.WriteAllText(f, "old"); Install(p, true); Is("a newer setup updates", File.ReadAllText(f) != "old");
        Is("the place of the screen is noted", p.Did.Any(d => d == "FirePanelReset.exe --check")); p = New(); p.connected = false; Install(p, true); Is("no screen, no place", !p.Did.Any(d => d.StartsWith("FirePanelReset.exe")));
        try
        {
            p = New(); Setup.Chosen = true; Directory.CreateDirectory(Setup.To); f = Path.Combine(Setup.To, "setup.log"); File.WriteAllText(f, "mine"); t = Install(p, true); Is("a folder with other things is not taken over: " + t, t.Contains("Setup stopped early") && File.ReadAllText(f) == "mine" && Directory.GetFileSystemEntries(Setup.To).Length == 1 && p.Did.Count == 0);
            p = New(); Directory.CreateDirectory(Setup.To); Install(p, true); Is("an empty folder is fine", File.Exists(Path.Combine(Setup.To, "Fire Panel.exe"))); t = Install(p, true); Is("and its own one later: " + t, !t.Contains("Setup stopped early"));
        }
        finally { Setup.Chosen = false; }
    }
    static bool Clean(PretendPc p) { return p.Tasks.Count == 0 && Directory.GetFileSystemEntries(p.Programs).Length == 0; }
    static bool Up(PretendPc p) { return p.Tasks.ContainsKey(T) && !p.Off.Contains(T) && p.Running; }
    static void Used(PretendPc p)
    {
        foreach (string d in new[] { "spare", "freezes", "saved looks" }) Directory.CreateDirectory(Path.Combine(Setup.To, d)); foreach (string f in new[] { "spare\\settings.ini", "spare\\fire.loop", "freezes\\freeze-1.bin", "reset.txt", "reset.txt.ok", "panel.log", "look.ini", "saved looks\\mine.ini" }) File.WriteAllText(Path.Combine(Setup.To, f), "x");
        foreach (string f in new[] { "reset.log", "reset.log.old", "port.log", "port.log.old", "last.txt" }) File.WriteAllText(Path.Combine(p.Programs, T + " Reset", f), "x");
    }

    [STAThread]
    static int Main(string[] a)
    {
        root = Path.Combine(Path.GetTempPath(), "firepanel-trial-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(root);
        try { if (a.Length == 2 && a[0] == "--look") { Look(a[1]); return 0; } if (a.Length == 2 && a[0] == "--part") { if (a[1] == "abroad") Abroad(); else Everywhere(a[1]); } else { All(); Preservation(); DriverCases(); Folders(); } } finally { try { Directory.Delete(root, true); } catch (Exception) { } } Console.WriteLine(good + " passed, " + bad + " failed. Nothing real was started or changed."); return bad == 0 ? 0 : 1;
    }

    static void DriverCases()
    {
        Is("only official HTTPS driver endpoints", Pc.DriverSite(new Uri("https://github.com/namazso/")) &&
            Pc.DriverSite(new Uri("https://release-assets.githubusercontent.com/signed")) &&
            !Pc.DriverSite(new Uri("http://github.com/release")) && !Pc.DriverSite(new Uri("https://github.com.example.org/")) &&
            !Pc.DriverSite(new Uri("https://example.org@github.com/release")) && !Pc.DriverSite(new Uri("https://github.com:8080/release")));
        var pc=New(); Install(pc,true);
        Is("already installed never fetches",pc.Fetches==0 && pc.StartsDriver==0);
        Is("MPL installed without bundled installer",File.Exists(Path.Combine(Setup.To,"Mozilla Public License 2.0.txt")) &&
           FirePanelInventory.Names().All(n=>!n.StartsWith("driver/")));
        Remove(true,false);
        Is("MPL removed",!File.Exists(Path.Combine(Setup.To,"Mozilla Public License 2.0.txt")));
        pc=New(); pc.cpu=false; Setup.Install(true,false,false,delegate{});
        Is("no opt-in never fetches",pc.Fetches==0 && pc.StartsDriver==0);
        foreach (string mode in new[]{"offline","hash","overflow","oversize","short","timeout"}) {
            pc=New(); pc.cpu=false; pc.FetchMode=mode;
            string status=Install(pc,true);
            Is(mode+" skips only optional driver",pc.Fetches==1 && pc.StartsDriver==0 && Up(pc) &&
                status.Contains("could not be loaded") && status.Contains("Run setup again") &&
                Directory.GetFiles(Path.Combine(pc.Programs,T+" Sensors"),"PawnIO_setup-*.exe").Length==0);
        }
        pc=New(); pc.admin=true;
        string file=Path.Combine(pc.Folder,"PawnIO_setup-trial.exe");
        File.WriteAllText(file,"abc",new System.Text.UTF8Encoding(false));
        Is("wrong digest never starts",Setup.VerifiedDriver(file,Setup.DriverSum)==11 && pc.StartsDriver==0);
        Is("verified file stays read locked through simulated start",
            Setup.VerifiedDriver(file,"BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")==0 &&
            pc.StartsDriver==1 && pc.Locked);
        pc.admin=false;
        Is("unprivileged launch refused",Setup.VerifiedDriver(file,Setup.DriverSum)==11 && pc.StartsDriver==1);
    }

    static void Preservation()
    {
        foreach (bool clear in new[]{false,true}) {
            var pc = New(); Install(pc,true);
            string home = Setup.To;
            string[] programs={"Fire Panel.exe","Fire Panel Remote.exe","PanelApp.exe"};
            string[] keep={"updates\\mine\\offer.txt","updates\\back\\personal.txt","updates\\0.21.0\\personal.txt","updates\\0.21.0\\mine\\offer.txt","Fire Panel.exe.notes.old","Fire Panel.exe.12345.old","Fire Panel.exe.previous.notes.old","Fire Panel.exe.1.old.txt","updates\\1.2\\PanelApp.exe"};
            string[] remove=programs.SelectMany(n=>new[]{n+".previous",n+".new",n+".639342310919558032.old",n+".previous.639342310919558032.old","updates\\0.21.0\\"+n}).Concat(new[]{"updates\\0.21.0\\offer.txt","offer.ini","count.ini","update.ini","update.pending","updates\\back\\PanelApp.exe","updates\\back\\Fire Panel.exe","updates\\0.21.1.4\\offer.txt"}).ToArray();
            foreach (string file in keep.Concat(remove).Concat(new[]{"updates.ini"})) {
                string dest=Path.Combine(home,file);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.WriteAllText(dest,"saved");
            }
            Is("update cache cleanup completes",Remove(clear,false)=="");
            Is("only exact update names removed",remove.All(n=>!File.Exists(Path.Combine(home,n))) && !Directory.Exists(Path.Combine(home,"updates","0.21.1.4")));
            Is("unknown update files survive",keep.All(n=>File.ReadAllText(Path.Combine(home,n))=="saved"));
            Is("update preference respects setting choice", File.Exists(Path.Combine(home,"updates.ini"))==!clear);
        }
        foreach (string mode in new[]{"no driver","no screen","frame probe"}) {
            var pc=New(); Install(pc,true);
            string main=Path.Combine(Setup.To,"Fire Panel.exe");
            string sensor=Path.Combine(pc.Programs,T+" Sensors","SensorHelper.exe");
            string frame=Path.Combine(pc.Programs,T+" Frames","FrameHelper.exe");
            foreach (string n in new[]{main,sensor,frame}) File.WriteAllText(n,"previous version");
            pc.cpu = mode!="no driver"; pc.sensorMissing = !pc.cpu;
            pc.connected = mode!="no screen"; pc.frameMissing = mode=="frame probe";
            string message = Setup.Install(true,false,pc.cpu,delegate{});
            Is("capability warning keeps updated files: "+mode,
                !message.Contains("restored") && new[]{main,sensor,frame}.All(n=>File.ReadAllText(n)=="x") &&
                (mode=="no driver" || message.Contains(mode=="no screen" ? "USB screen" : "frame rate")));
        }
        var missing = New(); Install(missing,true);
        string previousPath = Setup.To;
        if (Path.GetDirectoryName(previousPath)!=missing.Folder || Path.GetDirectoryName(missing.Folder)!=root)
            throw new IOException("Unexpected test folder");
        Directory.Move(previousPath,Path.Combine(missing.Folder,"moved"));
        Is("missing app still removes owned tasks and helpers",Remove(false,false)=="" && Clean(missing) && missing.OriginalSerial);
        string[] manifest = FirePanelInventory.Names();
        FirePanelInventory.Require(manifest);
        manifest[Array.IndexOf(manifest,"app/Flame credits.md")] = "app/extra.txt";
        bool refused = false;
        try { FirePanelInventory.Require(manifest); } catch (InvalidOperationException) { refused = true; }
        Is("same-count notice substitution is rejected",refused);
        var p = New(); Install(p,true);
        foreach (string folder in new[]{"updates","reports"}) {
            var path = Directory.CreateDirectory(Path.Combine(Setup.To,folder,"notes"));
            File.WriteAllText(Path.Combine(path.FullName,"mine.txt"),"mine");
        }
        Remove(true,false);
        Is("untracked files survive cleanup",new[]{"updates","reports"}.All(n => File.ReadAllText(Path.Combine(Setup.To,n,"notes","mine.txt"))=="mine"));
        p = New(); Install(p,true);
        string sensors = Path.Combine(p.Programs,T+" Sensors","SensorHelper.exe");
        string app = Path.Combine(Setup.To,"Fire Panel.exe");
        string old = p.Tasks[T+" Sensors"];
        p.Tasks[T+" Sensors"] = old.Replace("--serve","--different");
        File.WriteAllText(sensors,"other");
        Is("unowned action blocks replacement and removal",Install(p,true)!="" && Remove(true,false)!="" && File.ReadAllText(sensors)=="other" && p.Tasks.Count==5);
        p.Tasks[T+" Sensors"] = old;
        string owner = Path.Combine(p.Programs,T+" Sensors","FirePanel.owner");
        string identity = File.ReadAllText(owner);
        File.WriteAllText(owner,"another account");
        Is("another account keeps its helpers",Install(p,true)!="" && Remove(true,false)!="" && File.ReadAllText(sensors)=="other");
        File.WriteAllText(owner,identity);
        File.Delete(owner); File.Delete(Path.Combine(Setup.To,"FirePanel.owner")); p.legacy=true;
        Is("legacy registered app and matching tasks migrate",Install(p,true)=="" && File.Exists(owner));
        File.WriteAllText(app,"old app"); File.WriteAllText(sensors,"old sensor");
        p.declined=true;
        Is("permission refused restores app",Install(p,true)!="" && File.ReadAllText(app)=="old app");
        p.declined=false; p.FailOn="FrameHelper.exe --probe";
        Is("failed helper update restores both sets",Install(p,true)!="" && File.ReadAllText(app)=="old app" && File.ReadAllText(sensors)=="old sensor");
        p.FailOn=null;
        string journal = Directory.CreateDirectory(Path.Combine(Setup.To,".FirePanel-rollback")).FullName;
        File.WriteAllText(Path.Combine(journal,"owned"),"Fire Panel");
        File.WriteAllText(Path.Combine(journal,"pending"),"1");
        File.WriteAllText(Path.Combine(journal,"Fire Panel.exe"),"last working");
        File.WriteAllText(app,"interrupted");
        p.declined=true;
        Is("interrupted update recovers the saved version before retry", Install(p,true)!="" && File.ReadAllText(app)=="last working" && !Directory.Exists(journal));
        p.declined=false;
        string task = p.Tasks[T];
        var doc = new System.Xml.XmlDocument(); doc.LoadXml(task);
        foreach (System.Xml.XmlNode node in doc.GetElementsByTagName("UserId")) node.InnerText="S-1-5-19";
        p.Tasks[T]=doc.OuterXml;
        Is("another task principal is left alone",Install(p,true)!="" && Remove(false,false)!="" && p.Tasks[T]==doc.OuterXml && File.ReadAllText(app)=="last working");
        p.Tasks[T]=task;
        string report = Path.Combine(p.Folder,"report.txt");
        File.WriteAllText(report,"annotated");
        string first = Setup.Report(report), second = Setup.Report(report);
        Is("report collision keeps all copies",first!=second && File.ReadAllText(report)=="annotated" && File.Exists(first) && File.Exists(second));
        File.WriteAllText(Path.Combine(p.Programs,T+" Sensors","driver.txt"),"old install");
        string place = Path.Combine(Setup.To,"place.ini");
        using (var busy = File.Open(place,FileMode.Create,FileAccess.ReadWrite,FileShare.None)) {
            string result = Setup.Remove(true,true,false,delegate{});
            Is("shared driver never uninstalled from stale marker",!p.Did.Any(d=>d.StartsWith("uninstall.exe")));
            Is("locked settings reported with retry",result.Contains("retry") && File.Exists(Path.Combine(Setup.To,"Fire Panel Setup.exe")));
        }
        Is("retry cleans up",Remove(true,false)=="" && !File.Exists(place));
        p=New(); Directory.CreateDirectory(Setup.To);
        string unknown=Path.Combine(Setup.To,"settings.ini");
        File.WriteAllText(unknown,"unrelated");
        Is("unrecognized uninstall root is left alone",Remove(true,false)!="" && File.ReadAllText(unknown)=="unrelated");
        p=New(); Install(p,true);
        File.Delete(Path.Combine(Setup.To,"FirePanel.owner"));
        File.Delete(Path.Combine(p.Programs,T+" Sensors","FirePanel.owner"));
        p.legacy=true; p.Tasks.Remove(T+" Port"); p.Notes.Remove("SetupPort");
        File.Delete(Path.Combine(p.Programs,T+" Reset","PortHelper.exe"));
        File.WriteAllText(Path.Combine(Setup.To,"settings.ini"),"legacy");
        Is("older registration without optional port helper can update",Install(p,true)=="" && Up(p) && File.ReadAllText(Path.Combine(Setup.To,"settings.ini"))=="legacy");
    }

    static void All()
    {
        // a first installation
        var p = New(); string t = Install(p, true); Is("first installation says nothing went wrong: " + t, t == ""); Is("the screen has WinUSB", p.service == "WINUSB" && p.Switches == 1); Is("both notes are there", p.Notes.Count == 2); Is("five tasks", p.Tasks.Count == 5 && p.Off.Count == 0); Is("Fire Panel runs", Up(p));
        Is("the driver's own words are in the log", File.ReadAllText(Path.Combine(Setup.To, "setup.log")).Contains("driver switch ended with 0")); Used(p); string report = File.ReadAllText(Setup.Report(Path.Combine(p.Folder, "r.txt"))); Is("the report shows the quick repairs", report.Contains("quick repairs") && report.Contains("driver WINUSB") && report.Contains("the part with admin rights"));
        { string place = Path.Combine(Setup.To, "place.ini"), log = Path.Combine(Setup.To, "panel.log"), kept = File.Exists(log) ? File.ReadAllText(log) : null; File.WriteAllText(place, "47.12,-121.34|Smallville, Kansas"); File.WriteAllText(log, "C:\\Users\\" + Environment.UserName + "\\x mail a.b@example.org, smallville@lake.example at 192.168.1.20 and 2001:db8:0:1::5 and ::1234:5678 and 2001:db8:aa:bb:cc:dd:ee:ff card 00-1A-2B-3C-4D-5E in Smallville at 47.1234, -121.3456 took 12:14:08 S-1-5-21-111-222-333-1001 end"); report = File.ReadAllText(Setup.Report(Path.Combine(p.Folder, "s.txt"))); File.Delete(place); if (kept == null) File.Delete(log); else File.WriteAllText(log, kept);
          Is("the report leaves out names, places and addresses", report.Contains("12:14:08") && !new[] { Environment.UserName, "example.org", "lake.example", "192.168.1.20", "2001:db8", "1234:5678", "ee:ff", "aa:bb", "00-1A-2B", "Smallville", "47.1234", "121.3456", "111-222-333" }.Any(x => report.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)); }
        // the same again is an update
        t = Install(p, true); Is("an update works: " + t, t == "" && p.Switches == 1 && Up(p) && p.Tasks.Count == 5);
        // removal
        t = Remove(false, false); Is("removal says nothing is left: " + t, t == ""); Is("the original driver is back", p.OriginalSerial && p.Notes.Count == 0); Is("nothing left in Program Files or the tasks", Clean(p)); Is("settings, own looks stay", File.Exists(Path.Combine(Setup.To, "settings.ini")) && File.Exists(Path.Combine(Setup.To, "look.ini")) && File.Exists(Path.Combine(Setup.To, "saved looks\\mine.ini")));
        Is("no spare flames and no freeze records left", !Directory.Exists(Path.Combine(Setup.To, "spare")) && !Directory.Exists(Path.Combine(Setup.To, "freezes")) && !File.Exists(Path.Combine(Setup.To, "reset.txt.ok")));
        // removal with the settings, no own files
        p = New(); Install(p, true); Used(p); Directory.Delete(Path.Combine(Setup.To, "saved looks"), true); t = Remove(true, false); Is("everything is gone: " + t, t == "" && !Directory.Exists(Setup.To));

        // an update of a version that still used the serial driver: the startup task keeps bringing Fire Panel back
        p = New(); Install(p, true); p.service = "usbser"; p.guids = null; p.Notes.Clear(); foreach (var f in new[] { "PortHelper.exe" }) File.Delete(Path.Combine(p.Programs, T + " Reset", f)); p.Tasks.Remove(T + " Port"); p.Running = true; p.Switches = 0; t = Install(p, true); Is("update from the serial driver: " + t, t == "" && p.service == "WINUSB" && p.Switches == 1 && Up(p));
        // the switch fails
        p = New(); p.switchFails = 1; t = Install(p, true); Is("a failed switch is told: " + t, t.Contains("USB screen could not be set up")); Is("nothing is noted as changed", p.Notes.Count == 0 && p.OriginalSerial && !p.Tasks.ContainsKey(T));
        p.switchFails = 0; t = Install(p, true); Is("the next try works", t == "" && Up(p));
        // the switch fails on an update: what ran before goes on
        p = New(); Install(p, true); p.service = "usbser"; p.guids = null; p.Notes.Remove("ChangedFromSerial"); p.switchFails = 1; p.Running = false; t = Install(p, true); Is("Fire Panel goes on after a failed update: " + t, t != "" && Up(p));
        // the switch ends halfway
        p = New(); p.switchFails = 1; p.broken = true; t = Install(p, true); Is("a half switch stays noted", t != "" && p.Notes.ContainsKey("ChangedFromSerial")); p.broken = false; t = Install(p, true); Is("the next installation finishes it: " + t, t == "" && p.service == "WINUSB" && p.guids != null);
        p = New(); p.switchFails = 1; p.broken = true; Install(p, true); p.broken = false; t = Remove(false, false); Is("a removal undoes a half switch: " + t, t == "" && p.OriginalSerial && Clean(p) && p.Notes.Count == 0);
        // without the USB screen
        p = New(); p.connected = false; t = Install(p, false); Is("window only: " + t, t == "" && p.Switches == 0 && p.Notes.Count == 0 && !p.Tasks.ContainsKey(T)); t = Remove(false, false); Is("window only, removed: " + t, t == "" && Clean(p));
        p = New(); Install(p, true); p.Running = false; t = Install(p, false); Is("an update without the tick leaves the running screen alone", t == "" && Up(p) && p.Switches == 1);
        // WinUSB was there before
        p = New(); p.service = "WINUSB"; p.guids = new[] { PretendPc.Way }; t = Install(p, true); Is("a WinUSB that was there is used", t == "" && p.Switches == 0 && !p.Notes.ContainsKey("ChangedFromSerial")); t = Remove(false, false); Is("and stays", t == "" && p.service == "WINUSB" && p.Switches == 0 && Clean(p));
        // a driver from somebody else
        p = New(); p.service = "libusbK"; p.guids = new[] { "{11111111-1111-1111-1111-111111111111}" }; t = Install(p, true); Is("another driver is not touched", t != "" && p.Switches == 0 && p.service == "libusbK" && p.Notes.Count == 0);
        p = New(); Install(p, true); p.service = "libusbK"; p.guids = new[] { "{11111111-1111-1111-1111-111111111111}" }; t = Remove(false, false); Is("a driver chosen later is not touched: " + t, t == "" && p.service == "libusbK" && p.Switches == 1 && Clean(p) && p.Notes.Count == 0);

        // the screen is gone for good
        p = New(); Install(p, true); Used(p); p.connected = false; Is("asked before Windows is", SetupForm.Before(true, false, false, false).Contains("not connected") && SetupForm.Before(true, true, false, false) == null); int files = Directory.GetFiles(p.Programs, "*", SearchOption.AllDirectories).Length;
        t = Remove(false, false); Is("held up once", Setup.Again && t.Contains("was not removed yet")); Is("and really nothing was removed", p.Tasks.Count == 5 && Up(p) && Directory.GetFiles(p.Programs, "*", SearchOption.AllDirectories).Length >= files && File.Exists(Path.Combine(Setup.To, "Fire Panel.exe")));
        t = Remove(false, true); Is("then everything else goes: " + t, !Setup.Again && t.StartsWith("Fire Panel is gone.") && t.Contains("WinUSB") && Clean(p) && !File.Exists(Path.Combine(Setup.To, "Fire Panel.exe"))); Is("the note stays for later", p.Notes.Count == 1 && p.Notes.ContainsKey("ChangedFromSerial"));
        p.connected = true; Install(p, true); t = Remove(false, false); Is("later the driver goes back after all: " + t, t == "" && p.OriginalSerial && Clean(p) && p.Notes.Count == 0);
        // it was plugged in after the question
        p = New(); Install(p, true); t = Remove(false, true); Is("anyway still gives the driver back when it can", t == "" && p.OriginalSerial && Clean(p));
        // the switch back fails, the program of the screen is open
        p = New(); Install(p, true); p.switchFails = 1; t = Remove(false, false); Is("a failed switch back stops before anything is gone", Setup.Again && p.Tasks.Count == 5 && Up(p)); t = Remove(false, false); Is("the next try works", t == "" && Clean(p) && p.OriginalSerial);
        p = New(); Install(p, true); p.old = true; Is("the open program is named", SetupForm.Before(true, false, false, false).Contains("Close the program")); t = Remove(false, true); Is("it cannot hold up the removal for good", t.StartsWith("Fire Panel is gone.") && Clean(p));

        // no permission
        p = New(); p.declined = true; t = Install(p, true); Is("no permission, installation: " + t, t.Contains("permission") && p.Tasks.Count == 0 && p.Switches == 0); p.declined = false; Install(p, true); p.declined = true; p.Running = true; int did = p.Did.Count; t = Remove(false, false); Is("no permission, removal: nothing happened", t.Contains("nothing was removed") && Up(p) && p.Did.Count == did && File.Exists(Path.Combine(Setup.To, "Fire Panel.exe")));
        // something unexpected in between
        p = New(); Install(p, true); p.FailOn = "/delete"; t = Remove(false, false); Is("trouble in the middle is told: " + t, t.Contains("stopped early") && File.Exists(Path.Combine(Setup.To, "Fire Panel.exe"))); p.FailOn = null; t = Remove(false, false); Is("and the next try finishes: " + t, t == "" && Clean(p) && p.OriginalSerial);
        p = New(); Install(p, true); p.Running = false; p.FailOn = "Rehearsal Reset\" /xml"; t = Install(p, true); Is("trouble in an update: Fire Panel goes on: " + t, t.Contains("stopped early") && Up(p)); p.FailOn = null;
        // files and tasks of somebody else
        p = New(); Install(p, true); File.WriteAllText(Path.Combine(p.Programs, T + " Reset", "own notes.txt"), "x"); t = Remove(false, false); Is("a strange file stays, the removal finishes: " + t, t.Contains("small leftovers") && p.Tasks.Count == 0 && File.Exists(Path.Combine(p.Programs, T + " Reset", "own notes.txt")) && !File.Exists(Path.Combine(Setup.To, "Fire Panel.exe")));
        p = New(); Install(p, true); p.Tasks[T + " Port"] = p.Tasks[T + " Port"].Replace("--wait", "--other"); t = Remove(false, false); Is("a changed task stays with its program, the removal finishes: " + t, p.Tasks.Count == 1 && p.Tasks.ContainsKey(T + " Port") && p.OriginalSerial && File.Exists(Path.Combine(p.Programs, T + " Reset", "PortHelper.exe")) && !p.Did.Skip(p.Did.LastIndexOf("switch back") - 6).Any(d => d.StartsWith("schtasks.exe /end") && d.Contains("Port")));
        p = New(); Directory.CreateDirectory(Path.Combine(p.Programs, T + " Reset")); File.WriteAllText(Path.Combine(p.Programs, T + " Reset", "PortHelper.exe"), "mine"); t = Install(p, true); Is("a helper of somebody else is not replaced: " + t, t.Contains("quick repair") && File.ReadAllText(Path.Combine(p.Programs, T + " Reset", "PortHelper.exe")) == "mine" && !p.Tasks.ContainsKey(T + " Port") && Up(p));
        // a startup task the user switched off stays off
        p = New(); Install(p, true); p.Off.Add(T); p.Running = false; p.connected = false; Remove(false, false); Is("a task that was off stays off", p.Off.Contains(T) && !p.Running && p.Tasks.Count == 5);
        // the PC went off in the middle: the next run puts the startup task back
        p = New(); Install(p, true); p.Off.Add(T); p.Running = false; p.Notes["StartPaused"] = "1"; t = Install(p, false); Is("a cut off run is made good", t == "" && Up(p) && !p.Notes.ContainsKey("StartPaused"));
        Is("no pause note is left behind", Remove(false, false) == "" && p.Notes.Count == 0);
        // Windows does not say which driver there is: nothing is done on a guess
        p = New(); p.blind = true; t = Install(p, true); Is("no guess about the driver", t != "" && p.Switches == 0 && p.Notes.Count == 0); p.blind = false; Install(p, true); p.blind = true; Remove(false, false); Is("nor in a removal", Setup.Again && p.Switches == 1 && Up(p) && p.Notes.ContainsKey("ChangedFromSerial"));
        // Windows says no: nothing is touched, Fire Panel goes on
        foreach (string no in new[] { "/disable", "/query" }) { p = New(); Install(p, true); p.Running = false; int before = p.Switches; p.Refuse = no; t = Remove(false, false); Is("refused " + no + ": " + t, t.Contains("stopped early") && p.Switches == before && p.Tasks.Count == 5 && !p.Off.Contains(T)); p.Refuse = null; t = Remove(false, false); Is("then it works", t == "" && Clean(p)); }
        p = New(); p.Refuse = "/run"; t = Install(p, true); Is("a start that did not work is told: " + t, t.Contains("within a minute") && p.Tasks.Count == 5); p.Refuse = "Port\" /xml"; Is("an unclear helper stays", Remove(false, false).Contains("small leftovers") && p.Tasks.ContainsKey(T + " Port") && File.Exists(Path.Combine(p.Programs, T + " Reset", "PortHelper.exe")));
        p = New(); Install(p, true); p.resetting = true; t = Remove(false, false); Is("a reset is never cut short: " + t, t.Contains("stopped early") && p.Switches == 1 && Up(p));
        p = New(); Install(p, true); p.second = true; Is("two setups at once: " + Install(p, true), Install(p, true).Contains("still at work") && Remove(false, false).Contains("still at work") && p.Tasks.Count == 5 && !p.Off.Contains(T) && p.Switches == 1);
        // the way back fails halfway: Fire Panel gets its driver back and goes on
        p = New(); Install(p, true); p.switchFails = 1; p.broken = true; t = Remove(false, false); Is("Fire Panel works on after a failed way back", Setup.Again && p.service == "WINUSB" && p.guids != null && Up(p));
        // an account without admin rights
        p = New(); p.plain = true; t = Install(p, true); Is("told about the account: " + t, t.Contains("no admin rights")); Is("only what works there is set up", p.Tasks.Count == 1 && p.Tasks.ContainsKey(T) && p.Fetches == 0 && !p.Did.Any(x => x.Contains("--probe")) && p.service == "WINUSB" && File.Exists(Path.Combine(Setup.To, Setup.NoTemp))); t = Remove(false, false); Is("and all of it goes again: " + t, t == "" && Clean(p) && p.OriginalSerial);
            p = New(); p.declined = true; p.connected = false; Install(p, false); Is("without permission a removal needs none either", File.Exists(Path.Combine(Setup.To, "Fire Panel.exe")) && Remove(false, false) == "" && !File.Exists(Path.Combine(Setup.To, "Fire Panel.exe")));
            p = New(); p.connected = false; Install(p, false); p.declined = true; Is("with parts for the whole PC it does", Remove(false, false).Contains("nothing was removed") && File.Exists(Path.Combine(Setup.To, "Fire Panel.exe")));
        // found in the review of 29 December 2026
        p = New(); p.other = true; Is("another setup already copies files: " + Install(p, true), Install(p, true).Contains("still at work") && p.Did.Count == 0 && !Directory.Exists(Setup.To)); p.other = false; Install(p, true); p.other = true; did = p.Did.Count; Is("nor is anything removed under it", Remove(false, false).Contains("still at work") && p.Did.Count == did && p.Tasks.Count == 5 && !Setup.Again); p.other = false; Is("the turn is given back every time", p.Held1 == 0 && Remove(false, false) == "" && p.Held1 == 0);
        p = New(); Install(p, true); p.declined = true; t = Install(p, true); Is("an update without the permission says what is true: " + t, t.Contains("goes on as before") && !t.Contains("cannot start by itself") && p.Tasks.Count == 5 && !p.Off.Contains(T) && p.service == "WINUSB");
        p = New(); Install(p, true); Setup.Again = false; p.connected = false; Is("Remove anyway, still unplugged", SetupForm.Force(true) && !SetupForm.Force(false)); p.connected = true; Is("plugged in again: the full removal", !SetupForm.Force(true)); p.old = true; Is("the other program is open", SetupForm.Force(true)); p.old = false; p.switchFails = 1; Remove(false, false); Is("the way back failed before: anyway means anyway", Setup.Again && SetupForm.Force(true)); Remove(false, true); Setup.Again = false;
        Is("the right driver, in every language", FirePanelDriver.Fits("WINUSB", @"USB\MS_COMP_WINUSB", "Microsoft") && !FirePanelDriver.Fits("ADB", @"USB\Class_ff&SubClass_42&Prot_01", "Microsoft") && !FirePanelDriver.Fits("BILLBOARD", @"USB\Class_11&SubClass_00&Prot_00", "Microsoft") && !FirePanelDriver.Fits("WINUSB", @"USB\MS_COMP_WINUSB", "Somebody") && !FirePanelDriver.Fits(null, null, null));
        Is("a folder on a command line", Setup.Quoted(@"D:\") == "\"D:\\\\\"" && Setup.Quoted(@"C:\a b") == "\"C:\\a b\"");
        p = New(); p.ancient = true; Is("Windows too old is told first", SetupForm.Before(false, false, true, false).Contains("Windows 10")); Is("but it can still be removed", SetupForm.Before(true, false, false, false) == null);
        p = New(); p.raised = true; Is("started as administrator: asked to open it normally", SetupForm.Before(false, false, true, false).Contains("double-click") && SetupForm.Before(false, false, false, true) != null); Is("a removal goes on", SetupForm.Before(true, false, false, false) == null);
        p = New(); Install(p, true); p.wall = true; p.switchFails = 1; Remove(false, false); Is("a monitor shows it again after a removal that could not begin", Setup.Again && p.walls == 1); Remove(false, true); Is("but not after a full one", p.walls == 1); Setup.Again = false;
            p = New(); Install(p, true); Is("a setup that is cut off would open again at the next sign-in", p.sawAgain); Is("and not after a good end", p.SignIn.Count == 0); Is("nothing is shown on a monitor that was not before", p.walls == 0); p.wall = true; Install(p, true); Is("what was shown on a monitor before is shown again", p.walls == 1);
        { string folder = Path.Combine(p.Folder, "clean & up"), exe = Path.Combine(folder, "Fire Panel Setup.exe"), own = Path.Combine(folder, "FirePanel.owner"); Directory.CreateDirectory(folder); File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe); File.WriteAllText(own, "x"); Func<string, System.Diagnostics.Process> go = x => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), x) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() });
          using (var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 5 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })) using (var c = go(Setup.Cleaner(exe, own, folder))) { System.Threading.Thread.Sleep(2500); Is("a setup that still runs keeps the note of its owner", File.Exists(exe) && File.Exists(own)); run.WaitForExit(10000); c.WaitForExit(15000); Is("and is gone after it ended, with its folder", !Directory.Exists(folder)); }
          Directory.CreateDirectory(folder); File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe); using (var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 3 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })) { string away = Setup.Aside(exe, Path.GetTempPath()); Is("a setup that runs is moved out of the way at once", away != null && !File.Exists(exe) && File.Exists(away)); if (away != null) { File.WriteAllText(own, "new"); File.WriteAllText(Path.Combine(folder, "Fire Panel.exe"), "new"); using (var c = go(Setup.Cleaner(away, null, folder))) c.WaitForExit(15000); Is("and a new installation keeps everything while the old setup is cleaned up", !File.Exists(away) && File.Exists(own) && File.Exists(Path.Combine(folder, "Fire Panel.exe"))); } run.WaitForExit(10000); } Directory.Delete(folder, true);
            Directory.CreateDirectory(folder); File.WriteAllText(exe, "x"); File.WriteAllText(own, "x"); File.WriteAllText(Path.Combine(folder, "Fire Panel.exe"), "new"); using (var c = go(Setup.Cleaner(exe, own, folder))) c.WaitForExit(15000); Is("the owner of a new installation is never taken away", !File.Exists(exe) && File.Exists(own)); Directory.Delete(folder, true);
            Directory.CreateDirectory(folder); File.WriteAllText(exe, "x"); File.WriteAllText(own, "x"); File.WriteAllText(Path.Combine(folder, "mine.txt"), "mine"); using (var c = go(Setup.Cleaner(exe, null, folder))) c.WaitForExit(15000); Is("kept settings keep their owner, and strange files stay", !File.Exists(exe) && File.Exists(own) && File.Exists(Path.Combine(folder, "mine.txt"))); Directory.Delete(folder, true); }
        { string held = Path.Combine(p.Programs, T + " Frames", "FrameHelper.exe"); using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read)) Remove(false, false); Is("a helper that is held can be left over", File.Exists(held)); Is("and does not stand in the way of a new installation: ", Install(p, true) == ""); }
        File.WriteAllText(Path.Combine(Setup.To, "update.pending"), "9.9.9.0"); p.SignIn[Setup.UpdateName] = "x"; Install(p, true); { string j = Path.Combine(Setup.To, ".FirePanel-rollback"), own = Path.Combine(Setup.To, "Fire Panel Setup.exe"); Directory.CreateDirectory(j); File.WriteAllText(Path.Combine(j, "owned"), "Fire Panel"); File.WriteAllText(Path.Combine(j, "pending"), "1"); foreach (string x in new[] { "Fire Panel.exe", "Fire Panel Setup.exe" }) File.WriteAllText(Path.Combine(j, x), "old"); Setup.Pose = own; string before = File.ReadAllText(own), said = ""; try { said = Setup.Install(true, false, true, delegate { }); } catch (Exception e) { said = "ERROR " + e.Message; } finally { Setup.Pose = null; } Is("a setup that was cut off is finished by the installed copy of it: " + said, !said.StartsWith("ERROR") && !Directory.Exists(j) && File.ReadAllText(own) == before && File.ReadAllText(Path.Combine(Setup.To, "Fire Panel.exe")) == "x"); }
        Is("a complete setup settles an update that was cut off", !File.Exists(Path.Combine(Setup.To, "update.pending")) && p.SignIn.Count == 0);
        // removed after a setup that was cut off: its copies of the old files, its entry for the next sign-in and the older log go too
        foreach (bool all in new[] { true, false }) foreach (bool half in new[] { true, false }) {
            p = New(); Install(p, true); string way = (all ? "settings too" : "settings kept") + (half ? ", cut off" : ", nearly done") + ": ";
            Action<string, string[]> cut = (folder, copies) => { string j = Path.Combine(folder, ".FirePanel-rollback"); Directory.CreateDirectory(j); File.WriteAllText(Path.Combine(j, "owned"), "Fire Panel"); if (half) File.WriteAllText(Path.Combine(j, "pending"), "1"); foreach (string x in copies) File.WriteAllText(Path.Combine(j, x), "old"); };
            cut(Setup.To, new[] { "Fire Panel.exe", "Fire Panel Setup.exe", "PanelApp.exe.absent" }); cut(Path.Combine(p.Programs, T + " Sensors"), new[] { "SensorHelper.exe" }); cut(Path.Combine(p.Programs, T + " Frames"), new[] { "FrameHelper.exe" }); cut(Path.Combine(p.Programs, T + " Reset"), new[] { "FirePanelReset.exe", "PortHelper.exe" });
            p.SignIn[Setup.AgainName] = "x"; File.WriteAllText(Path.Combine(Setup.To, "panel.log.old"), "x"); string own = Path.Combine(Setup.To, "settings.ini"); if (!File.Exists(own)) File.WriteAllText(own, "mine"); t = Remove(all, false);
            Is(way + "removal finishes " + t, t == "" && p.SignIn.Count == 0); Is(way + "nothing of the cut off setup stays in Program Files", Clean(p));
            Is(way + "nor in its own folder", all ? !Directory.Exists(Setup.To) : !Directory.Exists(Path.Combine(Setup.To, ".FirePanel-rollback")) && File.Exists(own)); }
        p = New(); Install(p, true); { string j = Path.Combine(Setup.To, ".FirePanel-rollback"); Directory.CreateDirectory(j); File.WriteAllText(Path.Combine(j, "photo.txt"), "mine"); t = Remove(false, false); Is("a folder of that name that is not ours stays: " + t, t == "" && File.ReadAllText(Path.Combine(j, "photo.txt")) == "mine"); }
        // before the installation
        p = New(); Is("one place at least", SetupForm.Before(false, false, false, false) != null); Is("free to go", SetupForm.Before(false, false, true, false) == null && SetupForm.Before(false, false, false, true) == null); p.old = true; Is("the other program first", SetupForm.Before(false, false, true, false) != null && SetupForm.Before(false, false, false, true) == null); p.service = "WINUSB"; Is("not with WinUSB", SetupForm.Before(false, false, true, false) == null); p.connected = false; Is("plug it in", SetupForm.Before(false, false, true, true) != null);
    }

    // The same setup on PCs of other countries, and for users with unusual names. Until 0.19.4 Windows refused the startup task in Finland, and in Thailand it would have started in the year 2569.
    static void Abroad()
    {
        var home = System.Threading.Thread.CurrentThread.CurrentCulture; string[] folders = { "app", "J\u00F6rg \u7528\u6237 & Co 100% o'k", "\u0130\u0131 (x86) [a]" };
        try
        {
            foreach (string c in new[] { "en-US", "da-DK", "fi-FI", "id-ID", "th-TH", "ar-SA", "fa-IR", "tr-TR", "de-DE", "ja-JP" }) foreach (string f in folders)
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(c); var p = New(); Setup.To = Path.Combine(p.Folder, f); string at = c + ", folder " + Array.IndexOf(folders, f) + ": ", t = Install(p, true), why = "";
                foreach (var k in p.Tasks) try
                {
                    var x = new System.Xml.XmlDocument(); x.LoadXml(k.Value); var n = new System.Xml.XmlNamespaceManager(x.NameTable); n.AddNamespace("t", "http://schemas.microsoft.com/windows/2004/02/mit/task"); if (!File.Exists(x.SelectSingleNode("//t:Command", n).InnerText)) why += " " + k.Key + " starts a program that is not there";
                    var b = x.SelectSingleNode("//t:StartBoundary", n); if (b == null) { if (k.Key == T) why += " no start time"; continue; } DateTime when; if (!DateTime.TryParseExact(b.InnerText, "yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out when) || Math.Abs((when - DateTime.Now).TotalMinutes) > 3) why += " starts at " + b.InnerText;
                } catch (Exception e) { why += " " + k.Key + ": " + e.Message; }
                Is(at + "installed" + why + " " + t, t == "" && why == "" && Up(p) && p.Tasks.Count == 5); t = Install(p, true); Is(at + "updated " + t, t == "" && Up(p) && p.Switches == 1); t = Remove(false, false); Is(at + "removed " + t, t == "" && Clean(p) && p.OriginalSerial);
            }
        }
        finally { System.Threading.Thread.CurrentThread.CurrentCulture = home; }
    }

    // Trouble at every single step, once and for good (as when the PC goes off). Afterwards the same is done again, and all has to be well. Fire Panel must never run while its driver is switched.
    static void Everywhere(string part)
    {
        int ways = 0; var wrong = new List<string>();
        foreach (string what in new[] { part }) foreach (bool dead in new[] { false, true }) for (int n = 1; n < 400; n++)
        {
            var p = New(); if (what != "first") Install(p, true); if (what == "update") { p.service = "usbser"; p.guids = null; p.Notes.Remove("ChangedFromSerial"); } p.Steps = 0; p.StopAt = n; p.Dead = dead; string t;
            Func<string> go = () => { try { return what == "remove" || what == "anyway" ? Remove(false, what == "anyway") : Install(p, true); } catch (Exception e) { return "thrown: " + e.Message; } };
            t = go(); bool reached = p.Steps >= n; p.StopAt = -1; p.Dead = false; if (!reached) break; ways++; string at = what + (dead ? ", PC off" : "") + ", step " + n + ": ";
            // trouble once: either it is done, or what was there goes on
            if (!dead && p.Tasks.ContainsKey(T) && p.Off.Contains(T)) wrong.Add(at + "startup stays off (" + t + ")"); if (p.Clashes > 0) wrong.Add(at + "driver touched while Fire Panel ran");
            string again = go(); if (Setup.Again) again = go(); bool fine = what == "remove" || what == "anyway" ? Clean(p) && p.OriginalSerial && p.Notes.Count == 0 : Up(p) && p.service == "WINUSB" && p.guids != null && p.Tasks.Count == 5 && p.Notes.Count == 2;
            if (!fine || again != "") wrong.Add(at + "the second try did not mend it: " + again + " tasks " + p.Tasks.Count + ", " + p.service + ", notes " + string.Join("+", p.Notes.Keys.ToArray()));
        }
        foreach (string w in wrong.Take(12)) Console.WriteLine("  " + w); Is("trouble at any step, " + ways + " ways, " + wrong.Count + " wrong", wrong.Count == 0 && ways > 40); Console.WriteLine("trouble at every step, " + part + ": " + ways + " ways tried");
    }

    static void Look(string to)
    {
        Directory.CreateDirectory(to); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Shot(to, "1 found", p => { }, false, 0); Shot(to, "2 ready", p => p.service = "WINUSB", false, 0); Shot(to, "3 none", p => { p.connected = false; p.cpu = false; }, false, 0); Shot(to, "4 old program", p => p.old = true, false, 1); Shot(to, "5 no admin", p => { p.plain = true; p.near = true; p.connected = false; }, false, 0);
        Shot(to, "6 remove", p => { }, true, 0); Shot(to, "7 remove, unplugged", p => { p.Notes["ChangedFromSerial"] = Pc.Screen; p.connected = false; }, true, 1);
        Shot(to, "8 held up", p => { }, true, 0, new PretendWords().Longest()); Shot(to, "9 gone but", p => { }, true, 0, Setup.Left(64 + 4 + 2)); Shot(to, "10 much trouble", p => { }, false, 0, Setup.Told(64 + 8 + 2, true)); Shot(to, "11 done", p => { }, false, 0, "Done. Fire Panel is running. Open Fire Panel Remote on your desktop to change how it looks.");
    }
    sealed class PretendWords { public string Longest() { var p = New(); Install(p, true); p.connected = false; return Remove(false, false); } }
    static void Shot(string to, string name, Action<PretendPc> how, bool remove, int presses) { Shot(to, name, how, remove, presses, null); }
    static void Shot(string to, string name, Action<PretendPc> how, bool remove, int presses, string words)
    {
        var p = New(); how(p); using (var f = new SetupForm(remove) { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0), ShowInTaskbar = false })
        {
            f.Show(); Application.DoEvents(); for (int i = 0; i < presses; i++) f.Go(); Application.DoEvents(); var l = f.Controls.OfType<Label>().Last(); if (words != null) l.Text = words;
            foreach (Label x in f.Controls.OfType<Label>()) { var need = TextRenderer.MeasureText(x.Text, x.Font, new Size(x.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl); if (need.Height > x.Height) Console.WriteLine(name + ": TOO LONG by " + (need.Height - x.Height) + " in \"" + x.Text.Substring(0, Math.Min(50, x.Text.Length)) + "\""); }
            Application.DoEvents(); using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); b.Save(Path.Combine(to, name + ".png")); }
        }
    }
}
