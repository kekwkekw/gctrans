using System;
using System.Collections.Generic;
using GCCanvas.Services;
using HarmonyLib;

namespace GCCanvas.Patches;

public static class PatchManager
{
    private static readonly List<Harmony> Installed = new();
    internal static bool ZoomReady { get; private set; }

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
        if (!story || !ui) Plugin.NotifyLoadFailure();
        Install(typeof(EnhancePatch));
        Install(typeof(VisualPatch));
        Install(typeof(CgMessageLayoutPatch));
        Install(typeof(TextStylePatch));
        Install(typeof(ImagePatch));
        Install(typeof(FrameBudgetPatch));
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
        ZoomReady = Install(typeof(CgZoomController));
    }

    public static bool Uninstall()
    {
        ZoomReady = false;
        foreach (var owner in Installed.ToArray())
        {
            try { owner.UnpatchSelf(); Installed.Remove(owner); }
            catch (Exception ex) { Logger.Error($"[GCCanvas] Uninstall failed {owner.Id}: {ex}"); }
        }
        if (Installed.Count > 0) return false;
        foreach (Action cleanup in new Action[] {
            CgZoomController.Reset, SettingsUiPatch.Cleanup, FrameRateSettings.RestoreNative,
            TextStylePatch.Clear, VisualPatch.ClearBackgrounds, CgMessageLayoutPatch.Clear,
            () => GlossaryPatch.Refresh(false), () => ChoicePatch.Refresh(false),
            TextConfigPatch.Clear, MessageRevealerPatch.Clear, UiPatch.Clear, TranslationPatch.Clear, DisplayForms.Clear, GlossaryPatch.Clear
        })
        {
            try { cleanup(); }
            catch (Exception ex) { Logger.Warn($"[GCCanvas] Cleanup {cleanup.Method.Name}: {ex.Message}"); }
        }
        return true;
    }
}
