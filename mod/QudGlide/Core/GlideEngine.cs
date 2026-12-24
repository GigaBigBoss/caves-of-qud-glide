using System;
using System.Collections.Generic;

namespace QudGlide.Core
{
    public sealed class GlideEngine
    {
        readonly Dictionary<long, Glide> glides = new Dictionary<long, Glide>();
        readonly Dictionary<long, double> lastMove = new Dictionary<long, double>();
        readonly List<Glide> done = new List<Glide>();
        readonly List<Vec2> pathScratch = new List<Vec2>(8);
        readonly List<long> pruneScratch = new List<long>();
        long nextSerial = 1;
        double lastPruneMs = double.NegativeInfinity;

        public GlideSettings Settings { get; private set; }
        public IGlideObserver Observer { get; set; }
        public double LastTickMs { get; private set; }
        public long StepCapped;

        public GlideEngine(GlideSettings settings = null)
        {
            Settings = settings ?? new GlideSettings();
            LastTickMs = double.NaN;
        }

        public int ActiveCount
        {
            get { return glides.Count; }
        }

        public Dictionary<long, Glide>.ValueCollection Glides
        {
            get { return glides.Values; }
        }

        public bool IsGliding(long id)
        {
            return glides.ContainsKey(id);
        }

        public bool TryGetGlide(long id, out Glide glide)
        {
            return glides.TryGetValue(id, out glide);
        }

        public Vec2 GetVisual(long id, GridPos logical)
        {
            Glide g;
            if (glides.TryGetValue(id, out g)) return g.Started ? g.Visual : g.Path[0];
            return logical.ToVec();
        }

        public GlideEventKind NotifyMove(long id, GridPos from, GridPos to, bool isPlayer, double nowMs)
        {
            double prev;
            bool hadPrev = lastMove.TryGetValue(id, out prev);
            lastMove[id] = nowMs;

            int dist = from.Chebyshev(to);
            if (dist == 0) return GlideEventKind.Ignored;

            GlideSettings s = Settings;
            if (!s.Enabled) return Snap(id, from, to, nowMs, SnapReason.Disabled);
            if (s.PlayerOnly && !isPlayer) return Snap(id, from, to, nowMs, SnapReason.NotPlayer);
            if (dist > s.MaxStepDistance) return Snap(id, from, to, nowMs, SnapReason.TooFar);

            Glide g;
            if (glides.TryGetValue(id, out g))
            {
                if (g.Destination != from) return Snap(id, from, to, nowMs, SnapReason.Discontinuity);

                if (!g.Started)
                {
                    while (g.WaypointCount >= s.MaxWaypoints && g.Path.Count > 2) g.Path.RemoveAt(1);
                    g.Path.Add(to.ToVec());
                    g.DurationMs = Math.Max(g.DurationMs, SpeedCapMs(s, g));
                    g.Destination = to;
                    g.LastNotifyMs = nowMs;
                    g.IsPlayer = isPlayer;
                    Emit(GlideEventKind.Appended, id, SnapReason.None, nowMs, from, to, g.Serial);
                    return GlideEventKind.Appended;
                }

                int keepFrom = g.Segment + 1;
                int remaining = g.Path.Count - keepFrom;
                int excess = remaining + 1 - s.MaxWaypoints;
                if (excess > 0) keepFrom += System.Math.Min(excess, remaining);

                pathScratch.Clear();
                pathScratch.Add(g.Visual);
                for (int i = keepFrom; i < g.Path.Count; i++) pathScratch.Add(g.Path[i]);
                pathScratch.Add(to.ToVec());
                g.Path.Clear();
                g.Path.AddRange(pathScratch);

                g.DurationMs = Math.Max(Cadence(s, nowMs - g.LastNotifyMs, from, to), SpeedCapMs(s, g));
                g.Serial = nextSerial++;
                g.StartMs = double.NaN;
                g.LastNotifyMs = nowMs;
                g.Destination = to;
                g.IsPlayer = isPlayer;
                g.Progress = 0f;
                g.Segment = 0;
                Emit(GlideEventKind.Rebased, id, SnapReason.None, nowMs, from, to, g.Serial);
                return GlideEventKind.Rebased;
            }

            g = new Glide();
            g.Id = id;
            g.IsPlayer = isPlayer;
            g.Serial = nextSerial++;
            g.StartMs = double.NaN;
            g.DurationMs = Cadence(s, hadPrev ? nowMs - prev : double.PositiveInfinity, from, to);
            g.LastNotifyMs = nowMs;
            g.Destination = to;
            g.Path.Add(from.ToVec());
            g.Path.Add(to.ToVec());
            g.Visual = from.ToVec();
            glides[id] = g;
            Emit(GlideEventKind.Queued, id, SnapReason.None, nowMs, from, to, g.Serial);
            return GlideEventKind.Queued;
        }

