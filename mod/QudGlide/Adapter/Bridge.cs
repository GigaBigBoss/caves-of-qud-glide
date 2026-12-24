using System;
using System.Collections.Generic;
using System.Reflection;
using ConsoleLib.Console;
using QudGlide.Core;
using XRL;
using XRL.Core;
using XRL.World;

namespace QudGlide.Adapter
{
    public sealed class GlideExtra : QudScreenBufferExtra, IScreenBufferExtra
    {
        public FrameData Frame;

        public new void Free()
        {
            FrameData f = Frame;
            Frame = null;
            try
            {
                GlideBridge.Stats.ExtrasDisplayed++;
                if (f != null) GlideRuntime.FrameDisplayed(f);
            }
            catch (Exception ex)
            {
                GlideBridge.Fail("GlideExtra.Free", ex);
            }
            ImposterManager.freeExtra(this);
        }
    }

    public sealed class RenderHook : IEventHandler
    {
        public bool HandleEvent(BeforeRenderEvent E)
        {
            if (E.Pass == 1)
            {
                if (!E.AfterHandlers.Contains(this)) E.AfterHandlers.Add(this);
                return true;
            }
            GlideBridge.BeforeRender();
            return true;
        }
    }

    public sealed class BridgeStats
    {
        public long BeforeRender;
        public long AfterRender;
        public long Unmatched;
        public long FramesAttached;
        public long FramesReclaimed;
        public long ExtrasDisplayed;
        public long FramesDisplayed;
        public long MovesSeen;
        public long MovesEligible;
        public long Hidden;
        public long PlayerHooks;
        public double ScanMsTotal;
        public long BeforeTicks, BeforeMaxTicks, BeforeCount;
        public long AfterTicks, AfterMaxTicks, AfterCount;
        public long MaxObjects;

        public void AddBefore(long t)
        {
            BeforeTicks += t;
            BeforeCount++;
            if (t > BeforeMaxTicks) BeforeMaxTicks = t;
        }

        public void AddAfter(long t)
        {
            AfterTicks += t;
            AfterCount++;
            if (t > AfterMaxTicks) AfterMaxTicks = t;
        }

        public static double Ms(long ticks)
        {
            return ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }
    }

    public static class GlideBridge
    {
        const int MaxFailures = 20;
        const int PoolReserve = 16;
        const int HookOrder = -1000000;

        static readonly object Gate = new object();
        static readonly FrameSync sync = new FrameSync();
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameObject, object> ids = new System.Runtime.CompilerServices.ConditionalWeakTable<GameObject, object>();
        static readonly Dictionary<GameObject, Cell> lastCell = new Dictionary<GameObject, Cell>();
        static readonly HashSet<GameObject> seen = new HashSet<GameObject>();
        static readonly List<GameObject> goneScratch = new List<GameObject>();
        static readonly Dictionary<long, GameObject> tracked = new Dictionary<long, GameObject>();
        static readonly List<GameObject> restoreVisible = new List<GameObject>();
        static readonly HashSet<long> hideScratch = new HashSet<long>();
        static readonly List<long> idScratch = new List<long>();
        static readonly RenderHook hook = new RenderHook();
        static readonly FieldInfo poolField = typeof(ImposterManager).GetField("extraPool", BindingFlags.NonPublic | BindingFlags.Static);
        static readonly System.Diagnostics.Stopwatch scanWatch = new System.Diagnostics.Stopwatch();
        static long nextId;
        static Zone lastZone;
        static int lastPlayerX = -1, lastPlayerY = -1;
        static GameObject hookedPlayer;
        static GlideExtra armed;
        static bool hidThisRender;
        static bool restorePlayerFlag;
        static bool savedRenderHiddenPlayer;
        static int failures;

        public static readonly BridgeStats Stats = new BridgeStats();
        public static volatile bool Enabled = true;
        public static volatile bool PlayerOnly;
        public static string LastError;
        public static int FailureCount
        {
            get { return failures; }
        }

        public static bool PoolAccessible
        {
            get { return poolField != null; }
        }

        public static void Fail(string where, Exception ex)
        {
            LastError = where + ": " + ex;
            try { UnityEngine.Debug.LogError("[QudGlide] " + LastError); } catch { }
            if (++failures >= MaxFailures)
            {
                Enabled = false;
                try { UnityEngine.Debug.LogError("[QudGlide] too many errors; smooth movement disabled for this session"); } catch { }
            }
        }

