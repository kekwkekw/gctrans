using System;
using System.Collections.Generic;
using Il2CppDMM.OLG.Unity.Extensions.Novel;
using GCCanvas.Services;
using HarmonyLib;
using Il2CppTMPro;

namespace GCCanvas.Patches;

[HarmonyPatch]
public static class TranslationPatch
{
    private sealed class Line
    {
        public readonly string Source;
        public string Display;
        public Line(string jp, string display) { Source = jp; Display = display; }
    }
    private sealed class TrackedLine<T>
    {
        public T Owner;
        public Line Line;
        public TrackedLine(T owner, Line line) { Owner = owner; Line = line; }
    }
    private sealed record LogPair(string Name, string Body, string Raw);
    // Key by Unity InstanceID rather than IL2CPP wrapper references so freshly marshaled
    // wrappers on subsequent Harmony calls or getters always resolve the same entry.
    private static readonly Dictionary<int, TrackedLine<EventMessageWindow>> Bodies = new();
    private static readonly Dictionary<int, TrackedLine<EventMessage>> Speakers = new();
    private static readonly Dictionary<int, TrackedLine<EventTitle>> Titles = new();
    private static readonly Dictionary<long, LogPair> LogPairs = new();
    private static EventMessageWindow _active;
    private static EventMessage _speaker;
    private static bool _replaying;

    private static EventMessage CurrentSpeaker() =>
        BaseEventControl._Instance_k__BackingField?.basicObject?.eventMessage ?? _speaker;
    private static EventMessageWindow CurrentWindow() => CurrentSpeaker()?.Message ?? _active;

    public static void Clear()
    {
        Bodies.Clear(); Speakers.Clear(); Titles.Clear(); LogPairs.Clear();
        _active = null; _speaker = null; _replaying = false;
        ChoicePatch.Clear();
    }

