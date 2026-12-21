using System;
using System.Collections.Concurrent;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GCCanvas;

// Only Tick touches the presentation queue on Unity's thread. No input handlers.
internal static class NotificationService
{
    private static readonly ConcurrentQueue<(string text, bool error)> Pending = new();
    private static GameObject _root, _card;
    private static Image _background;
    private static TextMeshProUGUI _label;
    private static float _until;
    private static bool _failed;
    private static bool? _language;
    private static bool _showingLanguage;
    private static LanguageToastMotion _motion = new();
    private static Sprite _frame;
    private static float _nextSkinLookup;

    // Resolve the game's shared dialog art lazily. Never clone the
    // dialog's controls or take ownership of assets from the active scene.
    private static void BindLanguageSkin()
    {
        if (_frame == null && Time.unscaledTime >= _nextSkinLookup)
        {
            _nextSkinLookup = Time.unscaledTime + 10f;
            try
            {
                foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>())
                {
                    if (sprite == null) continue;
                    switch (sprite.name)
                    {
                        case "WindowNormalL": _frame = sprite; break;
                    }
                    if (_frame != null) break;
                }
            }
            catch (Exception ex) { Logger.Warn("[LanguageSkin] " + ex.GetType().Name); }
        }
        // Use the sprites' nine-slice borders at the scale of a compact panel.
        _background.sprite = _frame;
        _background.type = Image.Type.Sliced;
        _background.pixelsPerUnitMultiplier = 3.2f;
        _background.color = _frame != null ? Color.white : new Color(.91f, .9f, .87f);
    }

    internal static void Language(bool korean) => _language = korean;

    public static void Info(string title, string message) => Post(title, message, false);
    public static bool Error(string title, string message)
    {
        Logger.Error(title + " / " + message);
        Post(title, message, true);
        return true;
    }

    private static void Post(string title, string message, bool error)
    {
        while (Pending.Count >= 5 && Pending.TryDequeue(out _)) { }
        Pending.Enqueue((title + "\n" + message, error));
    }

    private static RectTransform Child(string name, Transform parent)
    {
        var rect = new GameObject(name).AddComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Create()
    {
        _root = new GameObject("GCCanvasToast");
        Object.DontDestroyOnLoad(_root);
        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        var scale = _root.AddComponent<CanvasScaler>();
        scale.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scale.referenceResolution = new Vector2(1280, 720);
        scale.matchWidthOrHeight = 0.5f;
        var box = Child("GCCanvasToastCard", canvas.transform);
        box.anchorMin = box.anchorMax = box.pivot = new Vector2(1, 0);
        box.anchoredPosition = new Vector2(-20, 22);
        box.sizeDelta = new Vector2(456, 96);
        _card = box.gameObject;
        _background = _card.AddComponent<Image>();
        _background.raycastTarget = false;
        var content = Child("GCCanvasToastLabel", box);
        content.anchorMin = Vector2.zero;
        content.anchorMax = Vector2.one;
        content.offsetMin = new Vector2(20, 10);
        content.offsetMax = new Vector2(-20, -10);
        _label = content.gameObject.AddComponent<TextMeshProUGUI>();
        TMP_FontAsset font = Services.FontService.Asset ?? TMP_Settings.defaultFontAsset;
        if (font != null) _label.font = font;
        _label.raycastTarget = _label.richText = false;
        _label.alignment = TextAlignmentOptions.MidlineLeft;
        _label.enableAutoSizing = true;
        _label.fontSizeMin = 14;
        _label.fontSizeMax = 20;
        _label.color = Color.white;
    }

    private static void Layout(bool compact)
    {
        var box = _background.rectTransform;
        box.anchorMin = box.anchorMax = box.pivot = compact ? new Vector2(.5f, 1) : new Vector2(1, 0);
        box.anchoredPosition = compact ? new Vector2(0, _motion.Y) : new Vector2(-20, 22);
        box.sizeDelta = compact ? new Vector2(292, 66) : new Vector2(456, 96);
        _label.rectTransform.offsetMin = compact ? new Vector2(27, 3) : new Vector2(20, 10);
        _label.rectTransform.offsetMax = compact ? new Vector2(-27, -5) : new Vector2(-20, -10);
        _label.alignment = compact ? TextAlignmentOptions.Midline : TextAlignmentOptions.MidlineLeft;
        _label.color = compact ? new Color(.25f, .21f, .19f) : Color.white;
        if (compact) BindLanguageSkin();
        else
        {
            _background.sprite = null;
            _background.type = Image.Type.Simple;
        }
        _showingLanguage = compact;
    }

    internal static void Tick()
    {
        if (_failed || (!Services.FontService.Ready && !Services.FontService.Failed)) return;
        try
        {
            // Coalesce rapid toggles without interrupting a pending error.
            float now = Time.unscaledTime;
            if (_language.HasValue && (_showingLanguage || now >= _until))
            {
                if (_root == null) Create();
                bool starting = !_showingLanguage;
                if (starting) Layout(true);
                _label.text = _language.Value ? "한국어 번역 ON" : "한국어 번역 OFF";
                _language = null;
                _motion.Show(now);
                if (!_card.activeSelf) _card.SetActive(true);
                if (starting) return;
            }
            if (_showingLanguage)
            {
                _showingLanguage = _motion.Tick(now, Time.unscaledDeltaTime);
                _background.rectTransform.anchoredPosition = new Vector2(0, _motion.Y);
                if (_showingLanguage)
                {
                    if (!_card.activeSelf) _card.SetActive(true);
                    return;
                }
                _card.SetActive(false);
            }
            if (now < _until)
            {
                if (_card != null && !_card.activeSelf) _card.SetActive(true);
                return;
            }
            if (!Pending.TryDequeue(out var item))
            {
                if (_card != null && _card.activeSelf) _card.SetActive(false);
                return;
            }
            if (_root == null) Create();
            Layout(false);
            _background.color = item.error ? new Color(.35f,.07f,.1f,.95f) : new Color(.06f,.07f,.12f,.94f);
            _label.text = item.text;
            _card.SetActive(true);
            _until = Time.unscaledTime + (item.error ? 4f : 1.8f);
        }
        catch (Exception ex)
        {
            _failed = true;
            if (_root != null) Object.Destroy(_root);
            Logger.Warn("[Notifications] " + ex.GetType().Name);
        }
    }

    internal static void Clear()
    {
        if (_root != null) Object.Destroy(_root);
        _root = _card = null;
        _label = null;
        _nextSkinLookup = 0;
        _language = null;
        _showingLanguage = false;
        _motion = new();
        _failed = false;
        _frame = null;
        _background = null;
        _until = 0;
        Pending.Clear();
    }
}
