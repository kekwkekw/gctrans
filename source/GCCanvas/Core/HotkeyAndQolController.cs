using GCCanvas.Patches;
using GCCanvas.Services;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace GCCanvas;

// Separate MonoBehaviour for keyboard/mouse QoL inputs so DialogueSettingsUpdater
// remains input-free and directly testable without UnityEngine.Input adapters.
public sealed class HotkeyAndQolController : MonoBehaviour
{
    private const float ToggleDebounceSeconds = 0.15f;
    private float _lastToggleTime = -1f;

    private void Update()
    {
        bool textInputFocused = IsTextInputFocused();

        // F2: instant session-temporary Korean <-> Japanese toggle.
        if (!textInputFocused
            && TranslationState.ToggleHotkeyEnabled
            && Input.GetKeyDown(KeyCode.F2)
            && Time.unscaledTime - _lastToggleTime >= ToggleDebounceSeconds)
        {
            _lastToggleTime = Time.unscaledTime;
            TranslationState.ToggleSession();
        }

        try { if (PatchManager.ZoomReady) CgZoomController.Tick(textInputFocused); }
        catch (System.Exception ex) { Plugin.Log.LogWarning("[CG Zoom] Input skipped: " + ex.Message); }
        try { CleanScreenshotController.Tick(textInputFocused); }
        catch (System.Exception ex) { Plugin.Log.LogWarning("[Screenshot] Input skipped: " + ex.Message); }
    }

    internal static bool IsTextInputFocused()
    {
        var es = EventSystem.current;
        if (es == null) return false;
        var selected = es.currentSelectedGameObject;
        if (selected == null) return false;

        var tmpInput = selected.GetComponent<TMP_InputField>();
        if (tmpInput != null && tmpInput.isFocused) return true;

        var legacyInput = selected.GetComponent<InputField>();
        if (legacyInput != null && legacyInput.isFocused) return true;

        return false;
    }
}
