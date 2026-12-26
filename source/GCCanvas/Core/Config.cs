using System;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using GCCanvas.Services;
using UnityEngine;

namespace GCCanvas;

public static class Config
{
    public static ConfigEntry<int> FrameRate;

    public static ConfigEntry<bool> ShowFpsInTitle;

    public static ConfigEntry<WindowResizeMode> WindowResizeMode;

    public static ConfigEntry<bool> Translation;

    public static ConfigEntry<bool> ToggleHotkeyEnabled;

    public static ConfigEntry<bool> CgZoomEnabled;

    public static ConfigEntry<bool> ScreenshotHotkeyEnabled;

    public static ConfigEntry<string> UpdateMode;

    public static ConfigEntry<string> TranslationLanguage;

    public static ConfigEntry<bool> AsyncMode;

    public static ConfigEntry<bool> LogUntranslated;

    public static ConfigEntry<string[]> MasterDataTables;

    public static ConfigEntry<string> FontBundlePath;

    public static ConfigEntry<float> NormalAlpha;

    public static ConfigEntry<float> CgModeAlpha;

    public static ConfigEntry<bool> ModifyText;
    public static ConfigEntry<bool> AutoReadability;

    public static ConfigEntry<string> NameTextColorHex;

    public static ConfigEntry<string> MessageTextColorHex;

    public static ConfigEntry<float> FaceDilate;

    public static ConfigEntry<string> OutlineColorHex;

    public static ConfigEntry<float> OutlineWidth;

    public static ConfigEntry<float> OutlineSoftness;

    public static ConfigEntry<float> CharacterSpacing;

    public static ConfigEntry<string> CustomTranslationPath;

    public static Color NameTextColor { get; private set; } = Color.white;


    public static Color MessageTextColor { get; private set; } = Color.white;


    public static Color OutlineColor { get; private set; } = new Color(0.235f, 0.235f, 0.235f);


    public static void Initialize()
    {
        BindAllEntries();
        BindColorEntries();
        BindSettingChangedLog();
    }

