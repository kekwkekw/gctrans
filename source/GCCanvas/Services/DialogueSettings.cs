using System;
using BepInEx.Configuration;
using GCCanvas.Patches;

namespace GCCanvas.Services;

public static class DialogueSettings
{
    public static DialogueEditSession Edit { get; private set; }
    private static ReadabilityMode SavedMode => Config.AutoReadability.Value ? ReadabilityMode.Auto
        : Config.ModifyText.Value ? ReadabilityMode.On : ReadabilityMode.Off;
    public static bool ReadabilityEnabled => IsReadabilityEnabled(false);
    public static bool ShowFpsInTitleEnabled => Edit?.ShowFpsInTitle ?? Config.ShowFpsInTitle?.Value ?? true;
    public static WindowResizeMode CurrentWindowResizeMode => Edit?.WindowResizeMode ?? Config.WindowResizeMode?.Value ?? WindowResizeMode.AspectRatio;
    public static bool IsReadabilityEnabled(bool cg)
    {
        var mode = Edit?.Readability ?? SavedMode;
        if (mode != ReadabilityMode.Auto) return mode == ReadabilityMode.On;
        float alpha = cg ? Edit?.Cg ?? DialogueEditSession.Normalize(Config.CgModeAlpha.Value)
                         : Edit?.Normal ?? DialogueEditSession.Normalize(Config.NormalAlpha.Value);
        return MathF.Round(alpha * 100f) <= 75f;
    }
    public static bool Committing { get; private set; }
    private static volatile bool refreshPending;
    private static bool _lastAppliedTranslation;
    private static bool _hasAppliedTranslation;

    public static void Initialize()
    {
        TranslationState.ClearSessionOverride();
        Watch(true);
        _lastAppliedTranslation = TranslationState.IsEnabled;
        _hasAppliedTranslation = true;
    }

    private static void Watch(bool subscribe)
    {
        if (subscribe)
        {
            Config.NormalAlpha.SettingChanged += OnChanged;
            Config.CgModeAlpha.SettingChanged += OnChanged;
            Config.ModifyText.SettingChanged += OnChanged;
            Config.AutoReadability.SettingChanged += OnChanged;
            Config.FrameRate.SettingChanged += OnChanged;
            Config.ShowFpsInTitle.SettingChanged += OnChanged;
            Config.WindowResizeMode.SettingChanged += OnChanged;
            Config.Translation.SettingChanged += OnChanged;
            Config.ToggleHotkeyEnabled.SettingChanged += OnChanged;
            Plugin.ConfigFile.ConfigReloaded += OnChanged;
        }
        else
        {
            Config.NormalAlpha.SettingChanged -= OnChanged;
            Config.CgModeAlpha.SettingChanged -= OnChanged;
            Config.ModifyText.SettingChanged -= OnChanged;
            Config.AutoReadability.SettingChanged -= OnChanged;
            Config.FrameRate.SettingChanged -= OnChanged;
            Config.ShowFpsInTitle.SettingChanged -= OnChanged;
            Config.WindowResizeMode.SettingChanged -= OnChanged;
            Config.Translation.SettingChanged -= OnChanged;
            Config.ToggleHotkeyEnabled.SettingChanged -= OnChanged;
            Plugin.ConfigFile.ConfigReloaded -= OnChanged;
        }
    }

    private static void OnChanged(object sender, EventArgs args) => refreshPending = true;
    public static void Shutdown()
    {
        Watch(false);
        Edit = null;
        TranslationState.ClearSessionOverride();
        _hasAppliedTranslation = false;
        refreshPending = false;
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
        Config.ToggleHotkeyEnabled.Value,
        Config.ShowFpsInTitle.Value,
        Config.WindowResizeMode.Value);

    public static void End() { TranslationState.Preview(null); Edit = null; Apply(); }

    public static void Reload()
    {
        refreshPending = false;
        TranslationState.Preview(null);
        Edit?.Reload(
            Config.NormalAlpha.Value,
            Config.CgModeAlpha.Value,
            SavedMode,
            Config.FrameRate.Value,
            Config.Translation.Value,
            Config.ToggleHotkeyEnabled.Value,
            Config.ShowFpsInTitle.Value,
            Config.WindowResizeMode.Value);
        SettingsUiPatch.Refresh();
        Apply();
    }

