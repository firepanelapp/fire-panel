// Help with placing boxes: where a box would sit in line with the others, and the lines that show it. (The owner, 29 December 2026: "a placement assist feature so boxes are not set mis aligned".)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace PanelApp
{
    public static class Align
    {
        public const int Border = 4;      // so far from the edge of the screen the boxes normally sit
        public struct Line { public bool Upright, Gap; public float At; public int From, To; }      // Gap: the space between two boxes, At is where across it is drawn

        // One direction at a time: x when across is true, else y.
        struct Span { public int A, Z, C, D; public Span(Rectangle r, bool across) { A = across ? r.Left : r.Top; Z = across ? r.Right : r.Bottom; C = across ? r.Top : r.Left; D = across ? r.Bottom : r.Right; } public bool Beside(Span o) { return Math.Min(D, o.D) - Math.Max(C, o.C) > 0; } public int Away(Span o) { return Math.Max(0, Math.Max(C, o.C) - Math.Min(D, o.D)); } }

        // The spaces that are used: the usual one, and those between other boxes that are next to each other.
        static Dictionary<int, double> Gaps(Span[] o, bool across)      // each with what it is worth: the more often it is used on this page, the more
        {
            var l = new Dictionary<int, double> { { across ? 6 : 5, 0.8 } }; foreach (var p in o) foreach (var q in o) { int gap = q.A - p.Z; if (gap < 2 || gap > 24 || !p.Beside(q)) continue; double had; l[gap] = l.TryGetValue(gap, out had) ? Math.Min(1.4, Math.Max(1.1, had) + 0.1) : 1.1; } return l;
        }
        // Not the nearest line wins but the place where the most fits: every line and space that fits there counts, the way to it counts a little against it.
        sealed class Best
        {
            readonly double reach; readonly Dictionary<int, double> all = new Dictionary<int, double>(); public Best(double r) { reach = r; }
            public void Try(double move, double worth) { int m = (int)Math.Round(move); if (Math.Abs(m) > reach) return; double had; all.TryGetValue(m, out had); all[m] = had + worth; }
            public int Move { get { int best = 0; double most = 0; foreach (var c in all.OrderBy(x => Math.Abs(x.Key))) { double v = c.Value - 0.9 * Math.Abs(c.Key) / reach; if (v > most) { most = v; best = c.Key; } } return best; } }
            public double Gain { get { int m = Move; double here; all.TryGetValue(0, out here); return m == 0 ? 0 : all[m] - 0.9 * Math.Abs(m) / reach - here; } }
        }
        static double Near(Span b, Span o) { return 1 / (1 + b.Away(o) / 60.0); }      // a box nearby counts more than one far away

        static int Whole(Rectangle box, Rectangle[] others, int size, bool across, double reach) { return WholeFit(box, others, size, across, reach).Move; }
        static int Edge(Rectangle box, Rectangle[] others, int size, bool across, bool first, double reach) { return EdgeFit(box, others, size, across, first, reach).Move; }
        static Best WholeFit(Rectangle box, Rectangle[] others, int size, bool across, double reach)
        {
            var b = new Span(box, across); var all = others.Select(r => new Span(r, across)).ToArray(); var best = new Best(reach); var gaps = Gaps(all, across); best.Try(Border - b.A, 1); best.Try(size - Border - b.Z, 1); best.Try(-b.A, 0.3); best.Try(size - b.Z, 0.3); best.Try((size - b.A - b.Z) / 2.0, 0.6);
            foreach (var o in all)
            {
                double near = Near(b, o); best.Try(o.A - b.A, near); best.Try(o.Z - b.Z, near); best.Try((o.A + o.Z - b.A - b.Z) / 2.0, 0.4 * near); if (!b.Beside(o)) continue;
                foreach (var gap in gaps) { best.Try(o.Z + gap.Key - b.A, gap.Value); best.Try(o.A - gap.Key - b.Z, gap.Value); }
                foreach (var q in all) if (b.Beside(q) && q.A - o.Z >= b.Z - b.A) best.Try((o.Z + q.A - b.A - b.Z) / 2.0, 1.2);      // in the middle between two boxes
            }
            return best;
        }
        static Best EdgeFit(Rectangle box, Rectangle[] others, int size, bool across, bool first, double reach)
        {
            var b = new Span(box, across); var all = others.Select(r => new Span(r, across)).ToArray(); var best = new Best(reach); int e = first ? b.A : b.Z; var gaps = Gaps(all, across); best.Try((first ? Border : size - Border) - e, 1); best.Try((first ? 0 : size) - e, 0.3);
            foreach (var o in all)
            {
                double near = Near(b, o); best.Try((first ? o.A : o.Z) - e, near); int same = o.Z - o.A; best.Try((first ? b.Z - same : b.A + same) - e, 0.3 * near);      // as wide or as high as another one
                if (b.Beside(o)) foreach (var gap in gaps) best.Try((first ? o.Z + gap.Key : o.A - gap.Key) - e, gap.Value);
            }
            return best;
        }

        // A box that is being moved.
        public static Rectangle Move(Rectangle b, Rectangle[] others, Size area, double reach)
        {
            b.X += Whole(b, others, area.Width, true, reach); b.Y += Whole(b, others, area.Height, false, reach); b.X += Whole(b, others, area.Width, true, reach); return Look.Inside(b, area.Width, area.Height);      // sideways once more, because it may have other neighbours now
        }
        // A box that is being made larger or smaller at one of its corners (0 to 3).
        public static Rectangle Resize(Rectangle b, Rectangle[] others, Size area, int corner, double reach)
        {
            bool left = corner % 2 == 0, top = corner < 2; for (int twice = 0; twice < 2; twice++) { b = Pull(b, true, left, Edge(b, others, area.Width, true, left, reach)); b = Pull(b, false, top, Edge(b, others, area.Height, false, top, reach)); } return b;
        }
        static Rectangle Pull(Rectangle b, bool across, bool first, int by)
        {
            if (by == 0) return b; int l = b.Left, t = b.Top, r = b.Right, o = b.Bottom; if (across) { if (first) l += by; else r += by; } else { if (first) t += by; else o += by; } return r - l < Look.LeastW || o - t < Look.LeastH ? b : Rectangle.FromLTRB(l, t, r, o);
        }

        // All boxes of a page: what is nearly in line is put in line, spaces that are nearly equal are made equal. What is far off stays, that was meant.
        // One change at a time, always the one that helps most: so the box that is out of place moves, and not the straight ones beside it.
        const double Worth = 0.75;
        public static Rectangle[] Tidy(Rectangle[] boxes, Size area, double reach)
        {
            var now = (Rectangle[])boxes.Clone();
            for (int step = 0; step < 80; step++)
            {
                double most = Worth; int which = -1; var to = Rectangle.Empty;
                for (int i = 0; i < now.Length; i++)
                {
                    var b = now[i]; var others = now.Where((r, n) => n != i).ToArray(); int had = others.Count(o => o.IntersectsWith(b));
                    for (int way = 0; way < 6; way++)
                    {
                        bool across = way % 2 == 0, first = way < 4; int size = across ? area.Width : area.Height; var f = way < 2 ? WholeFit(b, others, size, across, reach) : EdgeFit(b, others, size, across, first, reach); int by = f.Move; double gain = f.Gain * (way < 2 ? 1.25 : 1); if (by == 0 || gain <= most) continue;
                        var c = b; if (way > 1) c = Pull(b, across, first, by); else if (across) c.X += by; else c.Y += by; c = Look.Inside(c, area.Width, area.Height); if (c == b || others.Count(o => o.IntersectsWith(c)) > had) continue; most = gain; which = i; to = c;
                    }
                }
                if (which < 0) break; now[which] = to;
            }
            return now;
        }
        // What the box is in line with right now. Only what is really true is shown.
        public static List<Line> Lines(Rectangle box, Rectangle[] others, Size area)
        {
            var l = new List<Line>(); foreach (bool across in new[] { true, false })
            {
                var b = new Span(box, across); var all = others.Select(r => new Span(r, across)).ToArray(); int size = across ? area.Width : area.Height; var found = new Dictionary<float, int[]>();
                Action<float, Span> add = (at, o) => { int[] e; if (!found.TryGetValue(at, out e)) found[at] = e = new[] { b.C, b.D }; e[0] = Math.Min(e[0], o.C); e[1] = Math.Max(e[1], o.D); };
                foreach (var o in all) { bool one = b.A == o.A, two = b.Z == o.Z; if (one) add(b.A, o); if (two) add(b.Z, o); if (!one && !two && b.A + b.Z == o.A + o.Z) add((b.A + b.Z) / 2f, o); }
                if (b.A == Border) add(Border, b); if (b.Z == size - Border) add(size - Border, b); if (b.A + b.Z == size && b.A > Border) add(size / 2f, new Span(new Rectangle(Point.Empty, area), across));
                foreach (var f in found) l.Add(new Line { Upright = across, At = f.Key, From = f.Value[0], To = f.Value[1] });
                var gaps = Gaps(all, across); var next = new List<Span>(); foreach (var o in all) if (b.Beside(o) && !all.Any(x => x.Beside(b) && x.Beside(o) && (o.Z <= b.A ? x.A >= o.Z && x.Z <= b.A : x.A >= b.Z && x.Z <= o.A))) next.Add(o);
                Func<Span, int> space = o => o.Z <= b.A ? b.A - o.Z : o.A >= b.Z ? o.A - b.Z : -1;
                foreach (var o in next) { int gap = space(o); if (gap < 2 || !gaps.ContainsKey(gap) && !next.Any(q => space(q) == gap && q.Z <= b.A != o.Z <= b.A)) continue; l.Add(new Line { Upright = !across, Gap = true, At = (Math.Max(b.C, o.C) + Math.Min(b.D, o.D)) / 2f, From = o.Z <= b.A ? o.Z : b.Z, To = o.Z <= b.A ? b.A : o.A }); }
            }
            return l;
        }
    }
}