    private static void BindAllEntries()
    {
        bool existingConfig = File.Exists(Plugin.ConfigFile.ConfigFilePath);
        FrameRate = Plugin.ConfigFile.Bind<int>("General", "FrameRate", 60, "프레임 제한. 게임 옵션에서 30/60/120/240 FPS를 선택하고 저장할 수 있습니다. 0 이하는 게임 기본값을 따르는 고급 설정입니다.");
        ShowFpsInTitle = Plugin.ConfigFile.Bind<bool>("General", "ShowFpsInTitle", true, "창 제목 표시줄 옆에 실시간 FPS를 표시합니다. 게임 옵션에서 변경하고 저장할 수 있습니다.");
        WindowResizeMode = Plugin.ConfigFile.Bind<WindowResizeMode>("General", "WindowResizeMode", Services.WindowResizeMode.AspectRatio, "창 크기 조절. Off는 꺼짐, AspectRatio는 16:9 비율 유지, Free는 자유 조절입니다.");
        CustomTranslationPath = Plugin.ConfigFile.Bind<string>("Translation", "CustomPath", "", "고급 사용자 번역 폴더의 절대 경로. 비워 두면 BepInEx/plugins/GCCanvas/data를 사용합니다.");
        Translation = Plugin.ConfigFile.Bind<bool>("Translation", "Enabled", true, "대사·Master·UI·이미지 번역 기본 활성화 설정. 게임 옵션에서 변경하고 저장할 수 있습니다.");
        ToggleHotkeyEnabled = Plugin.ConfigFile.Bind<bool>("Translation", "ToggleHotkeyEnabled", true, "F2 키로 한국어↔일본어 원문을 세션 임시 전환합니다. 게임 재시작 시 기본 설정으로 복귀합니다.");
        CgZoomEnabled = Plugin.ConfigFile.Bind<bool>("QoL", "CgZoomEnabled", true, "노벨·메모리에서 휠 위로 확대, 아래로 축소. 확대 중 좌클릭 드래그 이동. 휠클릭/R 초기화, 숫자패드 +/- 보조. 로그는 ↑ 또는 로그 버튼.");
        ScreenshotHotkeyEnabled = Plugin.ConfigFile.Bind<bool>("QoL", "ScreenshotHotkeyEnabled", true, "F12 키로 클린 스크린샷(노벨/CG 씬에서는 UI 자동 숨김)을 Screenshots 폴더에 저장합니다.");
        Plugin.ConfigFile.Bind<int>("General", "SettingsSchema", 1, "GCCanvas 설정 형식");
        LogUntranslated = Plugin.ConfigFile.Bind<bool>("Diagnostics", "LogUntranslated", false, "개발자용 미번역 UI 진단 로그를 기록합니다. 일본어 원문 일부가 로그에 포함됩니다.");
        Services.TranslationDiagnostics.Enabled = LogUntranslated.Value;
        LogUntranslated.SettingChanged += (_, _) => Services.TranslationDiagnostics.Enabled = LogUntranslated.Value;
        UpdateMode = Plugin.ConfigFile.Bind<string>("Updates", "Mode", "stable", "stable 또는 offline. 사용자 자료는 항상 오프라인으로 읽습니다.");
        TranslationLanguage = Plugin.ConfigFile.Bind<string>("Translation", "Language", "ko", "번역 폴더의 locale. 한국어 패키지: ko");
        AsyncMode = Plugin.ConfigFile.Bind<bool>("Translation", "AsyncMode", false, "비동기 대사 로딩. 끄면 시나리오 진입 때 검증된 로컬 대사를 먼저 읽습니다. 서버 응답을 기다리지 않습니다.");
        if (!TomlTypeConverter.CanConvert(typeof(string[])))
        {
            TomlTypeConverter.AddConverter(typeof(string[]), new TypeConverter
            {
                ConvertToString = (object value, Type _) => string.Join(", ", (string[])value),
                ConvertToObject = (string value, Type _) => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            });
        }
        MasterDataTables = Plugin.ConfigFile.Bind<string[]>("Translation.MasterData", "EnabledTables", new string[1] { "*" }, "진단용 Master 번역 테이블 선택. 기본값 *는 전체 활성화입니다. mItems, mUnits처럼 쉼표로 구분하며 빈 값은 전체 비활성화합니다. 대소문자를 구분하고 변경 후에는 게임 재시작을 권장합니다.");
        FontBundlePath = Plugin.ConfigFile.Bind<string>("Translation.Font", "AssetBundlePath", "GCCanvas/fonts/RHR_Medium_GFSAFE_ADH.bundle", "검증된 한국어 TMP 폰트. plugins 기준 상대 경로 또는 절대 경로");
        NormalAlpha = Plugin.ConfigFile.Bind<float>("Message.Window", "NormalAlpha", 0f, "일반 대화창과 화자명 배경 불투명도. 0=투명, 1=불투명. 게임 옵션에서 미리보기 후 저장할 수 있습니다.");
        CgModeAlpha = Plugin.ConfigFile.Bind<float>("Message.Window", "CgModeAlpha", 0f, "CG 대화창 배경 불투명도. 0=투명, 1=불투명. 게임 옵션에서 미리보기 후 저장할 수 있습니다.");
        ModifyText = Plugin.ConfigFile.Bind<bool>("Message.Text", "Modified", true, "대화 글자 가독성 보정. 게임 옵션에서 미리보기 후 설정 저장을 눌러 적용합니다.");
        // Bind uses the default only for a missing key. Preserve a legacy manual OFF.
        AutoReadability = Plugin.ConfigFile.Bind<bool>("Message.Text", "AutoReadability", !existingConfig || ModifyText.Value,
            "일반·CG 대화창 불투명도가 각각 75% 이하일 때 자동으로 가독성을 보정합니다. 끄면 Modified 설정을 따릅니다.");
        NameTextColorHex = Plugin.ConfigFile.Bind<string>("Message.Text", "NameColor", "FFFFFFFF", "화자명 보정 색상. RGB만 적용하고 글자 표시/페이드의 알파는 게임이 제어합니다.");
        MessageTextColorHex = Plugin.ConfigFile.Bind<string>("Message.Text", "MessageColor", "FFFFFFFF", "본문·루비 보정 색상. RGB만 적용하고 글자 표시/페이드의 알파는 게임이 제어합니다.");
        FaceDilate = Plugin.ConfigFile.Bind<float>("Message.Text", "FaceDilate", 0.3f, "고급 글자 굵기 보정. 설정 범위 -1~1.");
        OutlineColorHex = Plugin.ConfigFile.Bind<string>("Message.Text", "OutlineColor", "3A3A3AFF", "고급 글자 외곽선 색상. 16진수 RGB 또는 RGBA 형식.");
        OutlineWidth = Plugin.ConfigFile.Bind<float>("Message.Text", "OutlineWidth", 0.3f, "고급 글자 외곽선 두께. 설정 범위 0~1.");
        OutlineSoftness = Plugin.ConfigFile.Bind<float>("Message.Text", "OutlineSoftness", 0.01f, "고급 글자 외곽선 부드러움. 설정 범위 0~1.");
        CharacterSpacing = Plugin.ConfigFile.Bind<float>("Message.Text", "CharacterSpacing", 0f, "고급 본문 자간. 기본값 0. 가독성 보정이 켜져 있을 때 사용하며 배치는 다음 대사부터 반영합니다. 화자명에는 적용하지 않습니다.");
    }

