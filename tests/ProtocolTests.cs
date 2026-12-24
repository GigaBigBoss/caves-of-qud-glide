using QudGlide.Core;

namespace QudGlide.Tests;

public static class ProtocolTests
{
    const int Seeds = 6;

    static void RunAll(string name, double maxJumpPerMille, double minInterpolatedPct)
    {
        var ps = ProtocolScenario.Get(name);
        for (int seed = 1; seed <= Seeds; seed++)
        {
            var r = ProtocolSim.Run(ps, seed);
            Check.Eq(r.Doubles, 0, $"{name} seed {seed} doubles: {r.Summary()}");
            Check.Eq(r.Vanishes, 0, $"{name} seed {seed} vanishes: {r.Summary()}");
            Check.Eq(r.Ghosts, 0, $"{name} seed {seed} ghosts: {r.Summary()}");
            Check.True(r.Report.Passed, $"{name} seed {seed}: {r.Summary()}");
            Check.True(r.Report.M("jumpPerMille") <= maxJumpPerMille, $"{name} seed {seed} jumps: {r.Report.Summary()}");
            Check.True(r.Report.M("interpolatedPct") >= minInterpolatedPct, $"{name} seed {seed} interpolation: {r.Report.Summary()}");
        }
    }

    [Test] public static void Step() => RunAll("proto-step", 0, 99);
    [Test] public static void HeldKey() => RunAll("proto-held", 0, 99);
    [Test] public static void Running() => RunAll("proto-run", 5, 95);
    [Test] public static void ThrottledIdleRender() => RunAll("proto-throttled", 0, 99);
    [Test] public static void NoIdleRender() => RunAll("proto-no-idle-render", 0, 99);
    [Test] public static void LowFps() => RunAll("proto-lowfps", 8, 85);
    [Test] public static void Crowd() => RunAll("proto-crowd", 0, 99);

    static (int moves, int glided) NpcCoverage(TraceModel m, double durationMs)
    {
        int moves = 0, glided = 0;
        for (int i = 0; i < m.Frames.Count; i++)
        {
            var f = m.Frames[i];
            foreach (var mv in f.Moves.Where(x => x.Id != 1 && x.Dist == 1))
            {
                if (f.Moves.LastOrDefault(x => x.Id == mv.Id) != mv) continue;
                moves++;
                for (int k = i; k < m.Frames.Count && m.Frames[k].T <= f.T + durationMs; k++)
                {
                    var o = m.Frames[k].Objects.FirstOrDefault(x => x.Id == mv.Id);
                    if (o != null && o.G && o.P > 0 && o.P < 1) { glided++; break; }
                }
            }
        }
        return (moves, glided);
    }

    [Test]
    public static void MonstersGlideNotJustThePlayer()
    {
        foreach (var name in new[] { "proto-step", "proto-held", "proto-crowd" })
            for (int seed = 1; seed <= 3; seed++)
            {
                var r = ProtocolSim.Run(ProtocolScenario.Get(name), seed);
                var (moves, glided) = NpcCoverage(r.Model, 110);
                Check.True(moves > 500, $"{name} seed {seed}: only {moves} monster moves simulated");
                double pct = 100.0 * glided / moves;
                Check.True(pct >= 99, $"{name} seed {seed}: monsters glided on {pct:0.##}% of one-tile moves ({glided}/{moves})");
            }
    }

    [Test]
    public static void PlayerOnlyLeavesNpcsSnapping()
    {
        for (int seed = 1; seed <= 3; seed++)
        {
            var r = ProtocolSim.Run(ProtocolScenario.Get("proto-step"), seed, new GlideSettings { PlayerOnly = true });
            Check.Eq(r.Doubles + r.Vanishes + r.Ghosts, 0, r.Summary());
            var bad = r.Report.Violations.Keys.Where(k => k != "start-latency").ToList();
            Check.True(bad.Count == 0, "only NPC start-latency allowed: " + r.Summary());
            var player = r.Model.Frames.SelectMany(f => f.Objects.Where(o => o.Id == 1)).ToList();
            Check.True(player.Count(o => o.G && o.P > 0 && o.P < 1) > 50, "player still glides");
        }
    }
}
