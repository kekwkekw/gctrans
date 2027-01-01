using System;
using System.Collections.Generic;
using GCCanvas.Services;
using HarmonyLib;

namespace GCCanvas.Patches;

public static class PatchManager
{
    private static readonly List<Harmony> Installed = new();
    internal static bool ImageReady { get; private set; }
    internal static bool ZoomReady { get; private set; }
    internal static bool WindowResizeReady { get; private set; }

    private static bool Install(Type module)
    {
        var owner = new Harmony(MyPluginInfo.PLUGIN_GUID + "." + module.Name);
        try
        {
            owner.PatchAll(module);
            Installed.Add(owner);
            return true;
        }
        catch (Exception ex)
        {
            try { owner.UnpatchSelf(); }
            catch (Exception error) { Installed.Add(owner); Logger.Error($"Partial rollback {module.Name}: {error}"); }
            Logger.Error($"[GCCanvas] Disabled {module.Name}: {ex}");
            return false;
        }
    }

    public static void Initialize()
    {
        if (Installed.Count != 0) return;
        bool story = Install(typeof(TranslationPatch));
        bool ui = Install(typeof(UiPatch));
        if (!story || !ui) Plugin.NotifyLoadFailure(LoadFailure.Patches);
        bool tracking = Install(typeof(EnhancePatch));
        Install(typeof(VisualPatch));
        Install(typeof(CgMessageLayoutPatch));
        Install(typeof(TextStylePatch));
        ImageReady = Install(typeof(ImagePatch));
        if (ImageReady) Install(typeof(RawTrace));
        if (ui) Install(typeof(BattlePanel));
        bool budget = Install(typeof(FrameBudgetPatch));
        FrameRateSettings.Configure(tracking, budget);
        if (!tracking) Logger.Warn("[FPS] Native target tracking unavailable, keeping game settings.");
        if (!budget) Logger.Warn("[FPS] Loading guard unavailable. Overrides capped at 60, paused loading unprotected.");
        BattleTimingPatch.Configure(BepInEx.Paths.ConfigPath);
        if (BattleTimingPatch.Enabled && !Install(typeof(BattleTimingPatch))) BattleTimingPatch.Stop();
        if (story) Install(typeof(ChoicePatch));
        if (ui)
        {
            Install(typeof(TypedItemPatch));
            Install(typeof(MessageRevealerPatch));
            if (Install(typeof(TextConfigPatch))) TextConfigPatch.Initialize();
            Install(typeof(GlossaryPatch));
            Install(typeof(SkillDescriptionPatch));
            Install(typeof(UltimateDescriptionPatch));
            Install(typeof(SkillArgumentPatch));
        }
        Install(typeof(SettingsUiPatch));
        WindowResizeReady = Install(typeof(WindowResizePatch));
        ZoomReady = Install(typeof(CgZoomController));
    }

    public static bool Uninstall()
    {
        // Always restore transient UI/zoom/image state before unpatching so even a partial
        // rollback never leaves dialogue hidden, zoom stuck, or reentrant callbacks bypassing
        // ImagePatch's final-clear interception.
        try { CleanScreenshotController.ForceRestore(); } catch (Exception ex) { Logger.Warn($"[GCCanvas] Screenshot restore: {ex.Message}"); }
        try { CgZoomController.Clear(); } catch (Exception ex) { Logger.Warn($"[GCCanvas] Zoom clear: {ex.Message}"); }
        try { ImagePatch.Clear(); } catch (Exception ex) { Logger.Warn($"[GCCanvas] Image clear: {ex.Message}"); }
        FrameRateSettings.Configure(false, false);
        BattleTimingPatch.Stop();
        ImageReady = false;
        ZoomReady = false;
        WindowResizeReady = false;
        try { WindowResizePatch.Clear(); } catch (Exception ex) { Logger.Warn($"[GCCanvas] Window resize clear: {ex.Message}"); }
        WindowResizeService.Shutdown();
        foreach (var owner in Installed.ToArray())
        {
            try { owner.UnpatchSelf(); Installed.Remove(owner); }
            catch (Exception ex) { Logger.Error($"[GCCanvas] Uninstall failed {owner.Id}: {ex}"); }
        }
        if (Installed.Count > 0) return false;
        foreach (Action cleanup in new Action[] {
            CleanScreenshotController.ForceRestore, CgZoomController.Clear, SettingsUiPatch.Cleanup, FrameRateSettings.RestoreNative,
            TextStylePatch.Clear, VisualPatch.ClearBackgrounds, CgMessageLayoutPatch.Clear,
            () => GlossaryPatch.Refresh(false), () => ChoicePatch.Refresh(false),
            TextConfigPatch.Clear, MessageRevealerPatch.Clear, UiPatch.Clear, TranslationPatch.RestoreAndClear,
            ImagePatch.Clear, DisplayForms.Clear, GlossaryPatch.Clear
        })
        {
            try { cleanup(); }
            catch (Exception ex) { Logger.Warn($"[GCCanvas] Cleanup {cleanup.Method.Name}: {ex.Message}"); }
        }
        return true;
    }
}
