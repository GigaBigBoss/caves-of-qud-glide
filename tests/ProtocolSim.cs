using QudGlide.Core;

namespace QudGlide.Tests;

public sealed class ProtocolScenario
{
    public string Name = "proto-step";
    public SimScenario World = SimScenario.Get("step");
    public double IdleRenderMs = 20;
    public double SkippedExtraProb = 0.02;
    public double UnityFrameMin = 6.9, UnityFrameMax = 16.7;
    public double UnityHitchProb = 0, UnityHitchMs = 0;

    public static readonly ProtocolScenario[] All =
    {
        new() { Name = "proto-step" },
        new() { Name = "proto-held", World = SimScenario.Get("held") },
        new() { Name = "proto-run", World = SimScenario.Get("run") },
        new() { Name = "proto-throttled", World = SimScenario.Get("held"), IdleRenderMs = 100 },
        new() { Name = "proto-no-idle-render", World = SimScenario.Get("step"), IdleRenderMs = double.PositiveInfinity },
        new() { Name = "proto-lowfps", World = SimScenario.Get("held"), UnityFrameMin = 30, UnityFrameMax = 36, UnityHitchProb = 0.05, UnityHitchMs = 120 },
        new() { Name = "proto-crowd", World = SimScenario.Get("crowd") },
    };

    public static ProtocolScenario Get(string name) => All.First(s => s.Name == name);
}

public sealed class ProtocolResult
{
    public int Doubles, Vanishes, Ghosts, UnityFrames, ObjectFrames;
    public readonly List<string> Samples = new();
    public TraceModel Model;
    public Report Report;

    public string Summary() =>
        $"doubles={Doubles} vanishes={Vanishes} ghosts={Ghosts} unityFrames={UnityFrames} objectFrames={ObjectFrames}\n" +
        string.Join("\n", Samples.Take(10)) + "\n" + Report.Summary();
}

public static class ProtocolSim
{
    const int W = 80, H = 25;

    sealed class Ent { public GridPos Pos; public bool Player; public bool Fast; }

    sealed class Buffer
    {
        public readonly Dictionary<long, GridPos> Pos = new();
        public readonly HashSet<long> Hidden = new();
        public readonly List<(long id, GridPos from, GridPos to)> TruthMoves = new();
        public bool Zone;
    }

