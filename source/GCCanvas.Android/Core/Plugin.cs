using GCCanvas.Services;

namespace GCCanvas;

internal static class Plugin
{
    internal static TranslationManager Trans { get; set; }
    internal static readonly RuntimeLog Log = new();
    private static bool _loadFailureShown;
    private static bool _signatureFailureShown;

    internal sealed class RuntimeLog
    {
        internal void LogInfo(string message) => Logger.Info(message);
        internal void LogWarning(string message) => Logger.Warn(message);
        internal void LogError(string message) => Logger.Error(message);
    }

    internal static void NotifySignatureFailure()
    {
        if (_signatureFailureShown) return;
        const string message = "게임 버전 변경으로 서명 우회 패치를 적용하지 못했습니다. 최신 GCCanvas 업데이트를 확인해 주세요.";
        Log.LogWarning(message);
        _signatureFailureShown = NotificationService.Error("GCCanvas", message);
    }

    internal static void NotifyLoadFailure()
    {
        if (!_loadFailureShown)
            _loadFailureShown = NotificationService.Error("GCCanvas", "한글 패치를 불러오지 못했습니다. LemonLoader 로그를 확인해 주세요.");
    }

    internal static void Shutdown()
    {
        var manager = Trans;
        Trans = null;
        _loadFailureShown = false;
        _signatureFailureShown = false;
        manager?.Dispose();
    }
}
