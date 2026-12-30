using BepInEx.Configuration;
using GCCanvas;
using GCCanvas.Patches;
using GCCanvas.Services;
using DMM.OLG.Unity.Extensions.Novel;
using TMPro;
using UnityEngine;


int assertions = 0;
void Check(bool condition, string message) { assertions++; if (!condition) throw new Exception(message); }

WindowResizeMathTests.Run(Check);
var resizeDraft = new DialogueEditSession(0, 0, ReadabilityMode.Auto);
Check(resizeDraft.WindowResizeMode == WindowResizeMode.Off && !resizeDraft.IsDirty, "Legacy constructor defaults to Off");
resizeDraft.SetWindowResizeMode(WindowResizeMode.AspectRatio);
Check(resizeDraft.IsDirty && resizeDraft.SavedWindowResizeMode == WindowResizeMode.Off, "Resize preview only changes the draft");
resizeDraft.Accept();
Check(!resizeDraft.IsDirty && resizeDraft.SavedWindowResizeMode == WindowResizeMode.AspectRatio, "Accept saves the resize mode");
resizeDraft.SetWindowResizeMode(WindowResizeMode.Free);
resizeDraft.Discard();
Check(!resizeDraft.IsDirty && resizeDraft.WindowResizeMode == WindowResizeMode.AspectRatio, "Discard restores the accepted mode");
bool invalidRejected = false;
try { resizeDraft.SetWindowResizeMode((WindowResizeMode)99); }
catch (ArgumentOutOfRangeException) { invalidRejected = true; }
Check(invalidRejected && !resizeDraft.IsDirty, "Undefined resize mode is rejected without changing the draft");
resizeDraft.Reload(0, 0, ReadabilityMode.Auto);
Check(resizeDraft.WindowResizeMode == WindowResizeMode.Off && !resizeDraft.IsDirty, "Legacy Reload defaults to Off");

