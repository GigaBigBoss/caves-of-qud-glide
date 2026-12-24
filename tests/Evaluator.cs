namespace QudGlide.Tests;

public sealed class EvalOptions
{
    public double JumpCells = 0.9;
    public double SpikeFactor = 2.5;
    public int SpikeWindow = 3;
    public double Eps = 1e-3;
    public double TimeEps = 0.5;
    public bool RequireHooked = false;
}

public sealed class Report
{
    public readonly List<string> Samples = new();
    public readonly SortedDictionary<string, int> Violations = new();
    public readonly SortedDictionary<string, double> Metrics = new();
    public readonly SortedDictionary<string, int> SnapReasons = new();

    public int TotalViolations => Violations.Values.Sum();
    public bool Passed => TotalViolations == 0;

    public void Fail(string check, string detail)
    {
        Violations[check] = Violations.GetValueOrDefault(check) + 1;
        if (Samples.Count < 20) Samples.Add(check + ": " + detail);
    }

    public double M(string k) => Metrics.GetValueOrDefault(k);

    public string Summary()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(Passed ? "PASS" : "FAIL");
        foreach (var kv in Metrics) sb.Append(' ').Append(kv.Key).Append('=').Append(kv.Value.ToString("0.###"));
        if (SnapReasons.Count > 0) sb.Append(" snaps{").Append(string.Join(",", SnapReasons.Select(kv => kv.Key + ":" + kv.Value))).Append('}');
        foreach (var kv in Violations) sb.Append("\n  violation ").Append(kv.Key).Append(" x").Append(kv.Value);
        foreach (var s in Samples) sb.Append("\n    ").Append(s);
        return sb.ToString();
    }
}

