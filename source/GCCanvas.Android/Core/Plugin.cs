using GCCanvas.Services;

namespace GCCanvas;

internal static class Plugin
{
    internal static TranslationManager Trans { get; set; }
    internal static readonly RuntimeLog Log = new();
    private static bool _loadFailureShown;

    internal sealed class RuntimeLog
    {
        internal void LogInfo(string message) => Logger.Info(message);
        internal void LogWarning(string message) => Logger.Warn(message);
        internal void LogError(string message) => Logger.Error(message);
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
        manager?.Dispose();
    }
}
