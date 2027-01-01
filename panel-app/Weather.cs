// Local weather: one word and the temperature, asked every ten minutes on its own thread, so a slow answer never holds anything up.
// Temperature, wind and day or night come from Open-Meteo, for any place in the world (see Place.cs). In the US the word comes from the nearest
// airport's real observation (National Weather Service) when that is recent, everywhere else from Open-Meteo. No account is needed.
using System;
using System.Globalization;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace PanelApp
{
    public sealed class Weather : IDisposable
    {
        public sealed class Now
        {
            public string Word; public double F; public DateTime Utc;
            internal DateTime First; internal double?[] Temperatures, Rain;

            // Re-evaluate the three hours at an hour boundary, even between downloads.
            public void Hours(DateTime utc, Reading r)
            {
                r.NextF = r.RainChance = null;
                if (First == DateTime.MinValue || utc < Utc || (utc - Utc).TotalMinutes >= 10) return;
                long hour = utc.Ticks / TimeSpan.TicksPerHour - First.Ticks / TimeSpan.TicksPerHour;
                if (hour < -1 || hour > 1000) return;
                int i = (int)hour + 1;
                if (Temperatures != null && i + 2 < Temperatures.Length) r.NextF = Temperatures[i + 2];
                if (Rain == null || i + 2 >= Rain.Length || !Rain[i].HasValue || !Rain[i + 1].HasValue || !Rain[i + 2].HasValue) return;
                r.RainChance = Math.Max(Rain[i].Value, Math.Max(Rain[i + 1].Value, Rain[i + 2].Value));
            }
        }
        readonly string place, station, file; readonly ManualResetEvent stop = new ManualResetEvent(false); volatile Now now; readonly Func<string, string> fetch; readonly Func<Spot> here; readonly int beat;
        // One line for the remote: which place is used, or what to do when there is none.
        public volatile string Where = ""; readonly Thread worker; public void Ended() { Dispose(); worker.Join(10000); }      // for the tests

        // place is "51.51,-0.13", empty for where this PC is, or "off". station is an airport code such as KJFK, or empty to find it.
        public Weather(string place, string station, string file) : this(place, station, file, Get, Places.Here, 3000) { }
        public Weather(string place, string station, string file, Func<string, string> fetch, Func<Spot> here, int beat)
        {
            this.place = (place ?? "").Trim(); this.station = station; this.file = file; this.fetch = fetch; this.here = here; this.beat = beat; ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;     // TLS 1.2
            worker = new Thread(delegate () { try { Work(); } finally { stop.Dispose(); } }) { IsBackground = true, Name = "weather" }; worker.Start();
        }

        // Looks every few seconds whether another place was picked, and asks for the weather every ten minutes, or every minute while there is no answer.
        void Work()
        {
            string picked = null; Spot spot = null, found = null; string airport = ""; DateTime next = DateTime.MinValue, foundAt = DateTime.MinValue;
            do
            {
                try
                {
                    string text = Places.Read(file); if (text == null) continue; if (text != picked) { picked = text; next = DateTime.MinValue; }
                    if (Steady.Now < next) continue; next = Steady.Now.AddSeconds(60);
                    if (text == Places.Off || text == "" && place.Equals("off", StringComparison.OrdinalIgnoreCase))      // nothing is asked for, not even where this PC is
                        { now = null; spot = found = null; Where = "Weather is switched off."; continue; }
                    // Windows is asked before every use, about every ten minutes: a laptop travels, and location may have been switched off meanwhile.
                    var want = text == "" ? Spot.Of(place, station) : text == Places.Auto ? null : Spot.Of(text, ""); bool own = want == null; if (!own) found = null;
                    if (own) { if (found == null || (Steady.Now - foundAt).TotalMinutes >= 9) { var h = here(); if (h != null) { found = h; foundAt = Steady.Now; } else if (found != null && (Places.Denied || (Steady.Now - foundAt).TotalHours >= 6)) found = null; /* or a laptop would show the weather of where it was yesterday */ } want = found; }
                    if (want == null) { now = null; spot = null; Where = "Windows does not share a location. Type your city, or turn on Location in Windows settings."; continue; }
                    if (!want.Same(spot)) { now = null; spot = want; airport = string.IsNullOrEmpty(want.Station) ? null : want.Station; } if (airport == null) airport = Airport(want);      // null: not known yet, because the internet did not answer. Then it is asked again next time
                    Where = own ? "Automatic: for where this PC is." : want.Name == "" ? "For the place set up on this PC." : "For " + want.Name + ".";
                    string url = "https://api.open-meteo.com/v1/forecast?latitude=" + Spot.N(want.A) + "&longitude=" + Spot.N(want.B) + "&current=temperature_2m,weather_code,is_day,wind_speed_10m,wind_gusts_10m&temperature_unit=fahrenheit&wind_speed_unit=mph&hourly=temperature_2m,precipitation_probability&forecast_days=2&timezone=GMT", seen = null;
                    try { if (Regex.IsMatch(airport ?? "", "^[A-Z0-9]{3,5}$")) seen = fetch("https://api.weather.gov/stations/" + airport + "/observations/latest"); } catch (Exception) { }
                    var n = Read(fetch(url), seen, DateTime.UtcNow); if (n != null) { now = n; next = Steady.Now.AddMinutes(10); }
                }
                catch (Exception) { }
            } while (!stop.WaitOne(beat));
        }

        // The nearest airport that reports to the US weather service. Asked only for places it can know.
        string Airport(Spot s)
        {
            if (s.A < 13 || s.A > 72 || (s.B > -64 && s.B < 144)) return "";
            try
            {
                const string site = "https://api.weather.gov/"; var m = Regex.Match(fetch(site + "points/" + s.A.ToString("0.##", CultureInfo.InvariantCulture) + "," + s.B.ToString("0.##", CultureInfo.InvariantCulture)) ?? "", "\"observationStations\"\\s*:\\s*\"([^\"]+)\"");
                if (!m.Success || !m.Groups[1].Value.StartsWith(site + "gridpoints/", StringComparison.Ordinal)) return "";
                var k = Regex.Match(fetch(m.Groups[1].Value) ?? "", "\"stationIdentifier\"\\s*:\\s*\"([A-Z0-9]{3,5})\""); return k.Success ? k.Groups[1].Value : "";
            }
            catch (Exception) { return null; }
        }

        static bool Num(string s, out double v) { return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v); }
        public static string Get(string url)
        {
            var q = (HttpWebRequest)WebRequest.Create(url); q.UserAgent = "FirePanel"; q.Timeout = q.ReadWriteTimeout = 10000; q.AllowAutoRedirect = false;
            HttpWebResponse got; try { got = (HttpWebResponse)q.GetResponse(); }
            // An answer such as "too many requests" has to be closed too, or the next two questions wait for nothing. Not found is an answer: there is nothing.
            catch (WebException e) { using (var no = e.Response as HttpWebResponse) if (no != null && no.StatusCode == HttpStatusCode.NotFound) return null; throw; }
            using (var r = got) using (var s = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
            {
                if (r.StatusCode != HttpStatusCode.OK) return null; var buf = new char[65536]; int n = 0, k; while (n < buf.Length && (k = s.Read(buf, n, buf.Length - n)) > 0) n += k; return new string(buf, 0, n);
            }
        }

        static double? Value(string json, string name) { var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*(-?[0-9.]+)"); double v; return m.Success && Num(m.Groups[1].Value, out v) ? v : (double?)null; }

        static IList ArrayOf(IDictionary<string, object> source, string key)
        {
            object value; return source.TryGetValue(key, out value) ? value as IList : null;
        }
        static double?[] Numbers(IList values, int count, double minimum, double maximum)
        {
            if (values == null || values.Count != count) return null;
            var result = new double?[count];
            for (int i = 0; i < count; i++)
            {
                object v = values[i];
                if (!(v is int || v is long || v is decimal || v is double)) continue;
                double n = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                if (n >= minimum && n <= maximum) result[i] = n;
            }
            return result;
        }
        static void Forecast(string model, Now n)
        {
            try
            {
                var parser = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 12 };
                var root = parser.DeserializeObject(model) as IDictionary<string, object>; object value;
                if (root == null || !root.TryGetValue("hourly", out value)) return;
                var hours = value as IDictionary<string, object>; if (hours == null) return;
                if (root.TryGetValue("utc_offset_seconds", out value) && (!(value is int) || (int)value != 0)) return;
                var times = ArrayOf(hours, "time"); if (times == null || times.Count < 3 || times.Count > 168) return;
                DateTime first = DateTime.MinValue;
                for (int i = 0; i < times.Count; i++)
                {
                    DateTime t;
                    if (!DateTime.TryParseExact(times[i] as string, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t) || t.Minute != 0) return;
                    if (i == 0) first = t; else if (t != first.AddHours(i)) return;
                }
                var temperatures = Numbers(ArrayOf(hours, "temperature_2m"), times.Count, -130, 140);
                var rain = Numbers(ArrayOf(hours, "precipitation_probability"), times.Count, 0, 100);
                n.Temperatures = temperatures; n.Rain = rain; n.First = first;
            }
            catch (Exception) { } // A damaged forecast must not take away the current observation.
        }

        public static Now Read(string model, string seen, DateTime utc)
        {
            if (model == null) return null; string answer = model;
            var current = Regex.Match(model, "\"current\"\\s*:\\s*\\{([^{}]*)\\}"); if (!current.Success) return null; model = current.Groups[1].Value;
            double? f = Value(model, "temperature_2m"), code = Value(model, "weather_code"), day = Value(model, "is_day"), wind = Value(model, "wind_speed_10m"), gust = Value(model, "wind_gusts_10m");
            if (!f.HasValue || !code.HasValue || f < -130 || f > 140) return null; string word = null;
            if (seen != null)
            {
                var t = Regex.Match(seen, "\"timestamp\"\\s*:\\s*\"([^\"]+)\""); var d = Regex.Match(seen, "\"textDescription\"\\s*:\\s*\"([^\"]*)\""); DateTime when;
                if (t.Success && d.Success && DateTime.TryParse(t.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out when) && Math.Abs((utc - when).TotalMinutes) <= 75) word = FromText(d.Groups[1].Value, day != 0);
            }
            if (word == null) word = FromCode((int)code.Value, day != 0);
            if ((word == "Sunny" || word == "Clear" || word == "Cloudy") && (wind >= 20 || gust >= 30)) word = "Windy";
            var n = new Now { Word = word, F = f.Value, Utc = utc };
            Forecast(answer, n); return n;
        }

        // The airport writes things like "Light Rain" or "Mostly Cloudy". Null when it says nothing usable.
        public static string FromText(string s, bool day)
        {
            s = s.ToLowerInvariant(); Func<string, bool> has = delegate (string w) { return s.IndexOf(w, StringComparison.Ordinal) >= 0; };
            if (has("hail")) return "Hailing"; if (has("thunder")) return "Stormy"; if (has("freezing rain") || has("sleet") || has("ice pellets")) return "Icy"; if (has("snow")) return "Snowing";
            if (has("drizzle") || has("light rain") || has("light shower")) return "Sprinkling"; if (has("rain") || has("shower")) return "Raining";
            if (has("fog") || has("mist")) return "Foggy"; if (has("smoke")) return "Smoky"; if (has("haze")) return "Hazy"; if (has("cloud") || has("overcast")) return "Cloudy";
            if (has("clear") || has("fair") || has("sunny")) return day ? "Sunny" : "Clear"; return has("wind") || has("breezy") ? "Windy" : null;
        }
        public static string FromCode(int c, bool day)
        {
            if (c <= 1) return day ? "Sunny" : "Clear"; if (c <= 3) return "Cloudy"; if (c == 45 || c == 48) return "Foggy"; if (c == 56 || c == 57 || c == 66 || c == 67) return "Icy";
            if (c >= 51 && c <= 55 || c == 61 || c == 80) return "Sprinkling"; if (c == 63 || c == 65 || c == 81 || c == 82) return "Raining"; if (c >= 71 && c <= 77 || c == 85 || c == 86) return "Snowing";
            if (c == 96 || c == 99) return "Hailing"; return c == 95 ? "Stormy" : "Cloudy";
        }

        // Older than an hour is not shown as if it were now.
        public Now Latest { get { var n = now; return n != null && Math.Abs((DateTime.UtcNow - n.Utc).TotalMinutes) < 60 ? n : null; } }
        public void Dispose() { try { stop.Set(); } catch (ObjectDisposedException) { } }      // the worker closes it when it ends
    }
}
