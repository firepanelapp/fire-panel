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

    // The array is a private copy. Reuse its beginning for the intervals, then
    // sort outside the trace lock. Never join two surfaces or two game sessions.
    internal static double? Low(long[] times, long now, long since)
    {
        if (times == null || times.Length < 100) return null;
        int end = times.Length - 1, first = 0;
        if (times[end] > now || now - times[end] > Second) return null;
        long start = Math.Max(since, now - Window);
        while (first <= end && times[first] < start) first++;
        int frames = end - first + 1;
        if (frames < 100) return null;
        long previous = times[first]; int count = 0;
        for (int i = first + 1; i <= end; i++)
        {
            long t = times[i]; if (t <= previous) return null;
            times[count++] = t - previous; previous = t;
        }
        Array.Sort(times, 0, count);
        int slow = Math.Max(1, frames / 100); long total = 0;
        for (int i = 0; i < slow; i++) total += times[count - 1 - i];
        double fps = slow * (double)Second / total;
        return fps > 0 && fps < 2000 ? fps : (double?)null;
    }
}
