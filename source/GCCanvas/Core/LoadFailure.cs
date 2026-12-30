namespace GCCanvas;

internal enum LoadFailure { Other, Patches, Font, Data }

internal static class LoadFailureMessages
{
    internal static string Message(this LoadFailure cause) => cause switch
    {
        LoadFailure.Patches => "게임에 한글 패치를 적용하지 못했습니다. 현재 게임 버전과 호환되는 최신 모드를 확인해 주세요.",
        LoadFailure.Font => "한글 글꼴을 불러오지 못했습니다. 글꼴 경로를 확인하고, 기본 글꼴이라면 모드를 다시 설치해 주세요.",
        LoadFailure.Data => "번역 데이터를 열 수 없습니다. 사용자 번역 경로를 확인하거나 update 패키지로 번역 파일을 복구해 주세요.",
        _ => "한글 패치를 초기화하지 못했습니다. BepInEx/LogOutput.log를 확인해 주세요."
    };
}
