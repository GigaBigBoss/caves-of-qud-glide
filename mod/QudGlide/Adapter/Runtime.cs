using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using ConsoleLib.Console;
using QudGlide.Core;
using UnityEngine;
using XRL.UI;

namespace QudGlide.Adapter
{
    public sealed class GlideRuntime : MonoBehaviour
    {
        public static GlideRuntime Instance;
        public static bool ZoneScrollActive { get { GlideRuntime r = Instance; return r != null && r.fx.ZoneActive; } }

        sealed class Overlay
        {
            public ex3DSprite2 Sprite;
            public GlideTile Tile;
            public Color Foreground;
            public Color Background;
            public Color Detail;
            public GridPos Logical;
            public float Alpha = 1f;
        }

        const float CameraSnapTiles = 6f;

        readonly GlideSettings settings = new GlideSettings();
        readonly ScreenFx fx = new ScreenFx();
        readonly StringBuilder stepLog = new StringBuilder();
        readonly Dictionary<long, Overlay> overlays = new Dictionary<long, Overlay>();
        readonly List<long> releaseScratch = new List<long>();
        readonly StringBuilder extra = new StringBuilder(4096);
        GlideCoordinator coord;
        HashSet<long> publishSet = new HashSet<long>();
        bool smoothCamera = true;
        double nextSettingsRefresh;
        double nextHeartbeat;
        double nextLogHeartbeat;
        StreamWriter traceWriter;
        int framesSinceFlush;
        bool loggedFirstFrame;

        Camera mapCam;
        bool camInit;
        bool camSaved;
        Vector3 camSavedLocal;
        Vector3 lastGameCam;
        float lastCamSize;
        Vector3 displayedCam;
        Vector3 tweenFrom;
        Vector3 tweenTo;
        double tweenStart;
        double tweenDur;
        bool tweenActive;
        bool camFollow;
        bool applyCam;
        long followSerial;
        float followStartProg;
        Vector3 followOffset;
        bool camResetPending;
        Vector3 logGameCam;
        Vector3 logShownCam;
        bool logFollow;
        long preCullCalls;
        long camSnaps;
        long camTweens;
        long glidesQueued;
        long framesDisplayed;
        double lastFrameMs;

        double Now
        {
            get { return GlideClock.NowMs; }
        }

        public static void EnsureCreated()
        {
            if (Instance != null) return;
            UnityEngine.GameObject go = new UnityEngine.GameObject("QudGlideRuntime");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<GlideRuntime>();
            UnityEngine.Debug.Log("[QudGlide] runtime created");
        }

        public static void FrameDisplayed(FrameData f)
        {
            if (Instance == null) EnsureCreated();
            if (Instance == null) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            Instance.OnFrameDisplayed(f);
            long dt = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            Instance.fdTicks += dt;
            Instance.fdCount++;
            if (dt > Instance.fdMax) Instance.fdMax = dt;
        }

        long fdTicks, fdCount, fdMax;
        long fxUpdMax, prewarmMax, hbMax, cameraMax, fxFrameMax;
        int lastGc0;

        void Awake()
        {
            coord = new GlideCoordinator(settings);
            RefreshSettings(true);
        }

        void OnEnable()
        {
            Camera.onPreCull += OnCameraPreCull;
            Camera.onPostRender += OnCameraPostRender;
        }

        void OnDisable()
        {
            Camera.onPreCull -= OnCameraPreCull;
            Camera.onPostRender -= OnCameraPostRender;
        }

        static bool OptionYes(string id, bool dflt)
        {
            string v = Options.GetOption(id, dflt ? "Yes" : "No");
            return string.Equals(v, "Yes", StringComparison.OrdinalIgnoreCase);
        }

