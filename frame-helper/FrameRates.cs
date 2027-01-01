using System;
using System.Collections.Generic;

// Windows present times are in hundredths of a microsecond. The event callback
// only keeps the times. All calculations below are made by the reporting thread.
internal static class FrameRates
{
    internal const long Second = 10000000L, Window = 10 * Second;

    // Select the same surface and the same last second as the original counter.
    internal static double? Fastest(Dictionary<uint, Dictionary<long, Queue<long>>> all, uint pid, long now, out long[] winner)
    {
        winner = null;
        Dictionary<long, Queue<long>> mine;
        if (pid == 0 || !all.TryGetValue(pid, out mine)) return null;
        double best = 0; long latest = 0;
        foreach (var q in mine.Values) foreach (long t in q) latest = Math.Max(latest, t);
        if (now - latest > 3 * Second) { all.Remove(pid); return null; }
        foreach (var q in mine.Values)
        {
            if (q.Count < 3) continue;
            var a = q.ToArray(); int end = a.Length - 1; long last = a[end];
            if (latest - last > Second / 2) continue;
            int first = end;
            while (first > 0 && last - a[first - 1] <= Second) first--;
            if (end - first < 2) continue;
            double span = (last - a[first]) / 1e7;
            if (span <= 0.05) continue;
            double rate = (end - first) / span;
            if (rate > best) { best = rate; winner = a; }
        }
        return best > 0 ? best : (double?)null;
    }

    // A short gap in the same game, for example one second in which another window was in front, does not start the count again,
    // and the last real value stays for up to five seconds. Another game never gets a value of the one before.
    internal sealed class Keeper
    {
        uint game; long since, seen = long.MinValue / 2, at; double? last;
        public long Since(uint pid, long now)
        {
            if (pid == 0) return now; bool on = pid == game && now >= seen && now - seen <= 5 * Second; if (!on) { since = now - Second; last = null; game = pid; } seen = now; return since;
        }
        public double? Keep(uint pid, long now, double? low)
        {
            if (pid == 0 || pid != game) return null; if (low.HasValue) { last = low; at = now; return low; } return last.HasValue && now >= at && now - at <= 5 * Second ? last : null;
        }
    }

    // The array is a private copy. Reuse its beginning for the intervals, then
    // sort outside the trace lock. Never join two surfaces or two game sessions.
    internal static double? Low(long[] times, long now, long since)
    {
        if (times == null || times.Length < 100) return null;
        // Windows hands the frames over in batches, up to more than a second late, and those of several processor cores not quite in order.
        // So they are sorted first, and the ten seconds end with the newest frame. (Until 0.25.1 one frame out of order gave "--" in the middle of a game.)
        Array.Sort(times); int end = times.Length - 1, first = 0;
        if (times[end] - now > Second || now - times[end] > 3 * Second) return null;
        long start = Math.Max(since, times[end] - Window);
        while (first <= end && times[first] < start) first++;
        int frames = end - first + 1;
        if (frames < 100) return null;
        long previous = times[first]; int count = 0;
        for (int i = first + 1; i <= end; i++)
        {
            long t = times[i]; if (t == previous) { frames--; continue; }
            times[count++] = t - previous; previous = t;
        }
        if (frames < 100) return null; Array.Sort(times, 0, count);
        int slow = Math.Max(1, frames / 100); long total = 0;
        for (int i = 0; i < slow; i++) total += times[count - 1 - i];
        double fps = slow * (double)Second / total;
        return fps > 0 && fps < 2000 ? fps : (double?)null;
    }
}
