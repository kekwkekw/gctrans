using System;
using System.IO;
using BepInEx;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GCCanvas.Services;

// This service alone owns the native bundle request and our TMP fallback registration.
// Poll on Unity's thread. No asset request is awaited on the translation workers.
internal static class FontService
{
    private const string AssetPath = "assets/font2/variants/rhr_medium_gfsafe_adh.asset";
    private const float LoadTimeoutSeconds = 30f;
    private static AssetBundleRequest _request;
    private static bool _enumerating;
    private static AssetBundle _bundle;
    private static TMP_FontAsset _asset;
    private static bool _registered, _pending;
    private static float _started;
    internal static TMP_FontAsset Asset => _asset;
    internal static bool Ready { get; private set; }
    internal static bool Failed { get; private set; }

    internal static void Begin()
    {
        Shutdown();
        _pending = true;
    }

    internal static void Tick()
    {
        if (!_pending) return;
        try
        {
            if (_asset == null)
            {
                // This player implements LoadFromFile and async asset reads. Some interop
                // overloads compile but only throw MissingMethodException in the player.
                if (_bundle == null)
                {
                    var path = Path.Combine(Paths.PluginPath, Config.FontBundlePath.Value);
                    if (!File.Exists(path)) throw new FileNotFoundException("Font bundle missing");
                    _bundle = AssetBundle.LoadFromFile(path);
                    if (_bundle == null) throw new IOException("Unable to open font bundle");
                    _enumerating = false;
                    _request = _bundle.LoadAssetAsync(AssetPath, Il2CppType.Of<Object>());
                    _started = Time.realtimeSinceStartup;
                }
                if (_request != null && !_request.isDone)
                {
                    if (Time.realtimeSinceStartup - _started >= LoadTimeoutSeconds)
                        throw new TimeoutException("Font bundle load timed out");
                    return;
                }
                if (!_enumerating)
                {
                    _asset = _request?.asset?.TryCast<TMP_FontAsset>();
                    if (_asset == null)
                    {
                        _enumerating = true;
                        _request = _bundle.LoadAllAssetsAsync(Il2CppType.Of<Object>());
                        _started = Time.realtimeSinceStartup;
                        return;
                    }
                }
                else
                {
                    TMP_FontAsset chosen = null;
                    if (_request == null) throw new IOException("Unable to enumerate font bundle");
                    foreach (var obj in _request.allAssets)
                    {
                        var font = obj?.TryCast<TMP_FontAsset>();
                        if (font == null) continue;
                        if (chosen != null) throw new FormatException("Multiple unnamed fonts");
                        chosen = font;
                    }
                    _asset = chosen ?? throw new FormatException("Bundle has no TMP font");
                }
                _request = null;
                _asset.hideFlags = HideFlags.HideAndDontSave;
                Object.DontDestroyOnLoad(_asset);
                _bundle.Unload(false);
                _bundle = null;
                _started = Time.realtimeSinceStartup;
            }
            var fallback = TMP_Settings.fallbackFontAssets;
            if (fallback == null && Time.realtimeSinceStartup - _started < 30f) return;
            if (fallback == null) throw new InvalidOperationException("TMP settings unavailable");
            if (!fallback.Contains(_asset))
            {
                fallback.Add(_asset);
                _registered = true;
            }
            _pending = false;
            Ready = true;
            Logger.Info("[Font] ready: " + _asset.name);
        }
        catch (Exception ex)
        {
            Logger.Error("[Font] Japanese fallback: " + ex.GetType().Name + " " + ex.Message);
            Shutdown();
            Failed = true;
            Plugin.NotifyLoadFailure(LoadFailure.Font);
            return;
        }
        DialogueSettings.ApplyLanguage();
    }

    internal static void Shutdown()
    {
        _pending = Ready = Failed = false;
        try
        {
            if (_bundle != null) _bundle.Unload(_asset == null);
            if (_registered && _asset != null) TMP_Settings.fallbackFontAssets?.Remove(_asset);
        }
        catch (Exception ex) { Logger.Warn("[Font] cleanup: " + ex.GetType().Name + " " + ex.Message); }
        finally { _registered = false; _asset = null; _bundle = null; _request = null; }
    }
}
