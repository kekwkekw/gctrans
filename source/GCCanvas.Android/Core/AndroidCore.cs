using System;
using System.IO;
using GCCanvas.Patches;
using GCCanvas.Services;
using MelonLoader;
using MelonLoader.Utils;

[assembly: MelonInfo(
    typeof(GCCanvas.AndroidCore),
    GCCanvas.MyPluginInfo.PLUGIN_NAME,
    GCCanvas.MyPluginInfo.PLUGIN_VERSION,
    GCCanvas.ModInfo.Author
)]
[assembly: HarmonyDontPatchAll]

namespace GCCanvas;

/// <summary>
/// GCCanvas.Android runtime entry (Unity 6000.3.8f1 + LemonLoader .4 + net10.0).
/// Links PC GCCanvas 1.0.11 pure Services unmodified, embeds Unity 6 Android font and core data-stable starter seed,
/// and excludes legacy Utility.dll dependencies.
/// </summary>
public sealed class AndroidCore : MelonMod
{
    internal static MelonLogger.Instance Log { get; private set; }
    internal static string UserDataRoot { get; private set; }
    private bool _corePatchesOk;
    private bool _running;
    private bool _receiptDispatched;

    public override void OnInitializeMelon()
    {
        Log = LoggerInstance;
        Logger.InfoSink = msg => Log?.Msg(msg);
        Logger.WarnSink = msg => Log?.Warning(msg);
        Logger.ErrorSink = msg => Log?.Error(msg);
        _receiptDispatched = false;
        try
        {
            UserDataRoot = Path.Combine(MelonEnvironment.UserDataDirectory, MyPluginInfo.PLUGIN_NAME);
            Directory.CreateDirectory(UserDataRoot);
            Config.Initialize(UserDataRoot);
            DialogueSettings.Initialize();
            FontService.Begin(FontPack.Resolve(UserDataRoot));
            Plugin.Trans = new TranslationManager(UserDataRoot);
            _corePatchesOk = PatchManager.Initialize();
            Plugin.Trans.Initialize();
            _running = true;
            Log.Msg($"[GCCanvas] {MyPluginInfo.Build} initialized, core patches={_corePatchesOk}");
        }
        catch (Exception ex)
        {
            Log?.Error($"[GCCanvas] Initialization failed: {ex}");
            StopRuntime();
            ReceiptBridge.SetCdnState("deferred");
            Report(false);
        }
    }

    private void Report(bool success)
    {
        _receiptDispatched = true;
        ReceiptBridge.Initialized(success);
    }

    public override void OnUpdate()
    {
        if (_running)
        {
            FontService.Tick();
            Plugin.Trans.Tick();
            if (!_receiptDispatched && (!_corePatchesOk || FontService.Failed || Plugin.Trans.SeedFailed ||
                (FontService.Ready && Plugin.Trans.SeedLoaded)))
            {
                bool ready = FontService.Ready && _corePatchesOk && Plugin.Trans.SeedLoaded;
                if (!ready) Plugin.NotifyLoadFailure(!_corePatchesOk ? Plugin.Failure.Patches :
                    FontService.Failed ? Plugin.Failure.Font : Plugin.Failure.Seed);
                Report(ready);
            }
            FrameRateSettings.CheckDisplay();
            DialogueSettings.Tick();
            ImagePatch.Tick();
            BattlePanel.Tick();
            NotificationService.Tick();
        }
        ReceiptBridge.Tick();
    }

    private void StopRuntime()
    {
        _running = false;
        _corePatchesOk = false;
        static void Cleanup(Action action)
        {
            try { action(); }
            catch (Exception ex) { Logger.Error($"Shutdown failed in {action.Method.Name}: {ex}"); }
        }
        Cleanup(() =>
        {
            if (!PatchManager.Uninstall()) Logger.Error("Some Harmony owners could not be removed");
        });
        Cleanup(Plugin.Shutdown);
        Cleanup(DialogueSettings.Shutdown);
        Cleanup(NotificationService.Clear);
        Cleanup(FontService.Shutdown);
    }

    public override void OnDeinitializeMelon()
    {
        try { StopRuntime(); }
        finally
        {
            ReceiptBridge.Shutdown();
            Logger.InfoSink = Logger.WarnSink = Logger.ErrorSink = null;
            Log = null;
            UserDataRoot = null;
        }
    }
}
