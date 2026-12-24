using System;
using System.IO;
using ConsoleLib.Console;
using UnityEngine;
using XRL;
using XRL.CharacterBuilds;
using XRL.CharacterBuilds.Qud;

namespace QudGlideAutotest
{
    [HasModSensitiveStaticCache]
    public static class AutotestBoot
    {
        static bool started;

        [ModSensitiveCacheInit]
        public static void Init()
        {
            if (started) return;
            started = true;
            if (!File.Exists(DataManager.SavePath("qudglide-autotest.flag")))
            {
                Debug.Log("[QudGlideAutotest] flag file missing; driver idle");
                return;
            }
            Application.runInBackground = true;
            UnityEngine.GameObject go = new UnityEngine.GameObject("QudGlideAutotest");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<AutotestDriver>();
            go.AddComponent<PixelProbe>();
            Debug.Log("[QudGlideAutotest] driver created");
        }
    }

    public sealed class AutotestDriver : MonoBehaviour
    {
        enum Phase { WaitMenu, WaitBuilder, WaitGame, Settle, Walk, Cross, Smoke, Done }

        readonly System.Collections.Generic.List<float> frameTimes = new System.Collections.Generic.List<float>();
        int smokeStage;
        volatile string smokeResult;
        static bool SmokeRun { get { return File.Exists(DataManager.SavePath("qudglide-autotest-smoke.flag")); } }
        static bool ShortRun { get { return File.Exists(DataManager.SavePath("qudglide-autotest-short.flag")); } }

        void LogFrameStats(Phase p)
        {
            if (frameTimes.Count < 10) { frameTimes.Clear(); return; }
            frameTimes.Sort();
            float sum = 0;
            int slow = 0;
            foreach (float f in frameTimes) { sum += f; if (f > 0.034f) slow++; }
            float mean = sum / frameTimes.Count;
            float p95 = frameTimes[(int)(frameTimes.Count * 0.95f)];
            float p99 = frameTimes[(int)(frameTimes.Count * 0.99f)];
            float max = frameTimes[frameTimes.Count - 1];
            Debug.Log("[QudGlideAutotest] frames phase=" + p + " n=" + frameTimes.Count + " meanMs=" + (mean * 1000f).ToString("0.00")
                + " p95Ms=" + (p95 * 1000f).ToString("0.0") + " p99Ms=" + (p99 * 1000f).ToString("0.0") + " maxMs=" + (max * 1000f).ToString("0.0")
                + " over34ms=" + slow);
            frameTimes.Clear();
        }

        void SpawnSmoke()
        {
            smokeResult = null;
            GameManager.Instance.gameQueue.queueTask(() =>
            {
                try
                {
                    XRL.World.Zone z = The.ActiveZone;
                    XRL.World.GameObject p = The.Player;
                    XRL.World.Cell pc = p != null ? p.CurrentCell : null;
                    if (z == null || pc == null) { smokeResult = "no player"; return; }
                    int gas = 0, casters = 0;
                    for (int dx = -6; dx <= 6; dx++)
                        for (int dy = -4; dy <= 4; dy++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            XRL.World.Cell c = z.GetCell(pc.X + dx, pc.Y + dy);
                            if (c == null || !c.IsEmptyOfSolid()) continue;
                            XRL.World.GameObject g = XRL.World.GameObject.Create("Steam");
                            XRL.World.Parts.Gas gp = g.GetPart<XRL.World.Parts.Gas>();
                            if (gp != null) gp.Density = 400;
                            c.AddObject(g);
                            gas++;
                            if ((dx == -6 || dx == 6) && (dy == -4 || dy == 4))
                            {
                                c.AddObject(XRL.World.GameObject.Create("StressSmokecaster"));
                                casters++;
                            }
                        }
                    smokeResult = "gas=" + gas + " casters=" + casters;
                }
                catch (Exception ex)
                {
                    smokeResult = "error " + ex.Message;
                }
            });
        }

