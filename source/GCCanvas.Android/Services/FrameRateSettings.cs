using UnityEngine;
using GCCanvas.Patches;

namespace GCCanvas.Services;

public static partial class FrameRateSettings
{
    private static int lastHz;
    private static float nextCheck;
    private static int DisplayHz => Screen.currentResolution.refreshRate;

    internal static void CheckDisplay()
    {
        if (!trackingReady || Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 1f;
        int hz = DisplayHz;
        if (lastHz == hz || hz <= 0) return;
        lastHz = hz;
        if (NativeTarget.HasValue) Apply();
        SettingsUiPatch.Refresh();
    }
}
