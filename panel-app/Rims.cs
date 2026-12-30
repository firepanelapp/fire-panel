// The borders of the boxes and the titles on the main page breathe with heat, asked for by the owner on 29 December 2026: slightly dark, then bright orange hot, then back.
// All of them breathe together in the colors of the flames, the boxes nearest to the fire a moment earlier. A border or a title always changes as a whole and only by a small step.
// The first version (0.20.2) sent the pieces with the largest difference first, each with its own brightness. It looked right in still pictures and glitchy in motion.
// The picture itself always holds the normal colors. The glow is a layer that is only sent.
using System;
using System.Collections.Generic;
using System.Drawing;

namespace PanelApp
{
    // One edge or corner of a border, or a part of a title: what is sent in one go.
    public sealed class Lamp { public int[] At, X, Y, Normal, Full; public float[] Cover, Down; public Rect Box; public ushort Last; public int Bytes; }
    // A whole border or a whole title. Rise: how far it has left the normal colors, so nothing jumps when the glow begins.
    public sealed class Lantern { public readonly List<Lamp> Parts = new List<Lamp>(); public bool Title, Kept, Still; public int Every = 1; public double Low, High; public double Lag, Sent = 0.5, Rise, Goal, Toward; public int Next = -1; public int Points { get { int n = 0; foreach (var l in Parts) n += l.At.Length; return n; } } }
    public sealed class LampSet { public readonly List<Lantern> All = new List<Lantern>(); public readonly bool[] Mask = new bool[Proto.W * Proto.H]; public int Pieces, Bytes; }

    public sealed partial class Face
    {
        readonly bool[][] rims = new bool[Pages][]; List<RectangleF> marks; LampSet lamps; int lampPage = -1, lampSum, lampCut; double lampForce;
        void Marked(string s, Font f, Color c, float x, float y, StringFormat sf) { if (marks != null && c == Orange && sf.Alignment == StringAlignment.Near) marks.Add(new RectangleF(offX + scale * (x - 1), offY + scale * (y + capTop * f.Size - 2), scale * (WidthOf(s, f) + 2), scale * ((capBottom - capTop + 0.24f) * f.Size + 2))); }

        // The dark, soft edge that every letter has against the flames, now also for the borders. 100 is right beside a border, from there it fades out.
        readonly byte[][] edges = new byte[Pages][];
        byte[] Edge(int n)
        {
            if (edges[n] != null) return edges[n]; var o = new byte[cw * ch]; int top = ch - StripH;
            for (int y = Math.Max(0, top - Reach); y < ch; y++) for (int x = 0; x < cw; x++) { if (!rims[n][At(x, y, turn)]) continue; for (int b = -Reach; b <= Reach; b++) for (int a = -Reach; a <= Reach; a++) { int k = (y + b) * cw + x + a; if (x + a < 0 || x + a >= cw || y + b < 0 || y + b >= ch) continue; byte v = shadow[0][(b + Reach) * (2 * Reach + 1) + a + Reach]; if (v > o[k]) o[k] = v; } }
            return edges[n] = o;
        }