        bool nightSet;
        int crossStage;
        int crossPushes;
        string crossStartZone;
        volatile string placed;

        static string ZoneId()
        {
            XRL.World.Zone z = The.ActiveZone;
            return z != null ? z.ZoneID : null;
        }

        void PlaceNearEastEdge()
        {
            placed = null;
            GameManager.Instance.gameQueue.queueTask(() =>
            {
                try
                {
                    XRL.World.Zone z = The.ActiveZone;
                    XRL.World.GameObject p = The.Player;
                    if (z == null || p == null) { placed = "no zone"; return; }
                    int py = p.CurrentCell != null ? p.CurrentCell.Y : 12;
                    for (int d = 0; d < 25; d++)
                        foreach (int y in new[] { py + d, py - d })
                        {
                            if (y < 1 || y > 23) continue;
                            XRL.World.Cell a = z.GetCell(77, y), b = z.GetCell(78, y), c = z.GetCell(79, y);
                            if (a == null || b == null || c == null) continue;
                            if (!a.IsEmptyOfSolid() || !b.IsEmptyOfSolid() || !c.IsEmptyOfSolid()) continue;
                            if (b.HasCombatObject() || c.HasCombatObject()) continue;
                            bool ok = p.DirectMoveTo(a, 0, true, true, true);
                            placed = ok ? ("77," + y) : "move failed";
                            return;
                        }
                    placed = "no open east edge";
                }
                catch (Exception ex)
                {
                    placed = "error " + ex.Message;
                }
            });
        }

        static readonly string[] Pattern =
        {
            "CmdMoveE", "CmdMoveE", "CmdMoveE", "CmdMoveE", "CmdMoveS", "CmdMoveS", "CmdMoveS",
            "CmdMoveW", "CmdMoveW", "CmdMoveW", "CmdMoveW", "CmdMoveN", "CmdMoveN", "CmdMoveN",
            "CmdMoveNE", "CmdMoveNE", "CmdMoveSE", "CmdMoveSE", "CmdMoveSW", "CmdMoveSW", "CmdMoveNW", "CmdMoveNW"
        };

        Phase phase = Phase.WaitMenu;
        float phaseStart;
        float nextAction;
        float nextLog;
        int step;
        int popupPokes;
        int moves;

        void Go(Phase p)
        {
            if (phase == Phase.Walk || phase == Phase.Cross || phase == Phase.Smoke) LogFrameStats(phase);
            else frameTimes.Clear();
            phase = p;
            phaseStart = Time.realtimeSinceStartup;
            Debug.Log("[QudGlideAutotest] phase " + p + " view=" + View());
        }

        static string View()
        {
            try { return GameManager.Instance != null ? GameManager.Instance.CurrentGameView : "(no gm)"; }
            catch (Exception ex) { return "(err " + ex.GetType().Name + ")"; }
        }

