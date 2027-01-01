// Optional PawnIO is fetched only when selected and missing. The remaining payload is offline.
//   Fire Panel Setup.exe                 the window
//   Fire Panel Setup.exe --remove        takes Fire Panel off this PC again
//   Fire Panel Setup.exe --report        writes a report for the maker to the desktop and shows it. Nothing is sent.
//   ... --admin / --unadmin              the part that needs one permission from Windows (started by the window)
//   ... --test NAME --to FOLDER          a rehearsal with its own names: no shortcuts, no entries in Windows, tasks switched off
// The app itself goes into the user's own folder. The four small helpers that need admin rights go to Program Files, where ordinary programs cannot change them.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// Setup asks for admin rights while it lies in a folder like Downloads. System files come only from Windows' own folder, never from beside it.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
[assembly: AssemblyTitle("Fire Panel Setup")]
[assembly: AssemblyProduct("Fire Panel")]
[assembly: AssemblyVersion("0.25.1.0")]

static class Setup
{
    public const string DriverSum = "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032", RunName = "Fire Panel screens", RemoveKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Fire Panel";
    public static string Test = "", To; public static readonly StringBuilder Notes = new StringBuilder();
    // The user's account has no admin rights, somebody else's password was typed in. The helpers would run with the rights of the user, and could do nothing.
    internal static bool Weak;
    static string Extra { get { return Test == "" ? "" : " " + Test; } }
    internal static Pc Os = new Pc();      // the tests put a pretend Windows here
    static bool Full { get { return Test == "" || Os.Pretend; } }      // a rehearsal never touches the screen's driver or the port helper
    internal static string Pose; static string Me { get { return Pose ?? Application.ExecutablePath; } }      // Pose: for the tests
    static string Tools(string kind) { return Path.Combine(Os.Programs, "Fire Panel" + Extra + " " + kind); }
    static string Sid { get { using (var i = WindowsIdentity.GetCurrent()) return i.User.Value; } }
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware(); [DllImport("kernel32.dll")] static extern bool SetDefaultDllDirectories(uint where);
    internal static void Note(string s) { Say(s); }
    static void Say(string s) { lock (Notes) Notes.AppendLine(DateTime.Now.ToString("HH:mm:ss ") + s); }

