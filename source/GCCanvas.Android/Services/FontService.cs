using System;
using System.IO;
using Il2CppInterop.Runtime;
using Il2CppTMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GCCanvas.Services;

/// <summary>
/// Main-thread Unity 6000.3.8f1 TMP font loader.
/// Uses AssetBundle.LoadFromFile + LoadAssetAsync (avoiding stripped LoadFromFileAsync and LoadAssetWithSubAssets ICalls).
/// </summary>
internal static class FontService
{
    private const string PrimaryAssetPath = "assets/generated/rhr_medium_android.asset";
    private const float FallbackWaitTimeoutSeconds = 30f;

    private static string _bundlePath;
    private static AssetBundle _bundle;
    private static AssetBundleRequest _request;
    private static bool _enumerating;
    private static TMP_FontAsset _asset;
    private static bool _registered;
    private static bool _pending;
    private static float _startedAt;

    internal static TMP_FontAsset Asset => _asset;
    internal static bool Ready { get; private set; }
    internal static bool Failed { get; private set; }

    internal static void Begin(string bundlePath)
    {
        Shutdown();
        _bundlePath = bundlePath;
        _pending = true;
        Ready = false;
        Failed = false;
    }

    internal static void Tick()
    {
        if (!_pending) return;
        try
        {
            if (_asset == null)
            {
                if (_bundle == null)
                {
                    if (string.IsNullOrEmpty(_bundlePath) || !File.Exists(_bundlePath))
                        throw new FileNotFoundException("Font bundle missing", _bundlePath);
                    _bundle = AssetBundle.LoadFromFile(_bundlePath);
                    if (_bundle == null)
                        throw new IOException("AssetBundle.LoadFromFile returned null");
                    _enumerating = false;
                    _request = _bundle.LoadAssetAsync(PrimaryAssetPath, Il2CppType.Of<Object>());
                    _startedAt = Time.realtimeSinceStartup;
                }

                if (_request != null && !_request.isDone)
                {
                    if (Time.realtimeSinceStartup - _startedAt >= FallbackWaitTimeoutSeconds)
                        throw new TimeoutException("AssetBundle font load request timed out");
                    return;
                }

                if (!_enumerating)
                {
                    _asset = _request?.asset?.TryCast<TMP_FontAsset>();
                    if (_asset == null)
                    {
                        _enumerating = true;
                        _request = _bundle.LoadAllAssetsAsync(Il2CppType.Of<Object>());
                        _startedAt = Time.realtimeSinceStartup;
                        return;
                    }
                }
                else
                {
                    TMP_FontAsset chosen = null;
                    if (_request?.allAssets == null)
                        throw new IOException("Unable to enumerate font bundle assets");
                    foreach (Object obj in _request.allAssets)
                    {
                        TMP_FontAsset font = obj?.TryCast<TMP_FontAsset>();
                        if (font == null) continue;
                        if (chosen != null) throw new FormatException("Multiple TMP_FontAsset entries in bundle");
                        chosen = font;
                    }
                    _asset = chosen ?? throw new FormatException("Bundle contains no TMP_FontAsset");
                }

                _request = null;
                _asset.hideFlags = HideFlags.HideAndDontSave;
                Object.DontDestroyOnLoad(_asset);
                _bundle.Unload(false);
                _bundle = null;
                _startedAt = Time.realtimeSinceStartup;
            }

            var fallbacks = TMP_Settings.fallbackFontAssets;
            if (fallbacks == null)
            {
                if (Time.realtimeSinceStartup - _startedAt >= FallbackWaitTimeoutSeconds)
                    throw new TimeoutException("TMP_Settings.fallbackFontAssets remained null past timeout");
                return;
            }

            if (!fallbacks.Contains(_asset))
            {
                fallbacks.Add(_asset);
                _registered = true;
            }

            _pending = false;
            Ready = true;
            Failed = false;
            AndroidCore.Log?.Msg($"[GCCanvas] Font ready and registered as TMP fallback: {_asset.name}");
        }
        catch (Exception ex)
        {
            _pending = false;
            Ready = false;
            Failed = true;
            AndroidCore.Log?.Error($"[GCCanvas] Font load failed: {ex}");
            DestroyOwnedAsset();
            CleanupBundleOnly();
            return;
        }

        // The font now belongs to the registered fallback list. A refresh
        // failure must never destroy it while that list still references it.
        TranslationState.OnFontReady();
    }

    internal static void Shutdown()
    {
        _pending = false;
        Ready = false;
        Failed = false;
        try
        {
            if (_registered && _asset != null)
            {
                var fallbacks = TMP_Settings.fallbackFontAssets;
                if (fallbacks != null && fallbacks.Contains(_asset))
                    fallbacks.Remove(_asset);
            }
        }
        catch (Exception ex)
        {
            AndroidCore.Log?.Warning($"[GCCanvas] Font fallback cleanup warning: {ex.Message}");
        }
        _registered = false;
        DestroyOwnedAsset();
        CleanupBundleOnly();
    }

    private static void DestroyOwnedAsset()
    {
        if (_asset != null)
        {
            try { Object.Destroy(_asset); } catch { }
            _asset = null;
        }
    }

    private static void CleanupBundleOnly()
    {
        _request = null;
        if (_bundle != null)
        {
            try { _bundle.Unload(false); } catch { }
            _bundle = null;
        }
    }
}
