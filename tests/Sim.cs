using QudGlide.Core;

namespace QudGlide.Tests;

public sealed class SimScenario
{
    public string Name = "step";
    public int Turns = 300;
    public double TurnGapMin = 250, TurnGapMax = 700;
    public double FrameMin = 6.9, FrameMax = 16.7;
    public double HitchProb = 0, HitchMs = 0;
    public int Npcs = 20;
    public double PlayerMoveProb = 1.0;
    public double NpcMoveProb = 0.5;
    public double FastFrac = 0.1;
    public double TeleportProb = 0.01;
    public double DeathProb = 0.01;
    public double ZoneProb = 0.005;

    public static readonly SimScenario[] All =
    {
        new() { Name = "step" },
        new() { Name = "held", TurnGapMin = 60, TurnGapMax = 100 },
        new() { Name = "run", TurnGapMin = 25, TurnGapMax = 45, Turns = 600 },
        new() { Name = "autoexplore", TurnGapMin = 5, TurnGapMax = 20, Turns = 800, Npcs = 10 },
        new() { Name = "lowfps", FrameMin = 30, FrameMax = 36, HitchProb = 0.05, HitchMs = 120, TurnGapMin = 100, TurnGapMax = 400 },
        new() { Name = "crowd", Npcs = 300, NpcMoveProb = 0.8, Turns = 120 },
    };

    public static SimScenario Get(string name) => All.First(s => s.Name == name);
}

public sealed class SimResult
{
    public string Trace;
    public TraceModel Model;
    public Report Report;
    public double MaxTickUs, MeanTickUs;
}

public static class Sim
{
    const int W = 80, H = 25;

    sealed class Ent { public GridPos Pos; public bool Player; public bool Fast; }

    public static SimResult Run(SimScenario sc, int seed, GlideSettings settings = null, EvalOptions opt = null)
    {
        settings ??= new GlideSettings();
        var rnd = new Random(seed);
        var eng = new GlideEngine(settings);
        var sw = new StringWriter();
        var rec = new TraceRecorder(sw, settings);
        eng.Observer = rec;
        var ents = new SortedDictionary<long, Ent>();
        long nextId = 1;
        GridPos RandPos() => new(rnd.Next(W), rnd.Next(H));
        ents[nextId++] = new Ent { Pos = RandPos(), Player = true };
        for (int i = 0; i < sc.Npcs; i++) ents[nextId++] = new Ent { Pos = RandPos(), Fast = rnd.NextDouble() < sc.FastFrac };

        void Move(long id, Ent e, GridPos to, long step, double t)
        {
            var from = e.Pos;
            e.Pos = to;
            rec.LogMove(id, from, to, step, t);
            eng.NotifyMove(id, from, to, e.Player, t);
        }

        GridPos StepFrom(GridPos p)
        {
            int dx = rnd.Next(3) - 1, dy = rnd.Next(3) - 1;
            return new GridPos(Math.Clamp(p.X + dx, 0, W - 1), Math.Clamp(p.Y + dy, 0, H - 1));
        }

        void DoTurn(double t, long step)
        {
            if (rnd.NextDouble() < sc.ZoneProb)
            {
                eng.Clear(t);
                rec.LogZoneChange(t);
                foreach (var e in ents.Values) e.Pos = RandPos();
                return;
            }
            foreach (var id in ents.Keys.ToList())
            {
                var e = ents[id];
                if (e.Player)
                {
                    if (rnd.NextDouble() < sc.PlayerMoveProb)
                    {
                        var to = StepFrom(e.Pos);
                        if (to != e.Pos) Move(id, e, to, step, t);
                    }
                    continue;
                }
                double roll = rnd.NextDouble();
                if (roll < sc.DeathProb)
                {
                    eng.Remove(id, t);
                    ents.Remove(id);
                    ents[nextId++] = new Ent { Pos = RandPos(), Fast = rnd.NextDouble() < sc.FastFrac };
                    continue;
                }
                if (roll < sc.DeathProb + sc.TeleportProb)
                {
                    var to = new GridPos(Math.Clamp(e.Pos.X + rnd.Next(3, 9), 0, W - 1), Math.Clamp(e.Pos.Y + rnd.Next(-8, 9), 0, H - 1));
                    if (to.Chebyshev(e.Pos) > 1) Move(id, e, to, step, t);
                    continue;
                }
                if (rnd.NextDouble() < sc.NpcMoveProb)
                {
                    int n = e.Fast ? 2 : 1;
                    for (int k = 0; k < n; k++)
                    {
                        var to = StepFrom(e.Pos);
                        if (to != e.Pos) Move(id, e, to, step, t);
                    }
                }
            }
        }

        var samples = new List<ObjectSample>();
        var stopwatch = new System.Diagnostics.Stopwatch();
        double maxTick = 0, sumTick = 0;
        int ticks = 0;

        void Frame(double t)
        {
            stopwatch.Restart();
            eng.Tick(t);
            stopwatch.Stop();
            double us = stopwatch.Elapsed.TotalMilliseconds * 1000.0;
            maxTick = Math.Max(maxTick, us);
            sumTick += us;
            ticks++;
            samples.Clear();
            foreach (var kv in ents)
            {
                bool gliding = eng.TryGetGlide(kv.Key, out var g);
                samples.Add(new ObjectSample
                {
                    Id = kv.Key, Logical = kv.Value.Pos, Visual = eng.GetVisual(kv.Key, kv.Value.Pos),
                    Gliding = gliding, Hidden = gliding, Serial = gliding ? g.Serial : 0, Progress = gliding ? g.Progress : 0f
                });
            }
            rec.WriteFrame(t, samples);
        }

        double time = 0, nextTurn = 50;
        int turn = 0;
        long stepId = 0;
        while (turn < sc.Turns)
        {
            double dt = sc.FrameMin + rnd.NextDouble() * (sc.FrameMax - sc.FrameMin);
            if (rnd.NextDouble() < sc.HitchProb) dt += sc.HitchMs;
            time += dt;
            while (nextTurn <= time && turn < sc.Turns)
            {
                DoTurn(nextTurn, stepId++);
                turn++;
                nextTurn += sc.TurnGapMin + rnd.NextDouble() * (sc.TurnGapMax - sc.TurnGapMin);
            }
            Frame(time);
        }
        double end = time + settings.DurationMs * 3;
        while (time < end) { time += sc.FrameMin; Frame(time); }

        rec.Flush();
        var trace = sw.ToString();
        var model = TraceModel.Parse(trace);
        return new SimResult
        {
            Trace = trace, Model = model, Report = Evaluator.Evaluate(model, opt),
            MaxTickUs = maxTick, MeanTickUs = ticks == 0 ? 0 : sumTick / ticks
        };
    }
}