    public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
    // Reports are meant to be passed on, so the name of the user never goes into them.
    static string Clean(string s) { return PanelApp.Discreet.Clean(s, PanelApp.Discreet.Secrets(To)); }
    static IEnumerable<string> About()
    {
        yield return "Fire Panel Setup " + Version + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        if (!Os.Pretend) foreach (var ask in new[] { "Caption,BuildNumber FROM Win32_OperatingSystem", "Name FROM Win32_Processor", "Name,DriverVersion FROM Win32_VideoController", "TotalPhysicalMemory,PCSystemType FROM Win32_ComputerSystem" })
        {
            string line = ""; try { using (var q = new System.Management.ManagementObjectSearcher("SELECT " + ask)) using (var r = q.Get()) foreach (System.Management.ManagementObject o in r) using (o) line += string.Join(" ", ask.Substring(0, ask.IndexOf(" FROM")).Split((char)44).Select(n => n == "TotalPhysicalMemory" ? Math.Round(Convert.ToDouble(o[n]) / 1073741824) + " GB" : n == "PCSystemType" ? (Convert.ToInt32(o[n]) == 2 ? "laptop" : "desktop") : Convert.ToString(o[n]).Trim())) + "; "; } catch (Exception e) { line = "not known (" + e.GetType().Name + ")"; } yield return line;
        }
        yield return "USB screen: " + (Os.UsbHere ? "supported model, driver " + DriverName : Os.UsbNear ? "similar model, not supported" : "none") + ", old screen program running: " + Os.OldApp + ", CPU temperature driver: " + Os.DriverHere + ", account without admin rights: " + Os.Plain + ", screens: " + string.Join(", ", Screen.AllScreens.Select(x => x.Bounds.Width + "x" + x.Bounds.Height));
    }
    static IEnumerable<string> Tail(string file, int lines) { string[] all = null; try { using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f)) all = r.ReadToEnd().Replace("\r", "").Split((char)10); } catch (Exception e) { return new[] { "(" + e.GetType().Name + ")" }; } return all.Skip(Math.Max(0, all.Length - lines)); }
    public static string Report(string to)
    {
        var o = new List<string>(); o.Add("Fire Panel report. It holds what this PC is made of and what Fire Panel noted while running. Names, places and network addresses are left out as far as they can be recognized. Please read it before you share it. Nothing is sent by itself."); o.AddRange(About());
        foreach (string n in new[] { "Fire Panel.exe", "Fire Panel Remote.exe" }) { string x = Path.Combine(To, n); o.Add(n + ": " + (File.Exists(x) ? FileVersionInfo.GetVersionInfo(x).FileVersion : "missing") + ", running: " + (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(n)).Length > 0)); }
        foreach (string k in new[] { "", " Sensors", " Frames", " Reset", " Port" }) { var r = Run("schtasks.exe", "/query /tn \"Fire Panel" + Extra + k + "\" /fo csv /nh", 15000); o.Add("task Fire Panel" + k + ": " + (r.Item1 == 0 ? r.Item2.Trim() : "missing")); }
        foreach (var part in new[] { Tuple.Create("setup", Path.Combine(To, "setup.log"), 60), Tuple.Create("setup, the part with admin rights", Path.Combine(Tools("Sensors"), "setup.log"), 60), Tuple.Create("quick repairs of the USB screen", Path.Combine(Tools("Reset"), "port.log"), 60), Tuple.Create("resets of the USB screen", Path.Combine(Tools("Reset"), "reset.log"), 60), Tuple.Create("Fire Panel, the last lines", Path.Combine(To, "panel.log"), 400) }) { o.Add(""); o.Add("--- " + part.Item1); o.AddRange(Tail(part.Item2, part.Item3)); }
        string path = to;
        for (int n = 1; ; n++) {
            if (n > 1) path = Path.Combine(Path.GetDirectoryName(to),Path.GetFileNameWithoutExtension(to)+" ("+n+")"+Path.GetExtension(to));
            FileStream file;
            try { file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) { if (n >= 10000 || !File.Exists(path)) throw; continue; }
            using (var writer = new StreamWriter(file,Encoding.UTF8)) writer.Write(Clean(string.Join("\r\n", o.ToArray())));
            return path;
        }
    }

    [STAThread]
    static int Main(string[] a)
    {
        try { SetDefaultDllDirectories(0x800); } catch (EntryPointNotFoundException) { }      // the same for what Windows itself loads later
        // Dates, numbers and text searches work the same in every country. The languages of the user's Windows stay as they are.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Func<string, string> arg = n => { int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }; Func<string, bool> has = n => Array.IndexOf(a, n) >= 0;
        Test = arg("--test") ?? ""; if (Test.Any(c => !char.IsLetterOrDigit(c))) return 1; To = arg("--to") ?? Folder(); Chosen = arg("--to") != null;
        if (has("--report")) { string file = Test != "" ? To + "-report.txt" : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Fire Panel report.txt"); try { file = Report(file); if (Test == "") Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + file + "\"") { UseShellExecute = false }); return 0; } catch (Exception e) { if (Test == "") MessageBox.Show("The report could not be written: " + e.Message, "Fire Panel"); return 1; } }
        Weak = has("--plain"); if (has("--admin")) return Machine(arg("--admin"), has("--usb"), has("--driver"));
        if (has("--unadmin")) return Unmachine(has("--driver"), has("--anyway"), arg("--owner") ?? Sid);
        if (arg("--picture") != null) { using (var f = new SetupForm(has("--remove"))) { f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-5000, 0); f.ShowInTaskbar = false; f.Show(); Application.DoEvents(); using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); b.Save(arg("--picture")); } } return 0; }
        if (Test != "" && has("--quiet"))
        {
            string end; try { end = has("--remove") ? Remove(false, has("--driver"), false, delegate { }) : Install(has("--usb"), false, has("--driver"), delegate { }); } catch (Exception e) { end = "ERROR " + e; } File.WriteAllText(To + ".log", Notes + "\r\n" + end); return 0;
        }
        Interrupted = has("--again"); Application.Run(new SetupForm(has("--remove"))); if (AtEnd != null) try { AtEnd(); } catch (Exception) { } return 0;
    }

    // An older Fire Panel is updated where it is, wherever that may be.
    static string Folder()
    {
        try { string x = Run("schtasks.exe", "/query /tn \"Fire Panel\" /xml", 15000).Item2; int i = x.IndexOf("<Command>"), j = x.IndexOf("</Command>"); if (i > 0 && j > i) { string exe = System.Net.WebUtility.HtmlDecode(x.Substring(i + 9, j - i - 9)).Trim('"'); if (File.Exists(exe) && string.Equals(Path.GetFileName(exe), "Fire Panel.exe", StringComparison.OrdinalIgnoreCase)) return Path.GetDirectoryName(exe); } } catch (Exception) { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Fire Panel");
    }

    static Tuple<int, string> Run(string exe, string args, int wait) { return Os.Run(exe, args, wait); }
    static ZipArchive Load() { return new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"), ZipArchiveMode.Read); }
    // Writes the files of one part. An old file is replaced only when the new one is complete.
    static List<string> Unpack(string part, string folder, Func<string, bool> skip)
    {
        var made = new List<string>(); Directory.CreateDirectory(folder); if ((new DirectoryInfo(folder).Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("The folder " + folder + " is a link.");
        using (var z = Load()) foreach (var e in z.Entries.Where(x => x.FullName.Replace((char)92, '/').StartsWith(part + "/") && x.Name != "").ToArray())
            {
                string to = Path.Combine(folder, e.Name); if (skip != null && File.Exists(to) && skip(e.Name)) continue; string tmp = to + "." + Guid.NewGuid().ToString("N") + ".new"; try { using (var i = e.Open()) using (var o = File.Create(tmp)) i.CopyTo(o); if (new FileInfo(tmp).Length != e.Length) throw new IOException(e.Name + " is not complete.");
                for (int n = 0; ; n++) try { if (File.Exists(to)) File.Replace(tmp,to,null); else File.Move(tmp, to); break; } catch (Exception) { if (n >= 20) throw; if (part == "app") End(folder, Apps); if (!Os.Pretend) Thread.Sleep(250); } made.Add(e.Name); } finally { if (File.Exists(tmp)) File.Delete(tmp); }      // the startup task may have started Fire Panel again in the meantime
            }
        return made;
    }
    static List<string> Names(string part) { using (var z = Load()) return z.Entries.Where(x => x.FullName.Replace((char)92, '/').StartsWith(part + "/") && x.Name != "").Select(x => x.Name).ToList(); }
    static void End(string folder, params string[] names)
    {
        if (Os.Pretend) return;
        foreach (string n in names) foreach (var p in Process.GetProcessesByName(n)) using (p) try { if (string.Equals(Path.GetDirectoryName(p.MainModule.FileName), folder, StringComparison.OrdinalIgnoreCase)) { if (p.MainWindowHandle != IntPtr.Zero) { p.CloseMainWindow(); if (p.WaitForExit(3000)) continue; } p.Kill(); p.WaitForExit(5000); } } catch (Exception) { }
    }
    static readonly string[] Apps = { "PanelApp", "Fire Panel", "Fire Panel Remote" };
    static bool stopped; static void StopApp(string folder) { stopped = true; if (Full) Os.AskToStop(); End(folder, Apps); }

    // The startup task looks every minute whether Fire Panel runs. While its driver and helpers are worked on, that task is switched off, or Fire Panel would come back in the middle.
    // Returns whether the task was on, so that it can be put back. A task somebody switched off stays off. That it was switched off here is noted, in case the PC goes off in the middle:
    // the next run of the setup then puts it back.
    // Anything unclear stops the setup here, before a driver or a helper is touched. "was" is known before the first change, so that whatever fails later, the task comes back.
    static void Pause(ref bool was)
    {
        string xml = TaskXml(""); was = xml != null && (DriverPlan.TaskOn(xml) || Full && Os.Mark(PauseMark) != null);
        if (was)
        {
            if (Full) Os.SetMark(PauseMark, "1"); Run("schtasks.exe", "/change /tn \"" + TaskName("") + "\" /disable", 15000);
            xml = TaskXml(""); if (xml != null && DriverPlan.TaskOn(xml)) throw new InvalidOperationException("The startup task could not be switched off.");
        }
        if (!Os.ResetDone()) throw new InvalidOperationException("The USB screen is still being reset."); StopApp(To);
    }
    // Null when there is no such task. An error when Windows does not say.
    static string TaskXml(string kind)
    {
        var r = Run("schtasks.exe", "/query /tn \"" + TaskName(kind) + "\" /xml", 15000); if (r.Item1 == 0) return r.Item2;
        if (r.Item1 < 0 || Os.TaskThere(TaskName(kind))) throw new InvalidOperationException("Windows does not say what the task " + TaskName(kind) + " is."); return null;
    }
    static void Resume(bool on)
    {
        if (!on) return; bool ok = false; for (int i = 0; i < 3 && !ok; i++) { if (i > 0) Thread.Sleep(Os.Pretend ? 0 : 1000); ok = Run("schtasks.exe", "/change /tn \"" + TaskName("") + "\" /enable", 15000).Item1 == 0; } Say("the startup task is back: " + ok); if (ok && Full) Os.SetMark(PauseMark, null); if (ok) Run("schtasks.exe", "/run /tn \"" + TaskName("") + "\"", 15000);
    }
    static string TaskName(string kind) { return "Fire Panel" + Extra + (kind == "" ? "" : " " + kind); }

    // Did this setup switch the driver of the screen? Then a removal switches it back. A WinUSB that was there before belongs to its owner and stays.
    const string DriverMark = "ChangedFromSerial", PortMark = "SetupPort", PauseMark = "StartPaused", Way = "{B0A35F0E-6A3B-4C0F-9D5A-51F1E9A8C3D7}";
    public static bool Owned { get { try { return Os.Mark(DriverMark) == Pc.Screen; } catch (Exception) { return false; } } }
    static string DriverName { get { try { return Os.UsbService ?? "none"; } catch (Exception e) { return "not known (" + e.GetType().Name + ")"; } } }
    public static bool NeedsSwitch { get { return !string.Equals(DriverName, "WINUSB", StringComparison.OrdinalIgnoreCase); } }
    // True when nothing is left to do. False when it could not be done now. Then the note stays, so that a later try can finish it.
    static bool ConfigurePanel(bool remove, bool anyway)
    {
        if (!Full) return true; if (!Os.Admin) return false;
        try
        {
            string saved = Os.Mark(DriverMark); bool owned = saved == Pc.Screen; if (remove && !owned) return true; if (saved != null && !owned) return false;
            object raw = Os.UsbMarks; var ids = raw as string[]; bool ours = ids != null && ids.Length == 1 && string.Equals(ids[0], Way, StringComparison.OrdinalIgnoreCase), here = Os.UsbHere, busy = Os.OldApp; string service = Os.UsbService;
            var plan = DriverPlan.Decide(remove, owned, here, service, ours, raw != null && !ours, busy); Say("USB screen connected " + here + ", driver " + (service ?? "none") + ", Fire Panel's mark " + ours + ", other mark " + (raw != null && !ours) + ", old program running " + busy + ": " + plan);
            if (plan == DriverPlan.Action.Hold) return false; if (plan == DriverPlan.Action.Leave) { if (remove) Os.SetMark(DriverMark, null); return true; }
            if (!remove) { Os.Peek(); Os.SetMark(DriverMark, Pc.Screen); }      // noted before anything changes
            int rc = Os.Switch(remove); Say("driver switch ended with " + rc);
            bool original = Os.OriginalSerial; if (original) Os.SetMark(DriverMark, null); if (!remove) return rc == 0; if (original) return true;
            // The way back failed. Fire Panel stays for now, so its driver has to be whole again. One try, and not when the old state is untouched.
            ids = Os.UsbMarks as string[]; bool whole = string.Equals(Os.UsbService, "WINUSB", StringComparison.OrdinalIgnoreCase) && ids != null && ids.Length == 1 && string.Equals(ids[0], Way, StringComparison.OrdinalIgnoreCase);
            if (!anyway && !whole && Os.UsbHere) Say("Fire Panel's driver put back, ended with " + Os.Switch(false)); return false;
        }
        catch (Exception e) { Say("the driver of the screen was not switched: " + e.Message); return false; }
    }

    // For a command line: a folder that ends in \ (a drive) would swallow the closing quotation mark.
    internal static string Quoted(string folder) { return "\"" + folder + (folder.EndsWith("\\") ? "\\" : "") + "\""; }
    
    const string OwnerFile = "FirePanel.owner", Conflict = "Setup stopped early. The folder or tasks belong to another installation or could not be verified. Use the original account.";
    const int OtherOwner = 602;
    static string Identity(string sid) { return sid + "|" + Path.GetFullPath(To).TrimEnd('\\'); }
    static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    static bool Normal(string path)
    {
        for (var d = new DirectoryInfo(path); d != null; d = d.Parent)
            if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }
    static bool Matches(string xml, string sid, string exe, string args)
    {
        var doc = new System.Xml.XmlDocument { XmlResolver = null };
        var options = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, MaxCharactersInDocument = 131072 };
        using (var reader = System.Xml.XmlReader.Create(new StringReader(xml), options)) doc.Load(reader);
        var ns = new System.Xml.XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("t", "http://schemas.microsoft.com/windows/2004/02/mit/task");
        Func<string,string> one = xpath => {
            var nodes = doc.SelectNodes("/t:Task/" + xpath, ns);
            return nodes.Count == 1 ? nodes[0].InnerText.Trim() : null;
        };
        return one("t:Actions/*") != null && one("t:Principals/*") != null &&
            Same(one("t:Principals/t:Principal/t:UserId"), sid) &&
            Same(one("t:Actions/t:Exec/t:Command"), exe) && one("t:Actions/t:Exec/t:Arguments") == args;
    }
    static bool MachineFits(string sid)
    {
        string owner = Path.Combine(Tools("Sensors"), OwnerFile);
        foreach (string part in new[] {"Sensors","Frames","Reset"}) if (!Normal(Tools(part))) return false;
        bool recorded = File.Exists(owner);
        if (recorded && !Same(File.ReadAllText(owner), Identity(sid))) return false;
        foreach (string kind in new[] {"", "Sensors", "Frames", "Reset"})
        {
            string exe = kind == "" ? Path.Combine(To,"Fire Panel.exe") :
                Path.Combine(Tools(kind), kind == "Sensors" ? "SensorHelper.exe" : kind == "Frames" ? "FrameHelper.exe" : "FirePanelReset.exe");
            string xml = TaskXml(kind);
            if (xml != null && !Matches(xml, sid, exe, kind == "" ? "--panel" : kind == "Reset" ? "--reset" : "--serve")) return false;
            if (!recorded && xml == null && kind != "" &&
                Names(kind.ToLowerInvariant()).Any(n => File.Exists(Path.Combine(Tools(kind),n)))) return false;
        }
        return true;
    }
    public static bool Chosen;      // the folder was named on the command line
    static bool AppFits(bool removing)
    {
        if (!Normal(To) || Same(Path.GetFullPath(To),Path.GetPathRoot(Path.GetFullPath(To)))) return false;
        string marker = Path.Combine(To, OwnerFile);
        if (File.Exists(marker)) return Same(File.ReadAllText(marker), Identity(Sid));
        // Old setup versions registered this directory before the machine phase.
        if (Os.LegacyInstall(To) && File.Exists(Path.Combine(To,"Fire Panel Setup.exe")) &&
            File.Exists(Path.Combine(To,"Fire Panel.exe")) && File.Exists(Path.Combine(To,"Fire Panel Remote.exe"))) return true;
        if (removing || Chosen && Directory.Exists(To) && Directory.EnumerateFileSystemEntries(To).Any()) return false;
        return !Names("app").Any(n => n != "settings.ini" && File.Exists(Path.Combine(To,n))) &&
            !File.Exists(Path.Combine(To,"Fire Panel Setup.exe"));
    }
    static void RecordOwner(string folder, string sid)
    {
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, OwnerFile);
        if (!File.Exists(file)) File.WriteAllText(file, Identity(sid));
        if (!Same(File.ReadAllText(file), Identity(sid))) throw new IOException(Conflict);
    }
    // Undo files live alongside the destination, never in the other account's folder.
    // Only names from the payload can be restored. An interrupted run leaves a pending set.
    sealed class FileSet : IDisposable
    {
        readonly List<string> folders = new List<string>();
        readonly Dictionary<string,string[]> entries = new Dictionary<string,string[]>();
        bool done; string running;
        static string Journal(string folder) { return Path.Combine(folder, ".FirePanel-rollback"); }
        static void Replace(string from, string to)
        {
            if (File.Exists(to)) File.Replace(from, to, null);
            else File.Move(from, to);
        }
        internal static void Finish(string folder, string[] names, bool restore, string running)
        {
            string j = Journal(folder);
            if (!Directory.Exists(j)) return;
            if (!Normal(j) || !File.Exists(Path.Combine(j,"owned")) || File.ReadAllText(Path.Combine(j,"owned")) != "Fire Panel") throw new IOException("Unrecognized recovery directory.");
            string pending = Path.Combine(j,"pending");
            if (restore && File.Exists(pending))
            {
                foreach (string n in names)
                {
                    if (Same(n, running)) continue;      // the setup that is at work cannot be replaced, and is the newer one
                    string backup = Path.Combine(j,n), to = Path.Combine(folder,n);
                    if (File.Exists(backup)) {
                        string temp = Path.Combine(j,"restore.tmp");
                        File.Copy(backup, temp, true);
                        Replace(temp,to);
                    } else if (File.Exists(backup+".absent")) File.Delete(to);
                }
            }
            File.Delete(pending);
            foreach (string n in names) { File.Delete(Path.Combine(j,n)); File.Delete(Path.Combine(j,n+".absent")); }
            File.Delete(Path.Combine(j,"restore.tmp"));
            if (Directory.GetFileSystemEntries(j).Length != 1) throw new IOException("Unexpected files in the recovery folder. The remaining files were kept.");
            File.Delete(Path.Combine(j,"owned")); Directory.Delete(j,false);
        }
        public void Save(string folder, IEnumerable<string> files, string running = null)
        {
            string[] names = files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            this.running = running; Finish(folder,names,true,running);
            if (!names.Any(n => File.Exists(Path.Combine(folder,n)))) return;
            string j = Journal(folder); Directory.CreateDirectory(j);
            File.WriteAllText(Path.Combine(j,"owned"),"Fire Panel");
            folders.Add(folder); entries.Add(folder,names);
            foreach (string n in names) {
                if (Same(n, running)) continue; string old = Path.Combine(folder,n), backup = Path.Combine(j,n);
                if (File.Exists(old)) File.Copy(old,backup);
                else File.WriteAllText(backup+".absent","");
            }
            File.WriteAllText(Path.Combine(j,"pending"),"1");
        }
        public void Commit()
        {
            foreach (string folder in folders) File.Delete(Path.Combine(Journal(folder),"pending"));
            done = true;
        }
        public void Dispose()
        {
            Exception trouble = null;
            foreach (string folder in folders) try { Finish(folder,entries[folder],!done,running); }
            catch (Exception e) { trouble = e; }
            if (trouble != null) throw new IOException("Run setup again to finish file recovery.", trouble);
        }
    }

    // When the PC goes off in the middle, setup opens again at the next sign-in, and pressing Install finishes it.
    internal const string AgainName = "Fire Panel Setup", UpdateName = "Fire Panel update", PendingFile = "update.pending"; public static bool Interrupted;
    // An update that was cut off is settled by a complete setup. Its way back must not come after that.
    // The copies it would use go first, so nothing can come back even if the note itself is held by something.
    static void Settle()
    {
        string back = Path.Combine(To, "updates", "back"); var all = new List<string>(); if (Normal(back)) all.AddRange(Apps.Select(n => Path.Combine(back, n + ".exe"))); all.Add(Path.Combine(To, PendingFile));
        foreach (string f in all) for (int i = 0; i < 20; i++) try { File.Delete(f); break; } catch (DirectoryNotFoundException) { break; } catch (Exception) { if (i == 19) Say("still there: " + Path.GetFileName(f)); else if (!Os.Pretend) Thread.Sleep(250); } if (Full) Os.AtSignIn(UpdateName, null);
    }
    const string Other = "Another setup is still at work. Wait until it is done, then open this again.";
    public static string Install(bool usb, bool window, bool driver, Action<string> step) { using (var only = Os.First()) { if (only == null) return Other; string newer = Newer(); if (newer != null) return newer; bool wall = Os.WallOn; stopped = false; string end; try { end = InstallAlone(usb, window, driver, step); if (Full) Os.AtSignIn(AgainName, null); } finally { if (wall && stopped && Full) Os.Start(Path.Combine(To, "Fire Panel Remote.exe"), "--wall"); } return end; } }      // after an error it stays }
    // Null, or why this setup is too old to touch what is there.
    static string Newer() { var there = Os.VersionOf(Path.Combine(To, "Fire Panel.exe")); return there == null || there <= Assembly.GetExecutingAssembly().GetName().Version ? null : "This PC already has Fire Panel " + there.ToString(3) + ", which is newer than this setup. Nothing was changed. If you want to repair it, load the newest setup from the Fire Panel website."; }
    static string InstallAlone(bool usb, bool window, bool driver, Action<string> step)
    {
        string remote = Path.Combine(To, "Fire Panel Remote.exe"), trouble = ""; if (Os.Plain) driver = false;
        string setup = Path.Combine(To,"Fire Panel Setup.exe");
        bool update = File.Exists(Path.Combine(To, "Fire Panel.exe")) || File.Exists(Path.Combine(To,".FirePanel-rollback","pending"));
        try { if (!AppFits(false) || !MachineFits(Sid)) return Conflict; } catch (Exception) { return Conflict; }
        RecordOwner(To,Sid);
        using (var files = new FileSet())
        {
        using (Full ? Os.KeepOut() : null) {
        if (Full && File.Exists(setup)) Os.AtSignIn(AgainName, "\"" + setup + "\" --again"); StopApp(To);
        files.Save(To,Names("app").Where(n => n != "settings.ini").Concat(new[]{"Fire Panel Setup.exe"}), Same(Me,setup) ? "Fire Panel Setup.exe" : null);
        step("Copying Fire Panel"); lock (Notes) foreach (string l in About()) Notes.AppendLine(l); Unpack("app", To, n => n == "settings.ini"); Say("app copied to its folder"); if (!string.Equals(Me, setup, StringComparison.OrdinalIgnoreCase)) {
            string temp = setup + "." + Guid.NewGuid().ToString("N") + ".new";
            try {
                if (Os.Pretend) File.WriteAllText(temp,"simulated setup"); else File.Copy(Me,temp);
                if (File.Exists(setup)) File.Replace(temp,setup,null);
                else File.Move(temp,setup);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        }
        
        if (Full) Os.AtSignIn(AgainName, "\"" + setup + "\" --again"); step("Setting up the readings. This takes about half a minute"); int code; string more = "--admin " + Sid + " --to " + Quoted(To) + (usb ? " --usb" : "") + (driver ? " --driver" : "") + (Os.Plain ? " --plain" : "") + (Test == "" ? "" : " --test " + Test);
        try { code = Os.Admin ? Machine(Sid, usb, driver) : Raise(more); } catch (Win32Exception) { code = 1024; }
        if (code == OtherOwner) return Conflict;
        // Capability warnings are a completed install, even without sensors or an attached screen.
        if (!update || (code >= 0 && code < 512)) { files.Commit(); Settle(); }
        else if (code == 1024) return "You did not give permission. Fire Panel goes on as before. Run setup again to finish the update.";
        else return Told(code,driver) + " The previous program files will be restored.";
        try { string no = Path.Combine(To, NoTemp); if (Os.Plain || !driver && !Os.DriverHere) File.WriteAllText(no, "The CPU temperature was not wanted in setup, or this Windows account cannot read it. Run Fire Panel Setup again to change that.\r\n"); else File.Delete(no); } catch (Exception) { }
        Say("machine part ended with " + code); bool before = false; if (code == 1024) try { before = TaskXml("") != null; } catch (Exception) { } trouble += code == 1024 && before ? "You did not give the permission, so only a part is new. Fire Panel goes on as before. Run this setup again to finish the update. " : Told(code, driver); if (Os.Plain && code >= 0 && code < 512) trouble += "This Windows account has no admin rights, so the CPU temperature, the frame rate and the repair of a fully frozen USB screen do not work in it. Everything else does. ";
        if (Test == "")
        {
            foreach (var f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs }) try { Shortcut(Path.Combine(Environment.GetFolderPath(f), "Fire Panel Remote.lnk"), remote); } catch (Exception) { trouble += "The shortcut could not be made. Open Fire Panel Remote in " + To + ". "; }
            try { Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Fire Panel Report.lnk"), setup, "--report", "Writes a report about Fire Panel to the desktop"); } catch (Exception) { }
            try { using (var k = Registry.CurrentUser.CreateSubKey(RemoveKey)) { k.SetValue("DisplayName", "Fire Panel"); k.SetValue("DisplayVersion", Version); k.SetValue("Publisher", "Fire Panel"); k.SetValue("DisplayIcon", remote); k.SetValue("InstallLocation", To); k.SetValue("UninstallString", "\"" + setup + "\" --remove"); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1); } } catch (Exception) { }
        }
        // What happened goes into a file, so a report can tell what did not work on this PC. The part with admin rights wrote its own, where only it may write.
        try { Say("told the user: " + (trouble == "" ? "all went well" : trouble)); var all = new List<string>(Notes.ToString().Replace("\r", "").Split((char)10)); if (!Os.Admin) all.AddRange(Tail(Path.Combine(Tools("Sensors"), "setup.log"), 40)); File.WriteAllText(Path.Combine(To, "setup.log"), Clean(string.Join("\r\n", all.Where(l => l != "").ToArray())) + "\r\n"); } catch (Exception) { }
        }
        if (Test == "") { step("Starting"); if (window) Start(remote, "--window-on"); Start(remote, ""); } return trouble;
    }
    internal static string Told(int code, bool driver)
    {
        if (code == 1024) return "You did not give the permission, so the USB screen, the frame rate, the delay in games and the CPU temperature do not work yet. Fire Panel works in a window or on a monitor. Run this setup again to add the rest. ";
        if (code == Twice || code == -2) return "An earlier setup is still at work. Wait a few minutes, then run this setup again. ";
        if (code < 0 || code >= 512) return "The part that needs permission stopped early (" + code + "). Run this setup again. "; string t = "";
        if ((code & 64) != 0) t += "The USB screen could not be set up now. Check that it is connected, close other programs that use it, and run this setup again. ";
        if ((code & 256) != 0) t += "Fire Panel appears on the USB screen within a minute. ";
        if ((code & 128) != 0) t += "The quick repair of the USB screen is not available, only the slower one. ";
        if ((code & 4) != 0) t += "The automatic restart of a frozen USB screen is missing. ";
        if ((code & 16) != 0) t += "Fire Panel could not be set to start with Windows. ";
        if ((code & 8) != 0) t += "The CPU temperature driver could not be loaded or installed. Run setup again with an internet connection and select PawnIO to add it. "; else if ((code & 32) != 0) t += "Restart the PC once, then the CPU temperature appears. "; else if ((code & 1) != 0 && (driver || Os.DriverHere)) t += "The CPU temperature cannot be read on this PC. The CPU box shows the load as its large number instead. ";
        if ((code & 2) != 0) t += "The frame rate cannot be read on this PC. "; return t;
    }
    static void Start(string exe, string args) { Os.Start(exe, args); }
    static int Raise(string args) { return Os.Raise(Me, args); }
    static void Shortcut(string file, string target) { Shortcut(file, target, "", "Fire Panel: pages, look and settings"); }
    static void Shortcut(string file, string target, string args, string what)
    {
        var t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t); object l = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { file }); Action<string, object> put = (n, v) => l.GetType().InvokeMember(n, BindingFlags.SetProperty, null, l, new[] { v }); put("TargetPath", target); put("WorkingDirectory", Path.GetDirectoryName(target)); put("Arguments", args); put("Description", what); l.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, l, null);
    }

    // The part with admin rights. Each bit of the answer is one thing that did not work: 1 CPU temperature, 2 frame rate, 4 screen restart, 8 driver, 16 start with Windows,
    // 64 the driver of the USB screen, 128 the quick repair, 256 the start right now (the startup task does it within a minute). 32: restart needed.
    internal static int Machine(string sid, bool usb, bool driver)
    {
        if (!Os.Admin) return 512; try { new SecurityIdentifier(sid); } catch (Exception) { return 513; } using (var only = Os.Alone()) return only == null ? Twice : MachineAlone(sid, usb, driver);
    }
    static int MachineAlone(string sid, bool usb, bool driver)
    {
        try { if (!MachineFits(sid)) return OtherOwner; } catch (Exception) { return 514; }
        var files = new FileSet();
        int bad = 0; bool was = false, fresh = false;
        try
        {
            string s = Tools("Sensors"), f = Tools("Frames"), r = Tools("Reset"); bool again = false;
            RecordOwner(s,sid);
            if (!Weak) {
            Halt("Sensors", s, "SensorHelper");
            files.Save(s,Names("sensors")); Unpack("sensors", s, null); if (driver && !Os.DriverHere) { int d = Driver(s); if (d == 3010) { again = true; bad |= 32; } else if (d != 0) bad |= 8; }
            var probe = Run(Path.Combine(s, "SensorHelper.exe"), "--probe 5", 40000); Say("sensor probe " + probe.Item1); if (probe.Item1 == 0 || again) { if (!Task("Sensors", sid, Path.Combine(s, "SensorHelper.exe"), "--serve", true, false, "Shares CPU temperature with Fire Panel. Read only.")) bad |= 1; } else bad |= 1;
            Halt("Frames", f, "FrameHelper"); files.Save(f,Names("frames")); Unpack("frames", f, null); probe = Run(Path.Combine(f, "FrameHelper.exe"), "--probe", 30000); Say("frame probe " + probe.Item1); if (probe.Item1 != 0 || !Task("Frames", sid, Path.Combine(f, "FrameHelper.exe"), "--serve", true, false, "Shares the frame rate of the game in front with Fire Panel. Read only.")) bad |= 2;
            }
            Pause(ref was);
            if (!Weak) { files.Save(r,OwnPort(Path.Combine(r,"PortHelper.exe")) ? Names("reset").Concat(Names("port")) : Names("reset")); Unpack("reset", r, null); if (!Task("Reset", sid, Path.Combine(r, "FirePanelReset.exe"), "--reset", true, false, "On demand only. Switches the Fire Panel USB screen off and on again after a full freeze. Touches no other device.")) bad |= 4; if (Os.UsbHere) try { var seen = Run(Path.Combine(r, "FirePanelReset.exe"), "--check", 15000); Say("place of the screen " + seen.Item1 + " " + seen.Item2.Trim()); } catch (Exception e) { Say("place of the screen not noted: " + e.GetType().Name); } }
            if (usb && !ConfigurePanel(false, false)) bad |= 64;
            else if (usb) { if (Full && !Weak && !InstallPort(sid, r)) bad |= 128; if (!Task("", sid, Path.Combine(To, "Fire Panel.exe"), "--panel", false, true, "Shows Fire Panel on the USB screen.")) bad |= 16; else { fresh = true; if (Full) Os.SetMark(PauseMark, null); if (Full && Run("schtasks.exe", "/run /tn \"" + TaskName("") + "\"", 15000).Item1 != 0) bad |= 256; } }
            files.Commit();
            Say("parts that failed: " + bad); return bad;
        }
        catch (Exception e) { Say(e.ToString()); return 514; }
        finally { try { files.Dispose(); } finally { if (!fresh) try { Resume(was); } catch (Exception e) { Say("the startup task is not back: " + e.Message); } try { File.WriteAllText(Path.Combine(Tools("Sensors"), "setup.log"), Notes.ToString()); } catch (Exception) { } } }
    }
    // The elevated phase holds the verified file open against writes and replacement through process exit.
    internal static int VerifiedDriver(string file,string expected)
    {
        using (var locked = new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
        using (var hash = SHA256.Create()) {
            if (!Os.Admin || locked.Length <= 0 || locked.Length > Pc.MaxDriverBytes ||
                BitConverter.ToString(hash.ComputeHash(locked)).Replace("-","") != expected) return 11;
            return Run(file,"-install -silent",120000).Item1;
        }
    }
    static int Driver(string folder)
    {
        if (!Os.Admin || !Same(folder,Tools("Sensors")) || !Normal(folder)) return 11;
        string x = Path.Combine(folder,"PawnIO_setup-" + Guid.NewGuid().ToString("N") + ".exe");
        bool created = false;
        try {
            using (var output = new FileStream(x,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                created = true;
                Os.FetchDriver(output);
            }
            int code = VerifiedDriver(x,DriverSum);
            Say("driver setup " + code);
            if (code == 0 || code == 3010)
                File.WriteAllText(Path.Combine(folder,"driver.txt"),"The CPU temperature driver PawnIO was added by Fire Panel Setup.");
            return code;
        } catch (Exception e) {
            Say("Optional CPU driver unavailable: " + e.GetType().Name);
            return 11;
        } finally {
            if (created) for (int attempt = 0; attempt < 5; attempt++) try { File.Delete(x); break; }
            catch (Exception) {
                if (attempt == 4) Say("The temporary driver installer could not be removed.");
                else if (!Os.Pretend) Thread.Sleep(200);
            }
        }
    }
    // The quick repair. A helper or task of that name that this setup did not make is left alone.
    static bool OwnPort(string exe) { return string.Equals(Os.Mark(PortMark), exe, StringComparison.OrdinalIgnoreCase); }
    static bool CompatiblePort(string exe, bool owned)
    {
        string xml = TaskXml("Port"); return xml == null || owned && DriverPlan.MatchesPort(xml, exe);
    }
    static bool InstallPort(string sid, string r)
    {
        try
        {
            string exe = Path.Combine(r, "PortHelper.exe"); if (!DriverPlan.Port(Os.Admin, Os.UsbHere, Os.UsbService)) { Say("quick repair: the screen is not ready for it"); return false; }
            bool owned = OwnPort(exe); if ((!owned && File.Exists(exe)) || !CompatiblePort(exe, owned)) { Say("quick repair: one is here that this setup did not make, it stays as it is"); return false; }
            if (owned) Halt("Port", r, "PortHelper"); Os.SetMark(PortMark, exe); Unpack("port", r, null);
            var c = Run(exe, "--check", 15000); Say("quick repair check " + c.Item1 + " " + c.Item2.Trim()); return c.Item1 == 0 && Task("Port", sid, exe, "--wait", true, false, "Fire Panel Screen USB recovery on demand.");
        }
        catch (Exception e) { Say("quick repair: " + e.Message); return false; }
    }
    static void Halt(string kind, string folder, string exe) { try { Run("schtasks.exe", "/end /tn \"" + TaskName(kind) + "\"", 15000); } catch (Exception) { } End(folder, exe); }
    static bool Task(string kind, string sid, string exe, string args, bool high, bool always, string what)
    {
        Func<string, string> x = System.Security.SecurityElement.Escape; string name = "Fire Panel" + Extra + (kind == "" ? "" : " " + kind), file = Path.Combine(Tools("Sensors"), "task.xml");
        string starts = !always ? "" : "<LogonTrigger><UserId>" + sid + "</UserId></LogonTrigger><TimeTrigger><StartBoundary>" + DateTime.Now.AddMinutes(1).ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "</StartBoundary><Repetition><Interval>PT1M</Interval></Repetition></TimeTrigger>";
        string text = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Description>" + x(what) + "</Description></RegistrationInfo><Triggers>" + starts + "</Triggers><Principals><Principal id=\"Author\"><UserId>" + sid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>" + (high ? "HighestAvailable" : "LeastPrivilege") + "</RunLevel></Principal></Principals><Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>" + (always ? "true" : "false") + "</StartWhenAvailable><IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings><Enabled>" + (Full ? "true" : "false") + "</Enabled><ExecutionTimeLimit>" + (kind == "Reset" ? "PT4M" : "PT0S") + "</ExecutionTimeLimit><Priority>5</Priority></Settings><Actions Context=\"Author\"><Exec><Command>" + x(exe) + "</Command><Arguments>" + args + "</Arguments><WorkingDirectory>" + x(Path.GetDirectoryName(exe)) + "</WorkingDirectory></Exec></Actions></Task>";
        try { File.WriteAllText(file, text, Encoding.Unicode); var r = Run("schtasks.exe", "/create /tn \"" + name + "\" /xml \"" + file + "\" /f", 30000); Say("task " + name + " " + r.Item1 + (r.Item1 == 0 ? "" : " " + r.Item2.Trim())); return r.Item1 == 0; } finally { try { File.Delete(file); } catch (Exception) { } }
    }

    internal const string NoTemp = "no-cpu-temp.txt"; public const int Blocked = 600, Twice = 601; public static bool Again;      // the last removal stopped only because the screen could not get its original driver back
    public static string Remove(bool settings, bool driver, bool anyway, Action<string> step) { using (var only = Os.First()) { if (only == null) { Again = false; return Other; } return RemoveAlone(settings, driver, anyway, step); } }
    // What is left to do when the window is closed.
    internal static Action AtEnd;
    // For a minute: once a second it tries to delete the setup, and when that worked the note of the owner and the empty folder. Nothing else is named here.
    internal static string Cleaner(string setup, string mark, string folder) { return "/d /v:off /c \"for /l %i in (1,1,60) do if exist \"" + setup + "\" (ping -n 2 127.0.0.1 >nul & del /q \"" + setup + "\" 2>nul) else (" + (mark == null ? "" : "(if not exist \"" + Path.Combine(folder, "Fire Panel.exe") + "\" del /q \"" + mark + "\" 2>nul) & ") + "rmdir \"" + folder + "\" 2>nul & exit)\""; }
    // A setup that runs cannot be deleted, but it can be moved out of the way. Then the folder is free at once, and a new installation cannot meet the clean-up of the old one. Null: it stayed where it was.
    internal static string Aside(string setup, string to) { string away = Path.Combine(to, "Fire Panel Setup " + Guid.NewGuid().ToString("N") + ".old"); if (!string.Equals(Path.GetPathRoot(setup), Path.GetPathRoot(away), StringComparison.OrdinalIgnoreCase)) return null; try { File.Move(setup, away); return away; } catch (Exception) { return null; } }
    // The permission was refused at the installation, so nothing needs one now. Any doubt means that it is asked for.
    static bool Bare { get { try { return !new[] { "Sensors", "Frames", "Reset" }.Any(k => Directory.Exists(Tools(k))) && Os.Mark(DriverMark) == null && Os.Mark(PortMark) == null && Os.Mark(PauseMark) == null && new[] { "", "Sensors", "Frames", "Reset", "Port" }.All(k => TaskXml(k) == null); } catch (Exception) { return false; } } }
    // What a setup left behind that was cut off: its own copies of the files from before. The names are the ones that Save was given.
    static void Settle(string folder, IEnumerable<string> names) { try { FileSet.Finish(folder, names.ToArray(), false, null); } catch (Exception e) { Say("the copies of an earlier setup stay: " + e.Message); } }
    static string RemoveAlone(bool settings, bool driver, bool anyway, Action<string> step)
    {
        Again = false; bool present = Directory.Exists(To); if (present && !AppFits(true)) return Conflict; step("Removing Fire Panel"); bool wall = Full && Os.WallOn; Action back = () => { if (wall) Os.Start(Path.Combine(To, "Fire Panel Remote.exe"), "--wall"); }; int code; try { code = !Os.Admin && !driver && Bare ? 0 : Os.Admin ? Unmachine(driver, anyway) : Raise("--unadmin --owner " + Sid + " --to " + Quoted(To) + (driver ? " --driver" : "") + (anyway ? " --anyway" : "") + (Test == "" ? "" : " --test " + Test)); } catch (Win32Exception) { return "Windows did not get your permission, so nothing was removed."; }
        Say("machine part ended with " + code);
        if (code == Blocked) { back(); Again = true; return "The USB screen could not get its original driver back, so Fire Panel was not removed yet. Check that the screen is connected and close other screen programs, then press the button. If it fails again, everything else is removed."; }
        if (code == OtherOwner) return Conflict; if (code == -2 || code == Twice) return "An earlier setup is still at work. Wait a few minutes, then open this again."; if (code < 0 || code >= 512) { back(); return "Removing stopped early (" + code + "). Restart the PC, then open this again."; }
        StopApp(To); if (Test == "") try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (k != null) k.DeleteValue(RunName, false); } catch (Exception) { }
        if (present) {
        var mine = Names("app").Where(n => settings || n != "settings.ini").ToList(); mine.AddRange(new[] { "setup.log", "reset.txt.ok", "spare\\settings.ini", "spare\\fire.loop", "spare\\settings.ini.new", "spare\\fire.loop.new" }); if (settings) mine.AddRange(new[] { "look.ini", "layout-own.ini", "layout-own.ini.new", "team.ini", "team.ini.new", "place.ini", "screens.ini", "page.txt", "remote.ini", "limits.txt", "panel.log", "panel.log.old", "reset.txt", "start.ini", "this-pc.ini", "problems.txt", "updates.ini", "settings.damaged.ini" });
        bool left = false;
        mine.AddRange(new[]{"offer.ini","count.ini","update.ini",PendingFile,NoTemp}); if (Full) { Os.AtSignIn(UpdateName, null); Os.AtSignIn(AgainName, null); } Settle(To, Names("app").Where(n => n != "settings.ini").Concat(new[] { "Fire Panel Setup.exe" }));
        var versionFolders = new List<string>();
        string updates = Path.Combine(To,"updates");
        string[] programs = Apps.Select(n => n + ".exe").ToArray();
        try {
            foreach (string exe in programs) {
                mine.Add(exe + ".previous"); mine.Add(exe + ".new");
                foreach (string path in Directory.GetFiles(To,exe+".*.old")) {
                    string leaf = Path.GetFileName(path);
                    if (System.Text.RegularExpressions.Regex.IsMatch(leaf,@"\A" +
                        System.Text.RegularExpressions.Regex.Escape(exe) + @"(?:\.previous)?\.[0-9]{15,20}\.old\z",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                        mine.Add(leaf);
                }
            }
            string kept = Path.Combine(updates,"back"); if (Directory.Exists(kept) && Normal(kept)) { versionFolders.Add(kept); foreach (string n in programs) mine.Add(Path.Combine("updates","back",n)); }
            if (Directory.Exists(updates) && Normal(updates)) foreach (string folder in Directory.GetDirectories(updates)) {
                string leaf = Path.GetFileName(folder);
                Version version;
                if (!System.Version.TryParse(leaf,out version) || version.Build < 0 || version.ToString()!=leaf || !Normal(folder)) continue;
                versionFolders.Add(folder);
                foreach (string n in programs.Concat(new[]{"offer.txt"})) mine.Add(Path.Combine("updates",leaf,n));
            }
        } catch (IOException) { left = true; } catch (UnauthorizedAccessException) { left = true; }
        try { if (Normal(Path.Combine(To,"freezes"))) foreach (string x in Directory.GetFiles(Path.Combine(To, "freezes"), "freeze-*.bin")) mine.Add(Path.Combine("freezes", Path.GetFileName(x))); } catch (Exception) { }
        foreach (string n in mine) for (int i = 0; i < 8; i++) try { string target = Path.Combine(To,n); if (!Normal(Path.GetDirectoryName(target))) { left = true; break; } File.Delete(target); break; } catch (DirectoryNotFoundException) { break; } catch (Exception) { if (i == 7) left = true; else if (!Os.Pretend) Thread.Sleep(250); }
        foreach (string folder in versionFolders.Concat(new[]{updates}))
            try { if (Normal(folder)) Directory.Delete(folder,false); } catch (IOException) { } catch (UnauthorizedAccessException) { left = true; }
        foreach (string n in new[] { "spare", "freezes" }) try { Directory.Delete(Path.Combine(To, n), false); } catch (Exception) { }      // only when nothing else is in them
        if (left) return "Some selected files could not be removed. Close other programs and retry removal.";
        }
        if (Test == "")
        {
            foreach (var f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.Programs }) try { File.Delete(Path.Combine(Environment.GetFolderPath(f), "Fire Panel Remote.lnk")); File.Delete(Path.Combine(Environment.GetFolderPath(f), "Fire Panel Report.lnk")); } catch (Exception) { return "A shortcut could not be removed. Retry removal."; } try { Registry.CurrentUser.DeleteSubKeyTree(RemoveKey, false); } catch (Exception) { return "The removal entry could not be cleared. Retry removal."; }
        }
        if (!present) return Left(code);
        // The setup that runs cannot delete itself. That is done right after its window was closed. Until it is gone, the note of the owner stays, so a new installation is never refused.
        bool all = settings || !File.Exists(Path.Combine(To, "settings.ini")); string setup = Path.Combine(To, "Fire Panel Setup.exe"), mark = Path.Combine(To, OwnerFile);
        string away = Same(Me, setup) ? Aside(setup, Path.GetTempPath()) : null; if (away != null) try { if (all) File.Delete(mark); Directory.Delete(To, false); } catch (Exception) { }
        if (away != null || Same(Me, setup)) AtEnd = () => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Cleaner(away ?? setup, all && away == null ? mark : null, To)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() }).Dispose();
        else try { File.Delete(setup); if (all) File.Delete(mark); Directory.Delete(To, false); } catch (Exception) { }
        return Left(code);
    }
    internal static string Left(int code)
    {
        string t = ""; if ((code & 64) != 0) t += "The USB screen keeps the Windows driver WinUSB. If it should work with its original program again: connect it, install Fire Panel once more and remove it again. ";
        if ((code & 2) != 0) t += "The CPU temperature driver is still there. Remove PawnIO in Windows Settings under Apps. "; if ((code & 5) != 0) t += "A few small leftovers stay in Program Files or the Task Scheduler. They do nothing. "; return t == "" ? "" : "Fire Panel is gone. " + t;
    }
    // Takes away only what the setup itself put there. The driver stays when it was there before, or when other programs may need it.
    // The driver of the screen comes first. When that does not work, nothing has been removed yet and Fire Panel goes on, unless the user wants it gone anyway.
    // Everything after that is never a reason to stop: 1 a task, 2 the CPU driver, 4 a folder, 64 the driver of the screen is still there.
    internal static int Unmachine(bool driver, bool anyway, string account = null)
    {
        if (!Os.Admin) return 512; using (var only = Os.Alone()) return only == null ? Twice : UnmachineAlone(driver, anyway, account ?? Sid);
    }
    static int UnmachineAlone(bool driver, bool anyway, string account)
    {
        try { if (!MachineFits(account)) return OtherOwner; } catch (Exception) { return 514; }
        int bad = 0; bool was = false, over = false;
        try
        {
            string s = Tools("Sensors"), portExe = Path.Combine(Tools("Reset"), "PortHelper.exe"); bool ours = File.Exists(Path.Combine(s, "driver.txt")), ownPort = false;
            // The quick repair goes only when it is certain that this setup made it. A task somebody changed stays, with its program.
            if (Full && OwnPort(portExe)) try { ownPort = CompatiblePort(portExe, true); if (!ownPort) Say("the quick repair was changed by somebody and stays"); } catch (InvalidOperationException e) { Say("the quick repair stays: " + e.Message); }
            Pause(ref was); if (ownPort) Halt("Port", Tools("Reset"), "PortHelper"); if (!ConfigurePanel(true, anyway)) { if (!anyway) return Blocked; bad |= 64; }
            Halt("Sensors", s, "SensorHelper"); Halt("Frames", Tools("Frames"), "FrameHelper");
            foreach (string k in new[] { "", "Sensors", "Frames", "Reset", "Port" })
            {
                string n = TaskName(k); if (k == "Port" && !ownPort) { if (Full && OwnPort(portExe)) bad |= 1; continue; }
                if (Run("schtasks.exe", "/delete /tn \"" + n + "\" /f", 15000).Item1 != 0 && Os.TaskThere(n)) bad |= 1;
            }
            if (driver && ours && Full && Os.DriverHere) bad |= 2; // Shared driver ownership cannot be established from a historic flag.
            foreach (string part in new[] { "Frames", "Reset", "Sensors" })      // the note of who owns all this lies in the last one, and goes only when the rest is gone
            {
                string d = Tools(part); if (!Directory.Exists(d)) continue; var names = Names(part.ToLowerInvariant()); Settle(d, part == "Reset" ? names.Concat(Names("port")) : names); names.AddRange(new[] { "driver.txt", "probe.txt", "last.txt", "task.xml", "setup.log", "reset.log", "reset.log.old" }); if (part == "Reset" && ownPort) names.AddRange(new[] { "PortHelper.exe", "port.log", "port.log.old" }); names.AddRange(names.Select(n => n + ".new").ToArray());
                foreach (string n in names) for (int i = 0; i < 12; i++) try { File.Delete(Path.Combine(d, n)); break; } catch (Exception) { if (!Os.Pretend) Thread.Sleep(250); }
                if (part == "Sensors" && !(ownPort && File.Exists(portExe)) && !new[] { "Sensors", "Frames", "Reset" }.Any(k => Names(k.ToLowerInvariant()).Any(n => File.Exists(Path.Combine(Tools(k), n))))) try { File.Delete(Path.Combine(d, OwnerFile)); } catch (Exception) { } try { Directory.Delete(d, false); } catch (Exception e) { Say(part + " folder stays: " + e.Message); bad |= 4; }
            }
            if (ownPort && !File.Exists(portExe)) Os.SetMark(PortMark, null); if (Full) Os.SetMark(PauseMark, null); over = true; return bad;
        }
        catch (Exception e) { Say(e.ToString()); return 514; }
        finally { if (!over) { try { Resume(was && TaskXml("") != null); } catch (Exception e) { Say("the startup task is not back: " + e.Message); } try { File.WriteAllText(Path.Combine(Tools("Sensors"), "setup.log"), Notes.ToString()); } catch (Exception) { } } }
    }
}

