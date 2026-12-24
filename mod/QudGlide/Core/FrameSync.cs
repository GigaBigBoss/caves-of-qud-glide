using System.Collections.Generic;

namespace QudGlide.Core
{
    public sealed class MoveData
    {
        public long Id;
        public GridPos From;
        public GridPos To;
        public bool IsPlayer;
        public bool Eligible;
        public double TimeMs;
        public object Payload;
    }

    public static class GlideClock
    {
        static readonly System.Diagnostics.Stopwatch Watch = System.Diagnostics.Stopwatch.StartNew();

        public static double NowMs
        {
            get { return Watch.Elapsed.TotalMilliseconds; }
        }
    }

    public sealed class FrameData
    {
        public long Seq;
        public bool ZoneChanged;
        public int ZoneDx;
        public int ZoneDy;
        public readonly List<long> StepIds = new List<long>();
        public readonly List<int> StepDx = new List<int>();
        public int ZonePrevPlayerX = -1;
        public int ZonePrevPlayerY = -1;
        public int ZoneNewPlayerX = -1, ZoneNewPlayerY = -1;
        public readonly List<MoveData> Moves = new List<MoveData>();
        public readonly Dictionary<long, GridPos> Hidden = new Dictionary<long, GridPos>();
        public readonly Dictionary<long, object> Payloads = new Dictionary<long, object>();
        public readonly List<long> Removed = new List<long>();
        public bool[] Visible;
        public int VisibleHeight;
    }

    public sealed class FrameSync
    {
        readonly Dictionary<long, long> unconfirmed = new Dictionary<long, long>();
        readonly List<MoveData> pendingMoves = new List<MoveData>();
        readonly List<long> scratch = new List<long>();
        HashSet<long> published = new HashSet<long>();
        long publishedSeq;
        long nextSeq = 1;
        FrameData pending;

        public int PendingMoveCount
        {
            get { return pendingMoves.Count; }
        }

        public bool IsTracked(long id)
        {
            return unconfirmed.ContainsKey(id) || published.Contains(id);
        }

        public void AddMove(MoveData m)
        {
            pendingMoves.Add(m);
        }

        public FrameData BeginRender(bool zoneChanged, HashSet<long> hideOut)
        {
            if (pending == null)
            {
                pending = new FrameData();
                pending.Seq = nextSeq++;
            }
            if (zoneChanged)
            {
                pending.ZoneChanged = true;
                pending.Moves.Clear();
                pendingMoves.Clear();
                unconfirmed.Clear();
                published.Clear();
            }
            for (int i = 0; i < pendingMoves.Count; i++)
            {
                pending.Moves.Add(pendingMoves[i]);
                unconfirmed[pendingMoves[i].Id] = pending.Seq;
            }
            pendingMoves.Clear();

            scratch.Clear();
            foreach (KeyValuePair<long, long> kv in unconfirmed)
                if (kv.Value <= publishedSeq) scratch.Add(kv.Key);
            for (int i = 0; i < scratch.Count; i++) unconfirmed.Remove(scratch[i]);

            hideOut.Clear();
            foreach (long id in published) hideOut.Add(id);
            foreach (long id in unconfirmed.Keys) hideOut.Add(id);
            pending.Hidden.Clear();
            pending.Payloads.Clear();
            return pending;
        }

        public void Drop(long id)
        {
            unconfirmed.Remove(id);
            if (pending == null) return;
            pending.Removed.Add(id);
            for (int i = pending.Moves.Count - 1; i >= 0; i--)
                if (pending.Moves[i].Id == id) pending.Moves.RemoveAt(i);
        }

        public void Restore(FrameData f)
        {
            if (f == null) return;
            if (pending == null)
            {
                pending = f;
                return;
            }
            if (ReferenceEquals(pending, f)) return;
            pending.ZoneChanged |= f.ZoneChanged;
            pending.StepIds.InsertRange(0, f.StepIds);
            pending.StepDx.InsertRange(0, f.StepDx);
            if (pending.ZoneDx == 0 && pending.ZoneDy == 0)
            {
                pending.ZoneDx = f.ZoneDx;
                pending.ZoneDy = f.ZoneDy;
                pending.ZonePrevPlayerX = f.ZonePrevPlayerX;
                pending.ZonePrevPlayerY = f.ZonePrevPlayerY;
                pending.ZoneNewPlayerX = f.ZoneNewPlayerX;
                pending.ZoneNewPlayerY = f.ZoneNewPlayerY;
            }
            pending.Moves.InsertRange(0, f.Moves);
            for (int i = 0; i < f.Removed.Count; i++) pending.Removed.Add(f.Removed[i]);
            if (f.Seq < pending.Seq)
                for (int i = 0; i < f.Moves.Count; i++)
                {
                    long seq;
                    if (unconfirmed.TryGetValue(f.Moves[i].Id, out seq) && seq == f.Seq) unconfirmed[f.Moves[i].Id] = pending.Seq;
                }
        }

        public FrameData TakePending()
        {
            FrameData p = pending;
            pending = null;
            return p;
        }

        public HashSet<long> Publish(HashSet<long> glidingIds, long processedSeq)
        {
            HashSet<long> old = published;
            published = glidingIds;
            if (processedSeq > publishedSeq) publishedSeq = processedSeq;
            old.Clear();
            return old;
        }

        public void Reset()
        {
            unconfirmed.Clear();
            pendingMoves.Clear();
            published.Clear();
            pending = null;
        }
    }
}
