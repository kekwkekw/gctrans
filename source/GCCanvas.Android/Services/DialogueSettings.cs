using System;
using GCCanvas.Patches;

namespace GCCanvas.Services;

public static class DialogueSettings
{
    public static DialogueEditSession Edit { get; private set; }
    private static ReadabilityMode SavedMode => Config.AutoReadability.Value ? ReadabilityMode.Auto
        : Config.ModifyText.Value ? ReadabilityMode.On : ReadabilityMode.Off;
    public static bool ReadabilityEnabled => IsReadabilityEnabled(false);
    public static bool IsReadabilityEnabled(bool cg)
    {
        var mode = Edit?.Readability ?? SavedMode;
        if (mode != ReadabilityMode.Auto) return mode == ReadabilityMode.On;
        float alpha = cg ? Edit?.Cg ?? DialogueEditSession.Normalize(Config.CgModeAlpha.Value)
                         : Edit?.Normal ?? DialogueEditSession.Normalize(Config.NormalAlpha.Value);
        return MathF.Round(alpha * 100f) <= 75f;
    }
    public static bool Committing { get; private set; }
    private static bool _lastAppliedTranslation;
    private static bool _hasAppliedTranslation;

    public static void Initialize()
    {
        TranslationState.Preview(null);
        _lastAppliedTranslation = TranslationState.IsEnabled;
        _hasAppliedTranslation = true;
    }

    public static void Shutdown()
    {
        Edit = null;
        TranslationState.Preview(null);
        _hasAppliedTranslation = false;
    }

    public static void Begin()
    {
        TranslationState.Preview(null);
        Edit = Snapshot();
        Apply();
    }

    private static DialogueEditSession Snapshot() => new(
        Config.NormalAlpha.Value,
        Config.CgModeAlpha.Value,
        SavedMode,
        Config.FrameRate.Value,
        Config.Translation.Value,
        false);

    public static void End() { TranslationState.Preview(null); Edit = null; Apply(); }

    public static void Reload()
    {
        TranslationState.Preview(null);
        Edit?.Reload(
            Config.NormalAlpha.Value,
            Config.CgModeAlpha.Value,
            SavedMode,
            Config.FrameRate.Value,
            Config.Translation.Value,
            false);
        SettingsUiPatch.Refresh();
        Apply();
    }

    public static void Tick()
    {
        SettingsUiPatch.CheckLifetime();
    }

    public static void Preview(bool cg, float value)
    {
        if (Edit == null) return;
        Edit.Set(cg, value);
        SettingsUiPatch.Refresh();
        Apply();
    }

    public static void CycleReadability()
    {
        // Ignore late UI callbacks after the options session has ended.
        if (Edit == null) return;
        Edit.CycleReadability();
        SettingsUiPatch.Refresh();
        Apply();
    }

    public static void ToggleTranslation()
    {
        if (Edit == null) return;
        PreviewTranslation(!Edit.TranslationEnabled);
    }

    public static void PreviewTranslation(bool enabled)
    {
        if (Edit == null) return;
        Edit.SetTranslationEnabled(enabled);
        TranslationState.Preview(enabled);
        SettingsUiPatch.Refresh();
        Apply();
    }

    public static void PreviewFrameRate(int value)
    {
        if (Edit == null) return;
        Edit.SetFrameRate(value);
        SettingsUiPatch.Refresh();
        FrameRateSettings.Apply();
    }

    public static void Apply()
    {
        FrameRateSettings.Apply();
        VisualPatch.ApplyBackgrounds(Edit?.Normal ?? Config.NormalAlpha.Value, Edit?.Cg ?? Config.CgModeAlpha.Value);
        TextStylePatch.ApplyTracked();

        ApplyLanguage();
    }

    public static void ApplyLanguage()
    {
        bool enabled = TranslationState.IsEnabled;
        if (!_hasAppliedTranslation || _lastAppliedTranslation != enabled)
        {
            _lastAppliedTranslation = enabled;
            _hasAppliedTranslation = true;
            TranslationState.ApplyNow();
        }
    }

    // Save only at the explicit UI boundary. Keep the existing config's other entries.
    public static bool Commit() => Commit(Edit);
    private static bool Commit(DialogueEditSession edit)
    {
        if (edit == null || !edit.IsDirty) return true;
        Committing = true;
        return DialogueSettingsCommitter.Commit(
            edit,
            readCurrent: () => new DialogueSettingsSnapshot(
                Config.NormalAlpha.Value,
                Config.CgModeAlpha.Value,
                Config.ModifyText.Value,
                Config.AutoReadability.Value,
                Config.FrameRate.Value,
                Config.Translation.Value),
            writeCurrent: snap =>
            {
                Config.NormalAlpha.Value = snap.Normal;
                Config.CgModeAlpha.Value = snap.Cg;
                Config.ModifyText.Value = snap.ModifyText;
                Config.AutoReadability.Value = snap.AutoReadability;
                Config.FrameRate.Value = snap.FrameRate;
                Config.Translation.Value = snap.Translation;
            },
            saveAtomic: Config.SaveAtomic,
            onSaved: changeDefault =>
            {
                TranslationState.Preview(null);
                if (changeDefault) NotificationService.Language(edit.TranslationEnabled);
                Plugin.Log.LogInfo($"[DialogueSettings] Saved normal={edit.Normal:0.####}, cg={edit.Cg:0.####}, readability={edit.Readability}, fps={edit.FrameRate}, translation={edit.TranslationEnabled}");
            },
            onError: ex =>
            {
                Plugin.Log.LogError("[DialogueSettings] Save failed: " + ex.Message);
                NotificationService.Error("GCCanvas", "설정 저장에 실패했습니다. 설정 파일을 확인한 뒤 다시 저장해 주세요.");
            },
            onFinally: () =>
            {
                Committing = false;
                Apply();
                SettingsUiPatch.Refresh();
            });
    }
}