        struct Facing
        {
            public GameObject Obj;
            public bool Right;
        }

        public static volatile bool FaceMovement = true;
        static readonly List<long> stepIds = new List<long>();
        static readonly List<int> stepDx = new List<int>();
        static readonly Dictionary<long, Facing> facing = new Dictionary<long, Facing>();
        static readonly List<KeyValuePair<XRL.World.Parts.Render, bool>> restoreFlip = new List<KeyValuePair<XRL.World.Parts.Render, bool>>();
        static readonly List<long> faceDrop = new List<long>();
        public static long FacingApplied;

        static void ApplyFacing(Zone z)
        {
            if (!FaceMovement || facing.Count == 0) return;
            faceDrop.Clear();
            foreach (KeyValuePair<long, Facing> kv in facing)
            {
                GameObject o = kv.Value.Obj;
                if (o == null || o.IsInvalid())
                {
                    faceDrop.Add(kv.Key);
                    continue;
                }
                Cell c = o.CurrentCell;
                if (c == null || c.ParentZone != z) continue;
                XRL.World.Parts.Render r = o.Render;
                if (r == null) continue;
                GameObject leader = o.PartyLeader;
                bool party = o.IsPlayer() || (leader != null && leader.Render != null && leader.Render.PartyFlip);
                bool want = kv.Value.Right != party;
                if (r.HFlip != want)
                {
                    restoreFlip.Add(new KeyValuePair<XRL.World.Parts.Render, bool>(r, r.HFlip));
                    r.HFlip = want;
                    FacingApplied++;
                }
            }
            foreach (long id in faceDrop)
                if (!(facing[id].Obj != null && facing[id].Obj.IsPlayer())) facing.Remove(id);
        }

        static void PruneFacing(Zone keep)
        {
            faceDrop.Clear();
            foreach (KeyValuePair<long, Facing> kv in facing)
            {
                GameObject o = kv.Value.Obj;
                Cell c = o != null && !o.IsInvalid() ? o.CurrentCell : null;
                if (c == null || c.ParentZone != keep) faceDrop.Add(kv.Key);
            }
            foreach (long id in faceDrop) facing.Remove(id);
            faceDrop.Clear();
        }

        public static string FacingDebug(long id)
        {
            try
            {
                Facing f;
                if (!facing.TryGetValue(id, out f)) return "none";
                GameObject o = f.Obj;
                XRL.World.Parts.Render r = o != null ? o.Render : null;
                if (r == null) return "norender";
                GameObject leader = o.PartyLeader;
                bool party = o.IsPlayer() || (leader != null && leader.Render != null && leader.Render.PartyFlip);
                return (f.Right ? "R" : "L") + " h" + (r.HFlip ? 1 : 0) + " pf" + (r.PartyFlip ? 1 : 0) + " party" + (party ? 1 : 0) + " ldr" + (leader != null ? 1 : 0);
            }
            catch (Exception) { return "err"; }
        }

        static void RestoreFacing()
        {
            for (int i = restoreFlip.Count - 1; i >= 0; i--)
            {
                try { restoreFlip[i].Key.HFlip = restoreFlip[i].Value; }
                catch (Exception ex) { Fail("RestoreFacing", ex); }
            }
            restoreFlip.Clear();
        }

        static long IdOf(GameObject obj)
        {
            return (long)ids.GetValue(obj, o => (object)System.Threading.Interlocked.Increment(ref nextId));
        }

        static bool[] visSnap = new bool[0];
        static Zone visZone;
        static int visH;
        static volatile bool resetRequested;
        const double StaleMoveMs = 250.0;

        static bool WasVisible(Cell c)
        {
            if (c == null || c.ParentZone != visZone) return false;
            int i = c.X * visH + c.Y;
            return i >= 0 && i < visSnap.Length && visSnap[i];
        }

        static void SnapshotVisibility()
        {
            Zone z = The.ActiveZone;
            if (z == null) return;
            int w = z.Width, h = z.Height;
            if (visSnap.Length != w * h) visSnap = new bool[w * h];
            for (int x = 0; x < w; x++)
                for (int y = 0; y < h; y++)
                {
                    Cell c = z.GetCell(x, y);
                    visSnap[x * h + y] = c != null && c.IsVisible();
                }
            visZone = z;
            visH = h;
        }

