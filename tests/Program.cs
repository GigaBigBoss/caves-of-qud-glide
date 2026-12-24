using QudGlide.Core;
using QudGlide.Tests;

string cmd = args.Length > 0 ? args[0] : "test";
switch (cmd)
{
    case "test":
        return Runner.Run(args.Length > 1 ? args[1] : null);
    case "pixels":
    {
        var pl = new PixelLimits { RequireNight = args.Contains("--night") };
        var pr = PixelCheck.RunFile(args[1], pl);
        Console.WriteLine(pr.Summary());
        return pr.Passed ? 0 : 1;
    }
    case "ingame":
    {
        var lim = new InGameLimits();
        int zi = Array.IndexOf(args, "--min-zone-slides");
        if (zi > 0 && zi + 1 < args.Length) lim.MinZoneSlides = int.Parse(args[zi + 1]);
        lim.ExpectFaceMovement = args.Contains("--face-movement");
        var igr = InGameCheck.RunFile(args[1], lim);
        Console.WriteLine(igr.Summary());
        var engine = Evaluator.Evaluate(TraceModel.Load(args[1]), new EvalOptions());
        Console.WriteLine("engine-level: " + engine.Summary());
        return igr.Passed ? 0 : 1;
    }
    case "eval":
    {
        var opt = new EvalOptions { RequireHooked = args.Contains("--require-hooked") };
        var report = Evaluator.Evaluate(TraceModel.Load(args[1]), opt);
        Console.WriteLine(report.Summary());
        return report.Passed ? 0 : 1;
    }
    case "sim":
    {
        var sc = SimScenario.Get(args[1]);
        int seed = args.Length > 2 ? int.Parse(args[2]) : 1;
        var res = Sim.Run(sc, seed);
        if (args.Length > 3) File.WriteAllText(args[3], res.Trace);
        Console.WriteLine($"{sc.Name} seed={seed} tick mean={res.MeanTickUs:0.0}us max={res.MaxTickUs:0.0}us");
        Console.WriteLine(res.Report.Summary());
        return res.Report.Passed ? 0 : 1;
    }
    case "jumps":
    {
        int jseed = args.Length > 2 ? int.Parse(args[2]) : 1;
        var m = args[1].StartsWith("proto-") ? ProtocolSim.Run(ProtocolScenario.Get(args[1]), jseed).Model : Sim.Run(SimScenario.Get(args[1]), jseed).Model;
        var prevById = new Dictionary<long, (TFrame f, TObj o)>();
        int shown = 0;
        for (int i = 0; i < m.Frames.Count && shown < 6; i++)
        {
            var f = m.Frames[i];
            foreach (var o in f.Objects)
            {
                if (prevById.TryGetValue(o.Id, out var p) && f.T - p.f.T <= m.Meta.DurationMs / 2 && !f.Zone && !f.Events.Any(e => e.Id == o.Id && e.Kind == "Removed") && !f.Moves.Any(x => x.Id == o.Id && x.Dist > 1))
                {
                    double step = Math.Sqrt(Math.Pow(o.Vx - p.o.Vx, 2) + Math.Pow(o.Vy - p.o.Vy, 2));
                    if (step > (args.Length > 3 ? double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture) : 1.2))
                    {
                        shown++;
                        Console.WriteLine($"JUMP id={o.Id} step={step:0.###} dt={f.T - p.f.T:0.#}");
                        for (int k = Math.Max(0, i - 8); k <= i; k++)
                        {
                            var fk = m.Frames[k];
                            var ok = fk.Objects.FirstOrDefault(x => x.Id == o.Id);
                            var evs = string.Join(" ", fk.Events.Where(e => e.Id == o.Id).Select(e => $"{e.Kind}/{e.Reason}#{e.Serial}"));
                            var mvs = string.Join(" ", fk.Moves.Where(x => x.Id == o.Id).Select(x => $"({x.Fx},{x.Fy})->({x.Tx},{x.Ty})@{x.T:0.#}"));
                            Console.WriteLine($"  t={fk.T:0.#} L=({ok?.Lx},{ok?.Ly}) V=({ok?.Vx:0.###},{ok?.Vy:0.###}) g={ok?.G} s={ok?.Serial} p={ok?.P:0.###} {evs} {mvs}");
                        }
                        break;
                    }
                }
            }
            foreach (var o in f.Objects) prevById[o.Id] = (f, o);
        }
        return 0;
    }
    case "frame":
    {
        var m = ProtocolSim.Run(ProtocolScenario.Get(args[1]), int.Parse(args[2])).Model;
        double at = double.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
        foreach (var f in m.Frames.Where(f => Math.Abs(f.T - at) < 40))
            Console.WriteLine($"t={f.T:0.##} zone={f.Zone} events={string.Join(",", f.Events.GroupBy(e => e.Kind).Select(g => g.Key + ":" + g.Count()))} moves={f.Moves.Count} objs={f.Objects.Count} gliding={f.Objects.Count(o => o.G)}");
        return 0;
    }
    case "external":
        return DebugCommands.ExternalSnaps(args[1], args.Length > 2 ? int.Parse(args[2]) : 1);
    case "report":
    {
        int seeds = args.Length > 1 ? int.Parse(args[1]) : 5;
        foreach (var sc in SimScenario.All)
            for (int s = 1; s <= seeds; s++)
            {
                var res = Sim.Run(sc, s);
                Console.WriteLine($"{sc.Name,-12} seed={s} tick={res.MeanTickUs:0.0}/{res.MaxTickUs:0.0}us {res.Report.Summary()}");
            }
        return 0;
    }
    default:
        Console.Error.WriteLine("usage: test [filter] | eval <trace.jsonl> [--require-hooked] | sim <scenario> [seed] [out] | report [seeds]");
        return 2;
}
