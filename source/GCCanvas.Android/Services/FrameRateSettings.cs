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
        if (!SettingsUiPatch.IsOpen) return;
        int hz = DisplayHz;
        if (lastHz == hz) return;
        lastHz = hz;
        SettingsUiPatch.Refresh();
    }
}
