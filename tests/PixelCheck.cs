using System.Globalization;
using System.Text.Json;

namespace QudGlide.Tests;

public sealed class PixelLimits
{
    public double MinMirrorCorr = 0.6;
    public double MinMirrorAdvantage = 0.15;
    public int MinCropsPerSide = 3;
    public double ChangeThreshold = 25;
    public double InstantRatio = 0.8;
    public double StallMs = 50;
    public double MapChangeVisFlipFraction = 0.25;
    public double MaxInstantPct = 10;
    public int MinFadeCells = 50;
    public int MinZoneWindows = 1;
    public int MinMovingFrames = 5;
    public double MaxShiftFraction = 0.25;
    public bool RequireNight = false;
    public double MinZoneChange = 1.5;
    public int ZoneScoreFrames = 20;
    public double ZoneStartDiff = 0.5;
    public double StableTolerance = 4;
}

public static class PixelCheck
{
    const int W = 80, H = 25;

    static int[] Hex(string s)
    {
        var a = new int[s.Length / 2];
        for (int i = 0; i < a.Length; i++) a[i] = int.Parse(s.AsSpan(i * 2, 2), NumberStyles.HexNumber);
        return a;
    }

    static double Corr(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average(), sab = 0, saa = 0, sbb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            double x = a[i] - ma, y = b[i] - mb;
            sab += x * y;
            saa += x * x;
            sbb += y * y;
        }
        return saa <= 0 || sbb <= 0 ? 0 : sab / Math.Sqrt(saa * sbb);
    }

    static (int shift, double err) BestShift(int[] a, int[] b, bool alongX, int max)
    {
        int best = 0;
        double bestErr = double.MaxValue;
        for (int s = -max; s <= max; s++)
        {
            double sum = 0;
            int n = 0;
            for (int x = 0; x < W; x++)
                for (int y = 0; y < H; y++)
                {
                    int bx = alongX ? x - s : x, by = alongX ? y : y - s;
                    if (bx < 0 || bx >= W || by < 0 || by >= H) continue;
                    sum += Math.Abs(a[x * H + y] - b[bx * H + by]);
                    n++;
                }
            if (n < W * H / 3) continue;
            double err = sum / n;
            if (err < bestErr - 1e-9) { bestErr = err; best = s; }
        }
        return (best, bestErr);
    }

    public static InGameReport RunFile(string path, PixelLimits lim = null) => Run(File.ReadLines(path), lim);

    public static InGameReport Run(IEnumerable<string> lines, PixelLimits lim = null)
    {
        lim ??= new PixelLimits();
        var r = new InGameReport();
        var steps = new Dictionary<int, SortedDictionary<int, (int[] g, int px, int py, int[] vis, string lv, double t, bool zs)>>();
        var zones = new Dictionary<int, SortedDictionary<int, int[]>>();
        var zoneTimes = new List<double>();
        var left = new List<double[]>();
        var right = new List<double[]>();
        int cw = 0, ch = 0;
        long nightFrames = 0, frames = 0;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var doc = JsonDocument.Parse(line);
            var o = doc.RootElement;
            string k = o.GetProperty("k").GetString();
            int[] g = Hex(o.GetProperty("g").GetString());
            if (o.TryGetProperty("night", out var nEl) && nEl.GetInt32() == 1) nightFrames++;
            frames++;
            if (k == "crop")
            {
                int w = o.GetProperty("w").GetInt32(), h = o.GetProperty("h").GetInt32();
                if (cw == 0) { cw = w; ch = h; }
                if (w != cw || h != ch) continue;
                int dx = o.GetProperty("dx").GetInt32();
                var d = g.Select(v => (double)v).ToArray();
                if (dx < 0) left.Add(d); else if (dx > 0) right.Add(d);
                continue;
            }
            int s = o.GetProperty("s").GetInt32(), f = o.GetProperty("f").GetInt32();
            if (k == "step")
            {
                if (!steps.TryGetValue(s, out var sd)) steps[s] = sd = new SortedDictionary<int, (int[], int, int, int[], string, double, bool)>();
                string lv = o.TryGetProperty("lv", out var lvEl) ? lvEl.GetString() : "";
                int[] vis = o.TryGetProperty("vis", out var vEl) ? vEl.EnumerateArray().Select(e => e.GetInt32()).ToArray() : new[] { 0, W - 1, 0, H - 1 };
                sd[f] = (g, o.GetProperty("px").GetInt32(), o.GetProperty("py").GetInt32(), vis, lv, o.TryGetProperty("t", out var tEl) ? tEl.GetDouble() : 0.0, o.TryGetProperty("zs", out var zsEl) && zsEl.GetInt32() == 1);
            }
            else if (k == "zone")
            {
                if (!zones.TryGetValue(s, out var zd)) zones[s] = zd = new SortedDictionary<int, int[]>();
                zd[f] = g;
                if (o.TryGetProperty("t", out var ztEl)) zoneTimes.Add(ztEl.GetDouble());
            }
        }
        r.M("pixelFrames", frames);
        r.M("nightFrames", nightFrames);
        if (lim.RequireNight && nightFrames < frames * 0.9) r.Failures.Add("pixel capture was not at night");

        r.M("cropsLeft", left.Count);
        r.M("cropsRight", right.Count);
        if (left.Count < lim.MinCropsPerSide || right.Count < lim.MinCropsPerSide)
            r.Failures.Add($"not enough player tile captures after left/right steps ({left.Count}/{right.Count})");
        else
        {
            int n = cw * ch;
            double[] L = new double[n], R = new double[n], Rm = new double[n];
            foreach (var c in left) for (int i = 0; i < n; i++) L[i] += c[i] / left.Count;
            foreach (var c in right) for (int i = 0; i < n; i++) R[i] += c[i] / right.Count;
            double mirror = -1, same = -1;
            for (int dx = -3; dx <= 3; dx++)
            {
                var Rs = new double[n];
                for (int y = 0; y < ch; y++)
                    for (int x = 0; x < cw; x++)
                    {
                        int mx = cw - 1 - x + dx, sx = x + dx;
                        Rm[y * cw + x] = mx >= 0 && mx < cw ? R[y * cw + mx] : 0;
                        Rs[y * cw + x] = sx >= 0 && sx < cw ? R[y * cw + sx] : 0;
                    }
                mirror = Math.Max(mirror, Corr(L, Rm));
                same = Math.Max(same, Corr(L, Rs));
            }
            r.M("facingMirrorCorr", Math.Round(mirror, 3));
            r.M("facingSameCorr", Math.Round(same, 3));
            if (mirror < lim.MinMirrorCorr || mirror - same < lim.MinMirrorAdvantage)
                r.Failures.Add($"player tile after left steps is not the mirror of the tile after right steps (mirror {mirror:0.##}, same {same:0.##})");
        }

        long cells = 0, instant = 0, unsettled = 0, otherChanges = 0, stalledFades = 0, stepsDuringZone = 0;
        var ratios = new List<double>();
        foreach (var (serial, sd) in steps)
        {
            if (sd.Count < 18 || !sd.ContainsKey(0)) continue;
            var keys = sd.Keys.ToList();
            if (keys[^1] - keys[0] != keys.Count - 1) continue;
            double ws = sd[keys[0]].t - 50, we = sd[keys[^1]].t + 50;
            if (zoneTimes.Any(zt => zt >= ws && zt <= we) || keys.Any(kk => sd[kk].zs)) { stepsDuringZone++; continue; }
            {
                var fl = sd[keys[0]].lv;
                var ll = sd[keys[^1]].lv;
                if (fl.Length == W * H && ll.Length == W * H)
                {
                    int flips = 0;
                    for (int q = 0; q < fl.Length; q++) if (fl[q] != ll[q]) flips++;
                    if (flips > fl.Length * lim.MapChangeVisFlipFraction) { stepsDuringZone++; continue; }
                }
            }
            var first = sd[keys[0]];
            var last = sd[keys[^1]];
            int bx0 = 0, bx1 = W - 1, by0 = 0, by1 = H - 1;
            foreach (var kf in keys)
            {
                var v = sd[kf].vis;
                bx0 = Math.Max(bx0, v[0]); bx1 = Math.Min(bx1, v[1]);
                by0 = Math.Max(by0, v[2]); by1 = Math.Min(by1, v[3]);
            }
            for (int x = bx0; x <= bx1; x++)
                for (int y = by0; y <= by1; y++)
                {
                    if (Math.Abs(x - first.px) <= 1 && Math.Abs(y - first.py) <= 1) continue;
                    if (Math.Abs(x - last.px) <= 1 && Math.Abs(y - last.py) <= 1) continue;
                    int i = x * H + y;
                    double total = Math.Abs(last.g[i] - first.g[i]);
                    if (total < lim.ChangeThreshold) continue;
                    if (first.lv.Length == W * H && last.lv.Length == W * H && first.lv[i] == last.lv[i]) { otherChanges++; continue; }
                    int n2 = keys.Count;
                    if (Math.Abs(sd[keys[1]].g[i] - first.g[i]) > lim.StableTolerance
                        || Math.Abs(sd[keys[n2 - 2]].g[i] - last.g[i]) > lim.StableTolerance) { unsettled++; continue; }
                    double maxJump = 0, jumpGap = 0;
                    for (int j = 1; j < keys.Count; j++)
                    {
                        double jv = Math.Abs(sd[keys[j]].g[i] - sd[keys[j - 1]].g[i]);
                        if (jv > maxJump) { maxJump = jv; jumpGap = sd[keys[j]].t - sd[keys[j - 1]].t; }
                    }
                    double ratio = maxJump / total;
                    if (ratio > lim.InstantRatio && jumpGap > lim.StallMs) { stalledFades++; continue; }
                    cells++;
                    ratios.Add(ratio);
                    if (ratio > lim.InstantRatio)
                    {
                        instant++;
                        r.Sample($"step {serial} t={first.t:0}: tile ({x},{y}) changed {total:0} at once (max jump {maxJump:0}, gap {jumpGap:0}ms, player {first.px},{first.py}->{last.px},{last.py}, visible {first.lv[i]}->{last.lv[i]})");
                    }
                }
        }
        r.M("fadeCells", cells);
        r.M("fadeCellsCutByWindow", unsettled);
        r.M("fadeCellsAcrossStall", stalledFades);
        r.M("stepWindowsDuringMapChange", stepsDuringZone);
        r.M("nonVisibilityChanges", otherChanges);
        if (ratios.Count > 0)
        {
            ratios.Sort();
            r.M("fadeMedianMaxJump", Math.Round(ratios[ratios.Count / 2], 3));
            double pct = 100.0 * instant / cells;
            r.M("fadeInstantPct", Math.Round(pct, 2));
            if (pct > lim.MaxInstantPct) r.Failures.Add($"{pct:0.#}% of changing tiles changed in one frame (limit {lim.MaxInstantPct}%)");
        }
        if (cells < lim.MinFadeCells) r.Failures.Add($"only {cells} changing tiles captured");

        int zoneOk = 0, zoneChecked = 0;
        var maxFracs = new List<double>();
        foreach (var (serial, zd) in zones)
        {
            var keys = zd.Keys.ToList();
            if (keys.Count < 10) continue;
            var all = new List<double>();
            for (int j = 1; j < keys.Count; j++)
            {
                int[] a = zd[keys[j - 1]], b = zd[keys[j]];
                double sum = 0;
                for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
                all.Add(sum / a.Length);
            }
            int startAt = all.FindIndex(d => d >= lim.ZoneStartDiff);
            if (startAt < 0) startAt = 0;
            var diffs = all.Skip(startAt).Take(lim.ZoneScoreFrames).ToList();
            if (diffs.Count == 0) continue;
            double total = diffs.Sum(), peak = diffs.Max();
            if (total < lim.MinZoneChange) continue;
            zoneChecked++;
            int moving = diffs.Count(d => d > peak * 0.2);
            double frac = peak / total;
            maxFracs.Add(frac);
            bool ok = frac <= lim.MaxShiftFraction && moving >= lim.MinMovingFrames;
            if (ok) zoneOk++;
            else r.Sample($"map change {serial}: {frac:P0} of the on-screen change happened in one frame, {moving} frames changing");
        }
        r.M("zoneWindows", zoneChecked);
        if (maxFracs.Count > 0) r.M("zoneWorstSingleFrameShare", Math.Round(maxFracs.Max(), 3));
        r.M("zoneSmooth", zoneOk);
        if (zoneChecked < lim.MinZoneWindows) r.Failures.Add("no map-change captures");
        else if (zoneOk < zoneChecked) r.Failures.Add($"{zoneChecked - zoneOk} of {zoneChecked} map changes did not scroll smoothly on screen");
        return r;
    }
}