    private static void BindSettingChangedLog()
    {
        Plugin.ConfigFile.SettingChanged += delegate (object _, SettingChangedEventArgs e)
        {
            ConfigEntryBase changedSetting = e.ChangedSetting;
            if (Services.DialogueSettings.Committing && (changedSetting == NormalAlpha || changedSetting == CgModeAlpha
                || changedSetting == ModifyText || changedSetting == AutoReadability || changedSetting == FrameRate
                || changedSetting == ShowFpsInTitle || changedSetting == WindowResizeMode
                || changedSetting == Translation || changedSetting == ToggleHotkeyEnabled)) return;
            Plugin.Log.LogInfo($"Changed [{changedSetting.Definition.Section}] {changedSetting.Definition.Key}");
            NotificationService.Info("설정 변경", changedSetting.Definition.Key);
        };
    }

    private static void BindColorEntries()
    {
        (ConfigEntry<string>, Action<Color>)[] array = new (ConfigEntry<string>, Action<Color>)[3]
        {
            (NameTextColorHex, delegate(Color c)
            {
				NameTextColor = c;
            }),
            (MessageTextColorHex, delegate(Color c)
            {
				MessageTextColor = c;
            }),
            (OutlineColorHex, delegate(Color c)
            {
				OutlineColor = c;
            })
        };
        for (int i = 0; i < array.Length; i++)
        {
            var (entry, setter) = array[i];
            ParseAndSetColor(entry, setter);
            entry.SettingChanged += delegate
            {
                ParseAndSetColor(entry, setter);
            };
        }
    }

    private static void ParseAndSetColor(ConfigEntry<string> entry, Action<Color> setter)
    {
        Color obj = default(Color);
        if (ColorUtility.TryParseHtmlString(NormalizeHexColor(entry.Value), out obj))
        {
            setter(obj);
        }
    }

    private static string NormalizeHexColor(string hex)
    {
        if (string.IsNullOrEmpty(hex))
        {
            return "#FFFFFF";
        }
        hex = hex.Trim().TrimStart('#');
        return "#" + hex;
    }
}