        public static double ParseSpeedMs(string v, double dflt)
        {
            if (string.IsNullOrEmpty(v)) return dflt;
            int end = v.LastIndexOf("ms", StringComparison.OrdinalIgnoreCase);
            if (end <= 0) return dflt;
            int start = end;
            while (start > 0 && char.IsDigit(v[start - 1])) start--;
            double d;
            if (start < end && double.TryParse(v.Substring(start, end - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 50 && d <= 1600) return d;
            return dflt;
        }

        void RefreshSettings(bool force)
        {
            double now = Now;
            if (!force && now < nextSettingsRefresh) return;
            nextSettingsRefresh = now + 1000.0;
            try
            {
                bool enabled = OptionYes("OptionQudGlideEnabled", true);
                bool playerOnly = OptionYes("OptionQudGlidePlayerOnly", false);
                settings.Enabled = enabled;
                settings.PlayerOnly = playerOnly;
                GlideBridge.PlayerOnly = playerOnly;
                if (!enabled && GlideBridge.Enabled && GlideBridge.FailureCount < 20) GlideBridge.Enabled = false;
                if (enabled && !GlideBridge.Enabled && GlideBridge.FailureCount < 20) GlideBridge.Enabled = true;
                smoothCamera = OptionYes("OptionQudGlideCamera", true);
                fx.FogOn = OptionYes("OptionQudGlideFog", true);
                GlideBridge.FaceMovement = OptionYes("OptionQudGlideFacing", true);
                string zoneOpt = Options.GetOption("OptionQudGlideZone", "Normal 300ms");
                fx.ZoneMs = zoneOpt != null && zoneOpt.StartsWith("Off", StringComparison.OrdinalIgnoreCase) ? 0 : ParseSpeedMs(zoneOpt, 300.0);
                settings.DurationMs = ParseSpeedMs(Options.GetOption("OptionQudGlideSpeed", "tgstation run 150ms"), 150.0);
                fx.FadeMs = settings.DurationMs;
                settings.DiagonalStretch = OptionYes("OptionQudGlideDiagonal", true);
                settings.Easing = EasingKind.Linear;
                bool wantTrace = OptionYes("OptionQudGlideTelemetry", false);
                if (wantTrace && traceWriter == null) StartTrace();
                if (!wantTrace && traceWriter != null) StopTrace();
                if (!enabled && overlays.Count > 0) ResetVisuals();
            }
            catch (Exception ex)
            {
                GlideBridge.Fail("RefreshSettings", ex);
            }
        }

        void StartTrace()
        {
            string path = XRL.DataManager.SavePath("qudglide-trace.jsonl");
            traceWriter = new StreamWriter(path, false);
            coord.AttachTrace(new TraceRecorder(traceWriter, settings));
            UnityEngine.Debug.Log("[QudGlide] telemetry -> " + path);
        }

        void StopTrace()
        {
            coord.AttachTrace(null);
            if (traceWriter != null) traceWriter.Dispose();
            traceWriter = null;
        }

        void OnDestroy()
        {
            StopTrace();
            ReleaseAll();
        }

        void ReleaseAll()
        {
            foreach (Overlay o in overlays.Values) Release(o);
            overlays.Clear();
        }

        void ResetVisuals()
        {
            coord.Reset(Now);
            ReleaseAll();
            fx.ClearAll();
            camResetPending = true;
        }

        void OnFrameDisplayed(FrameData f)
        {
            framesDisplayed++;
            GlideBridge.Stats.FramesDisplayed++;
            for (int i = 0; i < f.Moves.Count; i++)
                if (f.Moves[i].Eligible) glidesQueued++;
            if (coord.Trace != null)
            for (int i = 0; i < f.StepIds.Count && i < f.StepDx.Count; i++)
            {
                if (stepLog.Length > 0) stepLog.Append(',');
                stepLog.Append('[').Append(f.StepIds[i]).Append(',').Append(f.StepDx[i]).Append(']');
            }
            try
            {
                long q0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (GlideBridge.Enabled) fx.OnFrame(f, coord.DisplayedVisible, coord.DisplayedVisibleHeight, lastGameCam, camInit, Now);
                long qd = System.Diagnostics.Stopwatch.GetTimestamp() - q0;
                if (qd > fxFrameMax) fxFrameMax = qd;
            }
            catch (Exception ex)
            {
                GlideBridge.Fail("ScreenFx.OnFrame", ex);
            }
            if (coord.OnFrameDisplayed(f, Now))
            {
                ReleaseAll();
                camResetPending = true;
            }
            if (!loggedFirstFrame)
            {
                loggedFirstFrame = true;
                UnityEngine.Debug.Log("[QudGlide] first frame displayed through buffer-extra sync");
            }
        }

        long luTicks, luMax, luCount;
        int overlaysMax, fadesMax;
        long lastBeforeTicks, lastBeforeCount, lastAfterTicks, lastAfterCount;

        void LateUpdate()
        {
            long prof0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                LateUpdateBody();
            }
            finally
            {
                long dt = System.Diagnostics.Stopwatch.GetTimestamp() - prof0;
                luTicks += dt;
                luCount++;
                if (dt > luMax) luMax = dt;
                if (overlays.Count > overlaysMax) overlaysMax = overlays.Count;
                if (fx.ActiveFades > fadesMax) fadesMax = fx.ActiveFades;
            }
        }

        string PerfJson()
        {
            BridgeStats s = GlideBridge.Stats;
            long bt = s.BeforeTicks, bc = s.BeforeCount, at = s.AfterTicks, ac = s.AfterCount;
            double brAvg = bc > lastBeforeCount ? BridgeStats.Ms(bt - lastBeforeTicks) / (bc - lastBeforeCount) : 0;
            double arAvg = ac > lastAfterCount ? BridgeStats.Ms(at - lastAfterTicks) / (ac - lastAfterCount) : 0;
            string j = ",\"brAvgMs\":" + F(brAvg) + ",\"brMaxMs\":" + F(BridgeStats.Ms(s.BeforeMaxTicks))
                + ",\"arAvgMs\":" + F(arAvg) + ",\"arMaxMs\":" + F(BridgeStats.Ms(s.AfterMaxTicks))
                + ",\"luAvgMs\":" + F(luCount > 0 ? BridgeStats.Ms(luTicks) / luCount : 0) + ",\"luMaxMs\":" + F(BridgeStats.Ms(luMax))
                + ",\"fdAvgMs\":" + F(fdCount > 0 ? BridgeStats.Ms(fdTicks) / fdCount : 0) + ",\"fdMaxMs\":" + F(BridgeStats.Ms(fdMax))
                + ",\"fxUpdMaxMs\":" + F(BridgeStats.Ms(fxUpdMax)) + ",\"prewarmMaxMs\":" + F(BridgeStats.Ms(prewarmMax))
                + ",\"fxFrameMaxMs\":" + F(BridgeStats.Ms(fxFrameMax)) + ",\"gc0\":" + (GC.CollectionCount(0) - lastGc0)
                + ",\"hbMaxMs\":" + F(BridgeStats.Ms(hbMax)) + ",\"camMaxMs\":" + F(BridgeStats.Ms(cameraMax))
                + ",\"gcMB\":" + F(GC.GetTotalMemory(false) / 1048576.0)
                + ",\"overlaysMax\":" + overlaysMax + ",\"fadesMax\":" + fadesMax + ",\"objects\":" + s.MaxObjects + ",\"fxPool\":" + fx.PoolCreated + ",\"cellLooks\":" + GlideTile.CellLooks + ",\"cellLookMisses\":" + GlideTile.CellLookMisses;
            lastBeforeTicks = bt; lastBeforeCount = bc; lastAfterTicks = at; lastAfterCount = ac;
            s.BeforeMaxTicks = 0; s.AfterMaxTicks = 0; s.MaxObjects = 0;
            luTicks = 0; luCount = 0; luMax = 0; overlaysMax = 0; fadesMax = 0;
            fdTicks = 0; fdCount = 0; fdMax = 0;
            fxUpdMax = 0; prewarmMax = 0; hbMax = 0; cameraMax = 0; fxFrameMax = 0;
            lastGc0 = GC.CollectionCount(0);
            return j;
        }

        void LateUpdateBody()
        {
            try
            {
                RefreshSettings(false);
                double now = Now;
                if (!GlideBridge.Enabled)
                {
                    if (overlays.Count > 0) ResetVisuals();
                    fx.ClearAll();
                    GlideBridge.RequestReset();
                    UpdateCamera(now);
                    Heartbeat(now);
                    return;
                }
                coord.Update(now);
                long pc0 = System.Diagnostics.Stopwatch.GetTimestamp();
                UpdateCamera(now);
                long pcd = System.Diagnostics.Stopwatch.GetTimestamp() - pc0;
                if (pcd > cameraMax) cameraMax = pcd;
                long pf0 = System.Diagnostics.Stopwatch.GetTimestamp();
                fx.Update(now);
                long pf1 = System.Diagnostics.Stopwatch.GetTimestamp();
                if ((fx.ZoneMs > 0 || fx.FogOn) && framesDisplayed > 0) fx.Prewarm(fx.ZoneMs > 0 ? 3100 : 400, 10);
                long pf2 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (pf1 - pf0 > fxUpdMax) fxUpdMax = pf1 - pf0;
                if (pf2 - pf1 > prewarmMax) prewarmMax = pf2 - pf1;

                GameManager gm = GameManager.Instance;
                bool telemetry = coord.Trace != null;
                if (telemetry) BeginExtra(now, gm);

                bool modalView = false;
                try { modalView = gm != null && gm.CurrentGameView != "Stage"; } catch (Exception) { }
                if (gm != null && gm.TileRoot != null)
                {
                    foreach (long id in coord.Shown)
                    {
                        object payload;
                        if (!coord.Payloads.TryGetValue(id, out payload)) continue;
                        GlideTile tile = payload as GlideTile;
                        if (tile == null) continue;
                        Overlay o = Acquire(id, tile, gm);
                        if (o == null) continue;
                        Vec2 pos = coord.PositionOf(id);
                        o.Logical = LogicalOf(id, pos);
                        o.Alpha = modalView ? 0f : SightAlpha(pos);
                        o.Sprite.color = WithAlpha(o.Foreground, o.Alpha);
                        o.Sprite.backcolor = WithAlpha(o.Background, o.Alpha);
                        o.Sprite.detailcolor = WithAlpha(o.Detail, o.Alpha);
                        o.Sprite.transform.localPosition = gm.getTileCenter(pos.X, pos.Y, 5f);
                        if (telemetry) ExtraSprite(id, o, gm);
                    }
                }

                releaseScratch.Clear();
                foreach (KeyValuePair<long, Overlay> kv in overlays)
                    if (!coord.Shown.Contains(kv.Key)) releaseScratch.Add(kv.Key);
                if (telemetry) extra.Append("],\"rel\":[");
                for (int i = 0; i < releaseScratch.Count; i++)
                {
                    Overlay o = overlays[releaseScratch[i]];
                    if (telemetry) ExtraRelease(releaseScratch[i], o, gm, i);
                    Release(o);
                    overlays.Remove(releaseScratch[i]);
                }

                coord.FillPublish(publishSet);
                HashSet<long> recycled = GlideBridge.TryPublish(publishSet, coord.LastProcessedSeq);
                if (recycled != null) publishSet = recycled;

                if (telemetry)
                {
                    extra.Append(']');
                    fx.AppendTelemetry(extra, now);
                    extra.Append(",\"st\":[").Append(stepLog.ToString()).Append(']');
                    stepLog.Length = 0;
                    extra.Append('}');
                    coord.Trace.FrameExtra = extra.ToString();
                    coord.WriteTraceFrame(now);
                    if (++framesSinceFlush >= 30)
                    {
                        framesSinceFlush = 0;
                        coord.Trace.Flush();
                    }
                }
                lastFrameMs = now;
                Heartbeat(now);
            }
            catch (Exception ex)
            {
                GlideBridge.Fail("LateUpdate", ex);
            }
        }

        static Color WithAlpha(Color c, float a)
        {
            c.a *= a;
            return c;
        }

        float SightAlpha(Vec2 pos)
        {
            if (!fx.FogOn) return 1f;
            int ax = (int)Math.Floor(pos.X), ay = (int)Math.Floor(pos.Y);
            int bx = (int)Math.Ceiling(pos.X), by = (int)Math.Ceiling(pos.Y);
            float fx0 = (float)(pos.X - ax), fy0 = (float)(pos.Y - ay);
            float t = Math.Max(fx0, fy0);
            int va = coord.VisibleAt(new GridPos(ax, ay));
            int vb = coord.VisibleAt(new GridPos(bx, by));
            float a = va == 0 ? 0f : 1f;
            float b = vb == 0 ? 0f : 1f;
            return a + (b - a) * t;
        }

        GridPos LogicalOf(long id, Vec2 pos)
        {
            GridPos c;
            if (coord.DisplayedHidden.TryGetValue(id, out c)) return c;
            Glide g;
            if (coord.Engine.TryGetGlide(id, out g)) return g.Destination;
            return new GridPos((int)Math.Round(pos.X), (int)Math.Round(pos.Y));
        }

        static string F(double v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        void ToTiles(GameManager gm, Vector3 w, out double tx, out double ty)
        {
            Vector3 origin = gm.getTileCenter(0f, 0f, 0f);
            tx = (w.x - origin.x) / gm.tileWidth;
            ty = (origin.y - w.y) / gm.tileHeight;
        }

        static int MapShows(GameManager gm, GridPos p, GlideTile tile)
        {
            if (gm == null || tile == null) return -1;
            if (p.X < 0 || p.Y < 0 || p.X >= 80 || p.Y >= 25) return -1;
            ex3DSprite2 cc = gm.ConsoleCharacter[p.X, p.Y];
            if (cc == null) return -1;
            exTextureInfo want;
            if (XRL.Core.Globals.RenderMode == XRL.Core.RenderModeType.Text || string.IsNullOrEmpty(tile.Tile))
            {
                if (string.IsNullOrEmpty(tile.RenderString) || gm.CharInfos == null) return -1;
                uint ch = tile.RenderString[0];
                if (ch >= (uint)gm.CharInfos.Length) return -1;
                want = gm.CharInfos[ch];
            }
            else
            {
                want = Kobold.SpriteManager.GetTextureInfo(tile.Tile);
            }
            if (want == null) return -1;
            return ReferenceEquals(cc.textureInfo, want) ? 1 : 0;
        }

        void BeginExtra(double now, GameManager gm)
        {
            extra.Length = 0;
            double gx = 0, gy = 0, sx = 0, sy = 0;
            if (gm != null && camInit)
            {
                ToTiles(gm, logGameCam, out gx, out gy);
                ToTiles(gm, logShownCam, out sx, out sy);
            }
            extra.Append("{\"pid\":").Append(coord.PlayerId).Append(",\"dt\":").Append(F(double.IsNaN(lastFrameMs) || lastFrameMs <= 0 ? 0 : now - lastFrameMs));
            extra.Append(",\"cam\":[").Append(F(gx)).Append(',').Append(F(gy)).Append(',').Append(F(sx)).Append(',').Append(F(sy))
                .Append(',').Append(logFollow ? 1 : 0).Append(',').Append(camInit ? 1 : 0).Append(']');
            extra.Append(",\"spr\":[");
        }

        void ExtraSprite(long id, Overlay o, GameManager gm)
        {
            double tx, ty;
            ToTiles(gm, gm.TileRoot.transform.InverseTransformPoint(o.Sprite.transform.position), out tx, out ty);
            if (extra[extra.Length - 1] != '[') extra.Append(',');
            extra.Append('[').Append(id).Append(',').Append(F(tx)).Append(',').Append(F(ty)).Append(',')
                .Append(o.Logical.X).Append(',').Append(o.Logical.Y).Append(',').Append(MapShows(gm, o.Logical, o.Tile)).Append(',').Append(F(o.Alpha)).Append(']');
        }

        void ExtraRelease(long id, Overlay o, GameManager gm, int index)
        {
            if (index > 0) extra.Append(',');
            extra.Append('[').Append(id).Append(',').Append(o.Logical.X).Append(',').Append(o.Logical.Y).Append(',')
                .Append(MapShows(gm, o.Logical, o.Tile)).Append(',').Append(coord.VisibleAt(o.Logical));
            try
            {
                if (gm != null && o.Logical.X >= 0 && o.Logical.Y >= 0 && o.Logical.X < 80 && o.Logical.Y < 25)
                {
                    ex3DSprite2 cc = gm.ConsoleCharacter[o.Logical.X, o.Logical.Y];
                    int flipOk = -1;
                    if (cc != null && o.Sprite != null)
                    {
                        bool mapFlip = cc.transform.lossyScale.x < 0f;
                        bool sprFlip = o.Sprite.transform.lossyScale.x < 0f;
                        flipOk = mapFlip == sprFlip ? 1 : 0;
                    }
                    extra.Append(',').Append(flipOk);
                    extra.Append(',').Append(cc != null ? (cc.transform.lossyScale.x < 0f ? 1 : 0) : -1);
                    float cdiff = -1f;
                    if (cc != null)
                        cdiff = Math.Max(ColorDiff(cc.color, o.Foreground), ColorDiff(cc.detailcolor, o.Detail));
                    extra.Append(',').Append(F(cdiff));
                    string shown = cc != null && cc.textureInfo != null ? cc.textureInfo.name : "";
                    string want = o.Tile != null ? (o.Tile.Tile ?? o.Tile.RenderString ?? "") : "";
                    extra.Append(",\"").Append(Clean(shown)).Append("\",\"").Append(Clean(want)).Append('"');
                    if (cc != null && cdiff > 0.02f)
                        extra.Append(",\"").Append(UnityEngine.ColorUtility.ToHtmlStringRGB(cc.color)).Append('/').Append(UnityEngine.ColorUtility.ToHtmlStringRGB(cc.detailcolor))
                            .Append(' ').Append(UnityEngine.ColorUtility.ToHtmlStringRGB(o.Foreground)).Append('/').Append(UnityEngine.ColorUtility.ToHtmlStringRGB(o.Detail))
                            .Append(' ').Append(Clean(o.Tile != null ? (o.Tile.ColorString + "|" + o.Tile.TileColor + "|" + o.Tile.DetailColor) : "")).Append('"');
                    extra.Append(",\"F:").Append(Clean(GlideBridge.FacingDebug(id))).Append(" th").Append(o.Tile != null && o.Tile.HFlip ? 1 : 0).Append('"');
                }
            }
            catch (Exception) { }
            extra.Append(']');
        }

        static float ColorDiff(Color a, Color b)
        {
            return Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));
        }

