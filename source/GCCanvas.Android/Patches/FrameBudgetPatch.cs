using System;
using Il2CppDMM.OLG.Unity.Engine.AssetBundleManagement;
using Il2CppGc;
using GCCanvas.Services;
using HarmonyLib;
using UnityEngine;

namespace GCCanvas.Patches;

// Prevents AssetBundleManager and IsJumpy() coroutine starvation when GCCanvas
// unlocks frame rates above 60 FPS or while battle time is paused (timeScale == 0).
[HarmonyPatch]
public static class FrameBudgetPatch
{
    [HarmonyPatch(typeof(AssetBundleManager), nameof(AssetBundleManager.ShouldWait))]
    [HarmonyPrefix]
    public static bool ShouldWaitPrefix(AssetBundleManager __instance, ref float finalTime, ref bool __result)
    {
        if (__instance == null) return true;
        if (!FrameBudgetPolicy.ShouldOverrideWait(Application.targetFrameRate, Time.timeScale))
            return true;

        __result = FrameBudgetPolicy.ShouldWait(
            __instance.ShouldIgnoreJumpyFrame,
            Application.targetFrameRate,
            Time.realtimeSinceStartup,
            Time.unscaledTime,
            ref finalTime);
        return false;
    }

    [HarmonyPatch(typeof(TimeUtil), nameof(TimeUtil.IsJumpy), new Type[0])]
    [HarmonyPrefix]
    public static bool IsJumpyPrefix(ref bool __result)
    {
        if (!FrameBudgetPolicy.ShouldOverrideIsJumpy(Application.targetFrameRate))
            return true;

        __result = FrameBudgetPolicy.IsJumpyHighFps(Time.realtimeSinceStartup, Time.unscaledTime);
        return false;
    }

    // SmoothScrollFactory<T>.Acquire.MoveNext snapshots TimeUtil.DefaultJumpyThreshold
    // (0.5f / targetFrameRate = 2.08ms @ 240 FPS) and passes it to TimeUtil.IsJumpy(float).
    // Scope the high-FPS clamp to this default-threshold property so explicit callers of
    // IsJumpy(float) keep their own thresholds untouched.
    [HarmonyPatch(typeof(TimeUtil), nameof(TimeUtil.DefaultJumpyThreshold), MethodType.Getter)]
    [HarmonyPrefix]
    public static bool DefaultJumpyThresholdPrefix(ref float __result)
    {
        if (!FrameBudgetPolicy.ShouldOverrideIsJumpy(Application.targetFrameRate))
            return true;

        __result = FrameBudgetPolicy.EffectiveDefaultJumpyThreshold(Application.targetFrameRate);
        return false;
    }
}