        public void Tick(double nowMs)
        {
            if (!double.IsNaN(LastTickMs) && nowMs < LastTickMs) nowMs = LastTickMs;
            GlideSettings s = Settings;

            foreach (Glide g in glides.Values)
            {
                bool wasStarted = g.Started;
                if (!g.Started)
                {
                    double start = double.IsNaN(LastTickMs) ? nowMs : Math.Max(LastTickMs, nowMs - s.MaxBackdateMs);
                    if (start > nowMs) start = nowMs;
                    g.StartMs = start;
                    Emit(GlideEventKind.Started, g.Id, SnapReason.None, nowMs, Floor(g.Path[0]), g.Destination, g.Serial);
                }
                Vec2 before = g.Visual;
                float prevP = g.Progress;
                double p = g.DurationMs <= 0.0 ? 1.0 : (nowMs - g.StartMs) / g.DurationMs;
                if (p < 0.0) p = 0.0;
                if (p > 1.0) p = 1.0;
                g.Progress = (float)p;
                g.Evaluate(Easing.Apply(s.Easing, (float)p));
                if (s.MaxStepTiles > 0f && wasStarted && !double.IsNaN(LastTickMs) && nowMs - LastTickMs <= s.MaxStepFrameMs && g.DurationMs > 0.0 && before.DistanceTo(g.Visual) > s.MaxStepTiles)
                {
                    double lo = prevP <= p ? prevP : 0.0, hi = p;
                    for (int it = 0; it < 12; it++)
                    {
                        double mid = (lo + hi) * 0.5;
                        g.Evaluate(Easing.Apply(s.Easing, (float)mid));
                        if (before.DistanceTo(g.Visual) > s.MaxStepTiles) hi = mid; else lo = mid;
                    }
                    p = lo;
                    g.Progress = (float)p;
                    g.Evaluate(Easing.Apply(s.Easing, (float)p));
                    g.StartMs = nowMs - p * g.DurationMs;
                    StepCapped++;
                }
                if (p >= 1.0) done.Add(g);
            }

            for (int i = 0; i < done.Count; i++)
            {
                Glide g = done[i];
                glides.Remove(g.Id);
                Emit(GlideEventKind.Finished, g.Id, SnapReason.None, nowMs, g.Destination, g.Destination, g.Serial);
            }
            done.Clear();

            LastTickMs = nowMs;
            Prune(nowMs);
        }

        public void Snap(long id, double nowMs)
        {
            Glide g;
            if (!glides.TryGetValue(id, out g)) return;
            Snap(id, g.Destination, g.Destination, nowMs, SnapReason.External);
        }

        public void Remove(long id, double nowMs)
        {
            Glide g;
            long serial = 0;
            GridPos dest = default(GridPos);
            if (glides.TryGetValue(id, out g))
            {
                serial = g.Serial;
                dest = g.Destination;
                glides.Remove(id);
            }
            lastMove.Remove(id);
            Emit(GlideEventKind.Removed, id, SnapReason.None, nowMs, dest, dest, serial);
        }

        public void Clear(double nowMs)
        {
            glides.Clear();
            lastMove.Clear();
            Emit(GlideEventKind.Cleared, 0, SnapReason.None, nowMs, default(GridPos), default(GridPos), 0);
        }

        GlideEventKind Snap(long id, GridPos from, GridPos to, double nowMs, SnapReason reason)
        {
            Glide g;
            long serial = 0;
            if (glides.TryGetValue(id, out g))
            {
                serial = g.Serial;
                glides.Remove(id);
            }
            Emit(GlideEventKind.Snapped, id, reason, nowMs, from, to, serial);
            return GlideEventKind.Snapped;
        }

        static double SpeedCapMs(GlideSettings s, Glide g)
        {
            return Math.Min(g.TileLength(), s.SpeedCapBacklogTiles) * s.MinDurationMs;
        }

        public static double Cadence(GlideSettings s, double gapMs, GridPos from, GridPos to)
        {
            double d = s.DurationMs;
            bool diagonal = from.X != to.X && from.Y != to.Y;
            if (diagonal && s.DiagonalStretch)
            {
                double tick = s.TickMs > 0 ? s.TickMs : 1.0;
                d = Math.Floor(d * 1.4142135623730951 / tick) * tick;
            }
            if (s.AdaptToCadence && gapMs < d) d = gapMs;
            if (d < s.MinDurationMs) d = s.MinDurationMs;
            if (s.MaxDurationMs > 0 && d > s.MaxDurationMs) d = s.MaxDurationMs;
            return d;
        }

        static GridPos Floor(Vec2 v)
        {
            return new GridPos((int)Math.Round(v.X), (int)Math.Round(v.Y));
        }

        void Prune(double nowMs)
        {
            if (nowMs - lastPruneMs < 1000.0) return;
            lastPruneMs = nowMs;
            double cutoff = nowMs - Settings.DurationMs * 4.0;
            pruneScratch.Clear();
            foreach (KeyValuePair<long, double> kv in lastMove)
                if (kv.Value < cutoff && !glides.ContainsKey(kv.Key)) pruneScratch.Add(kv.Key);
            for (int i = 0; i < pruneScratch.Count; i++) lastMove.Remove(pruneScratch[i]);
        }

        void Emit(GlideEventKind kind, long id, SnapReason reason, double t, GridPos from, GridPos to, long serial)
        {
            IGlideObserver o = Observer;
            if (o == null) return;
            GlideEvent e = new GlideEvent(kind, id, reason, t, from, to, serial);
            o.OnEvent(in e);
        }
    }
}