    public static void Tick()
    {
        SettingsUiPatch.CheckLifetime();
        if (refreshPending && !Committing) Reload();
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

    public static void ToggleHotkey()
    {
        if (Edit == null) return;
        Edit.SetToggleHotkeyEnabled(!Edit.ToggleHotkeyEnabled);
        SettingsUiPatch.Refresh();
    }

    public static void ToggleShowFpsInTitle()
    {
        if (Edit == null) return;
        Edit.SetShowFpsInTitle(!Edit.ShowFpsInTitle);
        SettingsUiPatch.Refresh();
        WindowTitleService.Refresh();
    }

    public static void PreviewWindowResizeMode(WindowResizeMode mode)
    {
        if (Edit == null) return;
        Edit.SetWindowResizeMode(mode);
        SettingsUiPatch.Refresh();
        WindowResizeService.Refresh();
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
        WindowTitleService.Refresh();
        WindowResizeService.Refresh();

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

    // ConfigFileSnapshot copies primitive entries. Project the enum as its serialized
    // name for that single atomic write, keeping the live binding strongly typed.
    private sealed class SnapshotEntries : ConfigFile
    {
        public SnapshotEntries(ConfigFile source) : base(source.ConfigFilePath, false)
        {
            SaveOnConfigSet = false;
            GenerateSettingDescriptions = source.GenerateSettingDescriptions;
            foreach (var entry in source.Values)
            {
                if (entry is ConfigEntry<WindowResizeMode> mode)
                    Bind(mode.Definition, mode.DefaultValue.ToString(), mode.Description).Value = mode.GetSerializedValue();
                else
                    Entries.Add(entry.Definition, entry);
            }
        }
    }

    // Save only at the explicit UI boundary. Keep the existing config's other entries.
    public static bool Commit() => Commit(Edit);
    private static bool Commit(DialogueEditSession edit)
    {
        if (edit == null || !edit.IsDirty) return true;
        var file = Plugin.ConfigFile;
        float oldNormal = Config.NormalAlpha.Value, oldCg = Config.CgModeAlpha.Value;
        bool oldReadability = Config.ModifyText.Value;
        bool oldAuto = Config.AutoReadability.Value;
        int oldFrameRate = Config.FrameRate.Value;
        bool oldShowFpsInTitle = Config.ShowFpsInTitle.Value;
        var oldWindowResizeMode = Config.WindowResizeMode.Value;
        bool changeDefault = edit.TranslationEnabled != edit.SavedTranslationEnabled;
        bool oldTranslation = Config.Translation.Value;
        bool oldToggleHotkey = Config.ToggleHotkeyEnabled.Value;
        bool autoSave = file.SaveOnConfigSet;
        try
        {
            Committing = true;
            file.SaveOnConfigSet = false;
            Config.NormalAlpha.Value = edit.Normal;
            Config.CgModeAlpha.Value = edit.Cg;
            Config.AutoReadability.Value = edit.Readability == ReadabilityMode.Auto;
            Config.ModifyText.Value = edit.Readability != ReadabilityMode.Off;
            Config.FrameRate.Value = edit.FrameRate;
            Config.ShowFpsInTitle.Value = edit.ShowFpsInTitle;
            Config.WindowResizeMode.Value = edit.WindowResizeMode;
            if (changeDefault) Config.Translation.Value = edit.TranslationEnabled;
            Config.ToggleHotkeyEnabled.Value = edit.ToggleHotkeyEnabled;
            ConfigFileSnapshot.SaveAtomic(new SnapshotEntries(file));
            edit.Accept();
            if (changeDefault) TranslationState.ClearSessionOverride();
            else TranslationState.Preview(null);
            Plugin.Log.LogInfo($"[DialogueSettings] Saved normal={edit.Normal:0.####}, cg={edit.Cg:0.####}, readability={edit.Readability}, fps={edit.FrameRate}, titleFps={edit.ShowFpsInTitle}, translation={edit.TranslationEnabled}, hotkey={edit.ToggleHotkeyEnabled}");
            return true;
        }
        catch (Exception ex)
        {
            Config.NormalAlpha.Value = oldNormal;
            Config.CgModeAlpha.Value = oldCg;
            Config.ModifyText.Value = oldReadability;
            Config.AutoReadability.Value = oldAuto;
            Config.FrameRate.Value = oldFrameRate;
            Config.ShowFpsInTitle.Value = oldShowFpsInTitle;
            Config.WindowResizeMode.Value = oldWindowResizeMode;
            Config.Translation.Value = oldTranslation;
            Config.ToggleHotkeyEnabled.Value = oldToggleHotkey;
            Plugin.Log.LogError("[DialogueSettings] Save failed: " + ex.Message);
            NotificationService.Error("GCCanvas", "설정 저장에 실패했습니다. 설정 파일을 확인한 뒤 다시 저장해 주세요.");
            return false;
        }
        finally
        {
            file.SaveOnConfigSet = autoSave;
            Committing = false;
            refreshPending = false;
            Apply();
            SettingsUiPatch.Refresh();
        }
    }
}
