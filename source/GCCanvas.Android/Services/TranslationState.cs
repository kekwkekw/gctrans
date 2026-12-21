using System;
using GCCanvas.Patches;

namespace GCCanvas.Services;

// Only an explicit default-language edit may change the saved language.
public static class TranslationState
{
    private static bool? _preview;
    public static bool IsEnabled => FontService.Ready && (_preview ?? Config.Translation.Value);
    internal static void OnFontReady() => DialogueSettings.ApplyLanguage();
    internal static void Preview(bool? enabled) => _preview = enabled;

    internal static void ApplyNow(bool dataChanged = false)
    {
        bool enabled = IsEnabled;
        if (enabled && !dataChanged) Refresh("load", () => Plugin.Trans?.EnsureLoaded());
        Refresh("UI", UiPatch.RefreshActiveTexts);
        Refresh("revealer", () => MessageRevealerPatch.Refresh(enabled));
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
