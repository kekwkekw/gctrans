using System;
using System.Collections.Generic;
using GCCanvas.Services;
using PatchOwner = HarmonyLib.Harmony;

namespace GCCanvas.Patches;

public static class PatchManager
{
    private static readonly List<PatchOwner> Installed = new();
    private static bool _coreReady;
    internal static bool ImageReady { get; private set; }
    internal static bool SignatureReady { get; private set; }

    private static bool Install(Type module)
    {
        var owner = new PatchOwner(MyPluginInfo.PLUGIN_GUID + "." + module.Name);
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

    public static bool Initialize()
    {
        if (Installed.Count != 0) return _coreReady;
        SignatureReady = Install(typeof(SignaturePatch));
        bool story = Install(typeof(TranslationPatch));
        bool ui = Install(typeof(UiPatch));
        if (!SignatureReady) Plugin.NotifySignatureFailure();
        if (!story || !ui) Plugin.NotifyLoadFailure();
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
        BattleTimingPatch.Configure(AndroidCore.UserDataRoot);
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
        return _coreReady = SignatureReady && story && ui;
    }

    public static bool Uninstall()
    {
        _coreReady = false;
        SignatureReady = false;
        FrameRateSettings.Configure(false, false);
        BattleTimingPatch.Stop();
        ImageReady = false;
        // Release images while final-clear interception is still installed.
        try { ImagePatch.Clear(); } catch (Exception ex) { Logger.Warn($"[GCCanvas] Image clear: {ex.Message}"); }
        foreach (var owner in Installed.ToArray())
        {
            try { owner.UnpatchSelf(); Installed.Remove(owner); }
            catch (Exception ex) { Logger.Error($"[GCCanvas] Uninstall failed {owner.Id}: {ex}"); }
        }
        foreach (Action cleanup in new Action[] {
            SettingsUiPatch.Cleanup, FrameRateSettings.RestoreNative,
            TextStylePatch.Clear, VisualPatch.ClearBackgrounds, CgMessageLayoutPatch.Clear,
            () => GlossaryPatch.Refresh(false), () => ChoicePatch.Refresh(false),
            TextConfigPatch.Clear, MessageRevealerPatch.Clear, UiPatch.Clear, TranslationPatch.RestoreAndClear,
            ImagePatch.Clear, DisplayForms.Clear, GlossaryPatch.Clear
        })
        {
            try { cleanup(); }
            catch (Exception ex) { Logger.Warn($"[GCCanvas] Cleanup {cleanup.Method.Name}: {ex.Message}"); }
        }
        return Installed.Count == 0;
    }
}