sealed class SetupForm : Form
{
    static readonly Color Ground = Color.FromArgb(18, 17, 21), CardColor = Color.FromArgb(30, 28, 34), Text1 = Color.FromArgb(245, 240, 232), Text2 = Color.FromArgb(190, 182, 172), Amber = Color.FromArgb(255, 173, 70);
    readonly bool remove; readonly CheckBox usb, window, driver; readonly Button go; readonly Label state; readonly float s; bool busy, done, anyway; readonly List<Rectangle> cards = new List<Rectangle>(); Image picture;
    int P(double v) { return (int)Math.Round(v * s); }
    public SetupForm(bool remove)
    {
        this.remove = remove; using (var g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f; Text = remove ? "Remove Fire Panel" : "Fire Panel Setup, beta " + Setup.Version; BackColor = Ground; ForeColor = Text1; Font = new Font("Segoe UI", 10); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; DoubleBuffered = true; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); try { using (var i = new Icon(System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico"), 256, 256)) picture = i.ToBitmap(); } catch (Exception) { }
        int y = 118; Action<string, int> note = (t, h) => { Controls.Add(new Label { Text = t, ForeColor = Text2, BackColor = CardColor, Font = new Font("Segoe UI", 9), Location = new Point(P(54), P(y)), Size = new Size(P(500), P(h)) }); y += h; };
        Func<string, bool, CheckBox> tick = (t, on) => { var c = new CheckBox { Text = t, Checked = on, ForeColor = Text1, BackColor = CardColor, Font = new Font("Segoe UI Semibold", 10.5f), Location = new Point(P(34), P(y)), Size = new Size(P(520), P(26)), FlatStyle = FlatStyle.Standard }; Controls.Add(c); y += 27; return c; };
        int top = y; y += 12; bool found = !remove && Setup.Os.UsbHere, old = !remove && Setup.Os.OldApp, had = !remove && Setup.Os.DriverHere;
        if (remove) { usb = tick("Also delete my settings and saved places", false); note("Leave this off if you may install Fire Panel again. Saved looks are always kept.", 24); y += 8; note("Other programs may use PawnIO. To remove it separately, use Windows Settings, Apps.", 40); }
        else
        {
            string about = found ? (Setup.NeedsSwitch ? "Your screen is plugged in. Setup gives it another driver that Windows already has. The program that came with the screen then stops working with it, until you remove Fire Panel." : "Your screen is plugged in and ready.") + " Fire Panel starts with Windows on it." : Setup.Os.UsbNear ? "The USB screen plugged in is a similar model that Fire Panel cannot use yet. Showing it on your monitor works." : "No supported screen is plugged in right now. One 3.5 inch model works (sold as Turing or TURZX). Plug it in, then tick this.";
            if (old) about += " First close the program that came with the screen, and switch off its start with Windows."; usb = tick("Show it on my small USB screen", found); int high; using (var small = new Font("Segoe UI", 9)) high = TextRenderer.MeasureText(about, small, new Size(P(492), 0), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height; note(about, (int)Math.Ceiling(high / s) + 8); y += 8;
            window = tick("Show it on my monitor, in a window", !found); note("Later you can fill any monitor or extra display with it, in Settings under Screens.", 24); y += 8;
            bool weak = Setup.Os.Plain; driver = tick("Show the CPU temperature", !weak); note(weak ? "Not possible in this Windows account, because it has no admin rights. The CPU box shows the load as its large number instead." : had ? "Always on here. The driver for this is already on this PC and is used as it is." : "This loads the free driver PawnIO from its maker on GitHub and checks it. Without it, everything else still works. The anti-cheat of FACEIT may ask for its latest version.", had && !weak ? 24 : 40); if (had || weak) driver.AutoCheck = false;
        }
        y += 10; cards.Add(new Rectangle(P(16), P(top), P(568), P(y - top))); y += 14;
        state = new Label { Text = remove ? "Your games and other programs are not touched." + (Setup.Owned ? " Your USB screen gets its original driver back, so leave it plugged in." : "") : Setup.Interrupted ? "The last setup was cut off. Press Install to finish it." : Setup.Os.Plain ? "This Windows account has no admin rights. Fire Panel works here, but without the CPU temperature, the frame rate and the repair of a fully frozen USB screen. Windows asks for the password of an admin. Its daily count of how many PCs use it can be switched off." : "Windows asks once for your permission. Only the optional PawnIO driver needs internet during setup. Fire Panel can use the internet for ping, weather, updates and a daily count of how many PCs use it. Each can be switched off.", ForeColor = Text2, Location = new Point(P(20), P(y)), Size = new Size(P(390), P(114)) }; Controls.Add(state);
        go = new Button { Text = remove ? "Remove" : "Install", FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(214, 92, 22), ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 11), Location = new Point(P(424), P(y)), Size = new Size(P(160), P(44)) }; go.FlatAppearance.BorderSize = 0; go.Click += delegate { Go(); }; Controls.Add(go); AcceptButton = go; ClientSize = new Size(P(600), P(y + 124));
        FormClosing += (o, e) => { if (busy) e.Cancel = true; };
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic; if (picture != null) g.DrawImage(picture, P(18), P(16), P(84), P(84));
        TextRenderer.DrawText(g, remove ? "Remove Fire Panel" : "Fire Panel", Head, new Point(P(114), P(22)), Amber); TextRenderer.DrawText(g, remove ? "Takes Fire Panel and its helpers off this PC." : "Your PC's numbers, with real flames. On any screen.", Font, new Point(P(117), P(64)), Text1);
        foreach (var r in cards) using (var p = new GraphicsPath()) { int d = P(26); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); using (var b = new SolidBrush(CardColor)) g.FillPath(b, p); }
    }
    static readonly Font Head = new Font("Segoe UI Semibold", 21);
    // What has to be settled before Windows is asked for permission. Null when nothing stands in the way. A removal is held up only once: the second press goes through.
    internal static string Before(bool remove, bool anyway, bool usb, bool window)
    {
        if (remove)
        {
            if (anyway || !Setup.Owned) return null; if (!Setup.Os.UsbHere) return "Your USB screen is not connected. Plug it in first if you want its original driver back, then press the button. Without it, everything else is removed.";
            return Setup.Os.OldApp ? "Close the program that came with the USB screen, then press the button. If it stays open, the screen may keep its present driver." : null;
        }
        if (Setup.Os.TooOld) return "Fire Panel needs Windows 10 or 11."; if (Setup.Os.RaisedByHand) return "Close this and open it with a normal double-click, not with \"Run as administrator\". Windows asks for your permission when it is needed."; if (!usb && !window) return "Pick at least one place for it: the USB screen or a window."; if (!usb) return null;
        if (!Setup.Os.UsbHere) return "Plug in the USB screen first, or show Fire Panel on your monitor instead."; return Setup.Os.OldApp && Setup.NeedsSwitch ? "Close the program that came with the USB screen first, then press Install again." : null;
    }
    // "Remove anyway" skips the way back of the driver only while the reason is still there. Whoever plugged the screen in again gets the full removal.
    internal static bool Force(bool anyway) { return anyway && (Setup.Again || Before(true, false, false, false) != null); }
    internal void Go()
    {
        if (done) { Close(); return; } if (busy) return; string stop = Before(remove, anyway, usb.Checked, window != null && window.Checked); if (stop != null) { state.ForeColor = Amber; state.Text = stop; if (remove) { anyway = true; go.Text = "Remove anyway"; } return; }
        busy = true; go.Enabled = false; state.ForeColor = Text2; bool a = usb.Checked, b = window != null && window.Checked, c = driver != null && driver.Checked, all = remove && Force(anyway); foreach (Control k in Controls) if (k is CheckBox) k.Enabled = false; Action<string> step = t => BeginInvoke((Action)delegate { state.Text = t + "..."; });
        new Thread(delegate () { string end; try { end = remove ? Setup.Remove(a, c, all, step) : Setup.Install(a, b, c, step); } catch (Exception e) { end = "It did not work: " + e.Message; } BeginInvoke((Action)delegate { busy = false; go.Enabled = true; state.ForeColor = end == "" ? Text1 : Amber; if (remove && Setup.Again) { anyway = true; go.Text = "Remove anyway"; state.Text = end; return; } done = true; go.Text = "Close"; state.Text = end != "" ? end : remove ? "Fire Panel is gone from this PC." : "Done. Fire Panel is running. Open Fire Panel Remote on your desktop to change how it looks."; }); }) { IsBackground = true }.Start();
    }
}
