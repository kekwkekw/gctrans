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

    internal enum Failure { Patches, Font, Seed }

    internal static void NotifyLoadFailure(Failure cause = Failure.Patches)
    {
        if (_loadFailureShown) return;
        string message = cause switch
        {
            Failure.Font => "한글 글꼴을 불러오지 못했습니다. 게임을 다시 실행하고, 반복되면 모드를 재설치해 주세요.",
            Failure.Seed => "기본 번역을 열 수 없습니다. 저장 공간을 확인하고 최신 모드를 다시 설치해 주세요.",
            _ => "게임의 핵심 번역 패치를 적용하지 못했습니다. 게임과 GCCanvas 버전이 호환되는지 확인해 주세요."
        };
        Logger.Error(message);
        _loadFailureShown = NotificationService.Error("GCCanvas", message);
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
