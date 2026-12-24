using System;
using System.Collections.Generic;
using System.Text;
using QudGlide.Core;
using UnityEngine;

namespace QudGlide.Adapter
{
    public sealed class ScreenFx
    {
        sealed class Fade
        {
            public ex3DSprite2 Sprite;
            public Color F, B, D;
            public double Start;
            public float StartAlpha = 1f;
        }

        const string BlankTile = "assets_content_textures_text_32.bmp";
        const int W = 80, H = 25;

        readonly Dictionary<int, Fade> fades = new Dictionary<int, Fade>();
        readonly List<int> doneScratch = new List<int>();
        readonly List<ex3DSprite2> snapshot = new List<ex3DSprite2>();
        readonly List<ex3DSprite2> zoneMask = new List<ex3DSprite2>();
        const int MaskDepthX = 30, MaskDepthY = 8;

        public bool FogOn = true;
        public int ActiveFades { get { return fades.Count; } }
        public double FadeMs = 150;
        public double ZoneMs = 300;

        public bool ZoneActive;
        double zoneStart;
        Vector3 zoneFromCam;
        public int ZoneDx, ZoneDy;

        public long FogCellsChanged, FogFadesSpawned, ZoneSlides, ZoneCuts;
        int frameChanged, frameSpawned;
        bool frameZone;

        public void OnFrame(FrameData f, bool[] prevVis, int prevH, Vector3 oldGameCam, bool camValid, double now)
        {
            GameManager gm = GameManager.Instance;
            if (gm == null || gm.TileRoot == null || gm.ConsoleCharacter == null) return;
            if (f.ZoneChanged)
            {
                ClearFades();
                frameZone = true;
                if (ZoneMs > 0 && camValid && (f.ZoneDx != 0 || f.ZoneDy != 0)) StartZone(gm, f, oldGameCam, now);
                else
                {
                    ClearSnapshot();
                    ZoneCuts++;
                }
                return;
            }
            if (!FogOn || FadeMs <= 0 || f.Visible == null || prevVis == null) return;
            if (prevVis.Length != f.Visible.Length || prevH != f.VisibleHeight || prevH <= 0) return;
            int h = f.VisibleHeight;
            int w = f.Visible.Length / h;
            for (int x = 0; x < w && x < W; x++)
                for (int y = 0; y < h && y < H; y++)
                {
                    int i = x * h + y;
                    if (prevVis[i] == f.Visible[i]) continue;
                    frameChanged++;
                    FogCellsChanged++;
                    if (SpawnFade(gm, x, y, now))
                    {
                        frameSpawned++;
                        FogFadesSpawned++;
                    }
                }
        }

        readonly Stack<ex3DSprite2> free = new Stack<ex3DSprite2>();
        static readonly Vector3 Parked = new Vector3(0f, 0f, -100000f);
        exTextureInfo blankInfo;
        Shader blankShader;
        public int PoolCreated;

        ex3DSprite2 Rent(GameManager gm)
        {
            while (free.Count > 0)
            {
                ex3DSprite2 s = free.Pop();
                if (s == null) continue;
                if (s.transform.parent != gm.TileRoot.transform) s.transform.SetParent(gm.TileRoot.transform, false);
                if (!s.gameObject.activeSelf) s.gameObject.SetActive(true);
                Renderer r = s.cachedRenderer;
                if (r != null && !r.enabled) r.enabled = true;
                return s;
            }
            return CreateNew(gm);
        }

        ex3DSprite2 CreateNew(GameManager gm)
        {
            ex3DSprite2 n = Kobold.SpriteManager.GetPooledSprite(BlankTile, Color.clear, Color.clear, Color.clear, false, false);
            if (n == null) return null;
            if (blankInfo == null)
            {
                blankInfo = n.textureInfo;
                blankShader = n.shader;
            }
            n.transform.SetParent(gm.TileRoot.transform, false);
            PoolCreated++;
            return n;
        }

        public void Prewarm(int target, int perFrame)
        {
            if (PoolCreated >= target) return;
            GameManager gm = GameManager.Instance;
            if (gm == null || gm.TileRoot == null) return;
            for (int i = 0; i < perFrame && PoolCreated < target; i++)
            {
                ex3DSprite2 s = CreateNew(gm);
                if (s == null) return;
                GiveBack(s);
            }
        }

