// Everything the owner can change in the remote: where the boxes are, colours, flames, readings, brightness, orientation.
// Kept in look.ini. Only what differs from the normal look is written, so an empty or missing file is the normal look.
// Any damaged value falls back to its normal one, so this file can never keep the display from starting.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace PanelApp
{
    public sealed class Look
    {
        public const string FileName = "look.ini";
        // The normal look. Values from settings.ini (flip, flame speed and load) take the place of these where given.
        static readonly Dictionary<string, string> Built = new Dictionary<string, string>
        {
            { "turn", "0" }, { "brightness", "100" }, { "night", "0" }, { "night_brightness", "50" }, { "night_from", "22" }, { "night_to", "7" },
            { "back", "000000" }, { "box", "000000" }, { "rim", "FF9100" }, { "title", "FFAC46" }, { "text", "FFFAF0" }, { "label", "FFC870" }, { "bar", "FFAC46" }, { "warm", "FFD040" }, { "hot", "FF5A1A" },
            { "corner", "10" }, { "border", "18" }, { "borders", "1" }, { "plain", "0" }, { "picture", "" }, { "picture_light", "80" }, { "picture_boxes", "45" },
            { "plain.back", "000000" }, { "plain.box", "15171B" }, { "plain.rim", "4A515C" }, { "plain.title", "DDE2EA" }, { "plain.text", "FFFFFF" }, { "plain.label", "B4BAC4" }, { "plain.bar", "C8CED8" }, { "plain.warm", "FFD040" }, { "plain.hot", "FF624E" }, { "plain.corner", "10" }, { "plain.border", "10" }, { "plain.borders", "1" },
            { "flames", "1" }, { "flame_file", "" }, { "flame_color", "" }, { "flame_light", "100" }, { "flame_inside", "100" }, { "flame_speed", "100" }, { "flame_speed_games", "100" }, { "flame_load", "80" }, { "flame_load_games", "45" },
            { "fahrenheit", "0" }, { "weather_celsius", "0" }, { "clock24", "0" }, { "names", "1" }, { "card", "" }, { "gpupage", "" }, { "drive", "" }, { "drive1", "" }, { "drive2", "" }, { "drive3", "" },
            { "name.cpu", "CPU" }, { "name.gpu", "GPU" }, { "name.ram", "RAM" }, { "name.net", "Network" }, { "name.disk", "" },
            { "slot.fps1", "fps" }, { "slot.lat1", "lat" }, { "slot.cpu0", "cpufan" }, { "slot.cpu1", "cpuload" }, { "slot.cpu2", "cpughz" }, { "slot.cpu3", "cpuwatts" }, { "slot.cpu4", "cpubusy" },
            { "slot.gpu0", "gpufan" }, { "slot.gpu1", "gpuload" }, { "slot.gpu2", "gpughz" }, { "slot.gpu3", "gpuwatts" }, { "slot.gpu4", "vram" },
            { "slot.ram1", "ramused" }, { "slot.ram2", "rampct" }, { "slot.net1", "down" }, { "slot.net2", "up" }, { "slot.disk1", "disktemp" }, { "slot.disk2", "diskpct" },
        };
        static readonly Dictionary<string, int[]> Range = new Dictionary<string, int[]>
        {
            { "turn", new[] { 0, 3 } }, { "brightness", new[] { 20, 100 } }, { "night_brightness", new[] { 20, 100 } }, { "night_from", new[] { 0, 23 } }, { "night_to", new[] { 0, 23 } }, { "corner", new[] { 0, 20 } }, { "border", new[] { 0, 50 } }, { "picture_light", new[] { 20, 100 } }, { "picture_boxes", new[] { 0, 90 } },
            { "flame_light", new[] { 30, 100 } }, { "flame_inside", new[] { 0, 100 } }, { "flame_speed", new[] { 50, 200 } }, { "flame_speed_games", new[] { 50, 200 } }, { "flame_load", new[] { 0, 85 } }, { "flame_load_games", new[] { 0, 85 } },
        };
        public static bool HasSlot(string k) { return Built.ContainsKey(k); }
        static readonly HashSet<string> Switches = new HashSet<string> { "borders", "night", "plain", "flames", "fahrenheit", "weather_celsius", "clock24", "names" }, Colours = new HashSet<string> { "back", "box", "rim", "title", "text", "label", "bar", "warm", "hot", "flame_color" };

        readonly Dictionary<string, string> basis = new Dictionary<string, string>(), mine = new Dictionary<string, string>();

        // Weather starts in Celsius, except where Windows is set to a country that uses Fahrenheit.
        public static bool Metric = Celsius(); static bool Celsius() { try { return RegionInfo.CurrentRegion.IsMetric; } catch (Exception) { return true; } }

        public Look() { }
        public Look(IDictionary<string, string> settings)
        {
            string v; bool speed = false; if (Metric) basis["weather_celsius"] = "1";
            if (settings.TryGetValue("flip", out v) && v.Equals("true", StringComparison.OrdinalIgnoreCase)) basis["turn"] = "1";
            foreach (var k in new[] { new[] { "flame_speed", "flame_speed" }, new[] { "flame_speed_in_games", "flame_speed_games" }, new[] { "fire_percent", "flame_load" }, new[] { "fire_percent_in_games", "flame_load_games" } })
                if (settings.TryGetValue(k[0], out v) && Right(k[1], v)) { basis[k[1]] = v; if (k[1] == "flame_speed_games") speed = true; }
            if (!speed && basis.ContainsKey("flame_speed")) basis["flame_speed_games"] = basis["flame_speed"];
        }
        public static Look Normal(string home)
        {
            var set = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try { foreach (var l in Stamina.Lines(Path.Combine(home, "settings.ini"))) { int i = l.IndexOf('='); if (i > 0 && !l.TrimStart().StartsWith("#")) set[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim(); } } catch (Exception) { }
            return new Look(set);
        }

        public Look Copy() { var l = new Look(); foreach (var p in basis) l.basis[p.Key] = p.Value; foreach (var p in mine) l.mine[p.Key] = p.Value; return l; }
        public Look Fresh() { var l = Copy(); l.mine.Clear(); return l; }

        // ---- reading and changing one value
        string Usual(string k) { string v; return basis.TryGetValue(k, out v) || Built.TryGetValue(k, out v) ? v : k.StartsWith("box.") ? Write(UsualBox(k)) : k.StartsWith("hide.") ? (k == "hide.U.0.disk" ? "1" : "0") : ""; }
        // The plain look has its own colors and box style, so going there and back changes nothing in the other one.
        public bool Plain { get { string v; return mine.TryGetValue("plain", out v) && v == "1"; } }
        string Real(string k) { return Plain && Built.ContainsKey("plain." + k) ? "plain." + k : k; }
        public string this[string k]
        {
            get { k = Real(k); string v; if (MainLine(k) && Upright && mine.TryGetValue("tall." + k, out v)) return v; return mine.TryGetValue(k, out v) ? v : Usual(k); }
            set { if (MainLine(k)) SetLine(k, value, Upright); else Raw(Real(k), value); }
        }
        // Old files use the same lines in both directions. Only a difference needs a tall override.
        static bool MainLine(string k) { return k.Length > 5 && k[4] == '.' && (k.StartsWith("slot.", StringComparison.Ordinal) || k.StartsWith("name.", StringComparison.Ordinal)) && Built.ContainsKey(k); }
        string WideLine(string k) { string v; return mine.TryGetValue(k, out v) ? v : Usual(k); }
        void SetLine(string k, string value, bool up)
        {
            if (!Right(k, value)) return;
            string other = "tall." + k, tall;
            if (!mine.TryGetValue(other, out tall)) tall = WideLine(k);
            if (up) tall = value; else Raw(k, value);
            if (tall == WideLine(k)) mine.Remove(other); else mine[other] = tall;
        }
        void Raw(string k, string value)
        {
            if (k.StartsWith("tall.", StringComparison.Ordinal)) { string line = k.Substring(5); if (MainLine(line) && Right(line, value)) mine[k] = value; return; }
            if (!Right(k, value)) return; if (value == Usual(k)) mine.Remove(k); else mine[k] = value;
        }
        public int Num(string k) { int v; return int.TryParse(this[k], out v) ? v : 0; }
        public bool Is(string k) { return this[k] == "1" && !(k == "flames" && Plain); }
        public void Put(string k, int v) { int[] r; if (Range.TryGetValue(k, out r)) v = Math.Max(r[0], Math.Min(r[1], v)); this[k] = v.ToString(CultureInfo.InvariantCulture); }
        public void Put(string k, bool on) { this[k] = on ? "1" : "0"; }
        public void Put(string k, Color c) { this[k] = Hex(c); }
        public Color Col(string k) { return Of(this[k]); }
        public static string Hex(Color c) { return (c.ToArgb() & 0xFFFFFF).ToString("X6"); }
        static Color Of(string s) { int v; return int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) ? Color.FromArgb(255, v >> 16 & 255, v >> 8 & 255, v & 255) : Color.Black; }

        static bool Right(string k, string v)
        {
            if (v == null || v.Length > 60 || v.IndexOfAny(new[] { '\r', '\n' }) >= 0) return false; int n; int[] r; if (k.StartsWith("plain.")) { if (!Built.ContainsKey(k)) return false; k = k.Substring(6); }
            if (Range.TryGetValue(k, out r)) return int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= r[0] && n <= r[1];
            if (Switches.Contains(k)) return v == "0" || v == "1";
            if (Colours.Contains(k)) return (k == "flame_color" && v == "") || (v.Length == 6 && int.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n));
            if (k == "flame_file") return v == "" || (v.EndsWith(".loop", StringComparison.OrdinalIgnoreCase) && v.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
            if (k == "picture") return Pictures.Known(v);
            if (k == "card" || k == "gpupage") return true;      // the name of a graphics card. One that is not there falls back to the strongest
            if (k.StartsWith("drive")) return Built.ContainsKey(k) && (v == "" || (v.Length == 1 && v[0] >= 'A' && v[0] <= 'Z'));
            if (k.StartsWith("name.")) return Built.ContainsKey(k) && v.Length <= 16;
            if (k.StartsWith("slot.")) return Built.ContainsKey(k) && Stats.Find(v) != null;
            if (k.StartsWith("hide.")) return Known(k) && (v == "0" || v == "1");
            if (k.StartsWith("box.")) { Rectangle b; return Known(k) && Read(v, out b); }
            return false;
        }

        // ---- the file
        public string Text()
        {
            var b = new StringBuilder("# How Fire Panel looks. Written by Fire Panel Remote (Settings). Only what differs from the normal look is listed.\r\n# Delete this file to go back to the normal look.\r\n");
            foreach (var k in mine.Keys.OrderBy(x => x, StringComparer.Ordinal)) b.Append(k).Append('=').Append(mine[k]).Append("\r\n"); return b.ToString();
        }
        public void Take(string text)
        {
            mine.Clear(); foreach (var l in text.Split('\n')) { int i = l.IndexOf('='); if (i > 0 && !l.StartsWith("#")) Raw(l.Substring(0, i).Trim(), l.Substring(i + 1).Trim()); }
        }
        public bool Same(Look o) { return o != null && Text() == o.Text(); }
        // A short mark, so the remote can see which look is on the display.
        public int Mark { get { unchecked { int h = 17; foreach (char c in Text()) h = h * 31 + c; return h == 0 ? 1 : h; } } }
        public static Look Load(string home, Look normal)
        {
            var l = normal.Fresh(); string f = Path.Combine(home, FileName); if (Stamina.There(f)) { string t = Take_(f); if (t.Length < 100000) l.Take(t); } return l;
        }
        // Reading never keeps another program from replacing or deleting the file.
        public static string Take_(string file) { return Stamina.Again(file, () => Once(file)); }
        static string Once(string file) { using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var s = new StreamReader(f, Encoding.UTF8)) return s.ReadToEnd(); }
        // First a new file, then in one go into place, so the display never reads half of it. When it is reading just now, this waits a moment, at most a second.
        public static void Put(string file, string text)
        {
                        for (int n = 0; ; n++) try { Stamina.Write(file, text, new UTF8Encoding(false), ".new"); return; } catch (Exception e) { if (n >= 40 || !(e is IOException || e is UnauthorizedAccessException)) throw; System.Threading.Thread.Sleep(25); }
        }
        public void Save(string file)
        {
            Put(file, Text());
        }

        // ---- orientation: 0 wide, 1 wide flipped, 2 tall, 3 tall flipped. None of them is upside down for an owner who mounted the screen that way
        public static readonly string[] Turns = { "Wide", "Wide (flipped)", "Tall", "Tall (flipped)" };
        public int Turn { get { return Num("turn"); } }
        public bool Upright { get { return Turn > 1; } }
        public int W { get { return Upright ? 320 : 480; } }
        public int H { get { return Upright ? 480 : 320; } }

        public int BrightnessAt(DateTime t)
        {
            if (!Is("night")) return Num("brightness"); int a = Num("night_from"), b = Num("night_to"), h = t.Hour; bool dark = a == b ? false : a < b ? h >= a && h < b : h >= a || h < b;
            return dark ? Math.Min(Num("night_brightness"), Num("brightness")) : Num("brightness");
        }

        // ---- the boxes
        static readonly string[] Main = { "time", "fps", "lat", "sky", "cpu", "gpu", "ram", "net", "disk" }, One = { "title", "clock", "body" }, Three = { "title", "clock", "drive1", "drive2", "drive3" };
        public static string[] Boxes(int page) { if (page == TeamOptions.Page) return new string[0]; return page == 0 ? Main : page == 3 ? Three : One; }
        public static string NameOf(int page, string id)
        {
            switch (id) { case "time": case "clock": return "Clock"; case "fps": return "FPS / Hz"; case "lat": return "LAT / PING"; case "sky": return "Weather"; case "cpu": return "Processor (CPU)"; case "gpu": return "Graphics card (GPU)"; case "ram": return "RAM"; case "net": return "Network"; case "disk": return "Drive"; case "title": return "Page title"; case "body": return "Readings"; }
            return "Drive " + id.Substring(5);
        }
        static Rectangle R(int x, int y, int w, int h) { return new Rectangle(x, y, w, h); }
        static Rectangle Usual(bool up, int page, string id)
        {
            // The boxes fill the whole screen, and the flames are seen through the lower ones. (The owner's wish of 28 December: the screen is small, so no strip may stay empty.)
            if (!up) switch (id)
                {
                    case "time": return R(4, 4, 112, 40); case "fps": return R(121, 4, 98, 40); case "lat": return R(224, 4, 115, 40); case "sky": return R(344, 4, 132, 40);
                    case "gpu": return R(4, 49, 233, 150); case "cpu": return R(243, 49, 233, 150);      // the owner wants the graphics card on the left
                    case "ram": return R(4, 204, 153, 112); case "net": return R(163, 204, 154, 112); case "disk": return R(323, 204, 153, 112);
                    case "title": return R(4, 4, 326, 38); case "clock": return R(336, 4, 140, 38); case "body": return R(4, 47, 472, 269); default: return R(4, 47 + (id[5] - '1') * 91, 472, 87);
                }
            switch (id)
            {
                case "time": return R(4, 4, 153, 40); case "sky": return R(163, 4, 153, 40); case "fps": return R(4, 49, 153, 40); case "lat": return R(163, 49, 153, 40);
                case "gpu": return R(4, 94, 312, 138); case "cpu": return R(4, 237, 312, 138);
                case "ram": return R(4, 380, 153, 96); case "net": return R(163, 380, 153, 96); case "disk": return R(84, 380, 153, 96);
                case "title": return R(4, 4, 196, 38); case "clock": return R(206, 4, 110, 38); case "body": return R(4, 47, 312, 429); default: return R(4, 47 + (id[5] - '1') * 145, 312, 139);
            }
        }
        static string Key(string kind, bool up, int page, string id) { return kind + (up ? ".U." : ".L.") + page + "." + id; }
        static bool Known(string k) { var p = k.Split('.'); int page; return p.Length == 4 && (p[1] == "L" || p[1] == "U") && int.TryParse(p[2], out page) && page >= 0 && page < Face.Pages && Boxes(page).Contains(p[3]); }
        static Rectangle UsualBox(string k) { var p = k.Split('.'); return Known(k) ? Usual(p[1] == "U", int.Parse(p[2]), p[3]) : Rectangle.Empty; }
        static string Write(Rectangle r) { return r.X + "," + r.Y + "," + r.Width + "," + r.Height; }
        static bool Read(string s, out Rectangle r)
        {
            r = Rectangle.Empty; var p = s.Split(','); var n = new int[4]; if (p.Length != 4) return false;
            for (int i = 0; i < 4; i++) if (!int.TryParse(p[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i]) || Math.Abs(n[i]) > 1000) return false; r = R(n[0], n[1], n[2], n[3]); return true;
        }
        public const int LeastW = 48, LeastH = 20;
        public static Rectangle Inside(Rectangle r, int w, int h)
        {
            r.Width = Math.Max(LeastW, Math.Min(w, r.Width)); r.Height = Math.Max(LeastH, Math.Min(h, r.Height)); r.X = Math.Max(0, Math.Min(w - r.Width, r.X)); r.Y = Math.Max(0, Math.Min(h - r.Height, r.Y)); return r;
        }
        public Rectangle Box(int page, string id) { Rectangle r; if (!Read(this[Key("box", Upright, page, id)], out r)) r = Usual(Upright, page, id); return Inside(r, W, H); }
        public void Put(int page, string id, Rectangle r) { this[Key("box", Upright, page, id)] = Write(Inside(r, W, H)); }
        public bool Shown(int page, string id) { return this[Key("hide", Upright, page, id)] != "1"; }
        public void Show(int page, string id, bool on) { this[Key("hide", Upright, page, id)] = on ? "0" : "1"; }
        // With a border of 0 there are no boxes at all: only the letters are left, and the whole background is seen behind them. (Asked for by the owner on 30 December 2026.)
        // With the borders switched off only the lines go. When the boxes then look exactly like what is around them, nothing of them is left either.
        public bool NoBoxes { get { return Num("border") == 0 || !Is("borders") && Col("box") == Col("back") && (Plain ? this["picture"] == "" : !Is("flames") || Num("flame_inside") == 100); } }
        // How thick the line around a box is, in tenths of a point.
        public int Line { get { return Is("borders") ? Num("border") : 0; } }
        // The color the letters stand on.
        public Color Behind { get { return Col(NoBoxes ? "back" : "box"); } }
        public Rectangle[] BoxesShown(int page) { return Boxes(page).Where(id => Shown(page, id)).Select(id => Box(page, id)).ToArray(); }
        public void UsualPage(int page) { foreach (var id in Boxes(page)) { mine.Remove(Key("box", Upright, page, id)); mine.Remove(Key("hide", Upright, page, id)); } }

        // Only the wide Main page. This same list is used for recognition, saving and restoring.
        static bool MainKey(string k) { return MainLine(k) || k.StartsWith("box.L.0.", StringComparison.Ordinal) || k.StartsWith("hide.L.0.", StringComparison.Ordinal); }
        public string MainText()
        {
            var page = new Look(); foreach (var pair in mine) if (MainKey(pair.Key)) page.mine[pair.Key] = pair.Value;
            return page.Text();
        }
        public void UseMain(string text)
        {
            var page = new Look(); page.Take(text);
            foreach (var id in Main) foreach (string kind in new[] { "box", "hide" })
            {
                string key = Key(kind, false, 0, id); Raw(key, page[key]);
            }
            foreach (var key in Built.Keys) if (MainLine(key)) SetLine(key, page.WideLine(key), false);
        }
        public const int OwnLayout = 4;
        public static readonly string[] LayoutNames = { "Current", "Gaming", "Simple", "Weather", "My own" };
        static class Layouts
        {
            internal static readonly string[] Texts = { Make(0), Make(1), Make(2), Make(3) };
            static string Make(int n)
            {
                var l = new Look();
                if (n == 1)
                {
                    l.Put(0, "time", R(4, 4, 205, 62)); l.Put(0, "sky", R(215, 4, 261, 62));
                    l.Put(0, "fps", R(4, 72, 233, 122)); l.Put(0, "lat", R(243, 72, 233, 122));
                    l.Put(0, "gpu", R(4, 200, 154, 116)); l.Put(0, "cpu", R(164, 200, 152, 116)); l.Put(0, "net", R(322, 200, 154, 116));
                    l.Raw("slot.lat1", "fpslow"); l.Raw("name.net", "Latency"); l.Raw("slot.net1", "ping"); l.Raw("slot.net2", "none");
                    l.Show(0, "ram", false); l.Show(0, "disk", false);
                }
                if (n == 2)
                {
                    l.Put(0, "gpu", R(4, 4, 233, 153)); l.Put(0, "cpu", R(243, 4, 233, 153));
                    l.Put(0, "fps", R(4, 163, 233, 153)); l.Put(0, "time", R(243, 163, 233, 153));
                    foreach (string id in new[] { "lat", "sky", "ram", "net", "disk" }) l.Show(0, id, false);
                }
                if (n == 1 || n == 2) foreach (string id in new[] { "gpu", "cpu" }) for (int i = 0; i < 5; i++) l.Raw("slot." + id + i, "none");
                if (n == 3)
                {
                    l.Put(0, "sky", R(4, 4, 472, 94)); l.Put(0, "time", R(4, 104, 472, 64));
                    l.Put(0, "fps", R(4, 174, 233, 142)); l.Put(0, "lat", R(243, 174, 233, 142));
                    l.Raw("slot.fps1", "wxnext"); l.Raw("slot.lat1", "wxrain");
                    foreach (string id in new[] { "cpu", "gpu", "ram", "net", "disk" }) l.Show(0, id, false);
                }
                return l.MainText();
            }
        }
        public static string LayoutText(int n) { return Layouts.Texts[n]; }
        public static int LayoutOf(string text) { int i = Array.IndexOf(Layouts.Texts, text); return i < 0 ? OwnLayout : i; }
        public int ReadyIndex() { return LayoutOf(MainText()); }

        // ---- flames
        // A row of colours from black to nearly white around the picked one. Every step is at least as bright as the one before.
        public double[][] Palette()
        {
            if (this["flame_color"] == "") return null; var c = Col("flame_color"); double top = Math.Max(1, Math.Max((int)c.R, Math.Max((int)c.G, (int)c.B))), r = c.R * 255 / top, g = c.G * 255 / top, b = c.B * 255 / top;
            var steps = new[] { new[] { 0, 0.0 }, new[] { 0.13, 0 }, new[] { 0.5, 0 }, new[] { 0.79, 0.02 }, new[] { 0.95, 0.12 }, new[] { 1, 0.42 }, new[] { 1, 0.72 } }; var p = new double[steps.Length][];
            for (int i = 0; i < p.Length; i++) { double k = steps[i][0], w = steps[i][1]; p[i] = new[] { r * k + (255 - r * k) * w, g * k + (255 - g * k) * w, b * k + (255 - b * k) * w }; } return p;
        }
        public void PaintFlames(int light) { var c = Face.Dimmed(Col("back"), light); var b = Face.Dimmed(Behind, light); FireLoop.Paint(Palette(), Num("flame_light") / 100.0 * light / 100.0, c.R, c.G, c.B, b.R, b.G, b.B); }

        // ---- ready-made colours
        public static readonly string[] Themes = { "Ember", "Ice", "Forest", "Violet", "Rose", "Silver" };
        static readonly string[] Parts = { "back", "box", "rim", "title", "text", "label", "bar", "flame_color" };
        static readonly string[][] Sets = {
            null, new[] { "000000", "030A12", "3CA8FF", "6CC4FF", "F2FAFF", "B4D4EC", "4CB4FF", "2C7CFF" }, new[] { "000000", "040D06", "46D06A", "7CE88C", "F4FFF2", "BCE0BE", "54D872", "2CC850" },
            new[] { "000000", "0B0514", "A864FF", "C894FF", "FAF4FF", "D6C2EE", "B070FF", "8C3CFF" }, new[] { "000000", "12040A", "FF5A94", "FF8CB4", "FFF4F8", "F0C0D0", "FF6A9E", "FF2C6E" }, new[] { "000000", "0A0A0C", "B4BAC4", "DCE2EA", "FFFFFF", "BEC4CC", "C8D0DA", "C8D4E8" } };
        public void Theme(int n) { for (int i = 0; i < Parts.Length; i++) { if (Plain && Parts[i] == "flame_color") continue; if (Sets[n] == null) mine.Remove(Real(Parts[i])); else this[Parts[i]] = Sets[n][i]; } }
        public string ThemeName(int n) { return n == 0 && Plain ? "Gray" : Themes[n]; }
        public Color[] Shades(int n) { return n == 0 && Plain ? new[] { Of(Built["plain.box"]), Of(Built["plain.rim"]), Of(Built["plain.title"]) } : Sample(n); }
        public static Color[] Sample(int n) { return Sets[n] == null ? new[] { Of(Built["box"]), Of(Built["rim"]), Of(Built["title"]) } : new[] { Of(Sets[n][1]), Of(Sets[n][7]), Of(Sets[n][3]) }; }

        static double Light(Color c) { Func<int, double> f = v => { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B); }
        public static double Contrast(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
        public double LowestContrast() { double low = 99; foreach (var k in new[] { "text", "label", "title" }) low = Math.Min(low, Contrast(Col(k), Behind)); return low; }
    }

    // The USB screen can be turned off in the settings, for whoever only wants Fire Panel on a monitor. It then shows plain black. The connection stays as it is, nothing is sent to the backlight.
    public static class UsbRest
    {
        static string file; static DateTime seen; static bool off;
        public static bool Off(string home)
        {
            try
            {
                string f = Path.Combine(home, "screens.ini"); var t = File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue; if (f == file && t == seen) return off;
                bool now = t != DateTime.MinValue && Look.Take_(f).Split('\n').Any(x => x.Trim() == "usb=0"); file = f; seen = t; off = now; return off;
            }
            catch (Exception) { return off; }
        }
        public static Look Dark(Look l)
        {
            var d = l.Copy(); d.Put("plain", false); d.Put("flames", false); d["back"] = "000000"; for (int p = 0; p < Face.Pages; p++) foreach (var id in Look.Boxes(p)) d.Show(p, id, false); return d;
        }
    }

    // Notices when look.ini was changed, and reads it. A file that cannot be read just now is tried again.
    public sealed class LookWatch
    {
        readonly string home; readonly Look normal; DateTime seen; bool any;
        public LookWatch(string home, Look normal) { this.home = home; this.normal = normal; }
        public Look Next()
        {
            try
            {
                string f = Path.Combine(home, Look.FileName); var t = File.Exists(f) ? File.GetLastWriteTimeUtc(f) : DateTime.MinValue; if (any && t == seen) return null;
                var l = Look.Load(home, normal); TeamFeed.Load(home); seen = t; any = true; return l;
            }
            catch (Exception) { return any ? null : normal.Fresh(); }
        }
    }
}
