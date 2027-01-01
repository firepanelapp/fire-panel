// Small glowing embers that rise from the flames to the top of the picture, asked for by the owner on 29 December 2026. How they move is in Embers.cs (Codex).
// They stay behind the text: never on a letter or right beside one. In the strip with the moving flames they are part of the picture that is sent anyway.
// Above it each one is a tiny piece of its own, and it is the first thing to give way when the connection is needed for something else.
using System;
using System.Collections.Generic;

namespace PanelApp
{
    // One ember above the strip: the points it covers on the screen now, and those it should cover next.
    public sealed class Spark { public readonly List<int> At = new List<int>(), Next = new List<int>(); public readonly List<ushort> Color = new List<ushort>(), NextColor = new List<ushort>(); }

    public sealed partial class Face
    {
        // The color of an empty place in a box, as the panel has it.
        ushort CardNow { get { int c = Card.ToArgb(); return Rgb565(light == 100 ? c : ((c >> 16 & 255) * light / 100 << 16) | ((c >> 8 & 255) * light / 100 << 8) | (c & 255) * light / 100); } }

        // Paints the embers into the open strip of this picture, and notes for the part above it which points each of them wants.
        public void Sparks(Dot[] dots, int count, int page, ushort[] o, Spark[] into)
        {
            Ready(page); var strip = low[page]; var area = fire[page]; var gaps = gap[page]; var g1 = glass[page]; var ground = GroundOf(page); ushort card = CardNow; int top = ch - StripH;
            for (int n = 0; n < into.Length; n++)
            {
                var s = into[n]; s.Next.Clear(); s.NextColor.Clear(); if (n >= count || dots[n].Heat < 40) continue; var d = dots[n]; float r = Math.Max(1.3f, Math.Min(2.4f, d.Size * 1.2f)); int reach = (int)Math.Ceiling(r * 1.4f), tail = (int)Math.Ceiling(r * 3f);
                // An ember passes right behind the text. Only its points beside a letter get dark, so the dark edge has the shape of the letter.
                // Until 0.23.2 the whole ember went out eight to ten points away, which left a dark box around the big numbers. (Asked for by the owner on 31 December 2026.)
                bool deep = d.Y > top + 6; bool close = Room(d.X, d.Y, o, ground, area) < 14; d.Heat = Math.Min(255, d.Heat * (deep ? 1.35f : 1.15f));
                for (int y = (int)d.Y - reach; y <= (int)d.Y + tail + 1; y++) for (int x = (int)d.X - reach; x <= (int)d.X + reach + 1; x++)
                {
                    if (x < 0 || y < 0 || x >= cw || y >= ch) continue; float dx = (x - d.X) / r, dy = (y - d.Y) / r, far = dx * dx + dy * dy * (dy < 0 ? 1f : 0.16f); int heat = (int)(d.Heat * Math.Exp(-0.9f * far));      // a short, cooler tail below, so it is seen as something that rises
                    if (heat < 45) continue; if (close && (heat = (int)(heat * Clear(x, y, o, ground, area))) < 45) continue; int i = At(x, y, turn);
                    if (y >= top) { if (!strip[i]) continue; ushort hot = FireLoop.Shade(heat, x, y, 256, g1[i]);      // full light: the flames get darker towards the top of the strip, an ember must not go out there and come back above it
                        if (FireLoop.Bright(hot) > FireLoop.Bright(o[i])) o[i] = hot; continue; }
                    bool open = gaps[i]; if (!open && (ground[i] != card || !Free(x, y, o, ground, area))) continue; s.Next.Add(i); s.NextColor.Add(FireLoop.Shade(heat, x, y, 256, !open));
                }
            }
        }
        // The picture with its embers, as it is seen on the screen: for the remote.
        public static void With(Spark[] sparks, ushort[] picture, ushort[] into) { Array.Copy(picture, into, into.Length); foreach (var s in sparks) for (int n = 0; n < s.Next.Count; n++) into[s.Next[n]] = s.NextColor[n]; }
        // A still picture gets the embers of one moment.
        public void Glowing(double seconds, int page, ushort[] o) { if (page == TeamOptions.Page || !look.Is("flames")) return; var dots = new Dot[60]; var s = new Spark[35]; for (int i = 0; i < s.Length; i++) s[i] = new Spark(); Sparks(dots, new Embers(cw, 800 - cw, s.Length, 7).Fill(seconds, dots), page, o, s); With(s, (ushort[])o.Clone(), o); }
        public int Spot(int x, int y) { return x < 0 || y < 0 || x >= cw || y >= ch ? -1 : At(x, y, turn); }
        // How far away the nearest letter is, at most fourteen points.
        float Room(float x, float y, ushort[] o, ushort[] ground, bool[] area)
        {
            int x0 = (int)Math.Round(x), y0 = (int)Math.Round(y), best = 196; for (int b = Math.Max(0, y0 - 13); b <= Math.Min(ch - 1, y0 + 13); b++) for (int a = Math.Max(0, x0 - 13); a <= Math.Min(cw - 1, x0 + 13); a++) { int far = (a - x0) * (a - x0) + (b - y0) * (b - y0); if (far >= best) continue; int i = At(a, b, turn); if (!area[i] && o[i] != ground[i]) best = far; } return (float)Math.Sqrt(best);
        }
        // How much of an ember is seen on this point: nothing on a letter or right beside it, all of it four points away.
        public static float Edge(double far) { if (far <= 1.5) return 0; float t = (float)Math.Min(1, (far - 1.5) / 2.5); return t * t * (3 - 2 * t); }
        float Clear(int x, int y, ushort[] o, ushort[] ground, bool[] area)
        {
            int best = 16; for (int b = Math.Max(0, y - 3); b <= Math.Min(ch - 1, y + 3); b++) for (int a = Math.Max(0, x - 3); a <= Math.Min(cw - 1, x + 3); a++) { int far = (a - x) * (a - x) + (b - y) * (b - y); if (far >= best) continue; int i = At(a, b, turn); if (!area[i] && o[i] != ground[i]) best = far; } return Edge(Math.Sqrt(best));
        }
        // No letter on this point or right beside it.
        bool Free(int x, int y, ushort[] o, ushort[] ground, bool[] area)
        {
            for (int b = Math.Max(0, y - 1); b <= Math.Min(ch - 1, y + 1); b++) for (int a = Math.Max(0, x - 1); a <= Math.Min(cw - 1, x + 1); a++) { int i = At(a, b, turn); if (o[i] != ground[i] && !area[i]) return false; } return true;
        }
    }