        public static void RequestReset()
        {
            resetRequested = true;
        }

        static void ServiceReset()
        {
            if (!resetRequested) return;
            resetRequested = false;
            ResetAll();
        }

        static int Sign(int v)
        {
            return v > 0 ? 1 : v < 0 ? -1 : 0;
        }

        static void RecordMove(GameObject obj, Cell from, Cell to, double now)
        {
            Stats.MovesSeen++;
            XRL.World.Parts.Render render = obj.Render;
            if (render == null) return;
            long id = IdOf(obj);
            bool isPlayer = obj.IsPlayer();
            int dx = to.X - from.X;
            int dy = to.Y - from.Y;
            int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
            bool eligible = dist >= 1 && dist <= 2
                && render.Visible
                && (isPlayer || !PlayerOnly)
                && (WasVisible(from) || WasVisible(to));
            if (FaceMovement && dx != 0 && dist <= 4 && obj.Brain != null)
            {
                if (facing.Count >= 4000 && !facing.ContainsKey(id)) PruneFacing(to.ParentZone);
                facing[id] = new Facing { Obj = obj, Right = dx > 0 };
                stepIds.Add(id);
                stepDx.Add(dx);
            }
            if (!eligible && !sync.IsTracked(id) && !tracked.ContainsKey(id)) return;
            GlideTile payload = eligible ? GlideTile.CaptureCellCached(id, obj, to) : null;
            GlideTile.ApplyLight(payload, to);
            Facing fc;
            if (payload != null && FaceMovement && facing.TryGetValue(id, out fc)) payload.HFlip = fc.Right;
            eligible = eligible && payload != null;
            if (eligible) Stats.MovesEligible++;
            GridPos a = new GridPos(from.X, from.Y);
            GridPos b = new GridPos(to.X, to.Y);
            if (eligible && dist == 2)
            {
                GridPos mid = new GridPos(from.X + Sign(dx), from.Y + Sign(dy));
                AddMove(id, a, mid, isPlayer, true, payload, now);
                a = mid;
            }
            AddMove(id, a, b, isPlayer, eligible, payload, now);
            tracked[id] = obj;
        }

        static void AddMove(long id, GridPos from, GridPos to, bool isPlayer, bool eligible, object payload, double now)
        {
            MoveData m = new MoveData();
            m.Id = id;
            m.From = from;
            m.To = to;
            m.IsPlayer = isPlayer;
            m.TimeMs = now;
            m.Payload = payload;
            m.Eligible = eligible;
            sync.AddMove(m);
        }

        public static void ZoneStep(Zone a, Zone b, out int dx, out int dy)
        {
            dx = 0;
            dy = 0;
            if (a == null || b == null) return;
            string ia = a.ZoneID, ib = b.ZoneID;
            if (ia == null || ib == null || ia.IndexOf('.') < 0 || ib.IndexOf('.') < 0) return;
            if (a.ZoneWorld != b.ZoneWorld || a.Z != b.Z) return;
            int ax = a.wX * 3 + a.X, ay = a.wY * 3 + a.Y;
            int bx = b.wX * 3 + b.X, by = b.wY * 3 + b.Y;
            int sx = bx - ax, sy = by - ay;
            if (sx < -1 || sx > 1 || sy < -1 || sy > 1 || (sx == 0 && sy == 0)) return;
            dx = sx;
            dy = sy;
        }