        public byte[] Edges(int page) { Ready(page); return Edge(page); }
        // Null: nothing glows. The same set comes back until a title changes.
        // Coarse: fewer and larger pieces, for games.
        public LampSet Lamps(int page, ushort[] frame, double strength, bool coarse = false)
        {
            if (page != 0 || strength <= 0 || !look.Is("flames") || Light(Card) > 0.05 || marks == null) return null; Ready(page); var ground = GroundOf(page); var area = fire[page]; int sum = marks.Count;
            foreach (var m in marks) sum = unchecked(sum * 31 + m.GetHashCode());      // also where it is: a title that only moves looks the same
            foreach (var m in marks) for (int y = Math.Max(0, (int)m.Top); y < Math.Min(ch, m.Bottom); y++) for (int x = Math.Max(0, (int)m.Left); x < Math.Min(cw, m.Right); x++) { int i = At(x, y, turn); if (!area[i]) sum = unchecked(sum * 31 + frame[i]); }
            if (lamps != null && lampPage == page && lampSum == sum && lampForce == strength && lampCut == (coarse ? 90 : 60)) return lamps; bool same = lampSum == sum; int cut = coarse ? 90 : 60;
            var set = new LampSet(); int near = look.Num("corner") + 1; var rim = rims[page]; bool own = Rim != RimMark, ownTitle = Orange != Color.FromArgb(255, 172, 70); var boxes = look.BoxesShown(page);
            foreach (var r in boxes)
            {
                // From the bottom up: the heat comes from below.
                var parts = new List<Point>[8]; var side = new List<Point>[8]; for (int y = Math.Max(0, r.Y - 2); y < Math.Min(ch, r.Bottom + 2); y++) for (int x = Math.Max(0, r.X - 2); x < Math.Min(cw, r.Right + 2); x++)
                {
                    int at = At(x, y, turn); if (!rim[at] || set.Mask[at]) continue; double most = (Rim.R + (RimLow.R - Rim.R) * (y + 1.0) / (ch + 2)) * light / 100; if ((frame[at] >> 11) * 255 / 31 < most * 0.45) continue;      // the faint outer edge stays as it is
                    bool l = x < r.X + near, t = y < r.Y + near, e = x >= r.Right - near, b = y >= r.Bottom - near; int key = b ? l ? 1 : e ? 2 : 0 : t ? l ? 5 : e ? 6 : 7 : l ? 3 : 4;
                    var to = (frame[at] >> 11) * 255 / 31 < most * 0.76 ? side : parts; if (to[key] == null) to[key] = new List<Point>(); to[key].Add(new Point(x, y)); set.Mask[at] = true;
                }
                // The bright line in the middle carries the breath. The dim points beside it keep one warm color, so the line can move in steps too small to see.
                foreach (var some in new[] { parts, side }) { var one = new Lantern { Lag = Late(r), Every = 1 }; if (some == side) one.Still = true; Heat(one, 166, 255, strength); foreach (var p in some) if (p != null) foreach (var q in Cut(p, cut)) one.Parts.Add(Lit(q, frame, false, own, r.Y, r.Height)); if (one.Parts.Count > 0) set.All.Add(one); }
            }
                        foreach (var m in marks)
            {
                int n = Math.Max(1, (int)Math.Round(m.Width / 26)); var parts = new List<Point>[n]; for (int y = Math.Max(0, (int)m.Top); y < Math.Min(ch, m.Bottom); y++) for (int x = Math.Max(0, (int)m.Left); x < Math.Min(cw, m.Right); x++) { int i = At(x, y, turn); if (area[i] || frame[i] == ground[i] || set.Mask[i] || Orange.B * 2 < Orange.R && (frame[i] & 31) * 2 > (frame[i] >> 11) + 1) continue; /* only the color of the title, no white letter that comes close */ int k = Math.Min(n - 1, (int)((x - m.Left) * n / m.Width)); if (parts[k] == null) parts[k] = new List<Point>(); parts[k].Add(new Point(x, y)); set.Mask[i] = true; }
                var one = new Lantern { Title = true }; Heat(one, 190, 255, strength); foreach (var r in boxes) if (r.Contains((int)(m.X + m.Width / 2), (int)(m.Y + m.Height / 2))) one.Lag = Late(r); foreach (var p in parts) if (p != null) foreach (var q in Cut(p, cut)) one.Parts.Add(Lit(q, frame, true, ownTitle, m.Y, m.Height)); if (one.Parts.Count > 0) set.All.Add(one);
            }
            // Sent from the bottom up, neighbours one after the other, so it runs over the screen like rising heat.
            var order = new List<Lantern>(set.All); set.All.Clear(); while (order.Count > 0) { int first = 0; for (int n = 1; n < order.Count; n++) if (order[n].Lag < order[first].Lag - 0.001) first = n; set.All.Add(order[first]); order.RemoveAt(first); }
            foreach (var one in set.All) foreach (var l in one.Parts) { set.Pieces++; set.Bytes += l.Bytes; }
            // When only a title changed, the borders go on breathing where they are.
            if (lamps != null && lampPage == page && lampForce == strength) for (int n = 0; n < set.All.Count && set.All.Count == lamps.All.Count; n++) { if (!same && set.All[n].Title) continue; var a = lamps.All[n]; var b = set.All[n]; if (a.Title != b.Title || a.Every != b.Every) continue; b.Sent = a.Sent; b.Rise = a.Rise; b.Kept = true; }
            lamps = set; lampPage = page; lampSum = sum; lampForce = strength; lampCut = cut; return set;
        }
        // Cuts a piece in two as long as that leaves out enough empty points, for example around a corner.
        static List<List<Point>> Cut(List<Point> p, int gain)
        {
            var done = new List<List<Point>>(); int all = Area(p), best = all - gain; List<Point> a = null, b = null; int x0 = 9999, x1 = -1, y0 = 9999, y1 = -1; foreach (var q in p) { x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y); }
            for (int way = 0; way < 2; way++) for (int c = (way == 0 ? x0 : y0) + 1; c <= (way == 0 ? x1 : y1); c++) { var l = new List<Point>(); var r = new List<Point>(); foreach (var q in p) if ((way == 0 ? q.X : q.Y) < c) l.Add(q); else r.Add(q); if (l.Count == 0 || r.Count == 0) continue; int now = Area(l) + Area(r); if (now < best) { best = now; a = l; b = r; } }
            if (a == null) { done.Add(p); return done; } done.AddRange(Cut(a, gain)); done.AddRange(Cut(b, gain)); return done;
        }
        static int Area(List<Point> p) { int x0 = 9999, x1 = -1, y0 = 9999, y1 = -1; foreach (var q in p) { x0 = Math.Min(x0, q.X); x1 = Math.Max(x1, q.X); y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y); } return (x1 - x0 + 1) * (y1 - y0 + 1); }
        double Late(Rectangle r) { return 0.08 * (1 - (r.Y + r.Height / 2.0) / ch); }
        // One orange that only gets darker and brighter. The colors of the flames turn red when they get dark, and on the panel that looks pink.
        static void Heat(Lantern one, double low, double high, double strength)
        {
            double mid = (low + high) / 2; one.Low = mid + (low - mid) * strength; one.High = mid + (high - mid) * strength;
        }


        Lamp Lit(List<Point> p, ushort[] frame, bool title, bool own, float top, float tall)
        {
            int n = p.Count, x0 = Proto.W, x1 = -1, y0 = Proto.H, y1 = -1; var l = new Lamp { At = new int[n], X = new int[n], Y = new int[n], Normal = new int[n], Full = own ? new int[n] : null, Cover = new float[n], Down = new float[n] }; double dim = light / 100.0;
            for (int k = 0; k < n; k++)
            {
                int x = p[k].X, y = p[k].Y, i = At(x, y, turn), v = frame[i], r = (v >> 11) * 255 / 31, g = (v >> 5 & 63) * 255 / 63, b = (v & 31) * 255 / 31; l.At[k] = i; l.X[k] = x; l.Y[k] = y; l.Down[k] = Math.Max(0, Math.Min(1, (y - top) / Math.Max(1, tall))); l.Normal[k] = r << 16 | g << 8 | b;
                double down = (y + 1.0) / (ch + 2), full = title ? Orange.R : Rim.R + (RimLow.R - Rim.R) * down, most = Math.Max(1, full * dim); l.Cover[k] = (float)Math.Max(0, Math.Min(1, title ? (r - Card.R * dim) / Math.Max(1, most - Card.R * dim) : r / most));
                // With colors of their own the borders and titles keep them and only get darker and lighter.
                if (own) { var c = title ? Orange : RimLow; l.Full[k] = Mix(c.R * dim, c.G * dim, c.B * dim); double big = Math.Max(1, Math.Max((int)Orange.G, (int)Orange.B)); if (title && Orange.R < 100) l.Cover[k] = (float)Math.Max(0, Math.Min(1, Math.Max(g, b) / (big * dim))); else if (!title && RimLow.R < 100) l.Cover[k] = 1; }
                int px = i % Proto.W, py = i / Proto.W; x0 = Math.Min(x0, px); x1 = Math.Max(x1, px); y0 = Math.Min(y0, py); y1 = Math.Max(y1, py);
            }
            l.Box = new Rect { X = x0, Y = y0, W = x1 - x0 + 1, H = y1 - y0 + 1 }; l.Bytes = l.Box.W * l.Box.H * 2 + 6; l.Last = frame[l.At[n / 2]]; return l;
        }
        static int Mix(double r, double g, double b) { return (int)Math.Max(0, Math.Min(255, r)) << 16 | (int)Math.Max(0, Math.Min(255, g)) << 8 | (int)Math.Max(0, Math.Min(255, b)); }
        static readonly int[] Grain = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
        // Hotter below than above, like metal that stands in the embers.
        const double Rise = 0.10, Green = 0.55;
        // Level: 0 slightly dark, 1 bright and hot. The fine grain makes the steps smaller than the 32 shades of the screen.
        public static ushort Tone(Lantern one, Lamp l, int k, double level, double rise)
        {
            double r, g, b, cover = l.Cover[k]; int c = l.Normal[k];
            if (l.Full != null) { double v = 0.74 + 0.28 * level; int f = l.Full[k]; r = Math.Min(255, (f >> 16) * v) * cover; g = Math.Min(255, (f >> 8 & 255) * v) * cover; b = Math.Min(255, (f & 255) * v) * cover; }
            else { r = Math.Min(255, (one.Low + (one.High - one.Low) * level) * (1 + Rise * (l.Down[k] - 0.5))); g = r * Green * cover; r *= cover; b = 0; }
            r = (c >> 16) + (r - (c >> 16)) * rise; g = (c >> 8 & 255) + (g - (c >> 8 & 255)) * rise; b = (c & 255) + (b - (c & 255)) * rise; double grain = (Grain[(l.Y[k] & 3) << 2 | l.X[k] & 3] + 0.5) / 16;
            return (ushort)(Math.Min(31, (int)(r * 31 / 255 + grain)) << 11 | Math.Min(63, (int)(g * 63 / 255 + grain)) << 5 | Math.Min(31, (int)(b * 31 / 255 + grain)));
        }
    }

    public sealed partial class Sender
    {
        // Points whose color is changed by the glow. They are never seen as a number that changed.
        public bool[] Lit; public long GlowPieces, GlowBytes, GlowLooks; public double GlowBehind, GlowStep; double breath, glowCredit; Lantern burning; int glowTurn, glowRound;
        bool Own(int i) { return Sparked[i] || Lit != null && Lit[i]; }
        public double Breath { get { return breath; } }
        double Hot(Lantern one) { if (one.Still) return 0.5; double x = breath - one.Lag; x -= Math.Floor(x); x = x < 0.44 ? x / 0.88 : 0.5 + (x - 0.44) / 1.12; return 0.5 - 0.5 * Math.Cos(x * 2 * Math.PI);      /* it heats up a little faster than it cools down */ }

        // Seconds since the last turn, seconds of one breath, bytes a second for the glow, and the most in this turn.
        public bool Glow(LampSet set, double seconds, double period, int rate, int most)
        {
            if (set == null || !open || shown == null || failures > 0 || rate <= 0) return true; double behind = 0; bool there = false;
            foreach (var one in set.All)
            {
                if (one == burning) there = true; if (one.Kept) { one.Kept = false; foreach (var l in one.Parts) l.Last = shown[l.At[l.At.Length / 2]]; }
                // The picture was drawn anew in its normal colors: the glow comes back softly.
                if (one.Next < 0) foreach (var l in one.Parts) if (shown[l.At[l.At.Length / 2]] != l.Last) { foreach (var m in one.Parts) m.Last = shown[m.At[m.At.Length / 2]]; one.Rise = 0; one.Sent = Hot(one); break; }
                if (one.Every == 1) behind = Math.Max(behind, Math.Abs(Hot(one) - one.Sent));
            }
            if (!there) burning = null; GlowBehind += behind; GlowLooks++;
            // When the line is busy, the breath gets slower. It never jumps to catch up.
            breath += seconds / Math.Max(1, period) * Math.Max(0.1, Math.Min(1, (0.28 - behind) / 0.12)); glowCredit = Math.Min(rate * 0.40, glowCredit + rate * seconds);
            while (most > 0 && glowCredit > 0)
            {
                if (Halt) return true;
                if (burning == null)
                {
                    // One after the other in a steady round, so all of them take equally small steps.
                    for (int tries = 0; tries < set.All.Count * 3 && burning == null; tries++) { if (++glowTurn >= set.All.Count) { glowTurn = 0; glowRound++; } var one = set.All[glowTurn]; if ((glowTurn + glowRound) % one.Every != 0) continue; if (Math.Abs(Hot(one) - one.Sent) > 0.025 || one.Rise < 1) burning = one; } if (burning == null) return true;
                    double was = burning.Sent; burning.Goal = Math.Max(was - Leap * burning.Every, Math.Min(was + Leap * burning.Every, Hot(burning))); burning.Toward = Math.Min(1, burning.Rise + 0.2); burning.Next = 0; if (burning.Rise >= 1 && burning.Every == 1) GlowStep = Math.Max(GlowStep, Math.Abs(burning.Goal - was));
                }
                var it = burning; var p = it.Parts[it.Next]; var r = p.Box; for (int y = r.Y; y < r.Y + r.H; y++) Array.Copy(shown, y * Proto.W + r.X, mix, y * Proto.W + r.X, r.W);
                for (int k = 0; k < p.At.Length; k++) if (!taken[p.At[k]]) mix[p.At[k]] = Face.Tone(it, p, k, it.Goal, it.Toward);
                try { Send(mix, r); } catch (Exception e) { it.Next = -1; burning = null; Fail("drawing the glow", e); return false; }
                p.Last = shown[p.At[p.At.Length / 2]]; glowCredit -= p.Bytes; most -= p.Bytes; GlowBytes += p.Bytes; GlowPieces++;
                if (++it.Next >= it.Parts.Count) { it.Next = -1; it.Sent = it.Goal; it.Rise = it.Toward; burning = null; }
            }
            return true;
        }
        const double Leap = 0.10;
        // A piece of the gaps between the boxes also covers borders and embers. Those keep the color they have now.
        void Quilt(ushort[] frame, Rect r)
        {
            for (int y = r.Y; y < r.Y + r.H; y++) for (int x = r.X, i = y * Proto.W + r.X; x < r.X + r.W; x++, i++) mix[i] = Own(i) ? shown[i] : frame[i]; Send(mix, r);
        }
    }
}