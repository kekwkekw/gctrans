using BepInEx.Configuration;
using GCCanvas;
using GCCanvas.Patches;
using GCCanvas.Services;


int assertions = 0;
void Check(bool condition, string message) { assertions++; if (!condition) throw new Exception(message); }
// Invoke the production Unity callback with a lightweight MonoBehaviour adapter.
// Native component registration and actual popup destruction still require game testing.
var updater = new DialogueSettingsUpdater();
var update = (Action)typeof(DialogueSettingsUpdater).GetMethod("Update", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
    .CreateDelegate(typeof(Action), updater);
var directory = Path.Combine(Path.GetTempPath(), "gcmod-dialogue-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
var path = Path.Combine(directory, "GCCanvas.cfg");
try
{
    Plugin.ConfigFile = new ConfigFile(path, false);
    Config.Bind();
    var unrelated = Plugin.ConfigFile.Bind("Other", "Keep", "사용자 설정");
    Plugin.ConfigFile.Save();
    DialogueSettings.Initialize();
    byte[] original = File.ReadAllBytes(path);
    DialogueSettings.Begin();
    DialogueSettings.Preview(false, 0.31f); DialogueSettings.Preview(true, 0.84f);
    DialogueSettings.ToggleReadability(); update();
    Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(original), "Combined preview never writes cfg");
    Check(Config.ModifyText.Value && Config.NormalAlpha.Value == 0.7f && !TextStylePatch.Enabled && VisualPatch.Normal == 0.31f,
        "Live preview changes renderer without changing persisted values");
    DialogueSettings.End();
    Check(TextStylePatch.Enabled && VisualPatch.Normal == 0.7f && VisualPatch.Cg == 0f, "Close restores all previewed settings");

    DialogueSettings.Begin(); DialogueSettings.ToggleReadability(); DialogueSettings.Preview(false, 0.6f);
    Check(DialogueSettings.Commit(), "Combined readability/opacity save succeeds");
    Check(!Config.ModifyText.Value && Config.NormalAlpha.Value == 0.6f && !DialogueSettings.Edit.IsDirty, "Commit accepts all three values");
    Check(Plugin.ConfigFile.SaveOnConfigSet && unrelated.Value == "사용자 설정", "Commit preserves auto-save mode and unrelated value");
    DialogueSettings.ToggleReadability(); DialogueSettings.End();
    Check(!TextStylePatch.Enabled, "Discard after save returns to the new saved baseline");

    DialogueSettings.Begin(); DialogueSettings.ToggleReadability(); DialogueSettings.Preview(true, 0.5f);
    byte[] saved = File.ReadAllBytes(path);
    using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        Check(!DialogueSettings.Commit(), "Real BepInEx Save rejects a locked cfg");
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved), "Failed combined save preserves every byte");
        Check(!Config.ModifyText.Value && Config.CgModeAlpha.Value == 0f, "Failed save rolls back both boolean and numeric config memory");
        update();
        Check(DialogueSettings.Edit.IsDirty && TextStylePatch.Enabled && VisualPatch.Cg == 0.5f, "Failure keeps preview available for retry");
        Check(Plugin.ConfigFile.SaveOnConfigSet && !DialogueSettings.Committing, "Failure restores auto-save and commit flags");
        Check(!Plugin.Log.Errors.Any(x => x.Contains("restore failed")), "Unchanged locked cfg never produces a false restore failure");
    }
    Check(DialogueSettings.Commit(), "Same preview can be saved after unlocking");
    DialogueSettings.End();
    Check(Config.ModifyText.Value && Config.CgModeAlpha.Value == 0.5f && TextStylePatch.Enabled, "Retry persists combined values");

    int notices = NotificationService.Infos, errors = NotificationService.Errors;
    saved = File.ReadAllBytes(path);
    using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) DialogueSettings.ToggleReadability();
    Check(Config.ModifyText.Value && TextStylePatch.Enabled && DialogueSettings.Edit == null,
        "Late readability callback outside options is ignored");
    Check(NotificationService.Infos == notices && NotificationService.Errors == errors && File.ReadAllBytes(path).AsSpan().SequenceEqual(saved),
        "No hidden immediate-save path or save-failure notice outside options");
    DialogueSettings.Preview(false, 0.9f); DialogueSettings.PreviewFrameRate(30); update();
    Check(Config.NormalAlpha.Value == 0.6f && Config.FrameRate.Value == 60 && File.ReadAllBytes(path).AsSpan().SequenceEqual(saved),
        "Late slider/FPS callbacks cannot change saved values");

    DialogueSettings.Begin(); DialogueSettings.ToggleReadability(); DialogueSettings.Preview(false, 0.9f);
    var external = new ConfigFile(path, false);
    external.Bind("Message.Window", "NormalAlpha", 0f).Value = 0.19f;
    external.Bind("Message.Text", "Modified", true).Value = false;
    external.Save();
    Plugin.ConfigFile.Reload(); update();
    Check(!DialogueSettings.Edit.IsDirty && !DialogueSettings.Edit.Readability && DialogueSettings.Edit.Normal == 0.19f,
        "Internal config reload is synchronized by the updater without a hotkey");
    Check(!TextStylePatch.Enabled && VisualPatch.Normal == 0.19f, "Reload immediately reapplies saved display values");
    DialogueSettings.ToggleReadability();
    saved = File.ReadAllBytes(path);
    File.Delete(path);
    Check(!DialogueSettings.Commit() && !Config.ModifyText.Value && DialogueSettings.Edit.IsDirty,
        "Missing snapshot rejects save without accepting the preview");
    File.WriteAllBytes(path, saved);
    Check(DialogueSettings.Commit(), "Save recovers after missing cfg is restored");
    var reread = new ConfigFile(path, false);
    Check(reread.Bind("Other", "Keep", "lost").Value == "사용자 설정", "Unrelated values survive saves, failure, retry and reload");

    // Exercise the actual FPS service and transaction with a native frame-target adapter.
    DialogueSettings.End();
    FrameRateSettings.NativeSettingsApplied();
    Check(UnityEngine.Application.targetFrameRate == 60, "Configured FPS is applied at native settings boundary");
    int calls = Gc.GcOptionData.Calls.Count;
    DialogueSettings.Apply(); DialogueSettings.Apply();
    Check(Gc.GcOptionData.Calls.Count == calls, "Unchanged frame target is not rewritten on unrelated display refresh");
    DialogueSettings.Begin();
    saved = File.ReadAllBytes(path);
    DialogueSettings.PreviewFrameRate(30);
    Check(UnityEngine.Application.targetFrameRate == 30 && Config.FrameRate.Value == 60 && DialogueSettings.Edit.IsDirty,
        "FPS selection previews immediately without updating persisted config memory");
    Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved), "FPS preview never saves cfg");
    DialogueSettings.End();
    Check(UnityEngine.Application.targetFrameRate == 60, "Closing unsaved FPS preview restores saved 60 immediately");

    DialogueSettings.Begin(); DialogueSettings.PreviewFrameRate(30); DialogueSettings.ToggleReadability();
    using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        Check(!DialogueSettings.Commit(), "Combined FPS/readability save rejects file lock");
        Check(Config.FrameRate.Value == 60 && UnityEngine.Application.targetFrameRate == 30 && DialogueSettings.Edit.IsDirty,
            "Save failure rolls cfg back while retaining selected FPS preview for retry");
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved), "Combined FPS failure preserves exact original file");
    }
    Check(DialogueSettings.Commit() && Config.FrameRate.Value == 30 && !DialogueSettings.Edit.IsDirty,
        "FPS and readability save together after lock is released");
    DialogueSettings.PreviewFrameRate(60); DialogueSettings.End();
    Check(UnityEngine.Application.targetFrameRate == 30, "Save then edit then close restores latest saved FPS");
    DialogueSettings.Begin();
    Check(DialogueSettings.Edit.FrameRate == 30, "Reentry loads saved FPS");
    DialogueSettings.End();

    // No hard-coded native FPS: a game's 15 FPS update must survive cancelling a 60 FPS preview.
    Config.FrameRate.Value = 0; DialogueSettings.Reload();
    UnityEngine.Application.targetFrameRate = 15;
    FrameRateSettings.NativeSettingsApplied();
    DialogueSettings.Begin(); DialogueSettings.PreviewFrameRate(60); DialogueSettings.End();
    Check(Config.FrameRate.Value == 0 && UnityEngine.Application.targetFrameRate == 15,
        "Cancel returns an advanced game-default cfg to its actual native target");
    DialogueSettings.Begin(); DialogueSettings.PreviewFrameRate(60);
    UnityEngine.Application.targetFrameRate = 30;
    FrameRateSettings.NativeSettingsApplied();
    Check(UnityEngine.Application.targetFrameRate == 60, "Native settings reapply keeps active 60 FPS draft");
    DialogueSettings.End();
    Check(UnityEngine.Application.targetFrameRate == 30, "Cancelling that draft follows the latest native target");

    Config.FrameRate.Value = 120; DialogueSettings.Reload(); DialogueSettings.Begin();
    DialogueSettings.Preview(false, 0.22f); Check(DialogueSettings.Commit(), "Unrelated edit can save an advanced FPS cfg");
    Check(Config.FrameRate.Value == 120 && DialogueSettings.Edit.FrameRate == 120, "Untouched advanced FPS is not silently rounded to 30 or 60");
    DialogueSettings.PreviewFrameRate(30);
    external = new ConfigFile(path, false);
    external.Bind("General", "FrameRate", 60).Value = 0; external.Save();
    Plugin.ConfigFile.Reload(); update();
    Check(DialogueSettings.Edit.FrameRate == 0 && !DialogueSettings.Edit.IsDirty && UnityEngine.Application.targetFrameRate == 30,
        "Internal reload discards FPS draft and immediately restores game-default target");
    DialogueSettings.End();
    Config.FrameRate.Value = 60; update();
    Check(UnityEngine.Application.targetFrameRate == 60, "External config change applies on main-thread tick");

    DialogueSettings.Begin(); DialogueSettings.Preview(false, 0.81f); DialogueSettings.ToggleReadability();
    saved = File.ReadAllBytes(path);
    int checks = SettingsUiPatch.LifetimeChecks;
    for (int i = 0; i < 30; i++) update();
    Check(DialogueSettings.Edit.IsDirty && VisualPatch.Normal == 0.81f && File.ReadAllBytes(path).AsSpan().SequenceEqual(saved),
        "Idle frames preserve unsaved preview and never write cfg");
    Check(SettingsUiPatch.LifetimeChecks == checks + 30, "The input-free component continues checking popup lifetime every frame");
    SettingsUiPatch.OnCheckLifetime = () => DialogueSettings.End();
    update();
    SettingsUiPatch.OnCheckLifetime = null;
    Check(DialogueSettings.Edit == null && VisualPatch.Normal == Config.NormalAlpha.Value && TextStylePatch.Enabled == Config.ModifyText.Value,
        "Popup lifetime cleanup restores saved display through the updater");
    Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved), "Lifetime cleanup never commits the discarded preview");
    FrameRateSettings.RestoreNative();
    Check(UnityEngine.Application.targetFrameRate == 30, "Unload restores captured native target");
    var restarted = new ConfigFile(path, false);
    Check(restarted.Bind("General", "FrameRate", -1).Value == 60, "A fresh ConfigFile reads the saved FPS");

    // Verify 120/240 FPS UI choices, session-temporary F2 toggle, and persistent Options translation toggle.
    DialogueSettings.Begin();
    DialogueSettings.PreviewFrameRate(120);
    Check(UnityEngine.Application.targetFrameRate == 120 && DialogueSettings.Edit.FrameRate == 120, "120 FPS previews cleanly");
    DialogueSettings.PreviewFrameRate(240);
    Check(UnityEngine.Application.targetFrameRate == 240 && DialogueSettings.Edit.FrameRate == 240, "240 FPS previews cleanly");
    DialogueSettings.End();

    saved = File.ReadAllBytes(path);
    Check(TranslationState.IsEnabled && Config.Translation.Value, "Translation starts enabled");
    TranslationState.ToggleSession();
    Check(!TranslationState.IsEnabled && Config.Translation.Value && TranslationState.SessionOverride == false,
        "F2 session toggle switches to JP without mutating persisted config");
    Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved), "F2 session toggle never writes cfg");
    Check(!TranslationPatch.LastKorean && UiPatch.RefreshCalls > 0,
        "F2 session toggle refreshes display owners immediately");
    TranslationState.ToggleSession();
    Check(TranslationState.IsEnabled && TranslationPatch.LastKorean,
        "Second F2 switches back to KO immediately");

    DisplayForms.Clear();
    DisplayForms.Remember("体力15%増加\n物理","체력15% 증가\n물리");
    Check(DisplayForms.TryGet("体力15%増加\r\n物理",out var dynKo) && dynKo=="체력15% 증가\r\n물리","CRLF retained");
    DialogueSettings.Begin();
    DialogueSettings.ToggleTranslation();
    DialogueSettings.ToggleHotkey();
    Check(!TranslationState.IsEnabled && !TranslationState.ToggleHotkeyEnabled && Config.Translation.Value,
        "Options translation/hotkey toggles preview live without saving");
    Check(DialogueSettings.Commit() && !Config.Translation.Value && !Config.ToggleHotkeyEnabled.Value && TranslationState.SessionOverride == null,
        "Committing Options persists translation/hotkey defaults and clears session override");
    DialogueSettings.End();

    Config.Translation.Value = true; Config.ToggleHotkeyEnabled.Value = true; DialogueSettings.Reload();
    TranslationState.ToggleSession();
    Check(!TranslationState.IsEnabled, "F2 enters JP before opening options");
    DialogueSettings.Begin();
    Check(!TranslationState.IsEnabled && DialogueSettings.Edit.TranslationEnabled && !DialogueSettings.Edit.IsDirty,
        "Open options does not copy active session into saved language");
    DialogueSettings.PreviewFrameRate(Config.FrameRate.Value==120 ? 60 : 120);
    Check(DialogueSettings.Commit() && !TranslationState.IsEnabled && Config.Translation.Value,"FPS save preserves KO and JP override");
    DialogueSettings.End();
    Plugin.ConfigFile.Reload();
    DialogueSettings.Tick();
    Check(!TranslationState.IsEnabled && !TranslationPatch.LastKorean && Config.Translation.Value,"Reload uses same effective language");
    DialogueSettings.Begin();
    TranslationState.ToggleSession();
    Check(TranslationState.IsEnabled && !DialogueSettings.Edit.IsDirty, "F2 in options only changes session");
    DialogueSettings.End();
    DisplayForms.Clear();
    DisplayForms.Remember("A","가"); DisplayForms.Remember("A","나");
    Check(!DisplayForms.TryGet("A", out _),"Never guess ambiguous formatted labels");

    // Verify bounded shop / exchange / coupon / period rules in UiTextLookup.
    var emptyDict = new Dictionary<string, string>(StringComparer.Ordinal);
    Check(UiTextLookup.TryTranslate(emptyDict, "20%OFF(上限金額1,500pt)", out var t1) && t1 == "20% OFF (최대 1,500pt)", "Shop percent-off cap rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "500pt(上限金額3,000pt)", out var t2) && t2 == "500pt (최대 3,000pt)", "Shop point-off cap rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "500お得!", out var t3) && t3 == "500 이득!", "Shop save-amount rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "利用可能なクーポン3件", out var t4) && t4 == "이용 가능한 쿠폰 3장", "Shop available coupons rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "1,000 pt利用可能", out var t5) && t5 == "1,000pt 이용 가능", "Shop point usable rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "【期間 : 2026/12/31 23:59まで】", out var t6) && t6 == "[기간: 2026/12/31 23:59까지]", "Shop bracket period rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "使用期限 2026/12/31 23:59", out var t7) && t7 == "사용 기한 2026/12/31 23:59", "Shop labeled deadline rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "受取期間 残り3日12時間", out var t8) && t8 == "수령 기간 3일 12시간 남음", "Shop labeled remaining rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "1/日", out var t9) && t9 == "1/일", "Shop per-day rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "毎日3回", out var t10) && t10 == "매일 3회", "Shop daily count rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "所持数 120", out var t11) && t11 == "보유 수 120", "Shop owned count rule");
    Check(UiTextLookup.TryTranslate(emptyDict, "예정석 팩を購入しますか？", out var t12) && t12 == "예정석 팩을 구매하시겠습니까?", "Shop buy confirm with batchim");
    Check(UiTextLookup.TryTranslate(emptyDict, "프리미엄 상자を購入しますか？", out var t13) && t13 == "프리미엄 상자를 구매하시겠습니까?", "Shop buy confirm without batchim");
    Check(UiTextLookup.TryTranslate(emptyDict, "황금 열쇠と交換します。\nよろしいですか？", out var t14) && t14 == "황금 열쇠와 교환합니다.\n진행하시겠습니까?", "Shop exchange confirm");
    Check(UiTextLookup.TryTranslate(emptyDict, "<color=#FF0000>・1,000pt以上ご購入の場合</color>\n<color=#FF0000>・お一人様1回限り</color>", out var t15)
        && t15 == "<color=#FF0000>・1,000pt 이상 구매 시</color>\n<color=#FF0000>・1인당 1회 한정</color>", "Shop coupon bullet block rule");
    Check(!UiTextLookup.TryTranslate(emptyDict, "日本語アイテムを購入しますか？", out _), "Shop confirm rule leaves untranslated JP item names untouched");

    Console.WriteLine($"Production dialogue settings with BepInEx/file-lock/toggle/shop checks passed: {assertions}");
}
finally
{
    if (File.Exists(path)) File.Delete(path);
    Directory.Delete(directory);
}
