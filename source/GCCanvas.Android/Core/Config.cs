using System;
using System.Collections.Generic;
using System.IO;
using GCCanvas.Services;
using MelonLoader;
using Tomlet.Models;
using UnityEngine;

namespace GCCanvas;

public static class Config
{
    private static string _path;
    private static MelonPreferences_Category _category;

    public static MelonPreferences_Entry<int> FrameRate { get; private set; }
    public static MelonPreferences_Entry<bool> Translation { get; private set; }
    public static MelonPreferences_Entry<bool> ToggleHotkeyEnabled { get; private set; }
    public static MelonPreferences_Entry<bool> CgZoomEnabled { get; private set; }
    public static MelonPreferences_Entry<bool> ScreenshotHotkeyEnabled { get; private set; }
    public static MelonPreferences_Entry<string> UpdateMode { get; private set; }
    public static MelonPreferences_Entry<string> TranslationLanguage { get; private set; }
    public static MelonPreferences_Entry<bool> AsyncMode { get; private set; }
    public static MelonPreferences_Entry<bool> LogUntranslated { get; private set; }
    public static MelonPreferences_Entry<string[]> MasterDataTables { get; private set; }
    public static MelonPreferences_Entry<string> FontBundlePath { get; private set; }
    public static MelonPreferences_Entry<float> NormalAlpha { get; private set; }
    public static MelonPreferences_Entry<float> CgModeAlpha { get; private set; }
    public static MelonPreferences_Entry<bool> ModifyText { get; private set; }
    public static MelonPreferences_Entry<bool> AutoReadability { get; private set; }
    public static MelonPreferences_Entry<string> NameTextColorHex { get; private set; }
    public static MelonPreferences_Entry<string> MessageTextColorHex { get; private set; }
    public static MelonPreferences_Entry<float> FaceDilate { get; private set; }
    public static MelonPreferences_Entry<string> OutlineColorHex { get; private set; }
    public static MelonPreferences_Entry<float> OutlineWidth { get; private set; }
    public static MelonPreferences_Entry<float> OutlineSoftness { get; private set; }
    public static MelonPreferences_Entry<float> CharacterSpacing { get; private set; }
    public static MelonPreferences_Entry<string> CustomTranslationPath { get; private set; }
    public static string TranslationCDN => UpdateMode.Value;
    public static Color NameTextColor { get; private set; }
    public static Color MessageTextColor { get; private set; }
    public static Color OutlineColor { get; private set; }

    internal static float SanitizeFloat(float value, float fallback, float min, float max) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static Color ParseColor(string hex, Color fallback) =>
        !string.IsNullOrWhiteSpace(hex) && ColorUtility.TryParseHtmlString("#" + hex.Trim().TrimStart('#'), out var color)
            ? color
            : fallback;

    internal static void Initialize(string userDataRoot)
    {
        _path = Path.Combine(userDataRoot, "settings.cfg");
        bool exists = File.Exists(_path);
        bool parsedOk = SettingsFile.TryRead(_path, out TomlDocument document, out string parseError);
        if (!parsedOk)
        {
            Logger.Warn($"[Config] Malformed settings.cfg preserved on disk; booting with defaults ({parseError})");
        }

        // LemonLoader also saves registered categories on exit. Keep this category
        // private so our atomic commit is the sole writer of settings.cfg.
        const string id = MyPluginInfo.PLUGIN_GUID + ".Android";
        if (MelonPreferences.GetCategory(id) != null)
            throw new InvalidOperationException("Duplicate GCCanvas preferences");
        _category = MelonPreferences.CreateCategory(id, MyPluginInfo.PLUGIN_NAME, is_hidden: true);
        MelonPreferences.Categories.Remove(_category);

        MelonPreferences_Entry<T> Bind<T>(string name, T initial)
        {
            var entry = _category.CreateEntry(name, initial);
            entry.Value = initial;
            TomlValue value = SettingsFile.ReadEntry(document, name);
            if (value != null) entry.Load(value);
            return entry;
        }

        FrameRate = Bind(nameof(FrameRate), 60);
        Translation = Bind(nameof(Translation), true);
        UpdateMode = Bind(nameof(TranslationCDN), "stable");
        TranslationLanguage = Bind(nameof(TranslationLanguage), "ko");
        AsyncMode = Bind(nameof(AsyncMode), false);
        LogUntranslated = Bind(nameof(LogUntranslated), false);
        TranslationDiagnostics.Enabled = LogUntranslated.Value;
        MasterDataTables = Bind(nameof(MasterDataTables), new[] { "*" });
        NormalAlpha = Bind(nameof(NormalAlpha), 0f);
        NormalAlpha.Value = SanitizeFloat(NormalAlpha.Value, 0f, 0f, 1f);
        CgModeAlpha = Bind(nameof(CgModeAlpha), 0f);
        CgModeAlpha.Value = SanitizeFloat(CgModeAlpha.Value, 0f, 0f, 1f);
        ModifyText = Bind(nameof(ModifyText), true);
        AutoReadability = Bind(nameof(AutoReadability), ModifyText.Value);
        NameTextColorHex = Bind(nameof(NameTextColorHex), "FFFFFFFF");
        MessageTextColorHex = Bind(nameof(MessageTextColorHex), "FFFFFFFF");
        FaceDilate = Bind(nameof(FaceDilate), 0.3f);
        FaceDilate.Value = SanitizeFloat(FaceDilate.Value, 0.3f, -1f, 1f);
        OutlineColorHex = Bind(nameof(OutlineColorHex), "3A3A3AFF");
        OutlineWidth = Bind(nameof(OutlineWidth), 0.3f);
        OutlineWidth.Value = SanitizeFloat(OutlineWidth.Value, 0.3f, 0f, 1f);
        OutlineSoftness = Bind(nameof(OutlineSoftness), 0.01f);
        OutlineSoftness.Value = SanitizeFloat(OutlineSoftness.Value, 0.01f, 0f, 1f);
        CharacterSpacing = Bind(nameof(CharacterSpacing), 0f);
        CharacterSpacing.Value = SanitizeFloat(CharacterSpacing.Value, 0f, -50f, 50f);
        NameTextColor = ParseColor(NameTextColorHex.Value, Color.white);
        MessageTextColor = ParseColor(MessageTextColorHex.Value, Color.white);
        OutlineColor = ParseColor(OutlineColorHex.Value, new Color(.235f, .235f, .235f));

        // PC compatibility only. Android always uses the verified seed and font.
        CustomTranslationPath = new() { Value = "" };
        FontBundlePath = new() { Value = "" };
        ToggleHotkeyEnabled = new();
        CgZoomEnabled = new();
        ScreenshotHotkeyEnabled = new();

        // Only seed an initial file when absent; never auto-overwrite a malformed existing file.
        if (!exists && parsedOk) SaveAtomic();
    }

    internal static void SaveAtomic()
    {
        var items = new List<(string Key, TomlValue Value)>(_category.Entries.Count);
        foreach (var entry in _category.Entries)
            items.Add((entry.Identifier, entry.Save()));

        string backup = SettingsFile.CommitEntries(_path, items, out string parseError);
        if (backup != null)
            Logger.Warn($"[Config] Backed up malformed settings.cfg to {Path.GetFileName(backup)} before saving ({parseError})");
    }
}