public static class Evaluator
{
    static double Dist(double ax, double ay, double bx, double by) => Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));

    public static Report Evaluate(TraceModel m, EvalOptions opt = null)
    {
        opt ??= new EvalOptions();
        var r = new Report();
        double D = m.Meta.DurationMs;
        var prev = new Dictionary<long, TObj>();
        var series = new Dictionary<long, List<(double t, double x, double y, bool exempt)>>();
        var lastChange = new Dictionary<long, double>();
        var pendingInterp = new Dictionary<long, Queue<double>>();
        double prevT = double.NaN;
        int dist1Moves = 0, interpolated = 0, jumpFrames = 0, unhooked = 0, teleports = 0, logicalMoves = 0, objectFrames = 0;
        double maxStep = 0, maxLag = 0, maxDt = 0;

        foreach (var f in m.Frames)
        {
            double dt = double.IsNaN(prevT) ? double.PositiveInfinity : f.T - prevT;
            if (!double.IsInfinity(dt)) maxDt = Math.Max(maxDt, dt);
            var snapped = new HashSet<long>();
            var started = new HashSet<long>();
            var tooFar = new HashSet<long>();
            var removed = new HashSet<long>();
            var farMoved = new HashSet<long>();
            bool cleared = f.Zone;
            foreach (var e in f.Events)
            {
                switch (e.Kind)
                {
                    case "Snapped":
                        snapped.Add(e.Id);
                        r.SnapReasons[e.Reason] = r.SnapReasons.GetValueOrDefault(e.Reason) + 1;
                        if (e.Reason == "TooFar") tooFar.Add(e.Id);
                        break;
                    case "Removed": snapped.Add(e.Id); removed.Add(e.Id); break;
                    case "Started": started.Add(e.Id); break;
                    case "Cleared": cleared = true; break;
                }
            }

            var moved = new HashSet<long>();
            foreach (var mv in f.Moves)
            {
                logicalMoves++;
                moved.Add(mv.Id);
                lastChange[mv.Id] = f.T;
                int d = mv.Dist;
                if (d == 0) continue;
                if (d > m.Meta.MaxStep)
                {
                    teleports++;
                    farMoved.Add(mv.Id);
                    var after = f.Objects.FirstOrDefault(o => o.Id == mv.Id);
                    bool lastMove = f.Moves.LastOrDefault(x => x.Id == mv.Id) == mv;
                    if (lastMove && after != null && after.G && Dist(after.Vx, after.Vy, after.Lx, after.Ly) > opt.Eps && !cleared)
                        r.Fail("teleport-glided", $"t={f.T} id={mv.Id} d={d} drawn at ({after.Vx:0.##},{after.Vy:0.##}) not ({after.Lx},{after.Ly})");
                    continue;
                }
                dist1Moves++;
                if (!pendingInterp.TryGetValue(mv.Id, out var q)) pendingInterp[mv.Id] = q = new Queue<double>();
                q.Enqueue(f.T);
                if (!snapped.Contains(mv.Id) && !cleared && !started.Contains(mv.Id))
                    r.Fail("start-latency", $"t={f.T} id={mv.Id} step={mv.Step} eligible move did not start on the next frame");
            }

            foreach (var o in f.Objects)
            {
                objectFrames++;
                bool hasPrev = prev.TryGetValue(o.Id, out var p);
                bool logicalChanged = !hasPrev || p.Lx != o.Lx || p.Ly != o.Ly;
                if (logicalChanged)
                {
                    lastChange[o.Id] = f.T;
                    if (hasPrev && !moved.Contains(o.Id) && !cleared)
                    {
                        unhooked++;
                        if (opt.RequireHooked) r.Fail("unhooked-move", $"t={f.T} id={o.Id}");
                    }
                }
                double lag = Dist(o.Vx, o.Vy, o.Lx, o.Ly);
                maxLag = Math.Max(maxLag, lag);
                if (!o.G && lag > opt.Eps) r.Fail("convergence", $"t={f.T} id={o.Id} lag={lag:0.###} while not gliding");
                if (o.H != o.G) r.Fail("hidden-mismatch", $"t={f.T} id={o.Id} hidden={o.H} gliding={o.G}");
                double settleBound = Math.Max(Math.Max(D, m.Meta.MaxGlideMs), m.Meta.MaxWaypoints * m.Meta.MinDurationMs);
                if (lag > opt.Eps && f.T - lastChange[o.Id] > settleBound + opt.TimeEps)
                    r.Fail("settle", $"t={f.T} id={o.Id} lag={lag:0.###} {f.T - lastChange[o.Id]:0.#}ms after last logical change");
                if (!series.TryGetValue(o.Id, out var ser)) series[o.Id] = ser = new List<(double, double, double, bool)>();
                bool exempt = !hasPrev || cleared || removed.Contains(o.Id) || farMoved.Contains(o.Id) || dt > D / 2;
                ser.Add((f.T, o.Vx, o.Vy, exempt));
                if (hasPrev && o.G && p.G && o.Serial == p.Serial && o.P < p.P - 1e-4)
                    r.Fail("progress", $"t={f.T} id={o.Id} progress {p.P:0.###}->{o.P:0.###}");
                if (pendingInterp.TryGetValue(o.Id, out var pq))
                {
                    while (pq.Count > 0 && f.T - pq.Peek() > D + opt.TimeEps) pq.Dequeue();
                    if (o.G && o.P > 1e-6 && o.P < 1 - 1e-6) { interpolated += pq.Count; pq.Clear(); }
                }
                prev[o.Id] = o;
            }
            prevT = f.T;
        }

        foreach (var ser in series.Values)
        {
            int n = ser.Count;
            var step = new double[n];
            var dts = new double[n];
            var ok = new bool[n];
            for (int k = 1; k < n; k++)
            {
                ok[k] = !ser[k].exempt && ser[k].t - ser[k - 1].t <= D / 2;
                if (!ok[k]) continue;
                step[k] = Dist(ser[k].x, ser[k].y, ser[k - 1].x, ser[k - 1].y);
                dts[k] = ser[k].t - ser[k - 1].t;
                maxStep = Math.Max(maxStep, step[k]);
            }
            for (int k = 1; k < n; k++)
            {
                if (!ok[k] || step[k] <= opt.JumpCells) continue;
                double sum = 0, span = 0;
                for (int j = k - 1; j >= Math.Max(1, k - opt.SpikeWindow) && ok[j]; j--) { sum += step[j]; span += dts[j]; }
                for (int j = k + 1; j < Math.Min(n, k + 1 + opt.SpikeWindow) && ok[j]; j++) { sum += step[j]; span += dts[j]; }
                sum += step[k];
                span += dts[k];
                double expected = span <= 0 ? 0 : sum / span * dts[k];
                if (step[k] > opt.SpikeFactor * expected || span <= dts[k]) jumpFrames++;
            }
        }

        r.Metrics["frames"] = m.Frames.Count;
        r.Metrics["objectFrames"] = objectFrames;
        r.Metrics["moves"] = logicalMoves;
        r.Metrics["steps1"] = dist1Moves;
        r.Metrics["teleports"] = teleports;
        r.Metrics["interpolatedPct"] = dist1Moves == 0 ? 0 : 100.0 * interpolated / dist1Moves;
        r.Metrics["jumpFrames"] = jumpFrames;
        r.Metrics["jumpPerMille"] = objectFrames == 0 ? 0 : 1000.0 * jumpFrames / objectFrames;
        r.Metrics["maxFrameStep"] = maxStep;
        r.Metrics["maxLag"] = maxLag;
        r.Metrics["maxFrameGapMs"] = maxDt;
        r.Metrics["unhooked"] = unhooked;
        return r;
    }
}
