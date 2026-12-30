// Takes everything out of a report that tells who or where somebody is, as far as a program can recognize it.
// Fire Panel and its Setup both use this file, so both reports leave out the same things.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PanelApp
{
    public static class Discreet
    {
        public static string Clean(string s, IEnumerable<string> secrets)
        {
            var l = new List<string>(); string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); l.Add(user); l.Add(user.Replace('\\', '/')); l.Add(Path.GetFileName(user)); l.Add(Environment.UserName); l.Add(Environment.MachineName); l.Add(Environment.UserDomainName); if (secrets != null) l.AddRange(secrets); l.RemoveAll(x => x == null || x.Trim().Length < 3); l.Sort((a, b) => b.Length.CompareTo(a.Length));
            s = Regex.Replace(s, @"-?\d{1,3}\.\d{2,}\s*[,;|]\s*-?\d{1,3}\.\d{2,}", "[place]"); l.RemoveAll(x => Regex.IsMatch(x, @"^[-\d.,\s]+$"));      // the place first, before a part of it is taken out
            s = Regex.Replace(s, @"[\w.+-]+@[\w-]+\.[\w.-]+", "[mail]"); s = Regex.Replace(s, @"(?<![\w:])([0-9A-F]{2}[:-]){5}[0-9A-F]{2}(?![\w:])", "[address]", RegexOptions.IgnoreCase); s = Regex.Replace(s, @"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.])", "[ip]"); s = Regex.Replace(s, @"(?<![\w:])(?:[0-9a-f]{1,4}:){3,7}[0-9a-f]{0,4}(?![\w:])|(?<![\w:])(?:[0-9a-f]{1,4}:)+:[0-9a-f:]*|(?<![\w:])::[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*(?!\w)", "[ip]", RegexOptions.IgnoreCase);
            // whole addresses first, or a name taken out of one would leave the rest of it
            foreach (string x in l) s = Regex.Replace(s, Regex.Escape(x.Trim()), "[...]", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"S-1-5-21-[\d-]+", "[user]");
        }
        static List<string> Lines(string file) { var l = new List<string>(); for (int i = 0; i < 10; i++) try { using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f)) { string x; while ((x = r.ReadLine()) != null) l.Add(x); return l; } } catch (FileNotFoundException) { return l; } catch (DirectoryNotFoundException) { return l; } catch (IOException) { l.Clear(); System.Threading.Thread.Sleep(50); } catch (UnauthorizedAccessException) { return l; } return l; }
        // The town is chosen by the owner, so its name counts as personal too, and so do the names of pictures.
        public static List<string> Secrets(string home)
        {
            var l = new List<string>(); foreach (string f in new[] { "place.ini", "settings.ini" }) foreach (string x in Lines(Path.Combine(home, f))) if (f != "settings.ini" || x.StartsWith("weather_", StringComparison.Ordinal)) foreach (string p in x.Substring(f == "settings.ini" ? x.IndexOf('=') + 1 : 0).Split('|')) { l.Add(p); int c = p.IndexOf(','); if (c > 2) l.Add(p.Substring(0, c)); }
            foreach (string x in Lines(Path.Combine(home, "look.ini"))) if (x.StartsWith("picture=", StringComparison.Ordinal) && x.Length > 9 && x[8] != '@') { l.Add(x.Substring(8)); l.Add(x.Substring(8, x.LastIndexOf('.') > 8 ? x.LastIndexOf('.') - 8 : x.Length - 8)); }
            l.RemoveAll(x => x.Trim().Length < 4 || x.Trim() == "auto"); return l;
        }
    }
}