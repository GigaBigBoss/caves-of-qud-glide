using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using XRL;

namespace QudGlideAutotest
{
    public sealed class PixelProbe : MonoBehaviour
    {
        const int W = 80, H = 25;
        const int StepWindow = 20;
        const int ZoneWindow = 34;
        const int MaxStepWindows = 400;

        StreamWriter outw;
        RenderTexture rt;
        Texture2D tex;
        string lastZone;
        int lastPx = int.MinValue, lastPy = int.MinValue;
        int lastDx;
        int stepFrames, zoneFrames, stepWindows, stepSerial, zoneSerial;
        readonly float[] grid = new float[W * H];
        int vx0, vx1, vy0, vy1;
        public static int Captures;

        static System.Reflection.PropertyInfo zoneProp;
        static bool zoneLookedUp;

        static bool ZoneScrolling()
        {
            try
            {
                if (!zoneLookedUp)
                {
                    zoneLookedUp = true;
                    foreach (System.Reflection.Assembly a in System.AppDomain.CurrentDomain.GetAssemblies())
                    {
                        System.Type t = a.GetType("QudGlide.Adapter.GlideRuntime", false);
                        if (t == null) continue;
                        zoneProp = t.GetProperty("ZoneScrollActive", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                        if (zoneProp != null) break;
                    }
                }
                return zoneProp != null && (bool)zoneProp.GetValue(null, null);
            }
            catch (System.Exception) { return false; }
        }

        void Start()
        {
            if (File.Exists(DataManager.SavePath("qudglide-autotest-noprobe.flag"))) return;
            StartCoroutine(Loop());
        }

        static string View()
        {
            try { return GameManager.Instance != null ? GameManager.Instance.CurrentGameView : ""; }
            catch (Exception) { return ""; }
        }

        IEnumerator Loop()
        {
            WaitForEndOfFrame eof = new WaitForEndOfFrame();
            while (true)
            {
                yield return eof;
                try { Tick(); }
                catch (Exception ex) { Debug.Log("[QudGlideAutotest] probe error: " + ex.Message); }
            }
        }

        void Tick()
        {
            if (View() != "Stage") return;
            XRL.World.Zone z = The.ActiveZone;
            XRL.World.GameObject p = The.Player;
            if (z == null || p == null) return;
            XRL.World.Cell c = p.CurrentCell;
            if (c == null) return;
            string zid = z.ZoneID;
            if (lastZone != null && zid != lastZone)
            {
                zoneFrames = ZoneWindow;
                zoneSerial++;
                stepFrames = 0;
            }
            else if (lastZone != null && (c.X != lastPx || c.Y != lastPy) && zoneFrames == 0)
            {
                int dx = c.X - lastPx, dy = c.Y - lastPy;
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) <= 2)
                {
                    if (dx != 0) lastDx = dx;
                    if (stepWindows < MaxStepWindows)
                    {
                        stepFrames = StepWindow;
                        stepSerial++;
                        stepWindows++;
                    }
                }
            }
            lastZone = zid;
            lastPx = c.X;
            lastPy = c.Y;
            if (zoneFrames > 0)
            {
                if (Capture()) WriteGrid("zone", zoneSerial, ZoneWindow - zoneFrames, false, c);
                zoneFrames--;
            }
            else if (stepFrames > 0)
            {
                if (Capture())
                {
                    WriteGrid("step", stepSerial, StepWindow - stepFrames, true, c);
                    if (stepFrames == 1) WriteCrop(c);
                }
                stepFrames--;
            }
        }

        bool Capture()
        {
            Camera cam = GameManager.MapCamera;
            if (cam == null) return false;
            int w = Math.Max(64, cam.pixelWidth), h = Math.Max(64, cam.pixelHeight);
            if (rt == null || rt.width != w || rt.height != h)
            {
                if (rt != null) rt.Release();
                rt = new RenderTexture(w, h, 24);
                tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            }
            RenderTexture prevT = cam.targetTexture;
            RenderTexture prevA = RenderTexture.active;
            cam.targetTexture = rt;
            mapValid = false;
            capturing = cam;
            cam.Render();
            capturing = null;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            cam.targetTexture = prevT;
            RenderTexture.active = prevA;
            Captures++;
            return true;
        }

        Camera capturing;
        bool mapValid;
        Vector2 mapP0, mapStep;

        void OnEnable() { Camera.onPreRender += OnPreRenderCam; }
        void OnDisable() { Camera.onPreRender -= OnPreRenderCam; }

        void OnPreRenderCam(Camera cam)
        {
            if (cam == null || cam != capturing) return;
            GameManager gm = GameManager.Instance;
            if (gm == null || gm.TileRoot == null) return;
            Transform root = gm.TileRoot.transform;
            Vector3 a = cam.WorldToScreenPoint(root.TransformPoint(gm.getTileCenter(0, 0, 0)));
            Vector3 b = cam.WorldToScreenPoint(root.TransformPoint(gm.getTileCenter(1, 1, 0)));
            mapP0 = new Vector2(a.x, a.y);
            mapStep = new Vector2(b.x - a.x, b.y - a.y);
            mapValid = Mathf.Abs(mapStep.x) > 0.5f && Mathf.Abs(mapStep.y) > 0.5f;
        }

        bool TileScreen(out Vector2 p0, out Vector2 step)
        {
            p0 = mapP0;
            step = mapStep;
            return mapValid;
        }

        static float Lum(Color32 c)
        {
            return 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
        }