    public static ProtocolResult Run(ProtocolScenario ps, int seed, GlideSettings settings = null)
    {
        settings ??= new GlideSettings();
        var sc = ps.World;
        var rnd = new Random(seed);
        var res = new ProtocolResult();

        var sync = new FrameSync();
        var coord = new GlideCoordinator(settings);
        var sw = new StringWriter();
        var rec = new TraceRecorder(sw, settings);
        coord.Engine.Observer = rec;
        var truthMoves = new List<(long id, GridPos from, GridPos to)>();
        var pendingTruth = new List<(long id, GridPos from, GridPos to)>();
        bool pendingZone = false;
        var undisplayed = new List<Buffer>();

        var ents = new SortedDictionary<long, Ent>();
        var tracked = new HashSet<long>();
        long nextId = 1;
        bool zoneDirty = true;
        GridPos RandPos() => new(rnd.Next(W), rnd.Next(H));
        ents[nextId++] = new Ent { Pos = RandPos(), Player = true };
        for (int i = 0; i < sc.Npcs; i++) ents[nextId++] = new Ent { Pos = RandPos(), Fast = rnd.NextDouble() < sc.FastFrac };

        var extras = new List<FrameData>();
        Buffer latest = null, displayed = null;
        bool bufferUpdated = false;
        var hide = new HashSet<long>();
        var publish = new HashSet<long>();
        var samples = new List<ObjectSample>();

        double logicNow = 0;

        void RecordMove(long id, Ent e, GridPos to)
        {
            var from = e.Pos;
            e.Pos = to;
            truthMoves.Add((id, from, to));
            bool eligible = from.Chebyshev(to) == 1 && (e.Player || !settings.PlayerOnly);
            if (!eligible && !sync.IsTracked(id) && !tracked.Contains(id)) return;
            sync.AddMove(new MoveData { Id = id, From = from, To = to, IsPlayer = e.Player, Eligible = eligible, TimeMs = logicNow, Payload = eligible ? "tile" : null });
            tracked.Add(id);
        }

        GridPos StepFrom(GridPos p) => new(Math.Clamp(p.X + rnd.Next(3) - 1, 0, W - 1), Math.Clamp(p.Y + rnd.Next(3) - 1, 0, H - 1));

        void DoTurn()
        {
            if (rnd.NextDouble() < sc.ZoneProb)
            {
                foreach (var e in ents.Values) e.Pos = RandPos();
                zoneDirty = true;
                truthMoves.Clear();
                pendingZone = true;
                tracked.Clear();
                return;
            }
            foreach (var id in ents.Keys.ToList())
            {
                var e = ents[id];
                if (e.Player)
                {
                    var to = StepFrom(e.Pos);
                    if (to != e.Pos) RecordMove(id, e, to);
                    continue;
                }
                double roll = rnd.NextDouble();
                if (roll < sc.DeathProb)
                {
                    ents.Remove(id);
                    ents[nextId++] = new Ent { Pos = RandPos(), Fast = rnd.NextDouble() < sc.FastFrac };
                    continue;
                }
                if (roll < sc.DeathProb + sc.TeleportProb)
                {
                    var to = new GridPos(Math.Clamp(e.Pos.X + rnd.Next(3, 9), 0, W - 1), Math.Clamp(e.Pos.Y + rnd.Next(-8, 9), 0, H - 1));
                    if (to.Chebyshev(e.Pos) > 1) RecordMove(id, e, to);
                    continue;
                }
                if (rnd.NextDouble() < sc.NpcMoveProb)
                {
                    int n = e.Fast ? 2 : 1;
                    for (int k = 0; k < n; k++)
                    {
                        var to = StepFrom(e.Pos);
                        if (to != e.Pos) RecordMove(id, e, to);
                    }
                }
            }
        }

        FrameData armedFrame = null;
        int Reclaimed = 0;

        void GameRender()
        {
            if (armedFrame != null)
            {
                sync.Restore(armedFrame);
                armedFrame = null;
                Reclaimed++;
            }
            bool zc = zoneDirty;
            zoneDirty = false;
            var frame = sync.BeginRender(zc, hide);
            var buf = new Buffer();
            foreach (var kv in ents) buf.Pos[kv.Key] = kv.Value.Pos;
            foreach (var id in hide)
            {
                if (!ents.TryGetValue(id, out var e)) { sync.Drop(id); tracked.Remove(id); continue; }
                frame.Hidden[id] = e.Pos;
                frame.Payloads[id] = "tile";
                buf.Hidden.Add(id);
            }
            tracked.RemoveWhere(id => !hide.Contains(id) && !sync.IsTracked(id));
            pendingTruth.AddRange(truthMoves);
            truthMoves.Clear();
            var taken = sync.TakePending();
            if (rnd.NextDouble() < ps.SkippedExtraProb)
            {
                armedFrame = taken;
                return;
            }
            buf.TruthMoves.AddRange(pendingTruth);
            buf.Zone = pendingZone;
            pendingTruth.Clear();
            pendingZone = false;
            undisplayed.Add(buf);
            if (taken != null) extras.Add(taken);
            latest = buf;
            bufferUpdated = true;
        }

        double PosDist(Vec2 a, GridPos b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        void UnityFrame(double now)
        {
            if (bufferUpdated)
            {
                foreach (var f in extras) coord.OnFrameDisplayed(f, now);
                extras.Clear();
                if (displayed != null)
                {
                    foreach (var b in undisplayed)
                    {
                        foreach (var mv in b.TruthMoves) rec.LogMove(mv.id, mv.from, mv.to, 0, now);
                        if (b.Zone) rec.LogZoneChange(now);
                    }
                }
                undisplayed.Clear();
                displayed = latest;
                bufferUpdated = false;
            }
            coord.Update(now);
            coord.FillPublish(publish);
            publish = sync.Publish(publish, coord.LastProcessedSeq);
            res.UnityFrames++;
            if (displayed == null) return;

            samples.Clear();
            foreach (var kv in displayed.Pos)
            {
                long id = kv.Key;
                res.ObjectFrames++;
                bool tileDrawn = !displayed.Hidden.Contains(id);
                bool overlay = coord.Shown.Contains(id) && coord.Payloads.ContainsKey(id);
                Vec2 ov = coord.PositionOf(id);
                if (tileDrawn && overlay && PosDist(ov, kv.Value) > 1e-3)
                {
                    res.Doubles++;
                    if (res.Samples.Count < 10) res.Samples.Add($"double t={now:0.#} id={id} tile={kv.Value} overlay={ov}");
                }
                if (!tileDrawn && !overlay)
                {
                    res.Vanishes++;
                    if (res.Samples.Count < 10) res.Samples.Add($"vanish t={now:0.#} id={id} at {kv.Value}");
                }
                samples.Add(new ObjectSample
                {
                    Id = id, Logical = kv.Value, Visual = overlay ? ov : kv.Value.ToVec(),
                    Gliding = overlay, Hidden = !tileDrawn,
                    Serial = coord.Engine.TryGetGlide(id, out var g) ? g.Serial : 0,
                    Progress = g != null ? g.Progress : 0f
                });
            }
            foreach (var id in coord.Shown)
                if (!displayed.Pos.ContainsKey(id) && coord.Payloads.ContainsKey(id))
                {
                    res.Ghosts++;
                    if (res.Samples.Count < 10) res.Samples.Add($"ghost t={now:0.#} id={id} gliding={coord.Engine.IsGliding(id)} dispHidden={coord.DisplayedHidden.ContainsKey(id)} existsNow={ents.ContainsKey(id)} seq={coord.LastProcessedSeq}");
                }
            rec.WriteFrame(now, samples);
        }

        double t = 0, nextTurn = 50, nextIdle = 0, nextUnity = 0;
        int turns = 0;
        GameRender();
        while (turns < sc.Turns || t < nextTurn + settings.DurationMs * 3)
        {
            double next = Math.Min(nextUnity, Math.Min(turns < sc.Turns ? nextTurn : double.PositiveInfinity, nextIdle));
            t = next;
            if (turns < sc.Turns && t == nextTurn)
            {
                logicNow = t;
                DoTurn();
                GameRender();
                turns++;
                nextTurn += sc.TurnGapMin + rnd.NextDouble() * (sc.TurnGapMax - sc.TurnGapMin);
                nextIdle = t + ps.IdleRenderMs;
                continue;
            }
            if (t == nextIdle)
            {
                GameRender();
                nextIdle = t + ps.IdleRenderMs;
                continue;
            }
            UnityFrame(t);
            double dt = ps.UnityFrameMin + rnd.NextDouble() * (ps.UnityFrameMax - ps.UnityFrameMin);
            if (rnd.NextDouble() < ps.UnityHitchProb) dt += ps.UnityHitchMs;
            nextUnity = t + dt;
            if (turns >= sc.Turns && double.IsInfinity(nextIdle) && t > nextTurn + settings.DurationMs * 3) break;
        }
        rec.Flush();
        res.Model = TraceModel.Parse(sw.ToString());
        res.Report = Evaluator.Evaluate(res.Model, new EvalOptions { RequireHooked = true });
        return res;
    }
}
