using ConsoleLib.Console;
using XRL.World;

namespace QudGlide.Adapter
{
    public sealed class GlideTile : IRenderable
    {
        public string Tile;
        public string RenderString;
        public string ColorString;
        public string TileColor;
        public char DetailColor;
        public ColorChars Colors;
        public bool HFlip;
        public bool VFlip;

        public static GlideTile Capture(GameObject obj)
        {
            IRenderable r = obj.RenderForUI();
            if (r == null) return null;
            GlideTile t = new GlideTile();
            t.Tile = r.getTile();
            t.RenderString = r.getRenderString();
            t.ColorString = r.getColorString();
            t.TileColor = r.getTileColor();
            t.DetailColor = r.getDetailColor();
            t.Colors = r.getColorChars();
            t.HFlip = r.getHFlip();
            t.VFlip = r.getVFlip();
            return t;
        }

        static readonly RenderEvent cellEvent = new RenderEvent();
        public static int CellLooks, CellLookMisses;

        struct CellLook { public GlideTile Plain; public GlideTile Cell; }
        static readonly System.Collections.Generic.Dictionary<long, CellLook> lookCache = new System.Collections.Generic.Dictionary<long, CellLook>();

        public static void ClearLooks() { lookCache.Clear(); }

        public static GlideTile CaptureCached(long id, GameObject obj)
        {
            GlideTile plain = Capture(obj);
            CellLook cl;
            if (plain != null && lookCache.TryGetValue(id, out cl) && plain.SameLook(cl.Plain))
            {
                GlideTile copy = (GlideTile)cl.Cell.MemberwiseClone();
                copy.HFlip = plain.HFlip;
                ApplyLight(copy, obj.CurrentCell);
                return copy;
            }
            ApplyLight(plain, obj.CurrentCell);
            return plain;
        }

        static Zone shotZone;
        static LightLevel[] shotLight;
        static bool[] shotVis;

        public static void SnapshotLight(Zone z)
        {
            if (z == null || z.LightMap == null || z.VisibilityMap == null) { shotZone = null; return; }
            if (shotLight == null || shotLight.Length != z.LightMap.Length) shotLight = new LightLevel[z.LightMap.Length];
            if (shotVis == null || shotVis.Length != z.VisibilityMap.Length) shotVis = new bool[z.VisibilityMap.Length];
            System.Array.Copy(z.LightMap, shotLight, shotLight.Length);
            System.Array.Copy(z.VisibilityMap, shotVis, shotVis.Length);
            shotZone = z;
        }

        public static void ApplyLight(GlideTile t, Cell c)
        {
            if (t == null || c == null) return;
            try
            {
                Zone z = c.ParentZone;
                if (z == null || !ReferenceEquals(z, shotZone) || shotLight == null || shotVis == null) return;
                int idx = c.X + c.Y * z.Width;
                if (idx < 0 || idx >= shotVis.Length || idx >= shotLight.Length) return;
                LightLevel lit = shotLight[idx];
                bool vis = shotVis[idx];
                bool tiles = XRL.Core.Globals.RenderMode == XRL.Core.RenderModeType.Tiles;
                string fg = null;
                char detail = '\0';
                if (!vis || (int)lit <= 1)
                {
                    fg = "&K";
                    if (tiles) detail = 'k';
                }
                else if (!XRL.UI.Options.DisableFullscreenColorEffects)
                {
                    if (lit == LightLevel.Safelight) { fg = "&r"; detail = 'R'; }
                    else if (lit == LightLevel.Radar) { fg = "&C"; detail = 'c'; }
                }
                if (fg == null) return;
                t.ColorString = fg;
                t.TileColor = fg;
                if (detail != '\0') t.DetailColor = detail;
                ColorChars cc = t.Colors;
                cc.foreground = fg[1];
                if (detail != '\0') cc.detail = detail;
                t.Colors = cc;
            }
            catch (System.Exception)
            {
            }
        }

        public static GlideTile CaptureCellCached(long id, GameObject obj, Cell c)
        {
            GlideTile plain = Capture(obj);
            GlideTile t = CaptureCell(obj, c);
            if (plain != null && t != null)
            {
                if (lookCache.Count > 512) lookCache.Clear();
                lookCache[id] = new CellLook { Plain = plain, Cell = (GlideTile)t.MemberwiseClone() };
            }
            return t;
        }

        public static GlideTile CaptureCell(GameObject obj, Cell c)
        {
            GlideTile t = Capture(obj);
            if (t == null || c == null) return t;
            try
            {
                Zone z = c.ParentZone;
                if (z == null || z.VisibilityMap == null || z.LightMap == null || z.ExploredMap == null) return t;
                int idx = c.X + c.Y * z.Width;
                if (idx < 0 || idx >= z.VisibilityMap.Length || idx >= z.LightMap.Length || idx >= z.ExploredMap.Length) return t;
                if (!z.VisibilityMap[idx]) return t;
                c.Render(cellEvent, true, LightLevel.Light, z.ExploredMap[idx], false, XRL.UI.Options.DisableFullscreenColorEffects, null);
                if (((IRenderable)cellEvent).getTile() != t.Tile || cellEvent.getRenderString() != t.RenderString)
                {
                    CellLookMisses++;
                    return t;
                }
                t.ColorString = cellEvent.getColorString();
                t.TileColor = ((IRenderable)cellEvent).getTileColor();
                t.DetailColor = cellEvent.getDetailColor();
                t.Colors = cellEvent.getColorChars();
                CellLooks++;
            }
            catch (System.Exception)
            {
            }
            return t;
        }

        public bool SameLook(GlideTile o)
        {
            return o != null && Tile == o.Tile && RenderString == o.RenderString && ColorString == o.ColorString
                && TileColor == o.TileColor && DetailColor == o.DetailColor && HFlip == o.HFlip && VFlip == o.VFlip;
        }

        public string getTile() { return Tile; }
        public string getRenderString() { return RenderString; }
        public string getColorString() { return ColorString; }
        public string getTileColor() { return TileColor; }
        public char getDetailColor() { return DetailColor; }
        public ColorChars getColorChars() { return Colors; }
        public bool getHFlip() { return HFlip; }
        public bool getVFlip() { return VFlip; }
    }
}