        void GiveBack(ex3DSprite2 s)
        {
            if (s == null) return;
            Renderer r = s.cachedRenderer;
            if (r != null && r.enabled) r.enabled = false;
            free.Push(s);
        }

        ex3DSprite2 CopyCell(GameManager gm, ex3DSprite2 cc, bool blank)
        {
            ex3DSprite2 s = Rent(gm);
            if (s == null) return null;
            exTextureInfo ti = blank ? blankInfo : cc.textureInfo;
            Shader sh = blank ? blankShader : cc.shader;
            if (ti != null && !ReferenceEquals(s.textureInfo, ti)) s.textureInfo = ti;
            if (sh != null && !ReferenceEquals(s.shader, sh)) s.shader = sh;
            s.color = cc.color;
            s.backcolor = cc.backcolor;
            s.detailcolor = cc.detailcolor;
            Vector3 ls = blank ? Vector3.one : cc.transform.localScale;
            if (s.transform.localScale != ls) s.transform.localScale = ls;
            return s;
        }

        bool SpawnFade(GameManager gm, int x, int y, double now)
        {
            ex3DSprite2 cc = gm.ConsoleCharacter[x, y];
            if (cc == null || cc.textureInfo == null || !cc.gameObject.activeInHierarchy) return false;
            int key = x * H + y;
            Fade old;
            float startAlpha = 1f;
            if (fades.TryGetValue(key, out old))
            {
                float ou = FadeMs > 0 ? Mathf.Clamp01((float)((now - old.Start) / FadeMs)) : 1f;
                float oldAlpha = old.StartAlpha * (1f - ou);
                startAlpha = 1f - oldAlpha;
                GiveBack(old.Sprite);
                fades.Remove(key);
            }
            ex3DSprite2 s = CopyCell(gm, cc, false);
            if (s == null) return false;
            s.transform.localPosition = gm.getTileCenter(x, y, 2);
            Fade fd = new Fade();
            fd.Sprite = s;
            fd.F = cc.color;
            fd.B = cc.backcolor;
            fd.D = cc.detailcolor;
            fd.Start = now;
            fd.StartAlpha = startAlpha;
            s.color = Alpha(fd.F, startAlpha);
            s.backcolor = Alpha(fd.B, startAlpha);
            s.detailcolor = Alpha(fd.D, startAlpha);
            fades[key] = fd;
            return true;
        }

        void StartZone(GameManager gm, FrameData f, Vector3 oldGameCam, double now)
        {
            ClearSnapshot();
            int dx = f.ZoneDx, dy = f.ZoneDy;
            for (int x = 0; x < W; x++)
                for (int y = 0; y < H; y++)
                {
                    ex3DSprite2 cc = gm.ConsoleCharacter[x, y];
                    if (cc == null || cc.textureInfo == null || !cc.gameObject.activeInHierarchy) continue;
                    bool blank = x == f.ZonePrevPlayerX && y == f.ZonePrevPlayerY;
                    ex3DSprite2 s = CopyCell(gm, cc, blank);
                    if (s == null) continue;
                    if (blank)
                    {
                        s.color = cc.backcolor;
                        s.backcolor = cc.backcolor;
                        s.detailcolor = cc.backcolor;
                    }
                    s.transform.localPosition = gm.getTileCenter(x - dx * W, y - dy * H, 0);
                    snapshot.Add(s);
                }
            int depthX = dx != 0 ? MaskDepthX : 0, depthY = dy != 0 ? MaskDepthY : 0;
            for (int x = 0; x < W; x++)
                for (int y = 0; y < H; y++)
                {
                    bool inX = dx > 0 ? x < depthX : dx < 0 ? x >= W - depthX : false;
                    bool inY = dy > 0 ? y < depthY : dy < 0 ? y >= H - depthY : false;
                    if (!inX && !inY) continue;
                    if (x == f.ZoneNewPlayerX && y == f.ZoneNewPlayerY) continue;
                    ex3DSprite2 m = Rent(gm);
                    if (m == null) continue;
                    if (blankInfo != null && !ReferenceEquals(m.textureInfo, blankInfo)) m.textureInfo = blankInfo;
                    if (blankShader != null && !ReferenceEquals(m.shader, blankShader)) m.shader = blankShader;
                    m.color = Color.black;
                    m.backcolor = Color.black;
                    m.detailcolor = Color.black;
                    if (m.transform.localScale != Vector3.one) m.transform.localScale = Vector3.one;
                    m.transform.localPosition = gm.getTileCenter(x, y, 3);
                    zoneMask.Add(m);
                }
            Vector3 localShift = new Vector3(-dx * W * gm.tileWidth, dy * H * gm.tileHeight, 0f);
            Vector3 worldShift = gm.TileRoot.transform.TransformVector(localShift);
            zoneFromCam = oldGameCam + worldShift;
            zoneStart = now;
            zoneElapsed = 0;
            zoneLastNow = now;
            ZoneActive = true;
            ZoneDx = dx;
            ZoneDy = dy;
            ZoneSlides++;
        }