        static bool IsPopup(string v)
        {
            return v == "PopupMessage" || v == "DynamicPopupMessage" || (v != null && v.IndexOf("Popup", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        void PokePopup()
        {
            try
            {
                Qud.UI.PopupMessage[] all = UnityEngine.Object.FindObjectsOfType<Qud.UI.PopupMessage>();
                int active = 0;
                foreach (Qud.UI.PopupMessage p in all)
                {
                if (p == null || !p.gameObject.activeInHierarchy) continue;
                active++;
                if (p.controller != null && p.controller.bottomContextOptions != null && p.controller.bottomContextOptions.Count > 0)
                {
                    var opts = p.controller.bottomContextOptions;
                    int idx = opts.FindIndex(i => i.hotkey != null && i.hotkey.Contains("Cancel"));
                    if (idx < 0) idx = opts.FindIndex(i => i.hotkey != null && i.hotkey.Contains("Accept"));
                    if (idx < 0) idx = 0;
                    Qud.UI.QudMenuItem pick = opts[idx];
                    Debug.Log("[QudGlideAutotest] popup: choosing '" + pick.text + "' (" + pick.command + "/" + pick.hotkey + ") of " + opts.Count);
                    p.OnActivateCommand(pick);
                    return;
                }
                }
                Debug.Log("[QudGlideAutotest] popup: none dismissable (found " + all.Length + ", active " + active + ")");
            }
            catch (Exception ex)
            {
                Debug.Log("[QudGlideAutotest] popup dismiss failed: " + ex.Message);
            }
            popupPokes++;
            switch (popupPokes % 4)
            {
                case 0: Keyboard.PushKey(UnityEngine.KeyCode.Space); break;
                case 1: Keyboard.PushKey(UnityEngine.KeyCode.Escape); break;
                case 2: Keyboard.PushKey(UnityEngine.KeyCode.Return); break;
                default: Keyboard.PushCommand("Cancel"); break;
            }
        }

        void Update()
        {
            try
            {
                if (phase != Phase.Done)
                {
                    XRL.Core.XRLCore.bThreadFocus = true;
                    if (!Application.runInBackground) Application.runInBackground = true;
                }
                float now = Time.realtimeSinceStartup;
                float inPhase = now - phaseStart;
                if ((phase == Phase.Walk || phase == Phase.Cross || phase == Phase.Smoke) && inPhase > 1f) frameTimes.Add(Time.unscaledDeltaTime);
                string view = View();
                if (now >= nextLog)
                {
                    nextLog = now + 5f;
                    Debug.Log("[QudGlideAutotest] tick phase=" + phase + " view=" + view + " t=" + inPhase.ToString("0.0") + " moves=" + moves);
                }
                switch (phase)
                {
                    case Phase.WaitMenu:
                        if (view == "MainMenu" && inPhase > 4f)
                        {
                            Keyboard.PushMouseEvent("Pick:New Game");
                            Go(Phase.WaitBuilder);
                        }
                        break;
                    case Phase.WaitBuilder:
                    {
                        EmbarkBuilder b = GameManager.Instance.gameObject.GetComponent<EmbarkBuilder>();
                        if (b != null && b.activeWindow != null && inPhase > 3f)
                        {
                            Debug.Log("[QudGlideAutotest] selecting Quickstart");
                            b.GetModule<QudGamemodeModule>().SelectMode("_Quickstart");
                            Go(Phase.WaitGame);
                        }
                        else if (inPhase > 25f)
                        {
                            Keyboard.PushMouseEvent("Pick:New Game");
                            Go(Phase.WaitBuilder);
                        }
                        break;
                    }
                    case Phase.WaitGame:
                        if (view == "Stage" && The.Player != null && The.ActiveZone != null) Go(Phase.Settle);
                        else if (IsPopup(view) && now >= nextAction)
                        {
                            nextAction = now + 1.0f;
                            PokePopup();
                        }
                        else if (inPhase > 300f)
                        {
                            Debug.Log("[QudGlideAutotest] FAILED: game never reached Stage");
                            Go(Phase.Done);
                        }
                        break;
                    case Phase.Settle:
                        if (!nightSet && File.Exists(DataManager.SavePath("qudglide-autotest-night.flag")))
                        {
                            nightSet = true;
                            GameManager.Instance.gameQueue.queueTask(() =>
                            {
                                try
                                {
                                    long t = The.Game.TimeTicks;
                                    The.Game.TimeTicks = t - (t % 1200) + 950;
                                    Debug.Log("[QudGlideAutotest] night: ticks=" + The.Game.TimeTicks + " isDay=" + XRL.World.Calendar.IsDay());
                                }
                                catch (Exception ex)
                                {
                                    Debug.Log("[QudGlideAutotest] night failed: " + ex.Message);
                                }
                            });
                        }
                        if (view != "Stage" && now >= nextAction)
                        {
                            nextAction = now + 1.0f;
                            PokePopup();
                        }
                        if (inPhase > 5f && view == "Stage") Go(Phase.Walk);
                        break;
                    case Phase.Walk:
                        if (inPhase > (ShortRun ? 25f : 75f))
                        {
                            if (ShortRun) { Go(Phase.Smoke); smokeStage = 0; break; }
                            Go(Phase.Cross);
                            crossStage = 0;
                            break;
                        }
                        if (view != "Stage")
                        {
                            if (now >= nextAction)
                            {
                                nextAction = now + 0.8f;
                                PokePopup();
                            }
                            break;
                        }
                        if (now >= nextAction)
                        {
                            bool held = ((int)(inPhase / 10f)) % 2 == 1;
                            nextAction = now + (held ? 0.07f : 0.45f);
                            Keyboard.PushCommand(Pattern[step % Pattern.Length]);
                            step++;
                            moves++;
                        }
                        break;
                    case Phase.Cross:
                        if (inPhase > 60f)
                        {
                            Debug.Log("[QudGlideAutotest] cross timed out at stage " + crossStage);
                            Go(Phase.Done);
                            break;
                        }
                        if (view != "Stage")
                        {
                            if (now >= nextAction)
                            {
                                nextAction = now + 0.8f;
                                PokePopup();
                            }
                            break;
                        }
                        if (now < nextAction) break;
                        if (crossStage == 0)
                        {
                            crossStartZone = ZoneId();
                            PlaceNearEastEdge();
                            crossStage = 1;
                            nextAction = now + 1.5f;
                        }
                        else if (crossStage == 1)
                        {
                            Debug.Log("[QudGlideAutotest] placed: " + placed + " zone=" + crossStartZone);
                            crossStage = 2;
                            crossPushes = 0;
                        }
                        else if (crossStage == 2)
                        {
                            if (ZoneId() != crossStartZone)
                            {
                                Debug.Log("[QudGlideAutotest] crossed east into " + ZoneId());
                                crossStage = 3;
                                crossPushes = 0;
                                nextAction = now + 2.5f;
                                break;
                            }
                            if (crossPushes++ > 8) { Debug.Log("[QudGlideAutotest] east crossing failed"); Go(Phase.Done); break; }
                            Keyboard.PushCommand("CmdMoveE");
                            moves++;
                            nextAction = now + 0.6f;
                        }
                        else if (crossStage == 3)
                        {
                            if (ZoneId() == crossStartZone)
                            {
                                Debug.Log("[QudGlideAutotest] crossed west back into " + ZoneId());
                                crossStage = 4;
                                nextAction = now + 3f;
                                break;
                            }
                            if (crossPushes++ > 8) { Debug.Log("[QudGlideAutotest] west crossing failed"); Go(Phase.Done); break; }
                            Keyboard.PushCommand("CmdMoveW");
                            moves++;
                            nextAction = now + 0.6f;
                        }
                        else if (SmokeRun) { Go(Phase.Smoke); smokeStage = 0; }
                        else Go(Phase.Done);
                        break;
                    case Phase.Smoke:
                        if (inPhase > 35f) { Go(Phase.Done); break; }
                        if (view != "Stage")
                        {
                            if (now >= nextAction) { nextAction = now + 0.8f; PokePopup(); }
                            break;
                        }
                        if (smokeStage == 0) { SpawnSmoke(); smokeStage = 1; nextAction = now + 1.0f; break; }
                        if (smokeStage == 1 && now >= nextAction) { Debug.Log("[QudGlideAutotest] smoke: " + smokeResult); smokeStage = 2; }
                        if (smokeStage == 2 && now >= nextAction)
                        {
                            bool held = ((int)(inPhase / 8f)) % 2 == 1;
                            nextAction = now + (held ? 0.07f : 0.45f);
                            Keyboard.PushCommand(Pattern[step % Pattern.Length]);
                            step++;
                            moves++;
                        }
                        break;
                    case Phase.Done:
                        if (inPhase > 3f)
                        {
                            Debug.Log("[QudGlideAutotest] done; quitting. moves=" + moves);
                            Application.Quit();
                            enabled = false;
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("[QudGlideAutotest] " + ex);
            }
        }
    }
}
