// Where the weather is asked for. In this order: the place picked in the remote (place.ini), the one in settings.ini, otherwise where this PC is,
// as Windows itself knows it. Only a rounded position (about a kilometre) goes to the weather service, and it is never written to the log.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace PanelApp
{
    public sealed class Spot
    {
        public double A, B; public string Name = "", Station = "";
        public bool Same(Spot o) { return o != null && Math.Abs(A - o.A) < 0.005 && Math.Abs(B - o.B) < 0.005 && Station == o.Station; }
        public string Text { get { return N(A) + "," + N(B) + "|" + Name; } }
        public static string N(double v) { return v.ToString("0.00", CultureInfo.InvariantCulture); }
        public override string ToString() { return Name == "" ? "the picked place" : Name; }

        // "48.86,2.35" or "48.86,2.35|Paris, France". Null when it makes no sense.
        public static Spot Of(string s, string station)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 300) return null; int cut = s.IndexOf('|'); string name = cut < 0 ? "" : s.Substring(cut + 1).Trim(); var c = (cut < 0 ? s : s.Substring(0, cut)).Split(','); double a, b;
            if (c.Length != 2 || !double.TryParse(c[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out a) || !double.TryParse(c[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out b) || !(Math.Abs(a) <= 90) || !(Math.Abs(b) <= 180)) return null;
            return new Spot { A = a, B = b, Name = name, Station = station ?? "" };
        }
    }

    public static class Places
    {
        public const string FileName = "place.ini", Auto = "auto", Off = "off";
        // Empty when nothing was picked. Null when the file cannot be read just now.
        public static string Read(string file) { try { if (file == null || !Stamina.There(file)) return ""; string t = Look.Take_(file); return t.Length < 2000 ? t.Trim() : ""; } catch (Exception) { return null; } }
        public static void Save(string file, string text) { Look.Put(file, text); }

        // The towns that fit what was typed, from Open-Meteo's own list of the whole world.
        public static string Url(string typed) { return "https://geocoding-api.open-meteo.com/v1/search?count=8&language=en&format=json&name=" + Uri.EscapeDataString(typed.Trim()); }
        public static List<Spot> Found(string json)
        {
            var l = new List<Spot>(); if (json == null) return l;
            foreach (var part in json.Split(new[] { "{\"id\":" }, StringSplitOptions.None))
            {
                string name = Word(part, "name"), region = Word(part, "admin1"), land = Word(part, "country"); var a = Regex.Match(part, "\"latitude\":(-?[0-9.]+)"); var b = Regex.Match(part, "\"longitude\":(-?[0-9.]+)"); if (name == "" || !a.Success || !b.Success) continue;
                var s = Spot.Of(a.Groups[1].Value + "," + b.Groups[1].Value + "|" + name + (region == "" || region == name ? "" : ", " + region) + (land == "" ? "" : ", " + land), ""); if (s != null) l.Add(s);
            }
            return l;
        }
        static string Word(string json, string key)
        {
            var m = Regex.Match(json, "\"" + key + "\":\"([^\"]*)\""); return m.Success ? m.Groups[1].Value.Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ').Replace('\\', ' ').Trim() : "";
        }

        // Asks Windows. Null when location is switched off there, or nothing is known. It never opens a question of its own.
        public static volatile bool Denied;      // location was switched off in Windows
        public static Spot Here() { try { return Ask(); } catch (Exception) { return null; } }
        static Spot Ask()
        {
            using (var w = new System.Device.Location.GeoCoordinateWatcher(System.Device.Location.GeoPositionAccuracy.Default))
            {
                w.TryStart(true, TimeSpan.FromSeconds(15)); for (int i = 0; i < 40 && w.Position.Location.IsUnknown && w.Permission != System.Device.Location.GeoPositionPermission.Denied; i++) System.Threading.Thread.Sleep(250);
                var p = w.Position.Location; bool ok = !p.IsUnknown && !(p.HorizontalAccuracy > 100000); Denied = w.Permission == System.Device.Location.GeoPositionPermission.Denied; w.Stop(); return ok && !Denied ? Spot.Of(Spot.N(p.Latitude) + "," + Spot.N(p.Longitude), "") : null;
            }
        }
    }
}