        static void Scan(Zone z, bool zoneChanged, double now)
        {
            if (zoneChanged) lastCell.Clear();
            seen.Clear();
            int w = z.Width;
            int h = z.Height;
            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    Cell c = z.GetCell(x, y);
                    if (c == null) continue;
                    Cell.ObjectRack objs = c.Objects;
                    for (int i = 0; i < objs.Count; i++)
                    {
                        GameObject obj = objs[i];
                        if (obj == null || obj.Render == null) continue;
                        if (!seen.Add(obj)) continue;
                        Cell prev;
                        if (lastCell.TryGetValue(obj, out prev))
                        {
                            if (prev != c)
                            {
                                if (prev.ParentZone == z) RecordMove(obj, prev, c, now);
                                lastCell[obj] = c;
                            }
                        }
                        else
                        {
                            lastCell[obj] = c;
                        }
                    }
                }
            }
            if (lastCell.Count != seen.Count)
            {
                goneScratch.Clear();
                foreach (GameObject o in lastCell.Keys)
                    if (!seen.Contains(o)) goneScratch.Add(o);
                for (int i = 0; i < goneScratch.Count; i++) lastCell.Remove(goneScratch[i]);
            }
            if (seen.Count > Stats.MaxObjects) Stats.MaxObjects = seen.Count;
        }

        static Queue<QudScreenBufferExtra> Pool()
        {
            return poolField == null ? null : poolField.GetValue(null) as Queue<QudScreenBufferExtra>;
        }

        static bool IsPoolHead(GlideExtra e)
        {
            Queue<QudScreenBufferExtra> q = Pool();
            if (q == null) return false;
            lock (q) return q.Count > 0 && ReferenceEquals(q.Peek(), e);
        }

        static GlideExtra EnsurePoolHead()
        {
            Queue<QudScreenBufferExtra> q = Pool();
            if (q == null) return null;
            lock (q)
            {
                while (q.Count > 0 && !(q.Peek() is GlideExtra)) q.Dequeue();
                if (q.Count < PoolReserve)
                {
                    List<QudScreenBufferExtra> keep = new List<QudScreenBufferExtra>(q);
                    q.Clear();
                    foreach (QudScreenBufferExtra e in keep) q.Enqueue(e);
                    while (q.Count < PoolReserve) q.Enqueue(new GlideExtra());
                }
                return q.Peek() as GlideExtra;
            }
        }

        public static void BeforeRender()
        {
            long prof0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                ServiceReset();
                if (!Enabled) return;
                lock (Gate)
                {
                    Stats.BeforeRender++;
                    RestoreHidden();
                    Zone z = The.ActiveZone;
                    if (z == null) return;
                    bool zoneChanged = z != lastZone;
                    Zone prevZone = lastZone;
                    lastZone = z;
                    double now = GlideClock.NowMs;

                    if (armed != null)
                    {
                        if (armed.Frame != null && IsPoolHead(armed))
                        {
                            for (int i = 0; i < armed.Frame.Moves.Count; i++)
                            {
                                MoveData m = armed.Frame.Moves[i];
                                if (now - m.TimeMs > StaleMoveMs) m.Eligible = false;
                            }
                            sync.Restore(armed.Frame);
                            armed.Frame = null;
                            Stats.FramesReclaimed++;
                        }
                        armed = null;
                    }

                    scanWatch.Restart();
                    Scan(z, zoneChanged, now);
                    ApplyFacing(z);
                    scanWatch.Stop();
                    Stats.ScanMsTotal += scanWatch.Elapsed.TotalMilliseconds;

                    FrameData frame = sync.BeginRender(zoneChanged, hideScratch);
                    frame.StepIds.AddRange(stepIds);
                    frame.StepDx.AddRange(stepDx);
                    stepIds.Clear();
                    stepDx.Clear();
                    if (zoneChanged)
                    {
                        int zdx, zdy;
                        ZoneStep(prevZone, z, out zdx, out zdy);
                        frame.ZoneDx = zdx;
                        frame.ZoneDy = zdy;
                        frame.ZonePrevPlayerX = lastPlayerX;
                        frame.ZonePrevPlayerY = lastPlayerY;
                    }
                    Cell pc = The.Player != null ? The.Player.CurrentCell : null;
                    if (pc != null && pc.ParentZone == z)
                    {
                        lastPlayerX = pc.X;
                        lastPlayerY = pc.Y;
                        if (frame.ZoneDx != 0 || frame.ZoneDy != 0)
                        {
                            frame.ZoneNewPlayerX = pc.X;
                            frame.ZoneNewPlayerY = pc.Y;
                        }
                    }
                    if (zoneChanged) tracked.Clear();

                    foreach (long id in hideScratch)
                    {
                        GameObject obj;
                        tracked.TryGetValue(id, out obj);
                        Cell c = obj != null && obj.IsValid() ? obj.CurrentCell : null;
                        if (c == null || c.ParentZone != z)
                        {
                            sync.Drop(id);
                            continue;
                        }
                        frame.Hidden[id] = new GridPos(c.X, c.Y);
                        GlideTile tile = GlideTile.CaptureCached(id, obj);
                        if (tile != null) frame.Payloads[id] = tile;
                        XRL.World.Parts.Render r = obj.Render;
                        if (r != null && r.Visible)
                        {
                            r.Visible = false;
                            restoreVisible.Add(obj);
                            Stats.Hidden++;
                        }
                        if (obj.IsPlayer() && !restorePlayerFlag)
                        {
                            savedRenderHiddenPlayer = XRLCore.RenderHiddenPlayer;
                            XRLCore.RenderHiddenPlayer = false;
                            restorePlayerFlag = true;
                        }
                    }
                    hidThisRender = true;

                    idScratch.Clear();
                    foreach (KeyValuePair<long, GameObject> kv in tracked)
                        if (!sync.IsTracked(kv.Key) && !hideScratch.Contains(kv.Key)) idScratch.Add(kv.Key);
                    for (int i = 0; i < idScratch.Count; i++) tracked.Remove(idScratch[i]);
                }
            }
            catch (Exception ex)
            {
                Fail("BeforeRender", ex);
            }
            finally
            {
                Stats.AddBefore(System.Diagnostics.Stopwatch.GetTimestamp() - prof0);
            }
        }

        public static void AfterRender(XRLCore core, ScreenBuffer buffer)
        {
            long prof0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                ServiceReset();
                lock (Gate)
                {
                    Stats.AfterRender++;
                    RestoreHidden();
                    EnsurePlayerHook();
                    SnapshotVisibility();
                    GlideTile.SnapshotLight(The.ActiveZone);
                    if (!hidThisRender)
                    {
                        Stats.Unmatched++;
                        return;
                    }
                    hidThisRender = false;
                    FrameData frame = sync.TakePending();
                    if (frame == null) return;
                    GlideExtra head = EnsurePoolHead();
                    if (head == null)
                    {
                        sync.Restore(frame);
                        return;
                    }
                    if (head.Frame != null)
                    {
                        sync.Restore(frame);
                        sync.Restore(head.Frame);
                        head.Frame = null;
                        frame = sync.TakePending();
                    }
                    if (visSnap.Length > 0 && visZone == The.ActiveZone)
                    {
                        frame.Visible = (bool[])visSnap.Clone();
                        frame.VisibleHeight = visH;
                    }
                    head.Frame = frame;
                    armed = head;
                    Stats.FramesAttached++;
                }
            }
            catch (Exception ex)
            {
                Fail("AfterRender", ex);
            }
            finally
            {
                Stats.AddAfter(System.Diagnostics.Stopwatch.GetTimestamp() - prof0);
            }
        }

        static void EnsurePlayerHook()
        {
            GameObject p = The.Player;
            if (!ReferenceEquals(p, hookedPlayer))
            {
                try
                {
                    if (hookedPlayer != null) hookedPlayer.UnregisterEvent(hook, BeforeRenderEvent.ID);
                }
                catch { }
                hookedPlayer = p;
                if (p != null) Stats.PlayerHooks++;
            }
            if (p != null) p.RegisterEvent(hook, BeforeRenderEvent.ID, HookOrder, false);
        }

        static void RestoreHidden()
        {
            RestoreFacing();
            for (int i = 0; i < restoreVisible.Count; i++)
            {
                try
                {
                    XRL.World.Parts.Render r = restoreVisible[i].Render;
                    if (r != null) r.Visible = true;
                }
                catch (Exception ex)
                {
                    Fail("RestoreHidden", ex);
                }
            }
            restoreVisible.Clear();
            if (restorePlayerFlag)
            {
                XRLCore.RenderHiddenPlayer = savedRenderHiddenPlayer;
                restorePlayerFlag = false;
            }
        }

        public static HashSet<long> TryPublish(HashSet<long> glidingIds, long processedSeq)
        {
            if (!System.Threading.Monitor.TryEnter(Gate)) return null;
            try
            {
                return sync.Publish(glidingIds, processedSeq);
            }
            finally
            {
                System.Threading.Monitor.Exit(Gate);
            }
        }

        public static void ResetAll()
        {
            lock (Gate)
            {
                RestoreHidden();
                sync.Reset();
                lastCell.Clear();
                tracked.Clear();
                lastZone = null;
                facing.Clear(); GlideTile.ClearLooks();
                armed = null;
            }
        }
    }
}
