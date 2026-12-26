using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using DMM.OLG.Unity.Engine;
using GCCanvas.Patches;
using GCCanvas.Services;
using TMPro;
using UnityEngine;

namespace GCCanvas;

[BepInIncompatibility("GCMod")]
[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public class Plugin : BasePlugin
{
    private const int HttpTimeoutSeconds = 60;

    private const int PooledConnectionLifetimeMinutes = 5;

    private const int PooledConnectionIdleTimeoutMinutes = 2;

    private static HttpClient _httpClient;
    private static bool _loadFailureShown;

    public static ConfigFile ConfigFile;

    public new static ManualLogSource Log;

    public static MonoBehaviour Instance;

    public static MonoBehaviour InputHost;

    public static TranslationManager Trans;

    public override void Load()
    {
        Log = ((BasePlugin)this).Log;
        if (File.Exists(Path.Combine(Paths.PluginPath, "GCMod", "GCMod.dll")))
        {
            const string message = "GCMod.dll과 GCCanvas.dll이 함께 설치되어 있습니다. GCMod.dll을 제거하거나 Setup.exe(migrate)로 이관하세요.";
            Log.LogError(message);
            throw new InvalidOperationException(message);
        }
        _loadFailureShown = false;
        try
        {
            ConfigFile = ((BasePlugin)this).Config;
            Log.LogInfo("GCCanvas Korean " + MyPluginInfo.PLUGIN_VERSION);
            GCCanvas.Config.Initialize();
            DialogueSettings.Initialize();
            Log.LogInfo("[SettingsUI] Runtime rebuild / display-only Master translation");
            Log.LogInfo("[Canvas] "+MyPluginInfo.Build+" / independent runtime");
            Instance = (MonoBehaviour)(object)((BasePlugin)this).AddComponent<DialogueSettingsUpdater>();
            FontService.Begin();
            WindowTitleService.Initialize();
            InputHost = (MonoBehaviour)(object)((BasePlugin)this).AddComponent<HotkeyAndQolController>();
            Initialize();
            PatchManager.Initialize();
            WindowResizeService.Initialize();
            Trans.Initialize();
        }
        catch
        {
            try
            {
                Unload();
            }
            catch (Exception cleanupError)
            {
                Log.LogWarning("Cleanup after GCCanvas load failure failed: " + cleanupError);
            }
            _loadFailureShown = false;
            NotifyLoadFailure();
            throw;
        }
    }

    internal static void NotifyLoadFailure()
    {
        if (_loadFailureShown)
        {
            return;
        }
        try
        {
            _loadFailureShown = NotificationService.Error("GCCanvas", "한글 패치 로드 중 오류가 발생했습니다. BepInEx/LogOutput.log를 확인해 주세요.");
        }
        catch (Exception notificationError)
        {
            Log.LogWarning("Could not display the GCCanvas load failure notification: " + notificationError.Message);
        }
    }

    private static void Initialize()
    {
        _httpClient = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Brotli | DecompressionMethods.Deflate,
            PooledConnectionLifetime = TimeSpan.FromMinutes(PooledConnectionLifetimeMinutes),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(PooledConnectionIdleTimeoutMinutes)
        })
        {
            Timeout = TimeSpan.FromSeconds(HttpTimeoutSeconds)
        };
        Trans = new TranslationManager(() =>
        {
            string custom = GCCanvas.Config.CustomTranslationPath.Value;
            bool personal = !string.IsNullOrWhiteSpace(custom);
            string root = personal ? custom : Path.Combine(Paths.PluginPath, MyPluginInfo.PLUGIN_NAME, "data");
            string cache = Path.Combine(Path.Combine(Paths.BepInExRootPath, "cache"), MyPluginInfo.PLUGIN_NAME, "v1");
            // Preview builds never consume a live channel or change the saved preference.
            string mode = MyPluginInfo.Build == MyPluginInfo.PLUGIN_VERSION ? GCCanvas.Config.UpdateMode.Value : "preview";
            return new TranslationCache(mode, root, GCCanvas.Config.TranslationLanguage.Value,
                _httpClient, cache, personal);
        });
        GCCanvas.Config.MasterDataTables.SettingChanged += OnDataChanged;
    }

    private static void OnDataChanged(object sender, EventArgs e) => Trans?.Refresh();

    public override bool Unload()
    {
        if (!PatchManager.Uninstall())
        {
            Log.LogWarning((object)"Some patch owners could not be unloaded");
            return false;
        }
        WindowTitleService.Shutdown();
        WindowResizeService.Shutdown();
        Trans?.Dispose();
        Trans = null;
        if (GCCanvas.Config.MasterDataTables != null) GCCanvas.Config.MasterDataTables.SettingChanged -= OnDataChanged;
        DialogueSettings.Shutdown();
        _httpClient?.Dispose();
        _httpClient = null;
        if ((UnityEngine.Object)(object)InputHost != (UnityEngine.Object)null)
        {
            UnityEngine.Object.Destroy((UnityEngine.Object)(object)InputHost);
        }
        InputHost = null;
        if ((UnityEngine.Object)(object)Instance != (UnityEngine.Object)null)
        {
            UnityEngine.Object.Destroy((UnityEngine.Object)(object)Instance);
        }
        Instance = null;
        NotificationService.Clear();
        FontService.Shutdown();
        return true;
    }
}
