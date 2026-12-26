using System;

namespace GCCanvas.Services;

public enum ReadabilityMode { Auto, On, Off }
public enum WindowResizeMode { Off, AspectRatio, Free }

// Pure value state: preview never mutates the persisted configuration.
public sealed class DialogueEditSession
{
    public static readonly int[] SupportedFrameRates = { 30, 60, 120, 240 };

    public float Normal { get; private set; }
    public float Cg { get; private set; }
    public float SavedNormal { get; private set; }
    public float SavedCg { get; private set; }
    public ReadabilityMode Readability { get; private set; }
    public ReadabilityMode SavedReadability { get; private set; }
    public int FrameRate { get; private set; }
    public int SavedFrameRate { get; private set; }
    public bool ShowFpsInTitle { get; private set; }
    public bool SavedShowFpsInTitle { get; private set; }
    public WindowResizeMode WindowResizeMode { get; private set; }
    public WindowResizeMode SavedWindowResizeMode { get; private set; }
    public bool TranslationEnabled { get; private set; }
    public bool SavedTranslationEnabled { get; private set; }
    public bool ToggleHotkeyEnabled { get; private set; }
    public bool SavedToggleHotkeyEnabled { get; private set; }

    public bool IsDirty =>
        Normal != SavedNormal
        || Cg != SavedCg
        || Readability != SavedReadability
        || FrameRate != SavedFrameRate
        || ShowFpsInTitle != SavedShowFpsInTitle
        || WindowResizeMode != SavedWindowResizeMode
        || TranslationEnabled != SavedTranslationEnabled
        || ToggleHotkeyEnabled != SavedToggleHotkeyEnabled;

    public DialogueEditSession(
        float normal,
        float cg,
        ReadabilityMode readability,
        int frameRate = 60,
        bool translationEnabled = true,
        bool toggleHotkeyEnabled = true,
        bool showFpsInTitle = false,
        WindowResizeMode windowResizeMode = WindowResizeMode.Off)
        => Reload(normal, cg, readability, frameRate, translationEnabled, toggleHotkeyEnabled, showFpsInTitle, windowResizeMode);

    public static float Normalize(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    public static bool IsSupportedFrameRate(int value) => Array.IndexOf(SupportedFrameRates, value) >= 0;

    public void Set(bool cg, float value)
    {
        if (cg) Cg = Normalize(value); else Normal = Normalize(value);
    }

    public void CycleReadability() => Readability = Readability switch
    {
        ReadabilityMode.Auto => ReadabilityMode.On,
        ReadabilityMode.On => ReadabilityMode.Off,
        _ => ReadabilityMode.Auto
    };
    public void SetShowFpsInTitle(bool enabled) => ShowFpsInTitle = enabled;
    public void SetTranslationEnabled(bool enabled) => TranslationEnabled = enabled;
    public void SetToggleHotkeyEnabled(bool enabled) => ToggleHotkeyEnabled = enabled;

    public void SetFrameRate(int value)
    {
        if (!IsSupportedFrameRate(value))
            throw new ArgumentOutOfRangeException(nameof(value), "UI offers 30, 60, 120, or 240 FPS.");
        FrameRate = value;
    }

    public void SetWindowResizeMode(WindowResizeMode mode)
    {
        if (!Enum.IsDefined(typeof(WindowResizeMode), mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        WindowResizeMode = mode;
    }

    public void Reload(
        float normal,
        float cg,
        ReadabilityMode readability,
        int frameRate = 60,
        bool translationEnabled = true,
        bool toggleHotkeyEnabled = true,
        bool showFpsInTitle = false,
        WindowResizeMode windowResizeMode = WindowResizeMode.Off)
    {
        SetWindowResizeMode(windowResizeMode);
        SavedWindowResizeMode = WindowResizeMode;
        Normal = SavedNormal = Normalize(normal);
        Cg = SavedCg = Normalize(cg);
        Readability = SavedReadability = readability;
        // Preserve advanced cfg values until the user explicitly selects a UI choice.
        FrameRate = SavedFrameRate = frameRate;
        ShowFpsInTitle = SavedShowFpsInTitle = showFpsInTitle;
        TranslationEnabled = SavedTranslationEnabled = translationEnabled;
        ToggleHotkeyEnabled = SavedToggleHotkeyEnabled = toggleHotkeyEnabled;
    }

    public void Accept()
    {
        SavedNormal = Normal;
        SavedCg = Cg;
        SavedReadability = Readability;
        SavedFrameRate = FrameRate;
        SavedShowFpsInTitle = ShowFpsInTitle;
        SavedWindowResizeMode = WindowResizeMode;
        SavedTranslationEnabled = TranslationEnabled;
        SavedToggleHotkeyEnabled = ToggleHotkeyEnabled;
    }

    public void Discard()
    {
        Normal = SavedNormal;
        Cg = SavedCg;
        Readability = SavedReadability;
        FrameRate = SavedFrameRate;
        ShowFpsInTitle = SavedShowFpsInTitle;
        WindowResizeMode = SavedWindowResizeMode;
        TranslationEnabled = SavedTranslationEnabled;
        ToggleHotkeyEnabled = SavedToggleHotkeyEnabled;
    }
}
