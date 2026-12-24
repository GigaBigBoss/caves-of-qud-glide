using QudGlide.Core;

namespace QudGlide.Tests;

public static class EngineTests
{
    static readonly GridPos O = new(5, 5);
    static GridPos P(int x, int y) => new(x, y);
    static GlideSettings Legacy() => new GlideSettings { DurationMs = 110, MinDurationMs = 24, DiagonalStretch = false };

    [Test]
    public static void Ss13DefaultsMatchTgstation()
    {
        var s = new GlideSettings();
        Check.Near(s.DurationMs, 150, 0, "tgstation run delay 1.5 ds");
        Check.Near(s.MinDurationMs, 50, 0, "MAX_GLIDE_SIZE = one tile per 50 ms tick");
        Check.Near(s.MaxDurationMs, 1600, 0, "MIN_GLIDE_SIZE = 1 px per tick over 32 px");
        Check.True(s.Easing == EasingKind.Linear, "BYOND glide is linear");
    }

    [Test]
    public static void Ss13DiagonalIsSqrt2FlooredToTick()
    {
        var s = new GlideSettings();
        double inf = double.PositiveInfinity;
        Check.Near(GlideEngine.Cadence(s, inf, P(0, 0), P(1, 0)), 150, 0, "cardinal = delay");
        Check.Near(GlideEngine.Cadence(s, inf, P(0, 0), P(1, 1)), 200, 0, "diagonal = floor(150*sqrt2 / 50)*50");
        s.DurationMs = 400;
        Check.Near(GlideEngine.Cadence(s, inf, P(0, 0), P(1, 1)), 550, 0, "tg walk diagonal 550 ms");
        s.DurationMs = 230;
        Check.Near(GlideEngine.Cadence(s, inf, P(0, 0), P(-1, 1)), 300, 0, "Bee run diagonal 300 ms");
        s.DiagonalStretch = false;
        Check.Near(GlideEngine.Cadence(s, inf, P(0, 0), P(1, 1)), 230, 0, "stretch off");
    }

    [Test]
    public static void Ss13FasterInputShortensGlideButNotBelowOneTick()
    {
        var s = new GlideSettings();
        Check.Near(GlideEngine.Cadence(s, 90, P(0, 0), P(1, 0)), 90, 0, "glide = gap when moves come faster than the delay");
        Check.Near(GlideEngine.Cadence(s, 10, P(0, 0), P(1, 0)), 50, 0, "never faster than one tile per tick");
        s.DurationMs = 5000;
        Check.Near(GlideEngine.Cadence(s, double.PositiveInfinity, P(0, 0), P(1, 0)), 1600, 0, "clamped like MIN_GLIDE_SIZE");
    }

    sealed class Log : IGlideObserver
    {
        public readonly List<GlideEvent> Events = new();
        public void OnEvent(in GlideEvent e) => Events.Add(e);
        public IEnumerable<GlideEvent> Of(GlideEventKind k) => Events.Where(e => e.Kind == k);
    }