        double zoneElapsed;
        double zoneLastNow;
        const double MaxScrollStepMs = 22.0;

        void AdvanceZone(double now)
        {
            if (zoneLastNow <= 0) zoneLastNow = zoneStart;
            double dt = now - zoneLastNow;
            if (dt > 0) zoneElapsed += Math.Min(dt, MaxScrollStepMs);
            zoneLastNow = now;
        }

        public float ZoneProgress(double now)
        {
            if (!ZoneActive) return 1f;
            return ZoneMs > 0 ? Mathf.Clamp01((float)(zoneElapsed / ZoneMs)) : 1f;
        }

        public bool ZoneCamera(double now, Vector3 game, out Vector3 shown)
        {
            shown = game;
            if (!ZoneActive) return false;
            AdvanceZone(now);
            float u = ZoneProgress(now);
            if (u >= 1f)
            {
                ClearSnapshot();
                return false;
            }
            float e = u * u * u * (u * (u * 6f - 15f) + 10f);
            if (zoneMask.Count > 0)
            {
                Color mc = new Color(0f, 0f, 0f, 1f - e);
                for (int i = 0; i < zoneMask.Count; i++)
                {
                    ex3DSprite2 m = zoneMask[i];
                    if (m == null) continue;
                    m.color = mc;
                    m.backcolor = mc;
                    m.detailcolor = mc;
                }
            }
            Vector3 from = zoneFromCam;
            from.z = game.z;
            shown = Vector3.LerpUnclamped(from, game, e);
            return true;
        }

        public void Update(double now)
        {
            if (fades.Count == 0) return;
            doneScratch.Clear();
            foreach (KeyValuePair<int, Fade> kv in fades)
            {
                Fade fd = kv.Value;
                float u = FadeMs > 0 ? (float)((now - fd.Start) / FadeMs) : 1f;
                if (u >= 1f || fd.Sprite == null)
                {
                    doneScratch.Add(kv.Key);
                    continue;
                }
                float a = fd.StartAlpha * (1f - Mathf.Clamp01(u));
                fd.Sprite.color = Alpha(fd.F, a);
                fd.Sprite.backcolor = Alpha(fd.B, a);
                fd.Sprite.detailcolor = Alpha(fd.D, a);
            }
            foreach (int k in doneScratch)
            {
                Fade fd = fades[k];
                if (fd.Sprite != null) GiveBack(fd.Sprite);
                fades.Remove(k);
            }
        }

        static Color Alpha(Color c, float a)
        {
            c.a *= a;
            return c;
        }

        public void AppendTelemetry(StringBuilder sb, double now)
        {
            sb.Append(",\"fx\":[").Append(frameChanged).Append(',').Append(frameSpawned).Append(',').Append(fades.Count)
                .Append(',').Append(frameZone ? 1 : 0).Append(',').Append(ZoneActive ? 1 : 0).Append(',')
                .Append(ZoneProgress(now).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))
                .Append(',').Append(ZoneDx).Append(',').Append(ZoneDy).Append(',').Append(snapshot.Count).Append(']');
            frameChanged = 0;
            frameSpawned = 0;
            frameZone = false;
        }

        public void ClearFades()
        {
            foreach (Fade fd in fades.Values)
                if (fd.Sprite != null) GiveBack(fd.Sprite);
            fades.Clear();
        }

        public void ClearSnapshot()
        {
            foreach (ex3DSprite2 s in snapshot)
                if (s != null) GiveBack(s);
            snapshot.Clear();
            foreach (ex3DSprite2 s in zoneMask)
                if (s != null) GiveBack(s);
            zoneMask.Clear();
            ZoneActive = false;
        }

        public void ClearAll()
        {
            ClearFades();
            ClearSnapshot();
        }
    }
}
