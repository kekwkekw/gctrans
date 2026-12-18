using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GCCanvas.Services;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GCCanvas.Patches;

// Only component references are replaced. Workers never call Unity APIs.
[HarmonyPatch]
public static class ImagePatch
{
    private sealed class Decoded
    {
        public Texture2D Texture;
        public string Hash;
        public long Bytes, Used;
        public int Pins;
    }
    private sealed class SpriteView
    {
        public Sprite Sprite, Original;
        public Decoded Payload;
        public int Pins, InstanceId;
    }
    private sealed class Binding
    {
        public Graphic Component;
        public Sprite SourceBase, SourceOverride;
        public Texture SourceTexture;
        public SpriteView BaseView, OverrideView;
        public Decoded TextureView;
        public string BaseKey, OverrideKey, TextureKey;
    }
    private const long TextureBudget = 64L * 1024 * 1024;
    private static readonly Dictionary<string, Decoded> Textures = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, Decoded> OwnTextures = new();
    private static readonly Dictionary<string, SpriteView> Sprites = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, SpriteView> OwnSprites = new();
    private static readonly Dictionary<int, Binding> Bindings = new();
    private static readonly HashSet<string> DecodeFailures = new(StringComparer.Ordinal);
    private static readonly Queue<string> Warm = new();
    private static ImagePayloadStore _store;
    private static long _textureBytes, _clock;
    private static int _frame = -1, _decodes;
    private static bool _wasEnabled;
    [ThreadStatic] private static bool _applying;

