using System.Collections.Generic;

namespace QudGlide.Core
{
    public sealed class GlideCoordinator
    {
        static readonly Dictionary<long, GridPos> Empty = new Dictionary<long, GridPos>();

        readonly List<ObjectSample> samples = new List<ObjectSample>();

        public readonly GlideEngine Engine;
        public readonly HashSet<long> Shown = new HashSet<long>();
        public readonly Dictionary<long, object> Payloads = new Dictionary<long, object>();
        public Dictionary<long, GridPos> DisplayedHidden = Empty;
        public long LastProcessedSeq;
        public long PlayerId = long.MinValue;
        public TraceRecorder Trace;

        public GlideCoordinator(GlideSettings settings)
        {
            Engine = new GlideEngine(settings);
        }

        public void AttachTrace(TraceRecorder trace)
        {
            Trace = trace;
            Engine.Observer = trace;
        }

        public bool OnFrameDisplayed(FrameData f, double now)
        {
            bool reset = false;
            if (f.ZoneChanged || f.Seq < LastProcessedSeq)
            {
                Reset(now);
                reset = true;
                if (Trace != null) Trace.LogZoneChange(now);
            }
            for (int i = 0; i < f.Moves.Count; i++)
            {
                MoveData m = f.Moves[i];
                if (Trace != null) Trace.LogMove(m.Id, m.From, m.To, f.Seq, now, m.Eligible);
                if (m.IsPlayer) PlayerId = m.Id;
                if (m.Payload != null) Payloads[m.Id] = m.Payload;
                double moveTime = m.TimeMs > 0 && m.TimeMs <= now ? m.TimeMs : now;
                if (m.Eligible) Engine.NotifyMove(m.Id, m.From, m.To, m.IsPlayer, moveTime);
                else Engine.Snap(m.Id, now);
            }
            for (int i = 0; i < f.Removed.Count; i++)
            {
                Engine.Remove(f.Removed[i], now);
                Payloads.Remove(f.Removed[i]);
            }
            foreach (KeyValuePair<long, object> kv in f.Payloads) Payloads[kv.Key] = kv.Value;
            foreach (KeyValuePair<long, GridPos> kv in f.Hidden)
            {
                Glide g;
                if (Engine.TryGetGlide(kv.Key, out g) && g.Destination != kv.Value) Engine.Snap(kv.Key, now);
            }
            DisplayedHidden = f.Hidden;
            if (f.Visible != null)
            {
                DisplayedVisible = f.Visible;
                DisplayedVisibleHeight = f.VisibleHeight;
            }
            LastProcessedSeq = f.Seq;
            return reset;
        }

        public void Update(double now)
        {
            Engine.Tick(now);
            Shown.Clear();
            foreach (Glide g in Engine.Glides) Shown.Add(g.Id);
            foreach (long id in DisplayedHidden.Keys) Shown.Add(id);
        }

        public Vec2 PositionOf(long id)
        {
            Glide g;
            if (Engine.TryGetGlide(id, out g)) return g.Started ? g.Visual : g.PathPoint(0);
            GridPos c;
            if (DisplayedHidden.TryGetValue(id, out c)) return c.ToVec();
            return new Vec2(0, 0);
        }

        public bool TryGetCameraTarget(out Vec2 pos)
        {
            if (PlayerId != long.MinValue && (Engine.IsGliding(PlayerId) || DisplayedHidden.ContainsKey(PlayerId)))
            {
                pos = PositionOf(PlayerId);
                return true;
            }
            pos = default(Vec2);
            return false;
        }

        public bool[] DisplayedVisible;
        public int DisplayedVisibleHeight;

        public int VisibleAt(GridPos p)
        {
            bool[] v = DisplayedVisible;
            int h = DisplayedVisibleHeight;
            if (v == null || h <= 0) return -1;
            int i = p.X * h + p.Y;
            if (p.X < 0 || p.Y < 0 || p.Y >= h || i >= v.Length) return -1;
            return v[i] ? 1 : 0;
        }

        public bool TryGetPlayerGlide(out Vec2 visual, out GridPos destination, out float progress, out long serial)
        {
            Glide g;
            if (PlayerId != long.MinValue && Engine.TryGetGlide(PlayerId, out g))
            {
                visual = g.Started ? g.Visual : g.PathPoint(0);
                destination = g.Destination;
                progress = g.Started ? g.Progress : 0f;
                serial = g.Serial;
                return true;
            }
            visual = default(Vec2);
            destination = default(GridPos);
            progress = 0f;
            serial = 0;
            return false;
        }

        public void FillPublish(HashSet<long> set)
        {
            set.Clear();
            foreach (Glide g in Engine.Glides) set.Add(g.Id);
        }

        public void Reset(double now)
        {
            Engine.Clear(now);
            DisplayedHidden = Empty;
            Payloads.Clear();
            Shown.Clear();
        }

        public void WriteTraceFrame(double now)
        {
            if (Trace == null) return;
            samples.Clear();
            foreach (long id in Shown)
            {
                Glide g;
                bool gliding = Engine.TryGetGlide(id, out g);
                GridPos truth;
                bool hidden = DisplayedHidden.TryGetValue(id, out truth);
                ObjectSample s = new ObjectSample();
                s.Id = id;
                s.Logical = hidden ? truth : (gliding ? g.Destination : default(GridPos));
                s.Visual = PositionOf(id);
                s.Gliding = true;
                s.Hidden = hidden;
                s.Serial = gliding ? g.Serial : 0;
                s.Progress = gliding ? g.Progress : 1f;
                samples.Add(s);
            }
            Trace.WriteFrame(now, samples);
        }
    }
}