        static string Clean(string s)
        {
            var b = new System.Text.StringBuilder(s.Length);
            foreach (char ch in s) if (ch >= 32 && ch < 127 && ch != '"' && ch != '\\') b.Append(ch);
            return b.ToString();
        }

        void Heartbeat(double now)
        {
            if (now < nextHeartbeat) return;
            long hb0 = System.Diagnostics.Stopwatch.GetTimestamp();
            HeartbeatBody(now);
            long hbd = System.Diagnostics.Stopwatch.GetTimestamp() - hb0;
            if (hbd > hbMax) hbMax = hbd;
        }

        void HeartbeatBody(double now)
        {
            nextHeartbeat = now + (coord.Trace != null ? 2000.0 : 10000.0);
            BridgeStats s = GlideBridge.Stats;
            double scanAvg = s.BeforeRender > 0 ? s.ScanMsTotal / s.BeforeRender : 0;
            string line = "{\"hb\":{\"t\":" + F(now) + ",\"v\":\"" + GlideBoot.Version + "\",\"enabled\":" + (GlideBridge.Enabled ? "true" : "false")
                + ",\"beforeRender\":" + s.BeforeRender + ",\"afterRender\":" + s.AfterRender + ",\"unmatched\":" + s.Unmatched
                + ",\"attached\":" + s.FramesAttached + ",\"reclaimed\":" + s.FramesReclaimed + ",\"extras\":" + s.ExtrasDisplayed
                + ",\"framesDisplayed\":" + framesDisplayed + ",\"movesSeen\":" + s.MovesSeen + ",\"movesEligible\":" + s.MovesEligible
                + ",\"glidesQueued\":" + glidesQueued + ",\"hidden\":" + s.Hidden + ",\"playerHooks\":" + s.PlayerHooks
                + ",\"scanMsAvg\":" + F(scanAvg) + ",\"preCull\":" + preCullCalls + ",\"camTweens\":" + camTweens + ",\"camSnaps\":" + camSnaps
                + ",\"overlays\":" + overlays.Count + ",\"durationMs\":" + F(settings.DurationMs) + ",\"fogChanged\":" + fx.FogCellsChanged + ",\"fogFades\":" + fx.FogFadesSpawned
                + PerfJson() + ",\"facingApplied\":" + GlideBridge.FacingApplied + ",\"zoneSlides\":" + fx.ZoneSlides + ",\"zoneCuts\":" + fx.ZoneCuts + ",\"errors\":" + GlideBridge.FailureCount + "}}";
            if (coord.Trace != null)
            {
                coord.Trace.WriteRaw(line);
                coord.Trace.Flush();
            }
            if (now >= nextLogHeartbeat)
            {
                nextLogHeartbeat = now + 10000.0;
                UnityEngine.Debug.Log("[QudGlide] " + line);
            }
        }

