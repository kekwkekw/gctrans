using System;
using System.Collections.Concurrent;
using TMPro;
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
    private static bool _hidden, _failed;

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
        _label.font = Services.FontService.Asset;
        _label.raycastTarget = _label.richText = false;
        _label.alignment = TextAlignmentOptions.MidlineLeft;
        _label.enableAutoSizing = true;
        _label.fontSizeMin = 14;
        _label.fontSizeMax = 20;
        _label.color = Color.white;
    }

    internal static void Hide(bool value)
    {
        _hidden = value;
        if (_card != null && value) _card.SetActive(false);
    }

    internal static void Tick()
    {
        if (_hidden || _failed || !Services.FontService.Ready) return;
        try
        {
            if (Time.unscaledTime < _until)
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
        _background = null;
        _failed = _hidden = false;
        _until = 0;
        Pending.Clear();
    }
}
