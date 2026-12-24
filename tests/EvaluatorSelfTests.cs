using QudGlide.Core;

namespace QudGlide.Tests;

public static class EvaluatorSelfTests
{
    static TraceModel Fresh(string scenario = "step", int seed = 11, GlideSettings s = null) => Sim.Run(SimScenario.Get(scenario), seed, s).Model;

    static void ExpectViolation(TraceModel m, string check, EvalOptions opt = null)
    {
        var r = Evaluator.Evaluate(m, opt);
        Check.True(r.Violations.ContainsKey(check), $"expected '{check}' to be flagged; got: {r.Summary()}");
    }

    static IEnumerable<(TFrame f, TObj o)> GlidingSamples(TraceModel m) =>
        m.Frames.SelectMany(f => f.Objects.Where(o => o.G && o.P > 0.2 && o.P < 0.8).Select(o => (f, o)));

    [Test]
    public static void CleanTracePasses()
    {
        var r = Evaluator.Evaluate(Fresh());
        Check.True(r.Passed, r.Summary());
    }

    [Test]
    public static void VanillaBehaviourScoresZeroInterpolation()
    {
        var r = Evaluator.Evaluate(Fresh(s: new GlideSettings { Enabled = false }));
        Check.True(r.Passed, "vanilla is self-consistent: " + r.Summary());
        Check.Eq(r.M("interpolatedPct"), 0.0, "no interpolation");
        Check.True(r.M("jumpFrames") > 0, "vanilla jumps are counted");
    }

    [Test]
    public static void FlagsHiddenMismatch()
    {
        var m = Fresh();
        GlidingSamples(m).First().o.H = false;
        ExpectViolation(m, "hidden-mismatch");
    }

    [Test]
    public static void FlagsVisualOffTileWhenNotGliding()
    {
        var m = Fresh();
        var (_, o) = GlidingSamples(m).First();
        o.G = false; o.H = false;
        ExpectViolation(m, "convergence");
    }

    [Test]
    public static void FlagsStuckSprite()
    {
        var m = Fresh();
        var (f0, o0) = GlidingSamples(m).First();
        int idx = m.Frames.IndexOf(f0);
        foreach (var f in m.Frames.Skip(idx).Where(f => f.T < f0.T + 400))
        {
            var o = f.Objects.FirstOrDefault(x => x.Id == o0.Id);
            if (o == null) break;
            o.Vx = o0.Vx; o.Vy = o0.Vy; o.G = true; o.H = true;
        }
        ExpectViolation(m, "settle");
    }

    [Test]
    public static void FlagsGlidingTeleport()
    {
        var m = Fresh();
        var f = m.Frames.First(fr => fr.Moves.Any(mv => mv.Dist > 1 && fr.Objects.Any(o => o.Id == mv.Id)));
        var mv = f.Moves.First(x => x.Dist > 1 && f.Objects.Any(o => o.Id == x.Id));
        var o = f.Objects.First(x => x.Id == mv.Id);
        o.G = true;
        o.H = true;
        o.Vx = mv.Fx;
        o.Vy = mv.Fy;
        ExpectViolation(m, "teleport-glided");
    }

    [Test]
    public static void FlagsLateStart()
    {
        var m = Fresh();
        var f = m.Frames.First(fr => fr.Events.Count(e => e.Kind == "Started") >= 2);
        var victim = f.Events.First(e => e.Kind == "Started");
        f.Events.Remove(victim);
        ExpectViolation(m, "start-latency");
    }

    [Test]
    public static void FlagsProgressGoingBackwards()
    {
        var m = Fresh();
        for (int i = 1; i < m.Frames.Count; i++)
        {
            var o = m.Frames[i].Objects.FirstOrDefault(x => x.G && x.P > 0.5);
            var p = o == null ? null : m.Frames[i - 1].Objects.FirstOrDefault(x => x.Id == o.Id && x.G && x.Serial == o.Serial);
            if (p == null) continue;
            o.P = p.P - 0.3;
            break;
        }
        ExpectViolation(m, "progress");
    }

    [Test]
    public static void FlagsUnhookedMovesWhenRequired()
    {
        var m = Fresh();
        var f = m.Frames.First(fr => fr.Moves.Count > 0 && !fr.Zone);
        f.Moves.RemoveAt(0);
        ExpectViolation(m, "unhooked-move", new EvalOptions { RequireHooked = true });
    }

    [Test]
    public static void CountsDelayedTeleportAsJump()
    {
        var m = Fresh();
        foreach (var f in m.Frames)
            foreach (var o in f.Objects.Where(o => o.G))
            {
                o.Vx = Math.Round(o.Vx);
                o.Vy = Math.Round(o.Vy);
            }
        var r = Evaluator.Evaluate(m);
        Check.True(r.M("jumpFrames") > 0, "sprites snapped to whole tiles must register as jumps: " + r.Summary());
    }
}
