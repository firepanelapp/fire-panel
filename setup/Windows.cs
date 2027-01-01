// Everything the setup asks of Windows itself, in one place. The tests put a pretend Windows here, so that every way through the setup can be tried
// without starting a program, changing a task, the registry or a driver.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

class Pc
{
    public const string Screen = @"USB\VID_1A86&PID_5722\USB35INCHIPSV2";
    const string EnumKey = @"SYSTEM\CurrentControlSet\Enum\" + Screen, Marks = @"SOFTWARE\Fire Panel\ScreenDriver", MarksAbove = @"SOFTWARE\Fire Panel";
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int what, out int value, int size, out int used);

    public virtual bool Admin { get { using (var i = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(i).IsInRole(WindowsBuiltInRole.Administrator); } }
    // An account that has no admin rights at all, not even after Windows asked. 1 means Windows has no second, stronger set of rights ready for it.
    public virtual bool Plain { get { try { if (Admin) return false; using (var i = WindowsIdentity.GetCurrent()) { int kind, used; return GetTokenInformation(i.Token, 18, out kind, 4, out used) && kind == 1; } } catch (Exception) { return false; } } }
    // The whole setup was started with "Run as administrator", on a PC where Windows keeps a weaker set of rights for everyday use. 2 means this is the strong one.
    public virtual bool RaisedByHand { get { try { using (var i = WindowsIdentity.GetCurrent()) { int kind, used; return GetTokenInformation(i.Token, 18, out kind, 4, out used) && kind == 2; } } catch (Exception) { return false; } } }
    // Windows does this once at the next sign-in. Null takes it back.
    public virtual void AtSignIn(string name, string command) { try { using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce")) if (command == null) k.DeleteValue(name, false); else k.SetValue(name, command); } catch (Exception) { } }
    public virtual string Programs { get { return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); } }
    public virtual bool LegacyInstall(string folder)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(Setup.RemoveKey))
            return key != null && String.Equals(key.GetValue("InstallLocation") as string,folder,StringComparison.OrdinalIgnoreCase)
                && String.Equals(key.GetValue("UninstallString") as string,"\"" + Path.Combine(folder,"Fire Panel Setup.exe") + "\" --remove",StringComparison.OrdinalIgnoreCase);
    }
    public virtual Version VersionOf(string program) { try { return File.Exists(program) ? System.Reflection.AssemblyName.GetAssemblyName(program).Version : null; } catch (Exception) { return null; } }
    public virtual bool Pretend { get { return false; } }

    public virtual Tuple<int, string> Run(string exe, string args, int wait)
    {
        string full = Path.IsPathRooted(exe) ? exe : Path.Combine(Environment.SystemDirectory, exe); var i = new ProcessStartInfo(full, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(full) };
        using (var p = Process.Start(i)) { var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync(); if (!p.WaitForExit(wait)) { try { p.Kill(); } catch (Exception) { } return Tuple.Create(-1, "took too long"); } return Tuple.Create(p.ExitCode, o.Result + e.Result); }
    }
    // Windows asks the user, then the same setup does the part with admin rights. Throws a Win32Exception when the user says no.
    public virtual int Raise(string exe, string args) { using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })) { if (!p.WaitForExit(900000)) return -2; return p.ExitCode; } }
    // Asks Fire Panel to finish in good order, by its own signals. Its program is not started for that: with admin rights nothing out of the user's folder may run.
    // The windows and monitors too: closing them like a person would, means "do not show this again" to Fire Panel.
    public virtual void AskToStop()
    {
        bool wall = Signal(@"Local\FirePanelWallStop"), usb = Signal(@"Global\FirePanelStop"); for (int i = 0; i < 24 && (usb && Count("Fire Panel") > 0 || wall && WallOn); i++) Thread.Sleep(250);
    }
    static bool Signal(string name) { EventWaitHandle stop; try { if (!EventWaitHandle.TryOpenExisting(name, out stop)) return false; using (stop) stop.Set(); return true; } catch (Exception) { return false; } }
    // Shown in a window or on a monitor right now.
    public virtual bool WallOn { get { Mutex m; try { if (!Mutex.TryOpenExisting(@"Local\FirePanelWall", out m)) return false; m.Dispose(); return true; } catch (Exception) { return false; } } }
    public virtual void Start(string exe, string args) { try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); } catch (Exception) { } }
    static int Count(string name) { var l = Process.GetProcessesByName(name); foreach (var p in l) p.Dispose(); return l.Length; }
    // A full reset switches the screen off and on again. It is never cut short, because the screen could stay off. False when it is still at it after a minute and a half.
    public virtual bool ResetDone() { for (int i = 0; i < 360 && Count("FirePanelReset") > 0; i++) Thread.Sleep(250); return Count("FirePanelReset") == 0; }
    // Is there a task of that name? Asked when schtasks gave no answer, so that "no answer" never passes for "not there".
    public virtual bool TaskThere(string name) { if (File.Exists(Path.Combine(Environment.SystemDirectory, "Tasks", name))) return true; using (var all = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = all.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree\" + name)) return k != null; }
    // While this is held, a Fire Panel that is started ends again at once, because it takes this for another copy of itself. Its files can then be replaced in peace.
    public virtual IDisposable KeepOut() { try { bool first; return new Mutex(true, @"Global\FirePanelSender", out first); } catch (Exception) { return null; } }
    // Only one setup at a time may work with admin rights. Null when another one still does.
    public virtual IDisposable Alone() { return Only(@"Global\FirePanelSetupAdmin"); }
    // The same for the part before and after that. Two setups side by side would replace and delete each other's files.
    public virtual IDisposable First() { return Only(@"Global\FirePanelSetupUser"); }
    static IDisposable Only(string name) { try { bool first; var m = new Mutex(true, name, out first); if (first) return m; m.Dispose(); return null; } catch (UnauthorizedAccessException) { return null; } }      // somebody else's account holds it
    public virtual bool TooOld { get { return Environment.OSVersion.Version.Major < 10; } }
    public virtual bool OldApp { get { return Count("UsbMonitor") + Count("UsbMonitorS") > 0; } }

    // Only the exact model Fire Panel knows. Others share its number, but Fire Panel would not open them.
    public virtual bool UsbHere { get { return Usb("= 'USB\\\\VID_1A86&PID_5722\\\\USB35INCHIPSV2'"); } }
    public virtual bool UsbNear { get { return Usb("LIKE 'USB\\\\VID_1A86&PID_5722%'"); } }
    static bool Usb(string which) { try { using (var q = new System.Management.ManagementObjectSearcher("SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID " + which)) using (var r = q.Get()) return r.Count > 0; } catch (Exception) { return false; } }
    // Null means the screen has no driver. Not being able to look is something else and an error, so that nobody acts on a guess.
    public virtual string UsbService { get { using (var k = Registry.LocalMachine.OpenSubKey(EnumKey)) { if (k == null) throw new InvalidOperationException("Windows has no entry for the screen."); return k.GetValue("Service") as string; } } }
    public virtual object UsbMarks { get { using (var k = Registry.LocalMachine.OpenSubKey(EnumKey + @"\Device Parameters")) return k == null ? null : k.GetValue("DeviceInterfaceGUIDs"); } }
    public virtual void Peek() { FirePanelDriver.Peek(); }
    public virtual int Switch(bool back) { return FirePanelDriver.SwitchForSetup(back); }
    public virtual bool OriginalSerial { get { return FirePanelDriver.OriginalSerial(); } }

    // Only setup's optional driver path uses the network. Each redirect is checked before a request.
    internal const int MaxDriverBytes = 8 * 1024 * 1024;
    internal static bool DriverSite(Uri u)
    {
        if (u == null || !u.IsAbsoluteUri || u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || u.UserInfo != "") return false;
        return u.Host == "github.com" || u.Host == "release-assets.githubusercontent.com" ||
               u.Host == "objects.githubusercontent.com" || u.Host == "github-releases.githubusercontent.com";
    }
    internal static void CopyDriver(Stream source, Stream target, long length, int limit)
    {
        if (length > limit || length == 0) throw new InvalidDataException("Driver size");
        byte[] block = new byte[32768]; int total = 0, read;
        while ((read = source.Read(block,0,Math.Min(block.Length,limit-total+1))) != 0) {
            if (read > limit-total) throw new InvalidDataException("Driver size");
            target.Write(block,0,read); total += read;
        }
        if (total == 0 || (length >= 0 && total != length)) throw new InvalidDataException("Incomplete driver");
    }
    public virtual void FetchDriver(Stream target)
    {
        if (!Admin || Pretend) throw new InvalidOperationException("Driver unavailable");
        var address = new Uri("https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe");
        System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType)3072;      // TLS 1.2: a program built this way would otherwise try older ones, which GitHub refuses. Asking for 1.3 fails on older Windows.
        var watch = Stopwatch.StartNew();
        for (int hop = 0; hop <= 4; hop++) {
            if (!DriverSite(address)) throw new InvalidDataException("Driver source");
            int remaining = 45000 - (int)watch.ElapsedMilliseconds;
            if (remaining <= 0) throw new TimeoutException();
            var request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(address);
            request.AllowAutoRedirect = false;
            request.Timeout = remaining; request.ReadWriteTimeout = Math.Min(10000,remaining);
            request.UserAgent = "FirePanel-Setup/0.25.1";
            using (var timer = new Timer(delegate { request.Abort(); }, null, remaining, Timeout.Infinite))
            using (var response = (System.Net.HttpWebResponse)request.GetResponse()) {
                int status = (int)response.StatusCode;
                if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308) {
                    Uri next;
                    if (!Uri.TryCreate(address,response.Headers["Location"],out next) || !DriverSite(next)) throw new InvalidDataException("Driver redirect");
                    address = next; continue;
                }
                if (status != 200) throw new InvalidDataException("Driver response");
                using (var input = response.GetResponseStream()) CopyDriver(input,target,response.ContentLength,MaxDriverBytes);
                if (watch.ElapsedMilliseconds >= 45000) throw new TimeoutException();
                return;
            }
        }
        throw new InvalidDataException("Too many redirects");
    }

    public virtual bool DriverHere { get { using (var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var s = k.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO")) return s != null; } }

    // What this setup changed on the PC, so that a removal takes back that and nothing else. Only admin rights can write it. Null takes a note away.
    public virtual string Mark(string name) { using (var k = Registry.LocalMachine.OpenSubKey(Marks)) return k == null ? null : k.GetValue(name) as string; }
    public virtual void SetMark(string name, string value)
    {
        if (value != null) { using (var k = Registry.LocalMachine.CreateSubKey(Marks)) { k.SetValue(name, value, RegistryValueKind.String); k.Flush(); } return; }
        bool empty; using (var k = Registry.LocalMachine.OpenSubKey(Marks, true)) { if (k == null) return; k.DeleteValue(name, false); empty = k.ValueCount == 0 && k.SubKeyCount == 0; }
        if (!empty) return; Registry.LocalMachine.DeleteSubKey(Marks, false); using (var k = Registry.LocalMachine.OpenSubKey(MarksAbove)) empty = k != null && k.ValueCount == 0 && k.SubKeyCount == 0; if (empty) Registry.LocalMachine.DeleteSubKey(MarksAbove, false);
    }
}
