namespace GCCanvas.Services;

// Pure frame-budget scheduling policy for high-FPS overrides and paused states.
// Native TimeUtil.IsJumpy() computes 0.5f / Application.targetFrameRate, which
// shrinks the per-frame coroutine budget from 8.33 ms (60 FPS) to 2.08 ms (240 FPS),
// while AssetBundleManager.ShouldWait() compares scaled Time.time (frozen when
// Time.timeScale == 0 during battle pause), causing indefinite asset starvation.
internal static class FrameBudgetPolicy
{
    internal const int NativeCapFps = 60;
    internal const float NativeJumpyThreshold = 0.5f / NativeCapFps;

    internal static bool ShouldOverrideIsJumpy(int targetFrameRate) => targetFrameRate > NativeCapFps;

    internal static bool IsJumpyHighFps(float realtimeSinceStartup, float unscaledTime) =>
        realtimeSinceStartup - unscaledTime > NativeJumpyThreshold;

    internal static float EffectiveDefaultJumpyThreshold(int targetFrameRate) =>
        EffectiveBudget(targetFrameRate);

    internal static bool ShouldOverrideWait(int targetFrameRate, float timeScale) =>
        targetFrameRate > NativeCapFps || timeScale == 0f;

    internal static float EffectiveBudget(int targetFrameRate) =>
        targetFrameRate > 0 && targetFrameRate < NativeCapFps
            ? 0.5f / targetFrameRate
            : NativeJumpyThreshold;

    internal static bool ShouldWait(
        bool shouldIgnoreJumpyFrame,
        int targetFrameRate,
        float realtimeSinceStartup,
        float unscaledTime,
        ref float finalTime)
    {
        if (!shouldIgnoreJumpyFrame &&
            (realtimeSinceStartup - unscaledTime > EffectiveBudget(targetFrameRate)) &&
            finalTime == unscaledTime)
        {
            return true;
        }

        finalTime = unscaledTime;
        return false;
    }
}
