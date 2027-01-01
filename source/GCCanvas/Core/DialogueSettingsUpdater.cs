using GCCanvas.Services;
using UnityEngine;

namespace GCCanvas;

// Main-thread settings maintenance and the plugin's coroutine host.
// This component deliberately has no keyboard/input handling.
public sealed class DialogueSettingsUpdater : MonoBehaviour
{
    private void Update()
    {
        FontService.Tick();
        Plugin.Trans?.Tick();
        DialogueSettings.Tick();
        WindowTitleService.Tick();
        WindowResizeService.Tick();
        GCCanvas.Patches.ImagePatch.Tick();
        GCCanvas.Patches.BattlePanel.Tick();
        NotificationService.Tick();
    }
}
