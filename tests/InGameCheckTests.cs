using System.Globalization;

namespace QudGlide.Tests;

public static class InGameCheckTests
{
    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    sealed class Fake
    {
        public bool Heartbeat = true;
        public long BeforeRender = 500, PreCull = 500, Errors = 0;
        public int DoubleAtFrame = -1;
        public int VanishAtFrame = -1;
        public int CamJumpAtFrame = -1;
        public int SpriteJumpAtFrame = -1;
        public int UncoveredMoveAtFrame = -1;
        public int FlipBadAtFrame = -1;
        public int FaceWrongAtFrame = -1;
        public bool Fx = true;
        public int FogMissAtFrame = -1;
        public bool FadeStuck = false;
        public int SlideFrames = 18;
        public bool SlideLeftover = false;
        public bool SlideBackwards = false;
        public bool SlideEndsOff = false;
    }

    static List<string> Build(Fake k)
    {
        var lines = new List<string> { "{\"meta\":{\"v\":1,\"durationMs\":150,\"minDurationMs\":50,\"maxBackdateMs\":20,\"maxStep\":1,\"maxWaypoints\":6,\"enabled\":true,\"playerOnly\":false}}" };
        double t = 0;
        int px = 10, npcX = 20;
        for (int i = 0; i < 200; i++, t += 16.7)
        {
            int phase = i % 10;
            string moves = "", events = "";
            if (phase == 0)
            {
                bool skip = i == k.UncoveredMoveAtFrame;
                moves = $"[1,{px},5,{px + 1},5,{i},{F(t)},1],[2,{npcX},8,{npcX + 1},8,{i},{F(t)},1]";
                events = skip ? $"[\"Queued\",1,\"None\",{F(t)},{px},5,{px + 1},5,{i}]"
                              : $"[\"Queued\",1,\"None\",{F(t)},{px},5,{px + 1},5,{i}],[\"Queued\",2,\"None\",{F(t)},{npcX},8,{npcX + 1},8,{i}]";
                px++;
                npcX++;
            }
            double u = phase / 9.0;
            double pv = px - 1 + u, nv = npcX - 1 + u;
            if (i == k.SpriteJumpAtFrame) nv += 1.5;
            int dbl = i == k.DoubleAtFrame ? 1 : 0;
            string spr = phase < 9 ? $"[1,{F(pv)},5,{px},5,0],[2,{F(nv)},8,{npcX},8,{dbl}]" : "";
            int flip = i - 9 <= k.FlipBadAtFrame && k.FlipBadAtFrame <= i ? 0 : 1;
            int faceR = k.FaceWrongAtFrame >= 0 && i - 9 <= k.FaceWrongAtFrame && k.FaceWrongAtFrame <= i ? 0 : 1;
            string rel = phase == 9 ? $"[1,{px},5,1,1,{flip},{faceR}],[2,{npcX},8,{(i == k.VanishAtFrame ? 0 : 1)},1,1,1]" : "";
            double camGame = px, camShown = phase < 9 ? pv : px;
            if (i == k.CamJumpAtFrame) camShown += 1.2;
            string fx = "";
            if (k.Fx)
            {
                int changed = phase == 3 && !(k.FadeStuck && i > 40) ? 4 : 0;
                int spawned = k.FogMissAtFrame >= 0 && i >= k.FogMissAtFrame ? 0 : changed;
                int active = (phase >= 3 && phase <= 8) || (k.FadeStuck && i > 3) ? 4 : 0;
                const int slideAt = 150;
                int zf = i == slideAt ? 1 : 0;
                bool on = i >= slideAt && i < slideAt + k.SlideFrames;
                double prog = on ? (i - slideAt + 1.0) / (k.SlideFrames + 1.0) : 1;
                if (on && k.SlideBackwards && i == slideAt + 3) prog = 0.01;
                double ease = prog * prog * (3 - 2 * prog);
                if (on) camShown = camGame - 80 * (1 - ease);
                if (on && i == slideAt + k.SlideFrames - 1 && k.SlideEndsOff) camShown = camGame - 3;
                int snap = on ? 2000 : (k.SlideLeftover && i >= slideAt + k.SlideFrames ? 37 : 0);
                fx = $",\"fx\":[{changed},{spawned},{active},{zf},{(on ? 1 : 0)},{F(prog)},1,0,{snap}]";
            }
            string x = $"{{\"pid\":1,\"dt\":16.7,\"cam\":[{F(camGame)},5,{F(camShown)},5,1,1],\"spr\":[{spr}],\"rel\":[{rel}]{fx}}}";
            lines.Add($"{{\"t\":{F(t)},\"o\":[],\"e\":[{events}],\"m\":[{moves}],\"z\":[],\"x\":{x}}}");
        }
        if (k.Heartbeat)
            lines.Add($"{{\"hb\":{{\"t\":{F(t)},\"v\":\"0.2.0\",\"enabled\":true,\"beforeRender\":{k.BeforeRender},\"afterRender\":500,\"unmatched\":0,\"attached\":400,\"reclaimed\":2,\"extras\":400,\"framesDisplayed\":400,\"preCull\":{k.PreCull},\"errors\":{k.Errors}}}}}");
        return lines;
    }