    public sealed partial class Sender
    {
        // Which points on the screen belong to an ember, above the strip.
        public readonly bool[] Sparked = new bool[Proto.W * Proto.H]; Spark[] sparks = new Spark[0]; int sparkNext; public long SparkPieces, SparkBytes;
        public int SparksShown { get { int n = 0; foreach (var s in sparks) if (s.At.Count > 0) n++; return n; } }

        // What belongs there without the ember.
        ushort Under(int i, ushort[] frame, bool[] fire) { return fire[i] || Ground == null ? frame[i] : Ground[i]; }

        // New numbers go first: an ember that is in the way of one goes at once. All: every ember goes.
        public bool SparksAway(ushort[] frame, bool[] fire, bool all)
        {
            if (!open || shown == null || failures > 0) return true; foreach (var s in sparks)
            {
                if (Halt) return true; if (s.At.Count == 0) continue; bool away = all; for (int n = 0; n < s.At.Count && !away; n++) { int i = s.At[n]; away = !fire[i] && Ground != null && Near(frame, fire, i); }
                if (!away) continue; s.Next.Clear(); s.NextColor.Clear(); if (!Move(s, frame, fire)) return false;
            }
            return true;
        }
        bool Near(ushort[] frame, bool[] fire, int i)
        {
            int x = i % Proto.W, y = i / Proto.W; for (int b = Math.Max(0, y - 1); b <= Math.Min(Proto.H - 1, y + 1); b++) for (int a = Math.Max(0, x - 1); a <= Math.Min(Proto.W - 1, x + 1); a++) { int k = b * Proto.W + a; if (frame[k] != Ground[k] && !fire[k]) return true; } return false;
        }