    public static void Initialize(string translationRoot, string language, ImagePayloadStore prepared = null)
    {
        Clear();
        _store = prepared;
        if (_store == null) return;
        foreach (string key in _store.Catalog.Prefetch ?? new List<string>()) Warm.Enqueue(key);
        _wasEnabled = false;
        _store.SetEnabled(Enabled);
        Plugin.Log.LogInfo("[ImagePatch] Index ready: " + _store.Entries.Count + " exact targets; pixels load on demand");
    }
    private static bool Enabled => _store != null && TranslationState.IsEnabled;
    private static string Key(Sprite s) => "sprite:" + s.name + ":" + (int)s.rect.width + "x" + (int)s.rect.height;
    private static string Key(Texture t) => "texture:" + t.name + ":" + t.width + "x" + t.height;
    private static Sprite Source(Sprite s) => s != null && OwnSprites.TryGetValue(s.GetInstanceID(), out var v) ? v.Original : s;
    private static bool IsDirectTexture(Texture t) => t != null && t.TryCast<RenderTexture>() == null;
    private static bool Mapped(Sprite s) => s != null && _store.Entries.ContainsKey(Key(s));
    private static bool Mapped(Texture t) => IsDirectTexture(t) && _store.Entries.ContainsKey(Key(t));
    private static void StartFrame()
    {
        int frame = Time.frameCount;
        if (_frame != frame) { _frame = frame; _decodes = 0; }
    }
    private static Decoded Load(string key)
    {
        if (!_store.Entries.TryGetValue(key, out var e)) return null;
        if (DecodeFailures.Contains(e.Sha256)) return null;
        if (Textures.TryGetValue(e.Sha256, out var cached))
        {
            if (cached.Texture != null) { cached.Used = ++_clock; return cached; }
            Drop(cached);
        }
        if (!_store.TryGet(key, out var bytes)) { _store.Request(key); return null; }
        StartFrame();
        if (_decodes >= 1) return null;
        long cost = (long)e.Width * e.Height * 4;
        while (_textureBytes + cost > TextureBudget)
        {
            var old = Textures.Values.Where(x => x.Pins == 0).OrderBy(x => x.Used).FirstOrDefault();
            if (old == null) return null;
            Drop(old);
        }
        _decodes++;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!ImageConversion.LoadImage(texture, bytes, true))
        { Object.Destroy(texture); DecodeFailures.Add(e.Sha256); Plugin.Log.LogWarning("Image PNG decode failed: " + key); return null; }
        texture.name = "GCCanvas:" + e.Sha256;
        texture.filterMode = FilterMode.Bilinear; texture.wrapMode = TextureWrapMode.Clamp;
        // Protect live replacement textures from Resources.UnloadUnusedAssets(); Drop()/Clear() destroy explicitly.
        texture.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Object.DontDestroyOnLoad(texture);
        var result = new Decoded { Texture = texture, Hash = e.Sha256, Bytes = cost, Used = ++_clock };
        Textures.Add(e.Sha256, result); OwnTextures[texture.GetInstanceID()] = result; _textureBytes += cost;
        Plugin.Log.LogInfo("[ImagePatch] Decoded " + key);
        return result;
    }
    private static SpriteView Translate(Sprite original)
    {
        if (!Mapped(original)) return null;
        string key = Key(original), id = original.GetInstanceID() + ":" + key;
        if (Sprites.TryGetValue(id, out var cached))
        {
            if (cached.Sprite != null && cached.Payload.Texture != null) { cached.Payload.Used = ++_clock; return cached; }
            if (cached.Pins != 0 && cached.Payload.Texture != null) return null;
            DropSprite(id, cached);
        }
        var payload = Load(key); if (payload == null) return null;
        if (Sprites.Count >= 2048)
        {
            var old = Sprites.FirstOrDefault(x => x.Value.Pins == 0);
            if (old.Value == null) return null;
            DropSprite(old.Key, old.Value);
        }
        var rect = original.rect; var pivot = original.pivot;
        var sprite = Sprite.Create(payload.Texture, new Rect(0, 0, payload.Texture.width, payload.Texture.height),
            new Vector2(pivot.x / rect.width, pivot.y / rect.height), original.pixelsPerUnit, 0, SpriteMeshType.FullRect, original.border);
        sprite.name = "GCCanvas:" + original.name;
        sprite.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        Object.DontDestroyOnLoad(sprite);
        var view = new SpriteView { Sprite = sprite, Original = original, Payload = payload, InstanceId = sprite.GetInstanceID() };
        Sprites.Add(id, view); OwnSprites[sprite.GetInstanceID()] = view; return view;
    }
    private static void Lease(ref SpriteView old, SpriteView next)
    {
        if (ReferenceEquals(old, next)) return;
        if (old != null) { old.Pins--; old.Payload.Pins--; }
        old = next;
        if (next != null) { next.Pins++; next.Payload.Pins++; }
    }
    private static void Lease(ref Decoded old, Decoded next)
    {
        if (ReferenceEquals(old, next)) return;
        if (old != null) old.Pins--;
        old = next; if (next != null) next.Pins++;
    }
    private static void Mark(string key, ref string previous)
    {
        if (key != previous) Plugin.Log.LogInfo("[ImagePatch] Replaced " + key);
        previous = key;
    }
    private static void DropSprite(string key, SpriteView v)
    {
        OwnSprites.Remove(v.InstanceId);
        if (v.Sprite != null) Object.Destroy(v.Sprite);
        Sprites.Remove(key);
    }
    private static void Drop(Decoded d)
    {
        foreach (var pair in Sprites.Where(x => ReferenceEquals(x.Value.Payload, d)).ToArray()) DropSprite(pair.Key, pair.Value);
        if (d.Texture != null)
        {
            OwnTextures.Remove(d.Texture.GetInstanceID());
            Object.Destroy(d.Texture);
        }
        else
        {
            foreach (var pair in OwnTextures.Where(x => ReferenceEquals(x.Value, d)).ToArray())
                OwnTextures.Remove(pair.Key);
        }
        Textures.Remove(d.Hash); _textureBytes -= d.Bytes;
    }
    private static Binding Observe(Image image)
    {
        int id = image.GetInstanceID();
        if (Bindings.TryGetValue(id, out var b)) return b;
        if (Bindings.Count >= 2048) return null;
        b = new Binding { Component = image, SourceBase = Source(image.sprite), SourceOverride = Source(image.m_OverrideSprite) };
        Bindings.Add(id, b); return b;
    }
    [HarmonyPatch(typeof(Image), "sprite", MethodType.Setter)]
    [HarmonyPrefix]
    public static void SetSprite(Image __instance, ref Sprite value) => SetImage(__instance, ref value, false);
    [HarmonyPatch(typeof(Image), "overrideSprite", MethodType.Setter)]
    [HarmonyPrefix]
    public static void SetOverride(Image __instance, ref Sprite value) => SetImage(__instance, ref value, true);
    private static void SetImage(Image image, ref Sprite value, bool over)
    {
        if (_applying || _store == null || image == null) return;
        try
        {
            value = Source(value);
            if (!image.isActiveAndEnabled || (!Bindings.ContainsKey(image.GetInstanceID()) && !Mapped(value))) return;
            var b = Observe(image); if (b == null) return;
            var view = Enabled ? Translate(value) : null;
            if (over) { b.SourceOverride = value; Lease(ref b.OverrideView, view); }
            else { b.SourceBase = value; Lease(ref b.BaseView, view); }
            if (view != null)
            {
                if (over) Mark(Key(value), ref b.OverrideKey); else Mark(Key(value), ref b.BaseKey);
                value = view.Sprite;
            }
            else if (over) b.OverrideKey = null; else b.BaseKey = null;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Image replacement skipped: " + ex.Message); }
    }
    [HarmonyPatch(typeof(Image), "OnEnable")]
    [HarmonyPostfix]
    public static void EnableImage(Image __instance)
    {
        if (_applying || !Enabled || __instance == null) return;
        try
        {
            if (!Mapped(Source(__instance.sprite)) && !Mapped(Source(__instance.m_OverrideSprite))) return;
            var b = Observe(__instance); if (b != null) Apply(b);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Image enable skipped: " + ex.Message); }
    }
    [HarmonyPatch(typeof(Gc.ReloadableRawImage), nameof(Gc.ReloadableRawImage.SetTexture))]
    [HarmonyPrefix]
    public static void ResetStaleThumbnailPath(Gc.ReloadableRawImage __instance, string thumbnailPath)
    {
        if (_store == null || __instance == null || string.IsNullOrEmpty(thumbnailPath)) return;
        try
        {
            // Only intervene on a confirmed same-path direct-texture request whose previously
            // rendered RawImage lost its texture. Never bypass CombinedTextureMaker.Unlock()
            // on atlas routes or different-path transitions, and never duplicate pending loads.
            if (__instance.textureMaker != null) return;
            if (!string.Equals(__instance.currentThumbnailPath, thumbnailPath, StringComparison.Ordinal)) return;
            var raw = __instance.rawImage;
            if (raw != null && raw.enabled && raw.texture == null)
                __instance.currentThumbnailPath = null;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("[ImagePatch] ReloadableRawImage reset skipped: " + ex.Message); }
    }
    [HarmonyPatch(typeof(RawImage), "texture", MethodType.Setter)]
    [HarmonyPrefix]
    public static void SetTexture(RawImage __instance, ref Texture value)
    {
        if (_applying || _store == null || __instance == null) return;
        try
        {
            int id = __instance.GetInstanceID();
            if (!__instance.isActiveAndEnabled || __instance.uvRect != new Rect(0, 0, 1, 1) || !IsDirectTexture(value))
            {
                // Reconcile recycled/inactive components so stale bindings never survive a same-frame reassign.
                if (Bindings.TryGetValue(id, out var stale) && (stale.TextureView == null || value != stale.TextureView.Texture))
                {
                    Lease(ref stale.TextureView, null);
                    stale.SourceTexture = value;
                    stale.TextureKey = null;
                    if (!__instance.isActiveAndEnabled || !IsDirectTexture(value)) Bindings.Remove(id);
                }
                return;
            }
            if (OwnTextures.TryGetValue(value.GetInstanceID(), out var own))
            {
                if (Bindings.TryGetValue(id, out var existing) && ReferenceEquals(existing.TextureView, own))
                {
                    if (Enabled) { own.Used = ++_clock; return; }
                    if (existing.SourceTexture != null) value = existing.SourceTexture;
                    else return;
                }
                else
                {
                    // Incoming texture is an owned replacement copied from another component (or re-enabled
                    // without a live binding). Never retain a stale SourceTexture from a different asset.
                    if (!Bindings.TryGetValue(id, out var ob))
                    {
                        if (Bindings.Count >= 2048) return;
                        ob = new Binding { Component = __instance }; Bindings.Add(id, ob);
                    }
                    ob.SourceTexture = null;
                    ob.TextureKey = null;
                    own.Used = ++_clock;
                    Lease(ref ob.TextureView, own);
                    return;
                }
            }
            if (!Bindings.TryGetValue(id, out var b))
            {
                if (!Mapped(value) || Bindings.Count >= 2048) return;
                b = new Binding { Component = __instance }; Bindings.Add(id, b);
            }
            if (b.TextureView != null && value == b.TextureView.Texture)
            {
                if (b.SourceTexture != null) value = b.SourceTexture;
                else if (Enabled) { b.TextureView.Used = ++_clock; return; }
                else return;
            }
            b.SourceTexture = value;
            var decoded = Enabled && Mapped(value) ? Load(Key(value)) : null;
            Lease(ref b.TextureView, decoded);
            if (decoded != null) { Mark(Key(value), ref b.TextureKey); value = decoded.Texture; }
            else b.TextureKey = null;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Texture replacement skipped: " + ex.Message); }
    }
    // RawImage has no declared OnEnable in the game's interop assembly.
    [HarmonyPatch(typeof(MaskableGraphic), "OnEnable")]
    [HarmonyPostfix]
    public static void EnableTexture(MaskableGraphic __instance)
    {
        if (_applying || __instance == null || !Enabled) return;
        try
        {
            var raw = __instance.TryCast<RawImage>(); if (raw == null) return;
            Texture value = raw.texture;
            if (!IsDirectTexture(value)) return;
            SetTexture(raw, ref value);
            if (value != raw.texture) { _applying = true; try { raw.texture = value; } finally { _applying = false; } }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Texture enable skipped: " + ex.Message); }
    }
    private static void Apply(Binding b)
    {
        // A late download must never overwrite a recycled component's newer source.
        var raw = b.Component.TryCast<RawImage>();
        if (raw != null)
        {
            if (raw.uvRect != new Rect(0, 0, 1, 1) || (raw.texture != null && !IsDirectTexture(raw.texture))) { Restore(b); return; }
            Texture expected = b.TextureView != null ? b.TextureView.Texture : b.SourceTexture;
            if (raw.texture != expected) { Lease(ref b.TextureView, null); b.SourceTexture = raw.texture; }
            if (b.TextureView?.Texture != null || !Mapped(b.SourceTexture)) return;
            var next = Load(Key(b.SourceTexture)); if (next == null) return;
            _applying = true;
            try { raw.texture = next.Texture; Lease(ref b.TextureView, next); Mark(Key(b.SourceTexture), ref b.TextureKey); }
            finally { _applying = false; }
            return;
        }
        var image = b.Component.TryCast<Image>(); if (image == null) return;
        Sprite current = image.sprite;
        if (current != (b.BaseView != null ? b.BaseView.Sprite : b.SourceBase))
        { Lease(ref b.BaseView, null); b.SourceBase = Source(current); }
        current = image.m_OverrideSprite;
        if (current != (b.OverrideView != null ? b.OverrideView.Sprite : b.SourceOverride))
        { Lease(ref b.OverrideView, null); b.SourceOverride = Source(current); }
        // Keep checking source identity and UV changes, but avoid setter calls on stable leases.
        var main = b.BaseView?.Sprite == null ? Translate(b.SourceBase) : null;
        var over = b.OverrideView?.Sprite == null ? Translate(b.SourceOverride) : null;
        if (main == null && over == null) return;
        _applying = true;
        try
        {
            if (main != null) { image.sprite = main.Sprite; Lease(ref b.BaseView, main); Mark(Key(b.SourceBase), ref b.BaseKey); }
            if (over != null) { image.overrideSprite = over.Sprite; Lease(ref b.OverrideView, over); Mark(Key(b.SourceOverride), ref b.OverrideKey); }
        }
        finally { _applying = false; }
    }
    private static bool Restore(Binding b, bool force = false)
    {
        bool keepTexture = false, keepBase = false, keepOverride = false;
        _applying = true;
        try
        {
            if (b.Component != null)
            {
                var raw = b.Component.TryCast<RawImage>();
                // Never overwrite a live texture with a native-unloaded (Unity-null) original,
                // and keep the replacement pinned while the component still references it so
                // budget eviction cannot Destroy() an in-use texture into a white rectangle.
                if (raw != null && b.TextureView != null && raw.texture == b.TextureView.Texture)
                {
                    if (b.SourceTexture != null) raw.texture = b.SourceTexture;
                    else if (!force) keepTexture = true;
                }
                var image = b.Component.TryCast<Image>();
                if (image != null)
                {
                    if (b.BaseView != null && image.sprite == b.BaseView.Sprite)
                    {
                        if (b.SourceBase != null) image.sprite = b.SourceBase;
                        else if (!force) keepBase = true;
                    }
                    if (b.OverrideView != null && image.m_OverrideSprite == b.OverrideView.Sprite)
                    {
                        if (b.SourceOverride != null) image.overrideSprite = b.SourceOverride;
                        else if (!force) keepOverride = true;
                    }
                }
            }
        }
        finally
        {
            _applying = false;
            if (!keepBase) Lease(ref b.BaseView, null);
            if (!keepOverride) Lease(ref b.OverrideView, null);
            if (!keepTexture) Lease(ref b.TextureView, null);
        }
        return !keepTexture && !keepBase && !keepOverride;
    }
    public static void Tick()
    {
        if (_store == null) return;
        if (_wasEnabled != Enabled) _store.SetEnabled(Enabled);
        if (Enabled && !_wasEnabled)
        {
            Warm.Clear();
            foreach (string key in _store.Catalog.Prefetch ?? new List<string>()) Warm.Enqueue(key);
            RebindActiveGraphics();
        }
        _wasEnabled = Enabled;
        StartFrame();
        foreach (var pair in Bindings.ToArray())
        {
            try
            {
                var b = pair.Value;
                if (!Enabled || b.Component == null || !b.Component.isActiveAndEnabled)
                { if (Restore(b)) Bindings.Remove(pair.Key); }
                else
                {
                    Apply(b);
                    if (b.BaseView == null && b.OverrideView == null && b.TextureView == null &&
                        !Mapped(b.SourceBase) && !Mapped(b.SourceOverride) && !Mapped(b.SourceTexture)) Bindings.Remove(pair.Key);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Deferred image skipped: " + ex.Message);
                try { Restore(pair.Value, force: true); } catch { /* Destroyed native component; leases release in finally. */ }
                Bindings.Remove(pair.Key);
            }
        }
        if (!Enabled)
        {
            // Keep decoded textures warm in cache (bounded by TextureBudget) so toggling
            // F2 back to KO doesn't re-decode all sprites on every toggle.
            Warm.Clear(); return;
        }
        if (_decodes >= 1) return;
        int count = Warm.Count;
        while (count-- > 0 && _decodes < 1)
        {
            string key = Warm.Dequeue();
            try
            {
                if (Load(key) == null && !DecodeFailures.Contains(_store.Entries[key].Sha256)) Warm.Enqueue(key);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Image warmup skipped: " + key + ": " + ex.Message); }
        }
    }
    private static void RebindActiveGraphics()
    {
        try
        {
            foreach (var image in Object.FindObjectsOfType<Image>())
            {
                if (image == null || !image.isActiveAndEnabled) continue;
                if (!Mapped(Source(image.sprite)) && !Mapped(Source(image.m_OverrideSprite))) continue;
                var b = Observe(image);
                if (b != null) Apply(b);
            }
            foreach (var raw in Object.FindObjectsOfType<RawImage>())
            {
                if (raw == null || !raw.isActiveAndEnabled || raw.uvRect != new Rect(0, 0, 1, 1)) continue;
                Texture value = raw.texture;
                if (!IsDirectTexture(value)) continue;
                if (!Mapped(value) && !OwnTextures.ContainsKey(value.GetInstanceID())) continue;
                SetTexture(raw, ref value);
                if (value != raw.texture)
                {
                    _applying = true;
                    try { raw.texture = value; }
                    finally { _applying = false; }
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("[ImagePatch] Active rebind skipped: " + ex.Message);
        }
    }

    public static void Clear()
    {
        _store?.Dispose(); _store = null;
        foreach (var b in Bindings.Values) Restore(b, force: true);
        Bindings.Clear(); Warm.Clear();
        foreach (var d in Textures.Values.ToArray()) Drop(d);
        OwnTextures.Clear(); Sprites.Clear(); OwnSprites.Clear(); DecodeFailures.Clear(); _textureBytes = 0; _frame = -1;
    }
}
