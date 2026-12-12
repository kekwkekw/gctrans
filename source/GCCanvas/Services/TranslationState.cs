using System;
using GCCanvas.Patches;

namespace GCCanvas.Services;

// Only an explicit default-language edit may change the saved language.
public static class TranslationState
{
    public static bool? SessionOverride { get; private set; }
    private static bool? _preview;
    public static bool IsEnabled => FontService.Ready && (_preview ?? SessionOverride ?? Config.Translation.Value);
    public static bool ToggleHotkeyEnabled => DialogueSettings.Edit?.ToggleHotkeyEnabled ?? Config.ToggleHotkeyEnabled.Value;

    public static void ToggleSession()
    {
        bool next = !(_preview ?? SessionOverride ?? Config.Translation.Value);
        _preview = null;
        SessionOverride = next;
        DialogueSettings.ApplyLanguage();
        Plugin.Log.LogInfo($"[Translation] F2 temporary KO={next}");
        NotificationService.Info("언어 전환 (F2)", next ? "한국어 표시 (세션 임시)" : "일본어 원문 표시 (세션 임시)");
    }

    internal static void Preview(bool? enabled) => _preview = enabled;
    public static void ClearSessionOverride() { SessionOverride = null; _preview = null; }

    internal static void ApplyNow(bool dataChanged = false)
    {
        bool enabled = IsEnabled;
        if (enabled && !dataChanged) Refresh("load", () => Plugin.Trans?.EnsureLoaded());
        Refresh("UI", UiPatch.RefreshActiveTexts);
        Refresh("story", () => TranslationPatch.RefreshActiveNovel(enabled));
        Refresh("images", ImagePatch.Tick);
        Refresh("glossary", () => GlossaryPatch.Refresh(enabled));
    }

    private static void Refresh(string subsystem, Action action)
    {
        try { action(); }
        catch (Exception ex) { Plugin.Log.LogWarning($"[Translation] {subsystem} refresh failed: {ex.Message}"); }
    }
}