    static InGameReport Run(Fake k) => InGameCheck.Run(Build(k));

    static void ExpectFail(Fake k, string needle)
    {
        var r = Run(k);
        Check.True(!r.Passed, $"expected failure containing '{needle}', got PASS");
        Check.True(r.Failures.Any(f => f.Contains(needle)), $"expected '{needle}' in: {string.Join(" | ", r.Failures)}");
    }

    [Test]
    public static void CleanTracePasses()
    {
        var r = Run(new Fake());
        Check.True(r.Passed, r.Summary());
        Check.True(r.Metrics["otherMoves"] != "0", "other creatures' moves counted");
        Check.True(r.Metrics["otherCoveragePct"] == "100", "monsters glided");
    }

    [Test]
    public static void CleanTraceChecksFacingFogAndZone()
    {
        var r = InGameCheck.Run(Build(new Fake()), new InGameLimits { MinZoneSlides = 1 });
        Check.True(r.Passed, r.Summary());
        Check.True(r.Metrics["facingChecked"] != "0", "facing compared");
        Check.True(r.Metrics["zoneSlides"] == "1", "one map scroll seen");
        Check.True(r.Metrics["fogFades"] != "0", "fog fades counted");
    }

    static void ExpectFail(Fake k, string needle, InGameLimits lim)
    {
        var r = InGameCheck.Run(Build(k), lim);
        Check.True(!r.Passed, $"expected failure containing '{needle}', got PASS");
        Check.True(r.Failures.Any(f => f.Contains(needle)), $"expected '{needle}' in: {string.Join(" | ", r.Failures)}");
    }

    [Test]
    public static void MovementFacingChecked()
    {
        var r = InGameCheck.Run(Build(new Fake()), new InGameLimits { ExpectFaceMovement = true });
        Check.True(r.Passed, r.Summary());
        Check.True(r.Metrics["faceMoveChecked"] != "0", "movement facing compared");
    }
    [Test] public static void FacingAwayFromStepFails() => ExpectFail(new Fake { FaceWrongAtFrame = 79 }, "faced away", new InGameLimits { ExpectFaceMovement = true });
    [Test] public static void FacingMismatchFails() => ExpectFail(new Fake { FlipBadAtFrame = 59 }, "facing differently");
    [Test] public static void FogWithoutFadeFails() => ExpectFail(new Fake { FogMissAtFrame = 13 }, "no fade");
    [Test] public static void StuckFogFadeFails() => ExpectFail(new Fake { FadeStuck = true }, "fog fades stayed");
    [Test] public static void ShortMapScrollFails() => ExpectFail(new Fake { SlideFrames = 2 }, "too short");
    [Test] public static void MapScrollLeftoverFails() => ExpectFail(new Fake { SlideLeftover = true }, "old-map sprites");
    [Test] public static void MapScrollBackwardsFails() => ExpectFail(new Fake { SlideBackwards = true }, "went backwards");
    [Test] public static void MapScrollEndingOffMapFails() => ExpectFail(new Fake { SlideEndsOff = true }, "ended off the new map");
    [Test] public static void MissingMapScrollFails() => ExpectFail(new Fake { SlideFrames = 0 }, "expected at least 1 map scrolls", new InGameLimits { MinZoneSlides = 1 });
    [Test] public static void MissingHeartbeatFails() => ExpectFail(new Fake { Heartbeat = false }, "no heartbeat");
    [Test] public static void DeadRenderHookFails() => ExpectFail(new Fake { BeforeRender = 0 }, "BeforeRenderEvent never reached");
    [Test] public static void DeadCameraHookFails() => ExpectFail(new Fake { PreCull = 0 }, "camera hook");
    [Test] public static void ErrorsFail() => ExpectFail(new Fake { Errors = 3 }, "errors");
    [Test] public static void DoubleFails() => ExpectFail(new Fake { DoubleAtFrame = 33 }, "doubles");
    [Test] public static void VanishFails() => ExpectFail(new Fake { VanishAtFrame = 49 }, "vanishes");
    [Test] public static void CameraPopFails() => ExpectFail(new Fake { CamJumpAtFrame = 44 }, "camera pops");
    [Test] public static void SpritePopFails() => ExpectFail(new Fake { SpriteJumpAtFrame = 55 }, "sprite pops");
    [Test] public static void MonsterMoveWithoutGlideFails() => ExpectFail(new Fake { UncoveredMoveAtFrame = 60 }, "of visible one-tile moves glided");

    [Test]
    public static void TruncatedLastLineIsReported()
    {
        var lines = Build(new Fake());
        lines.Add("{\"t\":1,\"o\":[");
        var r = InGameCheck.Run(lines);
        Check.True(r.Failures.Any(f => f.Contains("unparseable")), "truncation flagged");
    }
}