        void OnCameraPreCull(Camera c)
        {
            try
            {
                if (c == null || c != mapCam) return;
                preCullCalls++;
                if (!applyCam) return;
                Transform t = c.transform;
                camSavedLocal = t.localPosition;
                camSaved = true;
                t.position = displayedCam;
            }
            catch (Exception ex)
            {
                GlideBridge.Fail("CameraPreCull", ex);
            }
        }

        void StartTween(Vector3 from, Vector3 to, double now, double dur)
        {
            tweenFrom = from;
            tweenTo = to;
            tweenStart = now;
            tweenDur = dur;
            tweenActive = true;
            camTweens++;
        }

        double camLastNow;

        void UpdateCamera(double now)
        {
            try { UpdateCameraBody(now); }
            finally { camLastNow = now; }
        }

        void UpdateCameraBody(double now)
        {
            applyCam = false;
            try
            {
                if (mapCam == null) mapCam = GameManager.MapCamera;
                if (mapCam == null) return;
                Camera c = mapCam;
                Transform t = c.transform;
                Vector3 game = t.position;
                float size = c.orthographicSize;
                logGameCam = game;
                Vector3 zoneShown;
                if (settings.Enabled && GlideBridge.Enabled && fx.ZoneCamera(now, game, out zoneShown))
                {
                    camInit = true;
                    camResetPending = false;
                    lastGameCam = game;
                    lastCamSize = size;
                    displayedCam = zoneShown;
                    tweenActive = false;
                    camFollow = false;
                    logShownCam = zoneShown;
                    logFollow = false;
                    applyCam = true;
                    return;
                }
                if (!smoothCamera || !settings.Enabled || !GlideBridge.Enabled)
                {
                    camInit = true;
                    lastGameCam = game;
                    lastCamSize = size;
                    displayedCam = game;
                    tweenActive = false;
                    camFollow = false;
                    logShownCam = game;
                    logFollow = false;
                    return;
                }
                GameManager gm = GameManager.Instance;
                float tileW = gm != null ? gm.tileWidth : 16f;
                float tileH = gm != null ? gm.tileHeight : 24f;
                Vector3 delta = game - lastGameCam;
                bool moved = delta.sqrMagnitude > 1e-6f;
                bool snap = !camInit || camResetPending || Mathf.Abs(size - lastCamSize) > 1e-4f
                    || Mathf.Abs(delta.x) > CameraSnapTiles * tileW || Mathf.Abs(delta.y) > CameraSnapTiles * tileH;
                camResetPending = false;

                Vec2 pv;
                GridPos pd;
                float prog;
                long serial;
                bool playerGliding = coord.TryGetPlayerGlide(out pv, out pd, out prog, out serial);

                if (snap)
                {
                    tweenActive = false;
                    camFollow = false;
                    displayedCam = game;
                    camInit = true;
                    if (moved || camSnaps == 0) camSnaps++;
                }
                else if (moved)
                {
                    float sx = delta.x / tileW;
                    float sy = -delta.y / tileH;
                    bool small = Mathf.Abs(sx) <= 2.01f && Mathf.Abs(sy) <= 2.01f;
                    float ox = pd.X - pv.X;
                    float oy = pd.Y - pv.Y;
                    bool axisX = Mathf.Abs(sx) < 1e-3f || (Mathf.Abs(ox) > 1e-3f && Mathf.Sign(sx) == Mathf.Sign(ox));
                    bool axisY = Mathf.Abs(sy) < 1e-3f || (Mathf.Abs(oy) > 1e-3f && Mathf.Sign(sy) == Mathf.Sign(oy));
                    if (playerGliding && small && axisX && axisY && prog < 0.999f)
                    {
                        camFollow = true;
                        tweenActive = false;
                        followSerial = serial;
                        double frameMs = camLastNow > 0 ? Math.Min(50.0, Math.Max(0.0, now - camLastNow)) : 0.0;
                        float back = settings.DurationMs > 0 ? (float)(frameMs / settings.DurationMs) : 0f;
                        followStartProg = Mathf.Max(0f, prog - back);
                        followOffset = displayedCam - game;
                    }
                    else
                    {
                        camFollow = false;
                        StartTween(displayedCam, game, now, settings.DurationMs);
                    }
                }

                if (camFollow)
                {
                    if (playerGliding && serial == followSerial)
                    {
                        float rem = followStartProg >= 0.999f ? 0f : Mathf.Clamp01((1f - prog) / (1f - followStartProg));
                        displayedCam = game + followOffset * rem;
                    }
                    else
                    {
                        camFollow = false;
                        Vector3 gap = displayedCam - game;
                        if (gap.sqrMagnitude > 1e-6f)
                        {
                            float tiles = Mathf.Max(Mathf.Abs(gap.x) / tileW, Mathf.Abs(gap.y) / tileH);
                            StartTween(displayedCam, game, now, Math.Max(settings.MinDurationMs, settings.DurationMs * Math.Min(1.0, tiles)));
                        }
                    }
                }
                if (!camFollow)
                {
                    if (tweenActive)
                    {
                        if ((tweenTo - game).sqrMagnitude > 1e-6f) tweenTo = game;
                        float u = tweenDur > 0 ? (float)((now - tweenStart) / tweenDur) : 1f;
                        if (u >= 1f)
                        {
                            u = 1f;
                            tweenActive = false;
                        }
                        displayedCam = Vector3.LerpUnclamped(tweenFrom, tweenTo, u);
                    }
                    else
                    {
                        displayedCam = game;
                    }
                }

                lastGameCam = game;
                lastCamSize = size;
                logShownCam = displayedCam;
                logFollow = camFollow;
                applyCam = (displayedCam - game).sqrMagnitude > 1e-8f;
            }
            catch (Exception ex)
            {
                GlideBridge.Fail("UpdateCamera", ex);
            }
        }

        void OnCameraPostRender(Camera c)
        {
            if (!camSaved || c == null || c != mapCam) return;
            camSaved = false;
            try
            {
                c.transform.localPosition = camSavedLocal;
            }
            catch (Exception ex)
            {
                GlideBridge.Fail("CameraPostRender", ex);
            }
        }

        Overlay Acquire(long id, GlideTile tile, GameManager gm)
        {
            Overlay o;
            if (overlays.TryGetValue(id, out o))
            {
                if (o.Tile.SameLook(tile)) return o;
                Release(o);
                overlays.Remove(id);
            }
            ex3DSprite2 sprite = Kobold.SpriteManager.GetPooledSprite(tile, true);
            if (sprite == null) return null;
            o = new Overlay();
            o.Sprite = sprite;
            o.Tile = tile;
            o.Foreground = sprite.color;
            o.Background = sprite.backcolor;
            o.Detail = sprite.detailcolor;
            sprite.gameObject.transform.SetParent(gm.TileRoot.transform);
            overlays[id] = o;
            return o;
        }

        static void Release(Overlay o)
        {
            if (o != null && o.Sprite != null) Kobold.SpriteManager.Return(o.Sprite);
        }
    }
}
