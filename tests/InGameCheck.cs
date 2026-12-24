using System.Globalization;
using System.Text;
using System.Text.Json;

namespace QudGlide.Tests;

public sealed class InGameLimits
{
    public double PopTiles = 1.0;
    public double HitchMs = 50.0;
    public double MinAlpha = 0.05;
    public bool ExpectFaceMovement = false;
    public double MaxColorDiff = 0.02;
    public double MaxFaceWrongPct = 0.0;
    public double FadeStuckMs = 2000.0;
    public double MaxFogMissPct = 5.0;
    public int MinZoneSlides = 0;
    public int MinSlideFrames = 5;
    public double MaxDoublePct = 0.0;
    public double MaxVanishPct = 0.5;
    public double MinCoveragePct = 99.0;
    public int MinFrames = 60;
    public bool RequireCameraHook = true;
}

public sealed class InGameReport
{
    public readonly List<string> Failures = new();
    public readonly List<string> Samples = new();
    public readonly SortedDictionary<string, string> Metrics = new();
    public bool Passed => Failures.Count == 0;

    public void M(string k, double v) => Metrics[k] = v.ToString("0.###", CultureInfo.InvariantCulture);
    public void M(string k, string v) => Metrics[k] = v;

    public void Sample(string s)
    {
        if (Samples.Count < 12) Samples.Add(s);
    }

    public string Summary()
    {
        var sb = new StringBuilder();
        sb.Append(Passed ? "PASS" : "FAIL");
        foreach (var kv in Metrics) sb.Append(' ').Append(kv.Key).Append('=').Append(kv.Value);
        foreach (var f in Failures) sb.Append("\n  failure: ").Append(f);
        foreach (var s in Samples) sb.Append("\n    e.g. ").Append(s);
        return sb.ToString();
    }
}

public static class InGameCheck
{
    public static InGameReport RunFile(string path, InGameLimits lim = null) => Run(File.ReadLines(path), lim);

    static double D(JsonElement a, int i) => a[i].GetDouble();