    public static void RestoreAndClear()
    {
        RefreshActiveNovel(false);
        Clear();
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ScriptObjectManager), "Create")]
    public static void SetupTranslation(string prefix, string id)
    {
        TextStylePatch.Clear();
        Clear();
        Plugin.Trans?.PrepareNovel(int.TryParse(id, out int n) && n > 0 ? n : 0);
    }

    private static string Display(string jp, bool korean, bool name = false)
    {
        if (!korean || string.IsNullOrEmpty(jp) || Plugin.Trans == null) return jp;
        if (name) return Plugin.Trans.Names.TryGetValue(jp, out var speaker) && !string.IsNullOrEmpty(speaker) ? speaker : jp;
        if (Plugin.Trans.TryGetNovelTranslation(Plugin.Trans.CurrentNovelId, out var dict) && dict != null &&
            dict.TryGetValue(jp, out var ko) && !string.IsNullOrEmpty(ko)) return ko;
        return UiPatch.TryTranslate(jp, out var ui) && !string.IsNullOrEmpty(ui) ? ui : jp;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EventTitle), "ShowBlurEffect")]
    public static void SetMessageTitle(EventTitle __instance)
    {
        if (__instance == null || __instance._TitleMain == null) return;
        int id = __instance.GetInstanceID();
        var label = (TMP_Text)__instance._TitleMain;
        string jp = label.text;
        if (string.IsNullOrEmpty(jp)) { Titles.Remove(id); return; }
        if (Titles.TryGetValue(id, out var old) && jp == old.Line.Display) jp = old.Line.Source;
        var line = new Line(jp, Display(jp, TranslationState.IsEnabled));
        Titles[id] = new TrackedLine<EventTitle>(__instance, line);
        if (label.text != line.Display) label.text = line.Display;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EventMessage), "SetName")]
    public static void SetMessageName(EventMessage __instance, ref string text)
    {
        if (_replaying || __instance == null) return;
        int id = __instance.GetInstanceID();
        _speaker = __instance;
        if (string.IsNullOrEmpty(text)) { Speakers.Remove(id); return; }
        var line = new Line(text, Display(text, TranslationState.IsEnabled, true));
        Speakers[id] = new TrackedLine<EventMessage>(__instance, line);
        text = line.Display;
    }

    // Do not detour EventMessageWindow.SetText. Its nullable value-type argument
    // is unsafe in the IL2CPP trampoline. Capture the original at Parse.
    [HarmonyPrefix, HarmonyPatch(typeof(EventText), "Parse")]
    public static void SetMessageText(EventText __instance, ref string message)
    {
        try
        {
            if (!_replaying && __instance != null)
            {
                var win = __instance.GetComponentInParent<EventMessageWindow>(true);
                // A choice, ruby or another auxiliary parser may live inside the same
                // frame. Only the parser owned by the body may advance its source.
                if (win != null && (win.eventText == null || win.eventText == __instance))
                {
                    int winId = win.GetInstanceID();
                    if (string.IsNullOrEmpty(message)) Bodies.Remove(winId);
                    else
                    {
                        // Keep the exact source on a native redraw of our own display.
                        // Never infer the original by searching translated values.
                        if (Bodies.TryGetValue(winId, out var prior) && message == prior.Line.Display &&
                            prior.Line.Source != prior.Line.Display && win.messageCache == prior.Line.Source)
                            message = prior.Line.Source;
                        var line = new Line(message, Display(message, TranslationState.IsEnabled));
                        Bodies[winId] = new TrackedLine<EventMessageWindow>(win, line);
                        if (win.isActiveAndEnabled) _active = win;
                        message = line.Display;
                    }
                }
                else if (!string.IsNullOrEmpty(message)) message = Display(message, TranslationState.IsEnabled);
            }
            TextStylePatch.PrepareText(__instance);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("[Novel] Keep native parser active: " + ex.Message); }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(AdvLogController), nameof(AdvLogController.Commit))]
    public static void BeforeLogCommit(AdvLogController __instance)
    {
        if (__instance == null || __instance.currentlog == null) return;
        try
        {
            var log = __instance.currentlog;
            if (!LogPairs.TryGetValue(log.Pointer.ToInt64(), out var pair))
                pair = BuildLogPair(log);
            LogPairs[log.Pointer.ToInt64()] = pair;
            ApplyLogPair(log, pair, TranslationState.IsEnabled);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("[Backlog] Commit hook skipped: " + ex.Message);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(AdvLogController), nameof(AdvLogController.OpenLogPopup))]
    public static void BeforeOpenLogPopup(AdvLogController __instance)
    {
        SyncBacklog(__instance, TranslationState.IsEnabled);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(AdvLogController), nameof(AdvLogController.ReleaseLog))]
    public static void AfterReleaseLog()
    {
        LogPairs.Clear();
    }

    private static LogPair BuildLogPair(LogText log)
    {
        // Native logs may receive our displayed string. Only the originating
        // active line can supply its JP, never a dictionary reverse search.
        string Source(string value, Line line) =>
            line != null && !string.IsNullOrEmpty(value) && line.Display == value ? line.Source : value;
        var window = CurrentWindow();
        Line body = null;
        if (window != null && Bodies.TryGetValue(window.GetInstanceID(), out var bodyEntry)) body = bodyEntry.Line;
        var speaker = CurrentSpeaker();
        Line name = null;
        if (speaker != null && Speakers.TryGetValue(speaker.GetInstanceID(), out var speakerEntry)) name = speakerEntry.Line;
        return new LogPair(Source(log.CharacterName, name), Source(log.MessageText, body), Source(log.RawText, body));
    }

    private static void ApplyLogPair(LogText log, LogPair pair, bool korean)
    {
        if (log == null) return;
        if (pair.Name != null) log.CharacterName = Display(pair.Name, korean, true);
        if (pair.Body != null) log.MessageText = Display(pair.Body, korean);
        if (pair.Raw != null) log.RawText = Display(pair.Raw, korean);
    }

    private static void SyncBacklog(AdvLogController controller, bool korean)
    {
        if (controller == null || controller.logtext == null) return;
        try
        {
            var list = controller.logtext;
            int count = list.Count;
            for (int i = 0; i < count; i++)
            {
                var log = list[i];
                if (log == null) continue;
                long key = log.Pointer.ToInt64();
                if (!LogPairs.TryGetValue(key, out var pair))
                {
                    pair = BuildLogPair(log);
                    LogPairs[key] = pair;
                }
                ApplyLogPair(log, pair, korean);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("[Backlog] Sync skipped: " + ex.Message);
        }
    }

    private static void RefreshBacklogPopup(AdvLogController controller, bool korean)
    {
        if (controller == null || !controller.IsVisibleLog) return;
        // Existing cells own a separate data snapshot; updating LogText alone
        // cannot repaint an already-open log popup.
        foreach (var popup in UnityEngine.Object.FindObjectsOfType<Il2CppGc.Adv.MessageLogPopup>())
        {
            if (popup == null || !popup.isActiveAndEnabled || popup._scroll == null) continue;
            // The current native row may exist only as an instantiated cell,
            // outside popup._data. Repaint existing cells without rebuilding or
            // truncating the game's scroll data, selection or scroll position.
            foreach (var cell in popup.GetComponentsInChildren<Il2CppGc.Adv.MessageLogScrollViewCell>(true))
            {
                var data = cell?._cellData;
                var log = data?.LogText;
                if (log == null) continue;
                long key = log.Pointer.ToInt64();
                if (!LogPairs.TryGetValue(key, out var pair))
                    LogPairs[key] = pair = BuildLogPair(log);
                ApplyLogPair(log, pair, korean);
                cell.Setup(data);
            }
        }
    }

    public static void RefreshActiveNovel(bool korean)
    {
        // Re-render current active dialogue window immediately without replaying typewriter.
        foreach (var pair in new List<KeyValuePair<int, TrackedLine<EventMessageWindow>>>(Bodies))
        {
            try
            {
                var window = pair.Value.Owner;
                var line = pair.Value.Line;
                if (window == null || string.IsNullOrEmpty(line.Source)) continue;
                if (!window.isActiveAndEnabled && (window != CurrentWindow() ||
                    window.gameObject == null || !window.gameObject.activeInHierarchy)) continue;
                string target = Display(line.Source, korean);
                if (line.Display == target) continue;
                _replaying = true;
                try
                {
                    // SetText can still cache the original text while Parse rendered KO.
                    // Invalidate only an exact stale hit, then let the native setter own it.
                    bool cached = window.messageCache == target;
                    if (cached) window.messageCache = null;
                    try { window.SetText(target, new Il2CppSystem.Nullable<int>()); }
                    catch { if (cached) window.messageCache = target; throw; }
                    Plugin.Log.LogInfo($"[Novel] refresh KO={korean} active={window.isActiveAndEnabled} cached={cached}");
                    window.Skip();
                    line.Display = target;
                }
                finally { _replaying = false; }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[Novel] Body refresh skipped: " + ex.Message); }
        }
        foreach (var pair in new List<KeyValuePair<int, TrackedLine<EventMessage>>>(Speakers))
        {
            try
            {
                var owner = pair.Value.Owner;
                if (owner == null || owner.MessageName == null) continue;
                var line = pair.Value.Line;
                line.Display = Display(line.Source, korean, true);
                owner.MessageName.text = line.Display;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[Novel] Speaker refresh skipped: " + ex.Message); }
        }
        foreach (var pair in new List<KeyValuePair<int, TrackedLine<EventTitle>>>(Titles))
        {
            try
            {
                var owner = pair.Value.Owner;
                if (owner == null || owner._TitleMain == null || !owner.isActiveAndEnabled) continue;
                pair.Value.Line.Display = Display(pair.Value.Line.Source, korean);
                ((TMP_Text)owner._TitleMain).text = pair.Value.Line.Display;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[Novel] Title refresh skipped: " + ex.Message); }
        }

        try { ChoicePatch.Refresh(korean); }
        catch (Exception ex) { Plugin.Log.LogWarning("[Novel] Choice refresh skipped: " + ex.Message); }

        // Sync backlog history entries.
        try
        {
            SyncBacklog(AdvLogController.Instance, korean);
            RefreshBacklogPopup(AdvLogController.Instance, korean);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("[Novel] Backlog refresh skipped: " + ex.Message); }
    }
}