    [Test]
    public static void SingleStepInterpolatesLinearlyAndFinishes()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(0);
        Check.Eq(e.NotifyMove(1, O, P(6, 5), true, 5), GlideEventKind.Queued, "queued");
        Check.Near(e.GetVisual(1, P(6, 5)).X, 5, 1e-6, "pre-tick visual stays at origin");
        e.Tick(10);
        Check.Near(e.GetVisual(1, P(6, 5)).X, 5 + 10.0 / 110, 1e-4, "backdated start from last tick");
        e.Tick(55);
        Check.Near(e.GetVisual(1, P(6, 5)).X, 5.5, 1e-4, "halfway");
        Check.True(e.IsGliding(1), "still gliding");
        e.Tick(110);
        Check.True(!e.IsGliding(1), "finished");
        Check.Near(e.GetVisual(1, P(6, 5)).X, 6, 0, "exact destination");
    }

    [Test]
    public static void DiagonalStepMovesBothAxes()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(0);
        e.NotifyMove(1, O, P(6, 6), false, 0);
        e.Tick(16);
        e.Tick(55);
        var v = e.GetVisual(1, P(6, 6));
        Check.Near(v.X, 5.5, 1e-4, "x");
        Check.Near(v.Y, 5.5, 1e-4, "y");
    }

    [Test]
    public static void TeleportSnaps()
    {
        var log = new Log();
        var e = new GlideEngine { Observer = log };
        Check.Eq(e.NotifyMove(1, O, P(9, 5), false, 0), GlideEventKind.Snapped, "snapped");
        Check.True(!e.IsGliding(1), "not gliding");
        Check.Eq(log.Of(GlideEventKind.Snapped).Single().Reason, SnapReason.TooFar, "reason");
    }

    [Test]
    public static void TeleportMidGlideCancelsGlide()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(0);
        e.NotifyMove(1, O, P(6, 5), false, 0);
        e.Tick(30);
        e.NotifyMove(1, P(6, 5), P(20, 20), false, 31);
        Check.True(!e.IsGliding(1), "cancelled");
        Check.Near(e.GetVisual(1, P(20, 20)).X, 20, 0, "at teleport destination");
    }

    [Test]
    public static void DisabledAndPlayerOnly()
    {
        var e = new GlideEngine(new GlideSettings { Enabled = false });
        Check.Eq(e.NotifyMove(1, O, P(6, 5), true, 0), GlideEventKind.Snapped, "disabled");
        var p = new GlideEngine(new GlideSettings { PlayerOnly = true });
        Check.Eq(p.NotifyMove(1, O, P(6, 5), false, 0), GlideEventKind.Snapped, "npc snapped");
        Check.Eq(p.NotifyMove(2, O, P(6, 5), true, 0), GlideEventKind.Queued, "player glides");
    }

    [Test]
    public static void MovesBetweenFramesStartTogether()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(100);
        e.NotifyMove(1, O, P(6, 5), true, 101);
        e.NotifyMove(2, P(10, 10), P(11, 10), false, 108);
        e.NotifyMove(3, P(20, 10), P(20, 11), false, 115);
        e.Tick(116);
        e.TryGetGlide(1, out var a);
        e.TryGetGlide(2, out var b);
        e.TryGetGlide(3, out var c);
        Check.Eq(a.StartMs, b.StartMs, "1 vs 2");
        Check.Eq(b.StartMs, c.StartMs, "2 vs 3");
    }

    [Test]
    public static void TwoMovesInOneFrameFollowThePath()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(0);
        e.NotifyMove(1, O, P(6, 5), false, 1);
        Check.Eq(e.NotifyMove(1, P(6, 5), P(6, 6), false, 2), GlideEventKind.Appended, "appended");
        e.Tick(16);
        e.Tick(55);
        var v = e.GetVisual(1, P(6, 6));
        Check.Near(v.X, 6, 1e-4, "corner x");
        Check.Near(v.Y, 5, 1e-4, "corner y (does not cut the corner)");
        e.Tick(110);
        Check.True(!e.IsGliding(1), "whole turn's motion done within one duration");
    }

    [Test]
    public static void RebaseIsContinuous()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(0);
        e.NotifyMove(1, O, P(6, 5), true, 0);
        e.Tick(16);
        e.Tick(32);
        e.Tick(48);
        var before = e.GetVisual(1, P(6, 5));
        e.NotifyMove(1, P(6, 5), P(7, 5), true, 60);
        Check.Near(e.GetVisual(1, P(7, 5)).X, before.X, 1e-6, "no jump at rebase");
        e.Tick(64);
        var after = e.GetVisual(1, P(7, 5));
        Check.True(after.X > before.X && after.X - before.X < 0.5, $"small forward step {before.X}->{after.X}");
        e.TryGetGlide(1, out var g);
        Check.Near(g.DurationMs, 60, 1e-9, "duration adapts to cadence");
    }

    [Test]
    public static void HeldKeyLagIsBounded()
    {
        var e = new GlideEngine(Legacy());
        double t = 0;
        int x = 0;
        e.Tick(0);
        float maxLag = 0;
        for (int i = 0; i < 200; i++)
        {
            e.NotifyMove(1, P(x, 0), P(x + 1, 0), true, t + 1);
            x++;
            for (int k = 0; k < 4; k++) { t += 10; e.Tick(t); maxLag = Math.Max(maxLag, x - e.GetVisual(1, P(x, 0)).X); }
        }
        Check.True(maxLag < 2.0f, $"lag {maxLag} cells");
        for (int k = 0; k < 20; k++) { t += 10; e.Tick(t); }
        Check.True(!e.IsGliding(1), "settles");
    }

    [Test]
    public static void DiscontinuitySnaps()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(0);
        e.NotifyMove(1, O, P(6, 5), false, 0);
        Check.Eq(e.NotifyMove(1, P(30, 3), P(31, 3), false, 1), GlideEventKind.Snapped, "missed move detected");
    }

    [Test]
    public static void TooManyWaypointsCollapsesInsteadOfSnapping()
    {
        var e = new GlideEngine(new GlideSettings { MaxWaypoints = 2 });
        e.Tick(0);
        e.NotifyMove(1, P(0, 0), P(1, 0), false, 0);
        e.NotifyMove(1, P(1, 0), P(2, 0), false, 0);
        Check.Eq(e.NotifyMove(1, P(2, 0), P(3, 1), false, 0), GlideEventKind.Appended, "still gliding");
        e.TryGetGlide(1, out var g);
        Check.True(g.WaypointCount <= 2, $"capped at {g.WaypointCount}");
        Check.Near(g.PathPoint(0).X, 0, 0, "starts where it was drawn");
        Check.Eq(g.Destination, P(3, 1), "ends at the real tile");
        e.Tick(16);
        e.Tick(40);
        e.Tick(80);
        Check.Eq(e.NotifyMove(1, P(3, 1), P(4, 1), false, 81), GlideEventKind.Rebased, "rebase on overflow keeps gliding");
        e.TryGetGlide(1, out g);
        Check.True(g.WaypointCount <= 2, $"rebased path capped at {g.WaypointCount}");
        Check.Eq(g.Destination, P(4, 1), "rebased destination");
    }

    [Test]
    public static void RemoveAndClear()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(0);
        e.NotifyMove(1, O, P(6, 5), false, 0);
        e.NotifyMove(2, O, P(6, 5), false, 0);
        e.Remove(1, 1);
        Check.True(!e.IsGliding(1) && e.IsGliding(2), "remove one");
        e.Clear(2);
        Check.Eq(e.ActiveCount, 0, "clear");
    }

    [Test]
    public static void BackdateIsCappedAfterLongPause()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(0);
        e.NotifyMove(1, O, P(6, 5), false, 500);
        e.Tick(516);
        e.TryGetGlide(1, out var g);
        Check.Near(g.StartMs, 496, 1e-9, "start capped to 20ms before tick");
    }

    [Test]
    public static void ClockGoingBackwardsIsSafe()
    {
        var e = new GlideEngine(Legacy());
        e.Tick(100);
        e.NotifyMove(1, O, P(6, 5), false, 100);
        e.Tick(50);
        e.TryGetGlide(1, out var g);
        Check.True(g.Progress >= 0 && g.Progress <= 1, "progress in range");
    }

    [Test]
    public static void EasingEndpoints()
    {
        foreach (EasingKind k in Enum.GetValues(typeof(EasingKind)))
        {
            Check.Eq(Easing.Apply(k, 0), 0f, k + " at 0");
            Check.Eq(Easing.Apply(k, 1), 1f, k + " at 1");
            float prev = 0;
            for (int i = 1; i <= 100; i++) { float v = Easing.Apply(k, i / 100f); Check.True(v >= prev, k + " monotonic"); prev = v; }
        }
    }

    [Test]
    public static void TraceRoundTrips()
    {
        var res = Sim.Run(SimScenario.Get("step"), 7);
        Check.True(res.Model.Frames.Count > 100, "frames parsed");
        Check.True(res.Model.Frames.Any(f => f.Events.Any(e => e.Kind == "Started")), "events parsed");
        Check.True(res.Model.Frames.Any(f => f.Moves.Count > 0), "moves parsed");
        Check.Near(res.Model.Meta.DurationMs, 150, 0, "meta parsed");
    }
}
