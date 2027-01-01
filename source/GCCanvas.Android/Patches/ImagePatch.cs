global using CanvasNewsPopup = Il2CppGc.NewsPopup;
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
        public string PrimaryTextureKey;
        public bool MultiTextureKey, NoticePayload;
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
        public bool NoticeSlot;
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
    private static bool _wasEnabled, _finalClearing;
    [ThreadStatic] private static bool _suppressRawActive;
    [ThreadStatic] private static int _suppressRawId;
    [ThreadStatic] private static int _suppressRawValueId;
    [ThreadStatic] private static bool _suppressImageActive;
    [ThreadStatic] private static int _suppressImageId;
    [ThreadStatic] private static int _suppressImageValueId;
    [ThreadStatic] private static bool _suppressImageOver;

    // Compare Unity objects across IL2CPP Harmony trampolines by native InstanceID rather than
    // CLR ReferenceEquals: IL2CPP marshals native pointers into fresh managed wrappers per call.
    private static int ObjectId(Object obj) => obj == null ? 0 : obj.GetInstanceID();

    private static void WriteRawTexture(RawImage raw, Texture value)
    {
        bool prevActive = _suppressRawActive;
        bool wasWriting = RawTrace.Writing;
        int prevId = _suppressRawId;
        int prevValId = _suppressRawValueId;
        _suppressRawActive = true;
        _suppressRawId = raw.GetInstanceID();
        _suppressRawValueId = ObjectId(value);
        try { RawTrace.Writing = true; raw.texture = value; }
        finally
        {
            RawTrace.Writing = wasWriting;
            _suppressRawActive = prevActive;
            _suppressRawId = prevId;
            _suppressRawValueId = prevValId;
        }
    }

    private static void WriteImageSprite(Image image, Sprite value, bool over)
    {
        bool prevActive = _suppressImageActive;
        int prevId = _suppressImageId;
        int prevValId = _suppressImageValueId;
        bool prevOver = _suppressImageOver;
        _suppressImageActive = true;
        _suppressImageId = image.GetInstanceID();
        _suppressImageValueId = ObjectId(value);
        _suppressImageOver = over;
        try
        {
            if (over) image.overrideSprite = value;
            else image.sprite = value;
        }
        finally
        {
            _suppressImageActive = prevActive;
            _suppressImageId = prevId;
            _suppressImageValueId = prevValId;
            _suppressImageOver = prevOver;
        }
    }

    public static void Initialize(string translationRoot, string language, ImagePayloadStore prepared = null)
    {
        Clear(finalShutdown: false);
        if (!PatchManager.ImageReady) return;
        _store = prepared;
        if (_store == null) return;
        foreach (string key in _store.Catalog.Prefetch ?? new List<string>()) Warm.Enqueue(key);
        _wasEnabled = false;
        _store.SetEnabled(Enabled);
        Plugin.Log.LogInfo("[ImagePatch] Index ready: " + _store.Entries.Count + " exact targets; pixels load on demand");
    }
    private static bool Enabled => _store != null && TranslationState.IsEnabled;
    private static string Key(Sprite s) => "sprite:" + s.name + ":" + (int)s.rect.width + "x" + (int)s.rect.height;
    private static Sprite Source(Sprite s) => s != null && OwnSprites.TryGetValue(s.GetInstanceID(), out var v) ? (v.Original != null ? v.Original : null) : s;
    private static bool IsDirectTexture(Texture t) => t != null && t.TryCast<RenderTexture>() == null;
    private static bool Mapped(Sprite s) => s != null && _store.Registered(Key(s), s.name);
    private static void StartFrame()
    {
        int frame = Time.frameCount;
        if (_frame != frame) { _frame = frame; _decodes = 0; }
    }
    private static void RecordTextureKey(Decoded d, string key)
    {
        if (d == null || string.IsNullOrEmpty(key) || !key.StartsWith("texture:", StringComparison.Ordinal)) return;
        d.NoticePayload |= TextureIdentity.IsNoticeKey(key);
        if (d.PrimaryTextureKey == null) d.PrimaryTextureKey = key;
        else if (!string.Equals(d.PrimaryTextureKey, key, StringComparison.Ordinal)) d.MultiTextureKey = true;
    }

    private static Decoded Load(string key)
    {
        if (!_store.Entries.TryGetValue(key, out var e)) return null;
        if (DecodeFailures.Contains(e.Sha256)) return null;
        if (Textures.TryGetValue(e.Sha256, out var cached))
        {
            if (cached.Texture != null)
            {
                cached.Used = ++_clock;
                RecordTextureKey(cached, key);
                return cached;
            }
            Drop(cached);
        }
        if (!_store.TryGet(key, out var bytes)) { _store.Request(key); return null; }
        StartFrame();
        if (_decodes >= 1) return null;
        long cost = (long)e.Width * e.Height * 4;
        if (_textureBytes + cost > TextureBudget)
        {
            var heldTextures = new HashSet<Decoded>();
            var heldSprites = new HashSet<SpriteView>();
            CollectHeldOwnedGraphics(heldTextures, heldSprites);
            while (_textureBytes + cost > TextureBudget)
            {
                var old = Textures.Values.Where(x => x.Pins == 0 && !heldTextures.Contains(x)).OrderBy(x => x.Used).FirstOrDefault();
                if (old == null) return null;
                Drop(old);
            }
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
        RecordTextureKey(result, key);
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
            var heldTextures = new HashSet<Decoded>();
            var heldSprites = new HashSet<SpriteView>();
            CollectHeldOwnedGraphics(heldTextures, heldSprites);
            var old = Sprites.Where(x => x.Value.Pins == 0 && !heldSprites.Contains(x.Value))
                             .OrderBy(x => x.Value.Payload.Used)
                             .FirstOrDefault();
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
        if (image == null) return;
        int id = image.GetInstanceID();
        if (_suppressImageActive && id == _suppressImageId && over == _suppressImageOver && ObjectId(value) == _suppressImageValueId)
        {
            _suppressImageActive = false;
            _suppressImageId = 0;
            _suppressImageValueId = 0;
            return;
        }
        try
        {
            value = Source(value);
            if (_store == null) return;
            if (!image.isActiveAndEnabled || (!Bindings.ContainsKey(id) && !Mapped(value))) return;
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
        if (!Enabled || __instance == null || (_suppressImageActive && __instance.GetInstanceID() == _suppressImageId)) return;
        try
        {
            if (!Mapped(Source(__instance.sprite)) && !Mapped(Source(__instance.m_OverrideSprite))) return;
            var b = Observe(__instance); if (b != null) Apply(b);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Image enable skipped: " + ex.Message); }
    }
    [HarmonyPatch(typeof(Il2CppGc.ReloadableRawImage), nameof(Il2CppGc.ReloadableRawImage.SetTexture))]
    [HarmonyPrefix]
    public static void ResetStaleThumbnailPath(Il2CppGc.ReloadableRawImage __instance, string thumbnailPath)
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
    private static Texture FindSourceForOwned(Decoded own)
    {
        if (own == null || own.MultiTextureKey) return null;
        Texture found = null;
        foreach (var existing in Bindings.Values)
        {
            if (!ReferenceEquals(existing.TextureView, own)) continue;
            // If any live/orphan binding holding this payload lost its original texture,
            // a copied reference could originate from it rather than another binding's source.
            if (existing.SourceTexture == null) return null;
            if (found == null) found = existing.SourceTexture;
            else if (found != existing.SourceTexture) return null;
        }
        return found;
    }

    private static void PruneDeadBindings()
    {
        foreach (var pair in Bindings.ToArray())
        {
            if (pair.Value.Component != null) continue;
            try { Restore(pair.Value, force: true); } catch { /* Destroyed native component. */ }
            Bindings.Remove(pair.Key);
        }
    }

    [HarmonyPatch(typeof(RawImage), "texture", MethodType.Setter)]
    [HarmonyPrefix]
    public static void SetTexture(RawImage __instance, ref Texture value)
    {
        int seq = RawTrace.Current;
        Texture input = value;
        try { SetTextureCore(__instance, ref value); }
        finally { RawTrace.Substitution(seq, __instance, input, value); }
    }

    private static void SetTextureCore(RawImage __instance, ref Texture value)
    {
        if (__instance == null) return;
        int id = __instance.GetInstanceID();
        if (_suppressRawActive && id == _suppressRawId && ObjectId(value) == _suppressRawValueId)
        {
            _suppressRawActive = false;
            _suppressRawId = 0;
            _suppressRawValueId = 0;
            return;
        }
        try
        {
            bool direct = IsDirectTexture(value);
            Decoded own = direct && OwnTextures.TryGetValue(value.GetInstanceID(), out var found) ? found : null;
            if (_store == null && own == null && !Bindings.ContainsKey(id)) return;
            if (_finalClearing && own != null)
            {
                // A nested callback during final shutdown must never attach a doomed owned texture.
                value = FindSourceForOwned(own);
                if (Bindings.TryGetValue(id, out var clearingExisting))
                {
                    Lease(ref clearingExisting.TextureView, null);
                    clearingExisting.SourceTexture = value;
                    clearingExisting.TextureKey = null;
                }
                return;
            }
            // A copied notice texture grants no right to display it elsewhere.
            // Resolve the native donor first and run normal recipient validation.
            if (own != null && own.NoticePayload &&
                (!Bindings.TryGetValue(id, out var holder) || !ReferenceEquals(holder.TextureView, own)))
            {
                var donor = FindSourceForOwned(own);
                if (donor == null) { value = __instance.texture; return; }
                value = donor;
                own = null;
                direct = IsDirectTexture(value);
            }
            if (!__instance.isActiveAndEnabled || __instance.uvRect != new Rect(0, 0, 1, 1) || !direct)
            {
                // If an inactive or cropped RawImage receives a copied owned replacement texture,
                // substitute the original texture when unambiguous (or pin the copy so eviction cannot
                // destroy a texture referenced by a soon-to-be-enabled component). Never allow an
                // untracked component to retain an owned texture past binding capacity.
                if (own != null && direct)
                {
                    var recovered = FindSourceForOwned(own);
                    if (recovered != null)
                    {
                        value = recovered;
                        if (Bindings.TryGetValue(id, out var existingOwned))
                        {
                            Lease(ref existingOwned.TextureView, null);
                            existingOwned.SourceTexture = recovered;
                            existingOwned.TextureKey = null;
                            if (!__instance.isActiveAndEnabled) Bindings.Remove(id);
                        }
                        return;
                    }
                    if (!Bindings.TryGetValue(id, out var inactiveOwned))
                    {
                        if (Bindings.Count >= 2048) PruneDeadBindings();
                        if (Bindings.Count >= 2048) { value = null; return; }
                        inactiveOwned = new Binding { Component = __instance }; Bindings.Add(id, inactiveOwned);
                    }
                    inactiveOwned.SourceTexture = null;
                    inactiveOwned.TextureKey = null;
                    own.Used = ++_clock;
                    Lease(ref inactiveOwned.TextureView, own);
                    return;
                }
                // Reconcile recycled/inactive components so stale bindings never survive a same-frame reassign.
                if (Bindings.TryGetValue(id, out var stale) && (stale.TextureView == null || value != stale.TextureView.Texture))
                {
                    Lease(ref stale.TextureView, null);
                    stale.SourceTexture = value;
                    stale.TextureKey = null;
                    if (!__instance.isActiveAndEnabled || !direct) Bindings.Remove(id);
                }
                return;
            }
            if (own != null)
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
                    // without a live binding). Resolve the donor first so even at binding capacity we never
                    // leave an untracked component pointing at an owned texture that Clear()/Drop() destroys.
                    var donorSource = FindSourceForOwned(own);
                    if (!Bindings.TryGetValue(id, out var ob))
                    {
                        if (Bindings.Count >= 2048) PruneDeadBindings();
                        if (Bindings.Count >= 2048)
                        {
                            value = donorSource;
                            return;
                        }
                        ob = new Binding { Component = __instance }; Bindings.Add(id, ob);
                    }
                    ob.SourceTexture = donorSource;
                    ob.TextureKey = null;
                    if (!Enabled && donorSource != null)
                    {
                        Lease(ref ob.TextureView, null);
                        value = donorSource;
                        return;
                    }
                    own.Used = ++_clock;
                    Lease(ref ob.TextureView, own);
                    return;
                }
            }
            if (_store == null) return;
            bool existingBinding = Bindings.TryGetValue(id, out var b);
            string key = TextureIdentity.Resolve(__instance, value, _store, out bool noticeSlot);
            if (!existingBinding)
            {
                if (key == null && !noticeSlot) return;
                if (Bindings.Count >= 2048) PruneDeadBindings();
                if (Bindings.Count >= 2048) return;
                b = new Binding { Component = __instance }; Bindings.Add(id, b);
            }
            if (b.TextureView != null && value == b.TextureView.Texture)
            {
                if (b.SourceTexture != null)
                {
                    value = b.SourceTexture;
                    key = TextureIdentity.Resolve(__instance, value, _store, out noticeSlot);
                }
                else if (Enabled) { b.TextureView.Used = ++_clock; return; }
                else return;
            }
            b.SourceTexture = value;
            b.NoticeSlot = noticeSlot;
            var decoded = Enabled && key != null ? Load(key) : null;
            Lease(ref b.TextureView, decoded);
            if (decoded != null) { Mark(key, ref b.TextureKey); value = decoded.Texture; }
            else b.TextureKey = null;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Texture replacement skipped: " + ex.Message); }
    }
    // RawImage has no declared OnEnable in the game's interop assembly.
    [HarmonyPatch(typeof(MaskableGraphic), "OnEnable")]
    [HarmonyPostfix]
    public static void EnableTexture(MaskableGraphic __instance)
    {
        if (__instance == null || !Enabled || (_suppressRawActive && __instance.GetInstanceID() == _suppressRawId)) return;
        try
        {
            var raw = __instance.TryCast<RawImage>(); if (raw == null) return;
            Texture value = raw.texture;
            if (!IsDirectTexture(value)) return;
            SetTextureCore(raw, ref value);
            if (value != raw.texture) WriteRawTexture(raw, value);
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
            if (b.TextureView?.Texture != null && !b.NoticeSlot) return;
            string sourceKey = TextureIdentity.Resolve(raw, b.SourceTexture, _store, out bool noticeSlot, b.TextureKey);
            // A failed restore keeps a live lease. Do not drop the retry on loss of the popup.
            if (b.TextureView?.Texture != null)
            {
                // The popup can update paths/index before assigning the next texture.
                // Restore through the normal lease-safe path and retry on a later frame.
                if (sourceKey == null || sourceKey != b.TextureKey) Restore(b);
                return;
            }
            b.NoticeSlot = noticeSlot;
            if (sourceKey == null) return;
            var next = Load(sourceKey); if (next == null) return;
            // Establish recoverable ownership before invoking the native setter so any reentrant
            // callback (self-reassignment, sibling copy, or EnableTexture) can resolve the donor.
            Lease(ref b.TextureView, next);
            try
            {
                WriteRawTexture(raw, next.Texture);
            }
            catch
            {
                if (ReferenceEquals(b.TextureView, next) && (raw == null || raw.texture != next.Texture))
                    Lease(ref b.TextureView, null);
                throw;
            }
            if (ReferenceEquals(b.TextureView, next))
            {
                if (raw != null && raw.texture == next.Texture) Mark(sourceKey, ref b.TextureKey);
                else Lease(ref b.TextureView, null);
            }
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
        // Assign and lease BaseView before translating OverrideView so sprite-cache eviction at
        // 2,048 entries cannot evict the freshly created unpinned BaseView.
        if (b.BaseView?.Sprite == null)
        {
            var main = Translate(b.SourceBase);
            if (main != null)
            {
                string baseKey = Key(b.SourceBase);
                Lease(ref b.BaseView, main);
                try
                {
                    WriteImageSprite(image, main.Sprite, over: false);
                }
                catch
                {
                    if (ReferenceEquals(b.BaseView, main) && (image == null || image.sprite != main.Sprite))
                        Lease(ref b.BaseView, null);
                    throw;
                }
                if (ReferenceEquals(b.BaseView, main))
                {
                    if (image != null && image.sprite == main.Sprite) Mark(baseKey, ref b.BaseKey);
                    else Lease(ref b.BaseView, null);
                }
            }
        }
        if (image != null && b.OverrideView?.Sprite == null)
        {
            var over = Translate(b.SourceOverride);
            if (over != null)
            {
                string overKey = Key(b.SourceOverride);
                Lease(ref b.OverrideView, over);
                try
                {
                    WriteImageSprite(image, over.Sprite, over: true);
                }
                catch
                {
                    if (ReferenceEquals(b.OverrideView, over) && (image == null || image.m_OverrideSprite != over.Sprite))
                        Lease(ref b.OverrideView, null);
                    throw;
                }
                if (ReferenceEquals(b.OverrideView, over))
                {
                    if (image != null && image.m_OverrideSprite == over.Sprite) Mark(overKey, ref b.OverrideKey);
                    else Lease(ref b.OverrideView, null);
                }
            }
        }
    }
    private static bool Restore(Binding b, bool force = false)
    {
        bool keepTexture = false, keepBase = false, keepOverride = false;
        var prevTextureView = b.TextureView;
        var prevBaseView = b.BaseView;
        var prevOverrideView = b.OverrideView;
        try
        {
            if (b.Component != null)
            {
                var raw = b.Component.TryCast<RawImage>();
                // Never overwrite a live texture with a native-unloaded (Unity-null) original,
                // and keep the replacement pinned while the component still references it so
                // budget eviction or failed restoration cannot Destroy() an in-use texture.
                if (raw != null && prevTextureView != null)
                {
                    var ownedTex = prevTextureView.Texture;
                    try
                    {
                        if (raw.texture == ownedTex)
                        {
                            if (b.SourceTexture != null) WriteRawTexture(raw, b.SourceTexture);
                            else if (force) WriteRawTexture(raw, null);
                            else keepTexture = true;

                            // Re-verify: a reentrant setter callback (even if hooks are unpatched)
                            // may have re-assigned the same or a different owned texture to this component.
                            var afterTex = raw.texture;
                            if (!keepTexture && afterTex == ownedTex)
                            {
                                if (force && b.SourceTexture != null) WriteRawTexture(raw, null);
                                if (raw.texture == ownedTex) keepTexture = true;
                            }
                            else if (!keepTexture && afterTex != null && ReferenceEquals(b.TextureView, prevTextureView) &&
                                     OwnTextures.TryGetValue(afterTex.GetInstanceID(), out var swappedOwn))
                            {
                                if (force)
                                {
                                    WriteRawTexture(raw, FindSourceForOwned(swappedOwn));
                                    if (raw.texture == swappedOwn.Texture) WriteRawTexture(raw, null);
                                }
                                if (raw.texture == swappedOwn.Texture)
                                {
                                    b.SourceTexture = null;
                                    b.TextureKey = null;
                                    Lease(ref b.TextureView, swappedOwn);
                                    keepTexture = true;
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        keepTexture = true;
                        Plugin.Log.LogWarning("[ImagePatch] Texture restore failed; keeping pinned: " + ex.Message);
                    }
                }
                var image = b.Component.TryCast<Image>();
                if (image != null)
                {
                    if (prevBaseView != null)
                    {
                        var ownedBase = prevBaseView.Sprite;
                        try
                        {
                            if (image.sprite == ownedBase)
                            {
                                if (b.SourceBase != null) WriteImageSprite(image, b.SourceBase, over: false);
                                else if (force) WriteImageSprite(image, null, over: false);
                                else keepBase = true;

                                var afterBase = image.sprite;
                                if (!keepBase && afterBase == ownedBase)
                                {
                                    if (force && b.SourceBase != null) WriteImageSprite(image, null, over: false);
                                    if (image.sprite == ownedBase) keepBase = true;
                                }
                                else if (!keepBase && afterBase != null && ReferenceEquals(b.BaseView, prevBaseView) &&
                                         OwnSprites.TryGetValue(afterBase.GetInstanceID(), out var swappedBase))
                                {
                                    if (force)
                                    {
                                        var fallback = swappedBase.Original != null ? swappedBase.Original : null;
                                        WriteImageSprite(image, fallback, over: false);
                                        if (image.sprite == swappedBase.Sprite && fallback != null) WriteImageSprite(image, null, over: false);
                                    }
                                    if (image.sprite == swappedBase.Sprite)
                                    {
                                        b.SourceBase = swappedBase.Original != null ? swappedBase.Original : null;
                                        b.BaseKey = null;
                                        Lease(ref b.BaseView, swappedBase);
                                        keepBase = true;
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            keepBase = true;
                            Plugin.Log.LogWarning("[ImagePatch] Sprite restore failed; keeping pinned: " + ex.Message);
                        }
                    }
                    if (prevOverrideView != null)
                    {
                        var ownedOver = prevOverrideView.Sprite;
                        try
                        {
                            if (image.m_OverrideSprite == ownedOver)
                            {
                                if (b.SourceOverride != null) WriteImageSprite(image, b.SourceOverride, over: true);
                                else if (force) WriteImageSprite(image, null, over: true);
                                else keepOverride = true;

                                var afterOver = image.m_OverrideSprite;
                                if (!keepOverride && afterOver == ownedOver)
                                {
                                    if (force && b.SourceOverride != null) WriteImageSprite(image, null, over: true);
                                    if (image.m_OverrideSprite == ownedOver) keepOverride = true;
                                }
                                else if (!keepOverride && afterOver != null && ReferenceEquals(b.OverrideView, prevOverrideView) &&
                                         OwnSprites.TryGetValue(afterOver.GetInstanceID(), out var swappedOver))
                                {
                                    if (force)
                                    {
                                        var fallback = swappedOver.Original != null ? swappedOver.Original : null;
                                        WriteImageSprite(image, fallback, over: true);
                                        if (image.m_OverrideSprite == swappedOver.Sprite && fallback != null) WriteImageSprite(image, null, over: true);
                                    }
                                    if (image.m_OverrideSprite == swappedOver.Sprite)
                                    {
                                        b.SourceOverride = swappedOver.Original != null ? swappedOver.Original : null;
                                        b.OverrideKey = null;
                                        Lease(ref b.OverrideView, swappedOver);
                                        keepOverride = true;
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            keepOverride = true;
                            Plugin.Log.LogWarning("[ImagePatch] Override sprite restore failed; keeping pinned: " + ex.Message);
                        }
                    }
                }
            }
        }
        finally
        {
            // Only release leases that were NOT replaced by a reentrant setter callback during Restore().
            if (!keepBase && ReferenceEquals(b.BaseView, prevBaseView)) Lease(ref b.BaseView, null);
            if (!keepOverride && ReferenceEquals(b.OverrideView, prevOverrideView)) Lease(ref b.OverrideView, null);
            if (!keepTexture && ReferenceEquals(b.TextureView, prevTextureView)) Lease(ref b.TextureView, null);
        }
        return !keepTexture && !keepBase && !keepOverride &&
               b.TextureView == null && b.BaseView == null && b.OverrideView == null;
    }
    public static void Tick()
    {
        if (!PatchManager.ImageReady || _store == null) return;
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
                    if (!b.NoticeSlot && b.BaseView == null && b.OverrideView == null && b.TextureView == null &&
                        !Mapped(b.SourceBase) && !Mapped(b.SourceOverride) &&
                        TextureIdentity.Resolve(b.Component.TryCast<RawImage>(), b.SourceTexture, _store) == null) Bindings.Remove(pair.Key);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Deferred image skipped: " + ex.Message);
                bool released = false;
                try { released = Restore(pair.Value, force: true); } catch { released = pair.Value.Component == null; }
                if (released) Bindings.Remove(pair.Key);
            }
        }
        if (!Enabled)
        {
            // Keep decoded textures warm in cache (bounded by TextureBudget) so toggling
            // Switching back to KO doesn't re-decode all sprites on every toggle.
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
                SetTextureCore(raw, ref value);
                if (value != raw.texture) WriteRawTexture(raw, value);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("[ImagePatch] Active rebind skipped: " + ex.Message);
        }
    }

    private static void DetachSceneOwnedGraphics()
    {
        for (int pass = 0; pass < 2; pass++)
        {
            bool changed = false;
            try
            {
                if (OwnTextures.Count > 0)
                {
                    foreach (var raw in Object.FindObjectsOfType<RawImage>(true))
                    {
                        if (raw == null) continue;
                        try
                        {
                            var tex = raw.texture;
                            if (tex == null || !OwnTextures.TryGetValue(tex.GetInstanceID(), out var own)) continue;
                            var fallback = FindSourceForOwned(own);
                            WriteRawTexture(raw, fallback);
                            if (raw.texture == own.Texture && fallback != null) WriteRawTexture(raw, null);
                            if (raw.texture != own.Texture) changed = true;
                        }
                        catch (Exception ex) { Plugin.Log.LogWarning("[ImagePatch] Scene texture detach skipped: " + ex.Message); }
                    }
                }
                if (OwnSprites.Count > 0)
                {
                    foreach (var image in Object.FindObjectsOfType<Image>(true))
                    {
                        if (image == null) continue;
                        try
                        {
                            var s = image.sprite;
                            if (s != null && OwnSprites.TryGetValue(s.GetInstanceID(), out var baseView))
                            {
                                var fallback = baseView.Original != null ? baseView.Original : null;
                                WriteImageSprite(image, fallback, over: false);
                                if (image.sprite == baseView.Sprite && fallback != null) WriteImageSprite(image, null, over: false);
                                if (image.sprite != baseView.Sprite) changed = true;
                            }
                        }
                        catch (Exception ex) { Plugin.Log.LogWarning("[ImagePatch] Scene sprite detach skipped: " + ex.Message); }
                        try
                        {
                            var o = image.m_OverrideSprite;
                            if (o != null && OwnSprites.TryGetValue(o.GetInstanceID(), out var overView))
                            {
                                var fallback = overView.Original != null ? overView.Original : null;
                                WriteImageSprite(image, fallback, over: true);
                                if (image.m_OverrideSprite == overView.Sprite && fallback != null) WriteImageSprite(image, null, over: true);
                                if (image.m_OverrideSprite != overView.Sprite) changed = true;
                            }
                        }
                        catch (Exception ex) { Plugin.Log.LogWarning("[ImagePatch] Scene override detach skipped: " + ex.Message); }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[ImagePatch] Scene detach scan skipped: " + ex.Message);
                break;
            }
            if (!changed) break;
        }
    }

    private static void CollectHeldOwnedGraphics(HashSet<Decoded> heldTextures, HashSet<SpriteView> heldSprites)
    {
        foreach (var v in Sprites.Values)
        {
            if (v.Pins > 0) { heldSprites.Add(v); heldTextures.Add(v.Payload); }
        }
        if (OwnTextures.Count == 0 && OwnSprites.Count == 0) return;
        try
        {
            if (OwnTextures.Count > 0)
            {
                foreach (var raw in Object.FindObjectsOfType<RawImage>(true))
                {
                    if (raw == null) continue;
                    try
                    {
                        var tex = raw.texture;
                        if (tex != null && OwnTextures.TryGetValue(tex.GetInstanceID(), out var own))
                            heldTextures.Add(own);
                    }
                    catch { /* Component getter failed. */ }
                }
            }
            if (OwnSprites.Count > 0 || OwnTextures.Count > 0)
            {
                foreach (var image in Object.FindObjectsOfType<Image>(true))
                {
                    if (image == null) continue;
                    try
                    {
                        var s = image.sprite;
                        if (s != null)
                        {
                            if (OwnSprites.TryGetValue(s.GetInstanceID(), out var baseView))
                            { heldSprites.Add(baseView); heldTextures.Add(baseView.Payload); }
                            else
                            {
                                var stex = s.texture;
                                if (stex != null && OwnTextures.TryGetValue(stex.GetInstanceID(), out var indirectOwn))
                                    heldTextures.Add(indirectOwn);
                            }
                        }
                    }
                    catch { /* Component getter failed. */ }
                    try
                    {
                        var o = image.m_OverrideSprite;
                        if (o != null)
                        {
                            if (OwnSprites.TryGetValue(o.GetInstanceID(), out var overView))
                            { heldSprites.Add(overView); heldTextures.Add(overView.Payload); }
                            else
                            {
                                var otex = o.texture;
                                if (otex != null && OwnTextures.TryGetValue(otex.GetInstanceID(), out var indirectOwn))
                                    heldTextures.Add(indirectOwn);
                            }
                        }
                    }
                    catch { /* Component getter failed. */ }
                }
            }
            if (OwnTextures.Count > 0)
            {
                // Catch any game-owned Sprite (attached or detached) backed by an owned replacement Texture2D.
                foreach (var sprite in Object.FindObjectsOfType<Sprite>(true))
                {
                    if (sprite == null || OwnSprites.ContainsKey(sprite.GetInstanceID())) continue;
                    try
                    {
                        var stex = sprite.texture;
                        if (stex != null && OwnTextures.TryGetValue(stex.GetInstanceID(), out var indirectOwn))
                            heldTextures.Add(indirectOwn);
                    }
                    catch { /* Sprite texture getter failed. */ }
                }
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("[ImagePatch] Scene hold scan skipped: " + ex.Message); }
    }

    public static void Clear() => Clear(finalShutdown: true);

    private static void Clear(bool finalShutdown)
    {
        var oldStore = _store;
        _store = null;
        Warm.Clear();
        // An online edition can replace the store while the same popup is open.
        if (finalShutdown) TextureIdentity.ClearNotices();
        DecodeFailures.Clear();
        _frame = -1;
        _finalClearing = finalShutdown;
        try
        {
            // Run up to two passes so any component added by a nested setter callback
            // during pass 1 is also restored before dropping unpinned payloads.
            for (int pass = 0; pass < 2; pass++)
            {
                bool anyProgress = false;
                foreach (var pair in Bindings.ToArray())
                {
                    bool released = false;
                    try { released = Restore(pair.Value, force: finalShutdown); }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning("[ImagePatch] Restore during clear skipped: " + ex.Message);
                        released = pair.Value.Component == null;
                        if (released)
                        {
                            Lease(ref pair.Value.BaseView, null);
                            Lease(ref pair.Value.OverrideView, null);
                            Lease(ref pair.Value.TextureView, null);
                        }
                    }
                    if (released) { Bindings.Remove(pair.Key); anyProgress = true; }
                }
                if (!anyProgress || Bindings.Count == 0) break;
            }
            // Even if Harmony hooks were already unpatched before Clear(), sweep all scene
            // graphics (active and inactive) to detach any owned textures/sprites placed by
            // reentrant callbacks, and never destroy any payload still attached to a live graphic.
            if (finalShutdown && (OwnTextures.Count > 0 || OwnSprites.Count > 0))
                DetachSceneOwnedGraphics();
            var heldTextures = new HashSet<Decoded>();
            var heldSprites = new HashSet<SpriteView>();
            CollectHeldOwnedGraphics(heldTextures, heldSprites);
            foreach (var pair in Sprites.ToArray())
            {
                if (pair.Value.Pins > 0 || heldSprites.Contains(pair.Value)) continue;
                try { DropSprite(pair.Key, pair.Value); }
                catch (Exception ex) { Plugin.Log.LogWarning("[ImagePatch] DropSprite skipped: " + ex.Message); }
            }
            foreach (var d in Textures.Values.ToArray())
            {
                if (d.Pins > 0 || heldTextures.Contains(d)) continue;
                try { Drop(d); }
                catch (Exception ex) { Plugin.Log.LogWarning("[ImagePatch] Drop during clear skipped: " + ex.Message); }
            }
            if (Textures.Count == 0) _textureBytes = 0;
        }
        finally
        {
            _finalClearing = false;
            oldStore?.Dispose();
        }
    }
}
