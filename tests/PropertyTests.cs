using QudGlide.Core;

namespace QudGlide.Tests;

public static class PropertyTests
{
    const int Seeds = 8;

    static void RunScenario(string name, double minInterpolatedPct, double maxJumpPerMille)
    {
        var sc = SimScenario.Get(name);
        for (int seed = 1; seed <= Seeds; seed++)
        {
            var r = Sim.Run(sc, seed).Report;
            Check.True(r.Passed, $"{name} seed {seed}: {r.Summary()}");
            Check.True(r.M("interpolatedPct") >= minInterpolatedPct, $"{name} seed {seed}: interpolated {r.M("interpolatedPct"):0.#}% < {minInterpolatedPct}%");
            Check.True(r.M("jumpPerMille") <= maxJumpPerMille, $"{name} seed {seed}: {r.M("jumpFrames")} jump frames = {r.M("jumpPerMille"):0.###} per mille > {maxJumpPerMille} (maxFrameStep={r.M("maxFrameStep"):0.###})");
            Check.Eq(r.M("unhooked"), 0.0, $"{name} seed {seed}: unhooked moves");
        }
    }

    [Test] public static void Step() => RunScenario("step", 99, 0);
    [Test] public static void HeldKey() => RunScenario("held", 99, 0);
    [Test] public static void Run() => RunScenario("run", 99, 5);
    [Test] public static void AutoExplore() => RunScenario("autoexplore", 90, 50);
    [Test] public static void LowFpsWithHitches() => RunScenario("lowfps", 85, 0.5);
    [Test] public static void Crowd() => RunScenario("crowd", 99, 0);

    [Test]
    public static void SmoothStepEasingAlsoPasses()
    {
        var r = Sim.Run(SimScenario.Get("held"), 3, new GlideSettings { Easing = EasingKind.SmoothStep }).Report;
        Check.True(r.Passed, r.Summary());
    }

    [Test]
    public static void TickCostIsSmallWithLargeCrowd()
    {
        var sc = new SimScenario { Name = "perf", Npcs = 1000, NpcMoveProb = 1.0, Turns = 60, TurnGapMin = 60, TurnGapMax = 80 };
        Sim.Run(sc, 1);
        var res = Sim.Run(sc, 2);
        Check.True(res.MeanTickUs < 250, $"mean tick {res.MeanTickUs:0.0}us for 1000 objects");
    }
}