        void FillGrid(Color32[] px, int w, int h, bool tileAnchored)
        {
            Vector2 p0 = Vector2.zero, st = Vector2.zero;
            bool ok = tileAnchored && TileScreen(out p0, out st);
            if (!ok)
            {
                p0 = new Vector2(w / (2f * W), h - h / (2f * H));
                st = new Vector2(w / (float)W, -h / (float)H);
            }
            int hx = Math.Max(1, (int)(Mathf.Abs(st.x) * 0.4f));
            int hy = Math.Max(1, (int)(Mathf.Abs(st.y) * 0.4f));
            vx0 = W; vx1 = -1; vy0 = H; vy1 = -1;
            float mx = Mathf.Abs(st.x) * 1.5f, my = Mathf.Abs(st.y) * 1.5f;
            for (int x = 0; x < W; x++)
                for (int y = 0; y < H; y++)
                {
                    float cx = p0.x + x * st.x, cy = p0.y + y * st.y;
                    if (cx < mx || cx > w - mx || cy < my || cy > h - my) continue;
                    vx0 = Math.Min(vx0, x); vx1 = Math.Max(vx1, x);
                    vy0 = Math.Min(vy0, y); vy1 = Math.Max(vy1, y);
                }
            for (int x = 0; x < W; x++)
                for (int y = 0; y < H; y++)
                {
                    int cx = (int)(p0.x + x * st.x), cy = (int)(p0.y + y * st.y);
                    float sum = 0;
                    int n = 0;
                    for (int yy = cy - hy; yy <= cy + hy; yy++)
                    {
                        if (yy < 0 || yy >= h) continue;
                        for (int xx = cx - hx; xx <= cx + hx; xx++)
                        {
                            if (xx < 0 || xx >= w) continue;
                            sum += Lum(px[yy * w + xx]);
                            n++;
                        }
                    }
                    grid[x * H + y] = n > 0 ? sum / n : -1f;
                }
        }

        void Out(string line)
        {
            if (outw == null) outw = new StreamWriter(DataManager.SavePath("qudglide-pixels.jsonl"), false);
            outw.WriteLine(line);
            if (Captures % 50 == 0) outw.Flush();
        }

        void WriteGrid(string kind, int serial, int frame, bool tileAnchored, XRL.World.Cell c)
        {
            Color32[] px = tex.GetPixels32();
            FillGrid(px, tex.width, tex.height, tileAnchored);
            StringBuilder sb = new StringBuilder(W * H * 2 + 120);
            sb.Append("{\"k\":\"").Append(kind).Append("\",\"s\":").Append(serial).Append(",\"f\":").Append(frame)
              .Append(",\"t\":").Append((Time.realtimeSinceStartup * 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))
              .Append(",\"px\":").Append(c.X).Append(",\"py\":").Append(c.Y)
              .Append(",\"night\":").Append(XRL.World.Calendar.IsDay() ? 0 : 1)
              .Append(",\"zs\":").Append(ZoneScrolling() ? 1 : 0)
              .Append(",\"vis\":[").Append(vx0).Append(',').Append(vx1).Append(',').Append(vy0).Append(',').Append(vy1).Append(']')
              .Append(",\"lv\":\"").Append(tileAnchored ? VisBits() : "").Append('"')
              .Append(",\"g\":\"");
            for (int i = 0; i < grid.Length; i++)
            {
                int v = grid[i] < 0 ? 0 : Mathf.Clamp((int)grid[i], 0, 255);
                sb.Append(v.ToString("x2"));
            }
            sb.Append("\"}");
            Out(sb.ToString());
        }

        static string VisBits()
        {
            XRL.World.Zone z = The.ActiveZone;
            if (z == null) return "";
            char[] o = new char[W * H];
            for (int x = 0; x < W; x++)
                for (int y = 0; y < H; y++)
                {
                    XRL.World.Cell c = z.GetCell(x, y);
                    o[x * H + y] = c != null && c.IsVisible() ? '1' : '0';
                }
            return new string(o);
        }

        void WriteCrop(XRL.World.Cell c)
        {
            Vector2 p0, st;
            if (!TileScreen(out p0, out st)) return;
            int w = tex.width, h = tex.height;
            Color32[] px = tex.GetPixels32();
            float cx = p0.x + c.X * st.x, cy = p0.y + c.Y * st.y;
            int cw = Math.Max(4, (int)Mathf.Abs(st.x)), ch = Math.Max(4, (int)Mathf.Abs(st.y));
            int x0 = (int)(cx - cw / 2f), y0 = (int)(cy - ch / 2f);
            StringBuilder sb = new StringBuilder(cw * ch * 2 + 100);
            sb.Append("{\"k\":\"crop\",\"s\":").Append(stepSerial).Append(",\"dx\":").Append(lastDx)
              .Append(",\"w\":").Append(cw).Append(",\"h\":").Append(ch)
              .Append(",\"night\":").Append(XRL.World.Calendar.IsDay() ? 0 : 1).Append(",\"g\":\"");
            for (int yy = 0; yy < ch; yy++)
                for (int xx = 0; xx < cw; xx++)
                {
                    int sx = x0 + xx, sy = y0 + yy;
                    int v = sx >= 0 && sx < w && sy >= 0 && sy < h ? Mathf.Clamp((int)Lum(px[sy * w + sx]), 0, 255) : 0;
                    sb.Append(v.ToString("x2"));
                }
            sb.Append("\"}");
            Out(sb.ToString());
        }

        void OnApplicationQuit()
        {
            if (outw != null)
            {
                outw.Flush();
                outw.Close();
            }
        }
    }
}