        // Moves at most so many of them, by turns, so each gets its share.
        public bool Sparks(Spark[] now, ushort[] frame, bool[] fire, int most)
        {
            sparks = now; if (!open || shown == null || failures > 0 || now.Length == 0) return true;
            for (int k = 0; k < now.Length && most > 0; k++)
            {
                if (Halt) return true; var s = now[sparkNext % now.Length]; sparkNext = (sparkNext + 1) % now.Length; if (s.At.Count == 0 && s.Next.Count == 0) continue; most--; if (!Move(s, frame, fire)) return false;
            }
            return true;
        }

        bool Move(Spark s, ushort[] frame, bool[] fire)
        {
            // Old points go back to what belongs there, unless something else has been drawn on them meanwhile. New points must be free: no number is changing there, and no other ember is there.
            var at = new List<int>(); var what = new List<ushort>(); var place = new Dictionary<int, int>();
            for (int n = 0; n < s.At.Count; n++) { int i = s.At[n]; if (shown[i] != s.Color[n] || taken[i]) continue; place[i] = at.Count; at.Add(i); what.Add(Under(i, frame, fire)); }
            var keep = new List<int>(); var color = new List<ushort>();
            for (int n = 0; n < s.Next.Count; n++)
            {
                int i = s.Next[n], k; bool mine = place.TryGetValue(i, out k); if (taken[i] || !mine && (Sparked[i] || !fire[i] && Ground != null && shown[i] != Ground[i])) continue;
                if (mine) what[k] = s.NextColor[n]; else { at.Add(i); what.Add(s.NextColor[n]); } keep.Add(i); color.Add(s.NextColor[n]);
            }
            int x0 = Proto.W, x1 = -1, y0 = Proto.H, y1 = -1; for (int n = 0; n < at.Count; n++) { if (shown[at[n]] == what[n]) continue; int x = at[n] % Proto.W, y = at[n] / Proto.W; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            if (x1 >= 0)
            {
                // After a pause the old and the new place can be far apart: then two pieces instead of a large one.
                bool far = (x1 - x0 + 1) * (y1 - y0 + 1) > 160; try { if (far) { var old = new List<int>(); var back = new List<ushort>(); for (int n = 0; n < at.Count; n++) { old.Add(at[n]); back.Add(what[n]); } Apart(old, back, s); } else Patch(at, what, x0, y0, x1, y1); } catch (Exception e) { Fail("drawing an ember", e); return false; }
            }
            foreach (int i in s.At) Sparked[i] = false; s.At.Clear(); s.Color.Clear(); for (int n = 0; n < keep.Count; n++) { s.At.Add(keep[n]); s.Color.Add(color[n]); Sparked[keep[n]] = true; } return true;
        }
        void Apart(List<int> at, List<ushort> what, Spark s)
        {
            var was = new HashSet<int>(s.At); for (int part = 0; part < 2; part++)
            {
                var a = new List<int>(); var w = new List<ushort>(); int x0 = Proto.W, x1 = -1, y0 = Proto.H, y1 = -1; for (int n = 0; n < at.Count; n++) { if (was.Contains(at[n]) != (part == 0) || shown[at[n]] == what[n]) continue; a.Add(at[n]); w.Add(what[n]); int x = at[n] % Proto.W, y = at[n] / Proto.W; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
                if (x1 >= 0) Patch(a, w, x0, y0, x1, y1);
            }
        }
        void Patch(List<int> at, List<ushort> what, int x0, int y0, int x1, int y1)
        {
            var r = new Rect { X = x0, Y = y0, W = x1 - x0 + 1, H = y1 - y0 + 1 }; for (int y = y0; y <= y1; y++) Array.Copy(shown, y * Proto.W + x0, mix, y * Proto.W + x0, r.W); for (int n = 0; n < at.Count; n++) mix[at[n]] = what[n]; Send(mix, r); SparkPieces++; SparkBytes += r.W * r.H * 2 + 6;
        }
    }
}
