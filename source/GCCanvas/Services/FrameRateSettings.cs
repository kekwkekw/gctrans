#if GCCANVAS_ANDROID
using Il2CppGc;
#else
using Gc;
#endif
using UnityEngine;

namespace GCCanvas.Services;

public static partial class FrameRateSettings
{
    private static int? nativeTarget, appliedTarget;

    private static bool trackingReady, budgetReady;

    internal static void Configure(bool tracking, bool budget)
    {
        trackingReady = tracking;
        budgetReady = budget;
        if (!tracking) RestoreNative();
        // Wait for the first native settings boundary or a settings refresh.
        // A previous override may still be active during a change of readiness.
        else if (nativeTarget.HasValue) Apply();
    }

    internal static int Resolve(int requested, int native, bool tracking, bool budget)
    {
        if (!tracking || requested <= 0) return native;
        // An adaptive display may stay at its idle rate until we request more frames.
        return budget ? requested : System.Math.Min(requested, 60);
    }

#if !GCCANVAS_ANDROID
    private const int DisplayHz = 0;
#endif

    internal static string Hint(int requested)
    {
        if (requested <= 0) return null;
        if (!trackingReady) return "프레임 제어를 사용할 수 없어 게임 기본값을 따릅니다.";
        int hz = DisplayHz;
        int effective = Resolve(requested, 0, trackingReady, budgetReady);
        if (!budgetReady && requested > 60)
            return $"로딩 보정 비활성 · 적용 상한 {effective} FPS · 저장값은 유지됩니다.";
        return hz > 0 ? $"현재 화면 {hz} Hz · 요청 {effective} FPS · 저장하려면 설정 저장을 눌러 주세요." : null;
    }

    internal static int? NativeTarget => nativeTarget;

    // Called after the game has applied its own power-saving policy, before our override.
    public static void NativeSettingsApplied()
    {
        nativeTarget = Application.targetFrameRate;
        appliedTarget = null;
        Apply();
    }

    public static void Apply()
    {
        if (!trackingReady) return;
        int current = Application.targetFrameRate;
        // Observe a native change instead of restoring a stale hard-coded 30 FPS later.
        if (!nativeTarget.HasValue || !appliedTarget.HasValue || current != appliedTarget.Value)
            nativeTarget = current;
        int requested = DialogueSettings.Edit?.FrameRate ?? Config.FrameRate.Value;
        int target = Resolve(requested, nativeTarget.Value, trackingReady, budgetReady);
        if (current != target) GcOptionData.ChangeApplicationTargetFrameRate(target);
        appliedTarget = requested > 0 ? target : null;
    }

    public static void RestoreNative()
    {
        if (nativeTarget.HasValue && appliedTarget.HasValue && Application.targetFrameRate == appliedTarget.Value)
            GcOptionData.ChangeApplicationTargetFrameRate(nativeTarget.Value);
        nativeTarget = appliedTarget = null;
    }
}