var motion = new LanguageToastMotion();
motion.Show(0);
Check(motion.Y == 76, "F2 starts outside the top edge");
motion.Tick(.05f, .05f);
float initialY = motion.Y;
motion.Show(.05f);
Check(motion.Y == initialY, "Repress during entry leaves position unchanged");
motion.Tick(.1f, .05f);
motion.Tick(.11f, .01f);
Check(Math.Abs(motion.Y - (-4.5f)) < .001f, "Halfway through cubic entry only 1/8 distance remains");
motion.Tick(.16f, .05f);
motion.Tick(.21f, .05f);
motion.Tick(.221f, .011f);
Check(motion.Y == -16, "Entry finishes after 220ms");
motion.Show(1f);
Check(motion.Tick(2.19f, .05f) && motion.Y == -16, "Repress resets the 1.2s hold");
motion.Tick(2.25f, .05f);
motion.Tick(2.3f, .05f);
Check(Math.Abs(motion.Y - (-4.5f)) < .001f, "Halfway through cubic exit only 1/8 distance traveled");
float turnY = motion.Y;
motion.Show(2.3f);
Check(motion.Y == turnY, "Exit reversal starts at current Y");
motion.Tick(2.32f, .02f);
Check(motion.Y < turnY && motion.Y > -16, "Exit reversal moves toward the hold position");
motion.Tick(2.328f, .008f);
Check(motion.Y == -16, "One eighth of the distance takes one eighth of the entry time");
Check(motion.Tick(4f, 1.672f) && motion.Y < 0, "Delta cap prevents a spike skipping the exit");
motion.Tick(4.05f, .05f);
motion.Tick(4.1f, .05f);
Check(!motion.Tick(4.15f, .05f) && motion.Y == 76, "Exit deactivates offscreen after 200ms");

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
    foreach (var (modified, auto, expected) in new (bool, bool?, bool)[]
        { (false, null, false), (true, null, true), (false, true, true), (true, false, false), (false, false, false) })
    {
        File.WriteAllText(path, $"[Message.Text]\nModified = {modified}\n" +
            (auto.HasValue ? $"AutoReadability = {auto}\n" : "# AutoReadability = true\n[Other]\nAutoReadability = true\n"));
        Plugin.ConfigFile = new ConfigFile(path, false);
        Config.Initialize();
        Check(Config.AutoReadability.Value == expected && Config.ModifyText.Value == modified,
            $"Migration respects explicit settings (Modified={modified}, Auto={auto})");
        Check(new ConfigFile(path, false).Bind("Message.Text", "AutoReadability", !expected).Value == expected,
            "Migration persists on first bind");
        File.Delete(path);
    }
    Plugin.ConfigFile = new ConfigFile(path, false);
    Config.Initialize();
    Check(Config.AutoReadability.Value && Config.ModifyText.Value, "Fresh config starts in Auto");
    Config.NormalAlpha.Value = 0.7f;
    var unrelated = Plugin.ConfigFile.Bind("Other", "Keep", "사용자 설정");
    Plugin.ConfigFile.Save();
    File.AppendAllText(path, "\n[External]\nUnbound = 보존\n");
    DialogueSettings.Initialize();
    byte[] original = File.ReadAllBytes(path);
    DialogueSettings.Begin();
    var draft = DialogueSettings.Edit;
    Check(draft.WindowResizeMode == WindowResizeMode.AspectRatio, "PC config defaults to AspectRatio");
    DialogueSettings.PreviewWindowResizeMode(WindowResizeMode.Free);
    Check(DialogueSettings.CurrentWindowResizeMode == WindowResizeMode.Free && draft.IsDirty &&
        Config.WindowResizeMode.Value == WindowResizeMode.AspectRatio, "Live resize preview leaves config unchanged");
    draft.Discard();
    Check(draft.Readability == ReadabilityMode.Auto && !draft.IsDirty, "Initial draft uses persisted mode");
    foreach (float alpha in new[] { .74f, .75f, .75000006f, .754f, .756f, .76f, 1f })
    {
        DialogueSettings.Preview(false, alpha);
        DialogueSettings.Preview(true, 1 - alpha);
        Check(DialogueSettings.ReadabilityEnabled == (alpha < .755f) && DialogueSettings.IsReadabilityEnabled(true),
            $"Normal auto threshold rounds {alpha} independently of CG");
    }
    DialogueSettings.Preview(false, 0);
    DialogueSettings.Preview(true, .76f);
    Check(DialogueSettings.ReadabilityEnabled && !DialogueSettings.IsReadabilityEnabled(true), "Inverse mixed mode");
    DialogueSettings.Preview(true, .75f);
    Check(DialogueSettings.IsReadabilityEnabled(true), "CG includes 75%");
    DialogueSettings.Preview(false, 1);
    DialogueSettings.Preview(true, 0);
    Check(!DialogueSettings.IsReadabilityEnabled(false) && DialogueSettings.IsReadabilityEnabled(true), "Normal 100%, CG 0%");

    var speaker = new TextMeshProUGUI { fontSharedMaterial = new Material(), color = new Color(.1f, 0, 0) };
    var message = new EventMessage { MessageName = speaker };
    var parser = new EventText { Parent = message, fontSpacing = 3f };
    var normal = new Gc.EventMessageParentFrame { name = "NormalFrame", Message = new() { eventText = parser } };
    var cg = new Gc.EventMessageParentFrame { name = "CgModeFrame", Message = new() { eventText = parser } };
    message.parentFrames = [cg, normal];
    message.CurrentParentFrame = normal;
    var glyph = new TextMeshProUGUI { fontSharedMaterial = new Material(), color = new Color(.2f, 0, 0, .4f) };
    var ruby = new TextMeshProUGUI { fontSharedMaterial = new Material(), color = new Color(.3f, 0, 0, .5f) };
    var go = new GameObject();
    go.Texts.AddRange([glyph, ruby]);
    TextStylePatch.AfterName(message);
    TextStylePatch.PrepareText(parser);
    TextStylePatch.AfterLetter(parser, go, glyph);
    Check(speaker.color.r == .1f && glyph.color.r == .2f && ruby.color.r == .3f && parser.fontSpacing == 3,
        "Normal window stays native even when listed second");
    message.CurrentParentFrame = cg;
    TextStylePatch.AfterParentFrame(message);
    Check(speaker.color.r == 1 && glyph.color.r == 1 && ruby.color.r == 1 && parser.fontSpacing == 0,
        "Parent switch immediately restyles speaker, pooled glyph, ruby and spacing");
    message.CurrentParentFrame = normal;
    TextStylePatch.AfterFrame(message);
    Check(speaker.color.r == .1f && glyph.color.r == .2f && ruby.color.r == .3f && parser.fontSpacing == 3
        && glyph.color.a == .4f && ruby.color.a == .5f, "Frame switch restores native values without losing fades");
    normal.Message.eventText = new EventText { Parent = message, fontSpacing = 4 };
    TextStylePatch.PrepareText(normal.Message.eventText);
    TextStylePatch.AfterFrame(message);
    Check(parser.fontSpacing == 0 && normal.Message.eventText.fontSpacing == 4 && glyph.color.r == 1 && speaker.color.r == .1f,
        "Distinct parsers keep their own window mode even when another frame is current");
    var auxiliary = new EventText { parent = cg, fontSpacing = 6 };
    TextStylePatch.PrepareText(auxiliary);
    Check(auxiliary.fontSpacing == 0, "Detached parser follows its CG display parent");
    auxiliary.parent = normal;
    TextStylePatch.AfterFrame(message);
    Check(auxiliary.fontSpacing == 6, "Reparenting the parser restores normal spacing");
    // 1.0.8 P2-5: EventText.UnUseLetters bulk pool return restores tracked glyphs and tolerates null entries.
    var bulkLetters = new Il2CppSystem.Collections.Generic.List<EventText.Letter>();
    bulkLetters.Add(null);
    bulkLetters.Add(new EventText.Letter { g = null });
    bulkLetters.Add(new EventText.Letter { g = go });
    TextStylePatch.ReleaseLetters(bulkLetters);
    Check(glyph.color.r == .2f && ruby.color.r == .3f, "ReleaseLetters did not restore pooled glyph/ruby colors");
    TextStylePatch.ReleaseLetters(null);
    TextStylePatch.Clear();
    Check(parser.fontSpacing == 3 && ruby.color.r == .3f, "Cleanup restores CG styles");

    DialogueSettings.CycleReadability();
    DialogueSettings.Preview(true, 1);
    Check(draft.Readability == ReadabilityMode.On && DialogueSettings.ReadabilityEnabled && DialogueSettings.IsReadabilityEnabled(true),
        "Manual On ignores 100% opacity");
    DialogueSettings.Preview(false, 0); DialogueSettings.Preview(true, 0);
    Check(draft.Readability == ReadabilityMode.On, "Opacity reset preserves manual On");
    DialogueSettings.CycleReadability();
    DialogueSettings.Preview(false, 1); DialogueSettings.Preview(true, 1);
    DialogueSettings.Preview(false, 0); DialogueSettings.Preview(true, 0);
    Check(draft.Readability == ReadabilityMode.Off && !DialogueSettings.ReadabilityEnabled && !DialogueSettings.IsReadabilityEnabled(true),
        "Opacity reset preserves manual Off");
    DialogueSettings.CycleReadability();
    Check(draft.Readability == ReadabilityMode.Auto && DialogueSettings.ReadabilityEnabled && DialogueSettings.IsReadabilityEnabled(true),
        "Auto at reset opacity enables both frames");
    draft.CycleReadability();
    draft.Discard();
    Check(draft.Readability == ReadabilityMode.Auto && !draft.IsDirty, "Discard restores Auto and both sliders");
    DialogueSettings.Preview(false, 0.31f); DialogueSettings.Preview(true, 0.84f);
    DialogueSettings.CycleReadability(); DialogueSettings.CycleReadability(); update();
    Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(original), "Combined preview never writes cfg");
    Check(Config.ModifyText.Value && Config.NormalAlpha.Value == 0.7f && !DialogueSettings.ReadabilityEnabled && VisualPatch.Normal == 0.31f,
        "Live preview changes renderer without changing persisted values");
    DialogueSettings.End();
    Check(DialogueSettings.ReadabilityEnabled && VisualPatch.Normal == 0.7f && VisualPatch.Cg == 0f, "Close restores all previewed settings");

    DialogueSettings.Begin(); DialogueSettings.CycleReadability(); DialogueSettings.CycleReadability(); DialogueSettings.Preview(false, 0.6f);
    int beforeCommit = NotificationService.Infos;
    Check(DialogueSettings.Commit(), "Combined readability/opacity save failed " + Plugin.Log.Errors.LastOrDefault());
    Check(!Config.AutoReadability.Value && !Config.ModifyText.Value && Config.NormalAlpha.Value == 0.6f && !DialogueSettings.Edit.IsDirty,
        "Manual Off commits both flags and opacity");
    Check(beforeCommit == NotificationService.Infos, "Commit suppresses config notifications for both flags");
    Check(Plugin.ConfigFile.SaveOnConfigSet && unrelated.Value == "사용자 설정", "Commit preserves auto-save mode and unrelated value");
    DialogueSettings.CycleReadability(); DialogueSettings.End();
    Check(!DialogueSettings.ReadabilityEnabled, "Discard after save returns to the new saved baseline");

    DialogueSettings.Begin(); DialogueSettings.CycleReadability(); DialogueSettings.Preview(true, 0.5f);
    DialogueSettings.PreviewWindowResizeMode(WindowResizeMode.Free);
    byte[] saved = File.ReadAllBytes(path);
    using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        Check(!DialogueSettings.Commit(), "Atomic replacement rejects a locked cfg");
        Check(Config.WindowResizeMode.Value == WindowResizeMode.AspectRatio &&
            DialogueSettings.CurrentWindowResizeMode == WindowResizeMode.Free, "Failed commit rolls back resize config and retains preview");
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved), "Failed combined save preserves every byte");
        Check(!Config.AutoReadability.Value && !Config.ModifyText.Value && Config.CgModeAlpha.Value == 0f,
            "Failed save rolls back both mode flags and numeric config memory");
        update();
        Check(DialogueSettings.Edit.IsDirty && DialogueSettings.ReadabilityEnabled && VisualPatch.Cg == 0.5f, "Failure keeps preview available for retry");
        Check(Plugin.ConfigFile.SaveOnConfigSet && !DialogueSettings.Committing, "Failure restores auto-save and commit flags");
        Check(!Directory.EnumerateFiles(directory, "*.tmp").Any(), "Failed save removes its staging file");
    }
    Check(DialogueSettings.Commit(), "Same preview can be saved after unlocking");
    DialogueSettings.End();
    var retry = new ConfigFile(path, false);
    Check(retry.Bind("General", "WindowResizeMode", WindowResizeMode.Off).Value == WindowResizeMode.Free,
        "ConfigFileSnapshot writes Free with the other settings after retry");
    Check(retry.Bind("Message.Text", "AutoReadability", false).Value && retry.Bind("Message.Text", "Modified", false).Value
        && retry.Bind("Message.Window", "CgModeAlpha", 0f).Value == .5f, "Retry writes both flags and slider in one file");
    Check(retry.Bind("External", "Unbound", "lost").Value == "보존", "Atomic save preserves unbound user settings");
    Check(Config.AutoReadability.Value && Config.ModifyText.Value && Config.CgModeAlpha.Value == 0.5f && DialogueSettings.ReadabilityEnabled,
        "Retry persists Auto and opacity");

    int notices = NotificationService.Infos, errors = NotificationService.Errors;
    saved = File.ReadAllBytes(path);
    using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)) DialogueSettings.CycleReadability();
    Check(Config.ModifyText.Value && DialogueSettings.ReadabilityEnabled && DialogueSettings.Edit == null,
        "Late readability callback outside options is ignored");
    Check(NotificationService.Infos == notices && NotificationService.Errors == errors && File.ReadAllBytes(path).AsSpan().SequenceEqual(saved),
        "No hidden immediate-save path or save-failure notice outside options");
    DialogueSettings.Preview(false, 0.9f); DialogueSettings.PreviewFrameRate(30); update();
    Check(Config.NormalAlpha.Value == 0.6f && Config.FrameRate.Value == 60 && File.ReadAllBytes(path).AsSpan().SequenceEqual(saved),
        "Late slider/FPS callbacks cannot change saved values");

    DialogueSettings.Begin(); DialogueSettings.CycleReadability(); DialogueSettings.Preview(false, 0.9f);
    var external = new ConfigFile(path, false);
    external.Bind("Message.Window", "NormalAlpha", 0f).Value = 0.19f;
    external.Bind("Message.Text", "Modified", true).Value = false;
    external.Bind("Message.Text", "AutoReadability", true).Value = false;
    external.Save();
    Plugin.ConfigFile.Reload(); update();
    Check(!DialogueSettings.Edit.IsDirty && DialogueSettings.Edit.Readability == ReadabilityMode.Off && DialogueSettings.Edit.Normal == 0.19f,
        "Internal config reload is synchronized by the updater without a hotkey");
    Check(!DialogueSettings.ReadabilityEnabled && VisualPatch.Normal == 0.19f, "Reload immediately reapplies saved display values");
    Config.AutoReadability.Value = true; update();
    Check(DialogueSettings.Edit.Readability == ReadabilityMode.Auto && DialogueSettings.ReadabilityEnabled,
        "Changing AutoReadability alone reloads a previously manual Off draft");
    Config.AutoReadability.Value = false; update();
    DialogueSettings.CycleReadability();
    saved = File.ReadAllBytes(path);
    File.Delete(path);
    Check(DialogueSettings.Commit() && File.Exists(path) && Config.ModifyText.Value && !DialogueSettings.Edit.IsDirty,
        "Deleted cfg is recreated atomically from live bound entries");
    var reread = new ConfigFile(path, false);
    Check(reread.Bind("Message.Text", "Modified", false).Value && reread.Bind("Other", "Keep", "lost").Value == "사용자 설정",
        "Unrelated values survive saves, failure, retry, deletion recovery and reload");

    Check(FrameRateSettings.Resolve(240, 30, false, true) == 30, "No native tracking, no FPS override");
    Check(FrameRateSettings.Resolve(120, 15, true, false) == 60, "Loading guard failure caps high targets");
    Check(FrameRateSettings.Resolve(30, 60, true, false) == 30, "Lower request survives loading guard failure");
    Check(FrameRateSettings.Resolve(240, 30, true, true) == 240, "High requests survive idle refresh rates");
    Check(FrameRateSettings.Resolve(0, 15, true, true) == 15, "Native mode preserves 15");
    Check(FrameRateSettings.Resolve(-1, 30, true, true) == 30, "Invalid request uses native rate");
    Check(FrameRateSettings.Resolve(120, 60, true, true) == 120, "Desktop high frame rate allowed");
    FrameRateSettings.Configure(false, false);
    UnityEngine.Application.targetFrameRate = 30;
    FrameRateSettings.Apply();
    Check(UnityEngine.Application.targetFrameRate == 30, "Disabled tracking preserves native target");
    FrameRateSettings.Configure(true, true);
    FrameRateSettings.NativeSettingsApplied();
    Check(UnityEngine.Application.targetFrameRate == 60, "Ready patches enable configured frame rate");
    FrameRateSettings.Configure(false, false);
    Check(UnityEngine.Application.targetFrameRate == 30, "Losing tracking restores native target");
    FrameRateSettings.Configure(true, true);
    UnityEngine.Application.targetFrameRate = 30;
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

    DialogueSettings.Begin(); DialogueSettings.PreviewFrameRate(30); DialogueSettings.CycleReadability();
    using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
        Check(!DialogueSettings.Commit(), "Combined FPS/readability save rejects file lock");
        Check(Config.FrameRate.Value == 60 && UnityEngine.Application.targetFrameRate == 30 && DialogueSettings.Edit.IsDirty,
            "Save failure rolls cfg back while retaining selected FPS preview for retry");
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved), "Combined FPS failure preserves exact original file");
    }
    Check(DialogueSettings.Commit() && Config.FrameRate.Value == 30 && !DialogueSettings.Edit.IsDirty,
        "FPS and readability save together after lock is released");
    Check(!Config.AutoReadability.Value && Config.ModifyText.Value, "Manual On persists independently of Auto");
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

    DialogueSettings.Begin(); DialogueSettings.Preview(false, 0.81f); DialogueSettings.CycleReadability();
    saved = File.ReadAllBytes(path);
    int checks = SettingsUiPatch.LifetimeChecks;
    for (int i = 0; i < 30; i++) update();
    Check(DialogueSettings.Edit.IsDirty && VisualPatch.Normal == 0.81f && File.ReadAllBytes(path).AsSpan().SequenceEqual(saved),
        "Idle frames preserve unsaved preview and never write cfg");
    Check(SettingsUiPatch.LifetimeChecks == checks + 30, "The input-free component continues checking popup lifetime every frame");
    SettingsUiPatch.OnCheckLifetime = () => DialogueSettings.End();
    update();
    SettingsUiPatch.OnCheckLifetime = null;
    Check(DialogueSettings.Edit == null && VisualPatch.Normal == Config.NormalAlpha.Value && DialogueSettings.ReadabilityEnabled == Config.ModifyText.Value,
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
    WindowTitleServiceTests.Run(Check);
    WindowTitleNative.Windows[1] = WindowTitleServiceTests.Japanese;
    WindowTitleService.Initialize();
    Check(WindowTitleNative.Windows[1] == WindowTitleServiceTests.Korean, "Title starts in Korean");
    TranslationState.ToggleSession();
    Check(WindowTitleNative.Windows[1] == WindowTitleServiceTests.Japanese, "F2 immediately restores the Japanese title");
    Check(!TranslationState.IsEnabled && Config.Translation.Value && TranslationState.SessionOverride == false,
        "F2 session toggle switches to JP without mutating persisted config");
    Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(saved), "F2 session toggle never writes cfg");
    Check(!TranslationPatch.LastKorean && UiPatch.RefreshCalls > 0,
        "F2 session toggle refreshes display owners immediately");
    TranslationState.ToggleSession();
    Check(TranslationState.IsEnabled && TranslationPatch.LastKorean,
        "Second F2 switches back to KO immediately");
    Check(WindowTitleNative.Windows[1] == WindowTitleServiceTests.Korean, "Second F2 translates the title again");

    DisplayForms.Clear();
    DisplayForms.Remember("体力15%増加\n物理","체력15% 증가\n물리");
    Check(DisplayForms.TryGet("体力15%増加\r\n物理",out var dynKo) && dynKo=="체력15% 증가\r\n물리","CRLF retained");
    DialogueSettings.Begin();
    DialogueSettings.ToggleTranslation();
    Check(WindowTitleNative.Windows[1] == WindowTitleServiceTests.Japanese, "Options preview switches the title immediately");
    DialogueSettings.ToggleShowFpsInTitle();
    Check(!DialogueSettings.ShowFpsInTitleEnabled && Config.ShowFpsInTitle.Value && DialogueSettings.Edit.IsDirty,
        "Options title FPS toggle previews without saving");
    WindowTitleService.Shutdown();
    DialogueSettings.ToggleHotkey();
    Check(!TranslationState.IsEnabled && !TranslationState.ToggleHotkeyEnabled && Config.Translation.Value,
        "Options translation/hotkey toggles preview live without saving");
    Check(DialogueSettings.Commit() && !Config.Translation.Value && !Config.ToggleHotkeyEnabled.Value && !Config.ShowFpsInTitle.Value && TranslationState.SessionOverride == null,
        "Committing Options persists translation/hotkey/titleFps defaults and clears session override");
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

    DialogueSettings.Begin();
    foreach (var mode in new[] { WindowResizeMode.Off, WindowResizeMode.AspectRatio, WindowResizeMode.Free })
    {
        DialogueSettings.PreviewWindowResizeMode(mode);
        Check(DialogueSettings.Edit.IsDirty && DialogueSettings.Commit(), $"Commit resize mode {mode}");
        var fallback = mode == WindowResizeMode.Off ? WindowResizeMode.Free : WindowResizeMode.Off;
        Check(new ConfigFile(path, false).Bind("General", "WindowResizeMode", fallback).Value == mode,
            $"Atomic resize mode round trip for {mode}");
        if (Plugin.ConfigFile.GenerateSettingDescriptions)
            Check(File.ReadAllText(path).Contains("# Setting type: WindowResizeMode"),
                "Atomic save retains the typed resize setting description");
        DialogueSettings.PreviewWindowResizeMode(fallback);
        Plugin.ConfigFile.Reload();
        update();
        Check(!DialogueSettings.Edit.IsDirty && DialogueSettings.CurrentWindowResizeMode == mode, $"Reload restores {mode}");
    }
    DialogueSettings.End();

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

// The settings tests leave the Win32 service inactive.
namespace UnityEngine
{
    internal enum FullScreenMode { Windowed }
    internal static class Screen
    {
        internal static bool fullScreen => false;
        internal static FullScreenMode fullScreenMode => FullScreenMode.Windowed;
    }
}
