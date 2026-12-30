using System;
using System.IO;
using GCCanvas.Services;
using HarmonyLib;
using UnityEngine;
#if GCCANVAS_ANDROID
using Battle = Il2CppGc.Battle;
#else
using Battle = Gc.Battle;
#endif

namespace GCCanvas.Patches;

// Opt-in, read-only markers. No unit IDs, account data, input or story text.
[HarmonyPatch]
internal static class BattleTimingPatch
{
    internal static bool Enabled { get; private set; }
    private static float[] intervals;
    private static int count;
    private static int lastFrame = -1;

    internal static void Configure(string directory)
    {
        Stop();
        Enabled = File.Exists(Path.Combine(directory, "GCCanvas.fps-trace"));
        if (Enabled) intervals = new float[16384];
    }

    internal static void Stop()
    {
        Enabled = false;
        intervals = null;
        count = 0;
        lastFrame = -1;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Battle.BattleSystem), "UpdateSystem")]
    private static void Sample()
    {
        if (!Enabled) return;
        try
        {
            int frame = Time.frameCount;
            if (lastFrame == frame) return;
            lastFrame = frame;
            if (count < intervals.Length) intervals[count++] = Time.unscaledDeltaTime * 1000;
        }
        catch (Exception ex) { Disable(ex); }
    }

    // Android's stripped Unity player may expose the setter only.
#if GCCANVAS_ANDROID
    private const string VSync = "unavailable";
#else
    private static int VSync => QualitySettings.vSyncCount;
#endif

    private static void Mark(string phase)
    {
        if (!Enabled) return;
        try
        {
            Logger.Info(FormattableString.Invariant($"[BattleTime] {phase} real={Time.realtimeSinceStartup:F3} game={Time.time:F3} frame={Time.frameCount} speed={Time.timeScale:F2} native={FrameRateSettings.NativeTarget} saved={Config.FrameRate.Value} target={Application.targetFrameRate} vsync={VSync}"));
            if (phase is "begin" or "turn" or "exit")
            {
                if (count > 0 && phase != "begin")
                {
                    Array.Sort(intervals, 0, count);
                    Logger.Info(FormattableString.Invariant($"[BattleFrames] n={count} capped={count == intervals.Length} median={intervals[count/2]:F2} p95={intervals[(count-1)*95/100]:F2} p99={intervals[(count-1)*99/100]:F2} max={intervals[count-1]:F2}"));
                }
                count = 0;
            }
        }
        catch (Exception ex) { Disable(ex); }
    }

    private static void Disable(Exception ex)
    {
        Stop();
        Logger.Warn("[BattleTime] Stopped " + ex.GetType().Name);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Battle.BattleSystem), "BeginBattle")]
    private static void Begin() => Mark("begin");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.BattleSystem), "OnDestroy")]
    private static void Exit() => Mark("exit");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.BattleCommandFlow), "OnStartConduct")]
    private static void Conduct() => Mark("conduct");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.BattleCommandFlow), "OnStartCommand")]
    private static void Command() => Mark("command");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.BattleCommandFlow.StandbyState), "Enter")]
    private static void Standby() => Mark("standby");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.BattleCommandFlow.ConductEndState), "Enter")]
    private static void Done() => Mark("done");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.BattleSystem), "NextTurnChange")]
    private static void Turn() => Mark("turn");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.BattleSetting), "SetPause")]
    private static void Pause() => Mark("pause");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.UI.BottomView), "ChangeMode")]
    private static void Mode() => Mark("mode");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.UI.BottomView), "OnConductStart")]
    private static void Controls() => Mark("controls");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.Object.UseCase.UnitMoveState), "Enter")]
    private static void Move() => Mark("move");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.Object.UseCase.UnitDamageState), "Enter")]
    private static void Damage() => Mark("damage");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.Object.UseCase.UnitDeadState), "Enter")]
    private static void Dead() => Mark("dead");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.Command.Processor.SkillAttack.SkillAttackCalculator), "CalculateImpl")]
    private static void Skill() => Mark("skill");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.SkillWidget.CutInMoviePlayer), "PlayAsync")]
    private static void Movie() => Mark("movie");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.SkillWidget.CutInMoviePlayer), "OnFinishedPlaying")]
    private static void Finished() => Mark("finished");
    [HarmonyPrefix, HarmonyPatch(typeof(Battle.SkillWidget.CutInMoviePlayer), "Skip")]
    private static void Skip() => Mark("skip");
}