    public static InGameReport Run(IEnumerable<string> lines, InGameLimits lim = null)
    {
        lim ??= new InGameLimits();
        var r = new InGameReport();
        JsonElement? hb = null;
        JsonDocument hbDoc = null;
        int frames = 0, xFrames = 0;
        long spriteFrames = 0, doubles = 0, releases = 0, vanishes = 0, statusBlinks = 0, spritePops = 0;
        long camFrames = 0, camSmooth = 0, camFollow = 0, camPops = 0, camMoves = 0;
        long eligible = 0, covered = 0, npcEligible = 0, npcCovered = 0, playerEligible = 0, playerCovered = 0;
        double maxSpriteStep = 0, maxCamStep = 0;
        var lastSprite = new Dictionary<long, (int frame, double x, double y, double a)>();
        (int frame, double x, double y, double gx, double gy)? lastCam = null;
        int frameIndex = 0;
        double prevFrameT = double.NaN;
        long flipChecked = 0, flipMismatches = 0, hiddenSpriteFrames = 0, faceChecked = 0, faceWrong = 0;
        var lastDx = new Dictionary<long, int>();
        bool hasStepLog = false;
        long colorChecked = 0, colorWrong = 0, colorSkippedSnap = 0;
        var snapFrame = new Dictionary<long, int>();
        double maxColorDiff = 0;
        long fxFrames = 0, fogChanged = 0, fogSpawned = 0, fogStuck = 0;
        double lastFogSpawnT = double.NaN;
        bool fadeStuckReported = false, zoneLeakReported = false;
        long zoneChanges = 0, zoneSlides = 0, zoneCuts = 0, zoneLeftovers = 0, zoneShort = 0, zoneBackwards = 0, zoneEndPops = 0;
        int slideFrames = 0;
        double slideProg = -1, slideStartT = 0, maxZoneStep = 0;
        bool slideOk = true, wasSliding = false;
        var slideDurations = new List<double>();
        long hitches = 0;

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); }
            catch (JsonException) { r.Failures.Add("unparseable line (trace truncated?)"); continue; }
            var root = doc.RootElement;
            if (root.TryGetProperty("hb", out var h))
            {
                hbDoc?.Dispose();
                hbDoc = doc;
                hb = h;
                continue;
            }
            if (root.TryGetProperty("meta", out _)) { doc.Dispose(); continue; }
            if (!root.TryGetProperty("t", out var tEl)) { doc.Dispose(); continue; }
            frames++;
            frameIndex++;
            double t = tEl.GetDouble();
            bool hitch = !double.IsNaN(prevFrameT) && t - prevFrameT > lim.HitchMs;
            if (hitch) hitches++;
            prevFrameT = t;
            bool zone = root.TryGetProperty("z", out var z) && z.GetArrayLength() > 0;
            var accepted = new HashSet<long>();
            var removed = new HashSet<long>();
            var snapped = new HashSet<long>();
            bool cleared = false;
            if (root.TryGetProperty("e", out var evs))
                foreach (var e in evs.EnumerateArray())
                {
                    string kind = e[0].GetString();
                    long id = e[1].GetInt64();
                    if (kind == "Queued" || kind == "Appended" || kind == "Rebased") accepted.Add(id);
                    if (kind == "Removed") removed.Add(id);
                    if (kind == "Snapped") { snapped.Add(id); snapFrame[id] = frameIndex; }
                    if (kind == "Cleared") cleared = true;
                }
            long pid = long.MinValue;
            if (root.TryGetProperty("x", out var x) && x.TryGetProperty("pid", out var pidEl)) pid = pidEl.GetInt64();

            if (root.TryGetProperty("m", out var moves))
                foreach (var mv in moves.EnumerateArray())
                {
                    bool elig = mv.GetArrayLength() < 8 || mv[7].GetInt32() == 1;
                    int dist = Math.Max(Math.Abs(mv[1].GetInt32() - mv[3].GetInt32()), Math.Abs(mv[2].GetInt32() - mv[4].GetInt32()));
                    if (dist > 2) { snapped.Add(mv[0].GetInt64()); snapFrame[mv[0].GetInt64()] = frameIndex; }
                    int mdx = mv[3].GetInt32() - mv[1].GetInt32();
                    if (!hasStepLog && mdx != 0 && dist <= 2 && !zone) lastDx[mv[0].GetInt64()] = mdx;
                    if (!elig || dist != 1 || zone || cleared) continue;
                    long id = mv[0].GetInt64();
                    bool ok = accepted.Contains(id);
                    eligible++;
                    if (ok) covered++;
                    if (id == pid) { playerEligible++; if (ok) playerCovered++; }
                    else { npcEligible++; if (ok) npcCovered++; }
                    if (!ok) r.Sample($"t={t:0.#} id={id}: visible one-tile move did not start a glide");
                }

            if (root.TryGetProperty("x", out x))
            {
                xFrames++;
                if (x.TryGetProperty("spr", out var spr))
                    foreach (var s in spr.EnumerateArray())
                    {
                        long id = s[0].GetInt64();
                        double sx = D(s, 1), sy = D(s, 2);
                        int shows = s[5].GetInt32();
                        double alpha = s.GetArrayLength() > 6 ? s[6].GetDouble() : 1.0;
                        spriteFrames++;
                        if (alpha < lim.MinAlpha) hiddenSpriteFrames++;
                        if (shows == 1 && alpha >= lim.MinAlpha)
                        {
                            doubles++;
                            r.Sample($"t={t:0.#} id={id}: map draws the creature at ({s[3]},{s[4]}) while its glide sprite is shown (double)");
                        }
                        if (!zone && !snapped.Contains(id) && lastSprite.TryGetValue(id, out var ls) && ls.frame == frameIndex - 1 && ls.a >= lim.MinAlpha && alpha >= lim.MinAlpha)
                        {
                            double step = Math.Sqrt((sx - ls.x) * (sx - ls.x) + (sy - ls.y) * (sy - ls.y));
                            maxSpriteStep = Math.Max(maxSpriteStep, step);
                            if (step >= lim.PopTiles && hitch)
                            {
                                r.Sample($"t={t:0.#} id={id}: sprite moved {step:0.##} tiles across a game stall (not counted)");
                            }
                            else if (step >= lim.PopTiles)
                            {
                                spritePops++;
                                r.Sample($"t={t:0.#} id={id}: sprite moved {step:0.##} tiles in one frame");
                            }
                        }
                        lastSprite[id] = (frameIndex, sx, sy, alpha);
                    }
                if (x.TryGetProperty("st", out var steps))
                {
                    hasStepLog = true;
                    foreach (var st in steps.EnumerateArray()) lastDx[st[0].GetInt64()] = st[1].GetInt32();
                }
                if (x.TryGetProperty("rel", out var rel))
                    foreach (var s in rel.EnumerateArray())
                    {
                        long id = s[0].GetInt64();
                        int shows = s[3].GetInt32();
                        releases++;
                        bool unseen = s.GetArrayLength() > 4 && s[4].GetInt32() == 0;
                        if (lim.ExpectFaceMovement && shows == 1 && s.GetArrayLength() > 6 && s[6].ValueKind == JsonValueKind.Number && s[6].GetInt32() >= 0 && lastDx.TryGetValue(id, out int ldx))
                        {
                            faceChecked++;
                            bool mirrored = s[6].GetInt32() == 1;
                            if (mirrored != (ldx > 0))
                            {
                                faceWrong++;
                                r.Sample($"t={t:0.#} id={id}: last stepped {(ldx > 0 ? "right" : "left")} but faces {(mirrored ? "right" : "left")}");
                            }
                        }
                        bool recentSnap = snapFrame.TryGetValue(id, out var snapAt) && frameIndex - snapAt <= 3;
                        if (recentSnap) colorSkippedSnap++;
                        if (!recentSnap && shows == 1 && s.GetArrayLength() > 7 && s[7].ValueKind == JsonValueKind.Number && s[7].GetDouble() >= 0)
                        {
                            colorChecked++;
                            double cd = s[7].GetDouble();
                            maxColorDiff = Math.Max(maxColorDiff, cd);
                            if (cd > lim.MaxColorDiff)
                            {
                                colorWrong++;
                                r.Sample($"t={t:0.#} id={id}: glide sprite colour differs from the map tile by {cd:0.###}");
                            }
                        }
                        if (shows == 1 && s.GetArrayLength() > 5 && s[5].ValueKind == JsonValueKind.Number)
                        {
                            flipChecked++;
                            if (s[5].GetInt32() == 0)
                            {
                                flipMismatches++;
                                r.Sample($"t={t:0.#} id={id}: glide sprite faced the other way from the map tile");
                            }
                        }
                        bool statusBlink = shows == 0 && s.GetArrayLength() > 8 && s[8].ValueKind == JsonValueKind.String
                            && (s[8].GetString() ?? "").IndexOf("_status_", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (statusBlink) statusBlinks++;
                        if (shows == 0 && !statusBlink && !zone && !cleared && !removed.Contains(id) && !unseen)
                        {
                            vanishes++;
                            r.Sample($"t={t:0.#} id={id}: glide sprite removed but map does not draw the creature at ({s[1]},{s[2]}) (vanish)");
                        }
                    }
                bool zoneSliding = false;
                if (x.TryGetProperty("fx", out var fx) && fx.GetArrayLength() >= 9)
                {
                    int changed = fx[0].GetInt32(), spawned = fx[1].GetInt32(), active = fx[2].GetInt32();
                    bool zoneFrame = fx[3].GetInt32() == 1;
                    bool slideOn = fx[4].GetInt32() == 1;
                    double prog = fx[5].GetDouble();
                    int snap = fx[8].GetInt32();
                    fxFrames++;
                    fogChanged += changed;
                    fogSpawned += spawned;
                    if (spawned > 0) lastFogSpawnT = t;
                    if (active > 0 && !double.IsNaN(lastFogSpawnT) && t - lastFogSpawnT > lim.FadeStuckMs && !fadeStuckReported)
                    {
                        fadeStuckReported = true;
                        fogStuck++;
                        r.Sample($"t={t:0.#}: {active} fog fades still on screen {t - lastFogSpawnT:0}ms after the last one started");
                    }
                    if (zoneFrame)
                    {
                        zoneChanges++;
                        if (slideOn) { zoneSlides++; slideFrames = 0; slideProg = -1; slideOk = true; slideStartT = t; }
                        else zoneCuts++;
                    }
                    if (slideOn)
                    {
                        zoneSliding = true;
                        slideFrames++;
                        if (prog + 1e-6 < slideProg) { slideOk = false; r.Sample($"t={t:0.#}: map scroll went backwards ({slideProg:0.###} -> {prog:0.###})"); }
                        slideProg = prog;
                        wasSliding = true;
                    }
                    else if (wasSliding)
                    {
                        wasSliding = false;
                        zoneSliding = true;
                        if (snap != 0) { zoneLeftovers++; r.Sample($"t={t:0.#}: {snap} old-map sprites left after the scroll ended"); }
                        if (slideFrames < lim.MinSlideFrames) { zoneShort++; r.Sample($"t={t:0.#}: map scroll lasted only {slideFrames} frames"); }
                        if (!slideOk) zoneBackwards++;
                        slideDurations.Add(t - slideStartT);
                    }
                    else if (snap != 0 && !zoneLeakReported)
                    {
                        zoneLeakReported = true;
                        zoneLeftovers++;
                        r.Sample($"t={t:0.#}: {snap} old-map sprites on screen with no scroll running");
                    }
                }
                if (x.TryGetProperty("cam", out var cam) && cam[5].GetInt32() == 1)
                {
                    double gx = D(cam, 0), gy = D(cam, 1), sx = D(cam, 2), sy = D(cam, 3);
                    camFrames++;
                    if (Math.Abs(sx - gx) > 0.01 || Math.Abs(sy - gy) > 0.01) camSmooth++;
                    if (cam[4].GetInt32() == 1) camFollow++;
                    if (zoneSliding && lastCam is { } zc && zc.frame == frameIndex - 1)
                    {
                        double zs = Math.Sqrt((sx - zc.x) * (sx - zc.x) + (sy - zc.y) * (sy - zc.y));
                        maxZoneStep = Math.Max(maxZoneStep, zs);
                        bool ended = fx.ValueKind == JsonValueKind.Array && fx[4].GetInt32() == 0;
                        if (ended && zs >= lim.PopTiles && hitch)
                            r.Sample($"t={t:0.#}: camera moved {zs:0.##} tiles at the end of a map scroll across a game stall (not counted)");
                        else if (ended && zs >= lim.PopTiles)
                        {
                            zoneEndPops++;
                            r.Sample($"t={t:0.#}: camera jumped {zs:0.##} tiles when the map scroll ended");
                        }
                    }
                    else if (lastCam is { } lc && lc.frame == frameIndex - 1 && !zone)
                    {
                        if (Math.Abs(gx - lc.gx) > 1e-3 || Math.Abs(gy - lc.gy) > 1e-3) camMoves++;
                        double step = Math.Sqrt((sx - lc.x) * (sx - lc.x) + (sy - lc.y) * (sy - lc.y));
                        bool gameSnapBig = Math.Abs(gx - lc.gx) > 6 || Math.Abs(gy - lc.gy) > 6;
                        maxCamStep = Math.Max(maxCamStep, step);
                        if (step >= lim.PopTiles && !gameSnapBig)
                        {
                            camPops++;
                            r.Sample($"t={t:0.#}: camera jumped {step:0.##} tiles in one frame");
                        }
                    }
                    lastCam = (frameIndex, sx, sy, gx, gy);
                }
            }
            doc.Dispose();
        }

        if (hb is null)
        {
            r.Failures.Add("no heartbeat line: the mod's runtime never ran (mod not loaded, or telemetry off)");
        }
        else
        {
            var b = hb.Value;
            foreach (var p in b.EnumerateObject()) r.M("hb." + p.Name, p.Value.ToString());
            long G(string k) => b.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
            if (b.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.False) r.Failures.Add("mod reports itself disabled");
            if (G("beforeRender") == 0) r.Failures.Add("BeforeRenderEvent never reached the mod: creatures are never hidden, so no glide can show");
            if (G("afterRender") == 0) r.Failures.Add("after-render callback never ran");
            if (G("attached") == 0) r.Failures.Add("no frame was attached to a screen-buffer extra");
            if (G("extras") == 0) r.Failures.Add("Unity never displayed one of the mod's buffer extras (pool hook not working)");
            if (G("framesDisplayed") == 0) r.Failures.Add("no frame data reached the Unity side");
            if (lim.RequireCameraHook && G("preCull") == 0) r.Failures.Add("camera hook (Camera.onPreCull) never fired");
            if (G("errors") > 0) r.Failures.Add($"mod logged {G("errors")} errors (see Player.log lines starting with [QudGlide])");
        }
        hbDoc?.Dispose();

        if (xFrames < lim.MinFrames) r.Failures.Add($"only {xFrames} frames with screen data (need {lim.MinFrames}; was telemetry on while playing?)");
        double Pct(long a, long b2) => b2 == 0 ? 100 : 100.0 * a / b2;
        double doublePct = Pct(doubles, spriteFrames), vanishPct = Pct(vanishes, releases);
        if (doublePct > lim.MaxDoublePct) r.Failures.Add($"doubles on {doublePct:0.##}% of sprite frames (limit {lim.MaxDoublePct}%)");
        if (vanishPct > lim.MaxVanishPct) r.Failures.Add($"vanishes on {vanishPct:0.##}% of sprite releases (limit {lim.MaxVanishPct}%)");
        if (spritePops > 0) r.Failures.Add($"{spritePops} sprite pops (a tile or more in one frame)");
        if (camPops > 0) r.Failures.Add($"{camPops} camera pops (a tile or more in one frame)");
        if (eligible == 0) r.Failures.Add("no visible one-tile moves recorded: walk around with telemetry on");
        else if (Pct(covered, eligible) < lim.MinCoveragePct) r.Failures.Add($"only {Pct(covered, eligible):0.##}% of visible one-tile moves glided (limit {lim.MinCoveragePct}%)");

        r.M("frames", frames);
        r.M("screenFrames", xFrames);
        r.M("spriteFrames", spriteFrames);
        r.M("doubles", doubles);
        r.M("releases", releases);
        r.M("vanishes", vanishes);
        r.M("statusIconBlinks", statusBlinks);
        r.M("spritePops", spritePops);
        r.M("stalls", hitches);
        r.M("darkSpriteFrames", hiddenSpriteFrames);
        if (fxFrames > 0)
        {
            double missPct = fogChanged > 0 ? 100.0 * (fogChanged - fogSpawned) / fogChanged : 0;
            r.M("fogCellsChanged", fogChanged);
            r.M("fogFades", fogSpawned);
            r.M("fogMissPct", Math.Round(missPct, 2));
            if (missPct > lim.MaxFogMissPct) r.Failures.Add($"{missPct:0.#}% of line-of-sight changes had no fade (limit {lim.MaxFogMissPct}%)");
            if (fogStuck > 0) r.Failures.Add("fog fades stayed on screen after they should have finished");
            r.M("zoneChanges", zoneChanges);
            r.M("zoneSlides", zoneSlides);
            r.M("zoneCuts", zoneCuts);
            r.M("maxZoneScrollStep", Math.Round(maxZoneStep, 3));
            if (slideDurations.Count > 0) r.M("zoneSlideMs", Math.Round(slideDurations.Average(), 1));
            if (zoneSlides < lim.MinZoneSlides) r.Failures.Add($"expected at least {lim.MinZoneSlides} map scrolls, saw {zoneSlides}");
            if (zoneLeftovers > 0) r.Failures.Add($"{zoneLeftovers} times old-map sprites were left on screen");
            if (zoneShort > 0) r.Failures.Add($"{zoneShort} map scrolls were too short to be smooth");
            if (zoneBackwards > 0) r.Failures.Add($"{zoneBackwards} map scrolls went backwards");
            if (zoneEndPops > 0) r.Failures.Add($"{zoneEndPops} map scrolls ended off the new map");
        }
        else if (lim.MinZoneSlides > 0) r.Failures.Add("trace has no fx telemetry (old mod build?)");
        if (lim.ExpectFaceMovement)
        {
            r.M("faceMoveChecked", faceChecked);
            r.M("faceMoveWrong", faceWrong);
            if (faceChecked == 0) r.Failures.Add("no glide ends to check movement facing against");
            else if (100.0 * faceWrong / faceChecked > lim.MaxFaceWrongPct) r.Failures.Add($"{faceWrong} of {faceChecked} creatures faced away from their last horizontal step");
        }
        r.M("colorChecked", colorChecked);
        r.M("colorSkippedSnap", colorSkippedSnap);
        r.M("colorMismatches", colorWrong);
        r.M("maxColorDiff", Math.Round(maxColorDiff, 3));
        if (colorWrong > 0) r.Failures.Add($"{colorWrong} of {colorChecked} glide sprites were coloured differently from the map tile");
        r.M("facingChecked", flipChecked);
        r.M("facingMismatches", flipMismatches);
        if (flipMismatches > 0) r.Failures.Add($"{flipMismatches} of {flipChecked} glides ended facing differently from the game's own tile");
        r.M("maxSpriteStep", maxSpriteStep);
        r.M("camFrames", camFrames);
        r.M("camMoves", camMoves);
        r.M("camSmoothFrames", camSmooth);
        r.M("camFollowFrames", camFollow);
        r.M("camPops", camPops);
        r.M("maxCamStep", maxCamStep);
        r.M("moves", eligible);
        r.M("coveragePct", Pct(covered, eligible));
        r.M("playerMoves", playerEligible);
        r.M("playerCoveragePct", Pct(playerCovered, playerEligible));
        r.M("otherMoves", npcEligible);
        r.M("otherCoveragePct", Pct(npcCovered, npcEligible));
        return r;
    }
}
