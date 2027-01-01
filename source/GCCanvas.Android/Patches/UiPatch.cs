using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Il2CppGc;
using GCCanvas.Services;
using HarmonyLib;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GCCanvas.Patches;

// Non-destructive TMP buffer localization (inspired by Rlyeh.Localizer):
// TMP_Text.text keeps its original Japanese string; only m_TextBackingArray is
// swapped around PopulateTextProcessingArray and restored in Finalizer.
[HarmonyPatch]
public static class UiPatch
{
    public readonly struct RestoreState
    {
        public readonly string Source;
        public readonly string Written;
        public readonly long Generation;
        public readonly int TargetId;
        public RestoreState(string source, string written, long generation, int targetId)
        {
            Source = source;
            Written = written;
            Generation = generation;
            TargetId = targetId;
        }
    }

    private sealed record LegacyEntry(Text Component, string Original, string Applied, long Generation);

    private static Dictionary<string, string> _translations = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, TMP_Text> _trackedTmp = new();
    private static readonly Dictionary<int, float> MissionOriginalX = new();
    private static readonly Dictionary<int, LegacyEntry> _legacyOriginals = new();
    private static readonly Dictionary<int, long> _legacyGenerations = new();
    private static readonly Dictionary<int, long> _generations = new();
    private static readonly Dictionary<int, int> _activeSnapshots = new();
    private static long _nextGeneration;
    private static long _nextLegacyGeneration;

    [ThreadStatic]
    private static int _translatingTmpId;

    [ThreadStatic]
    private static bool _suppressLegacyActive;

    [ThreadStatic]
    private static int _suppressLegacyId;

    [ThreadStatic]
    private static string _suppressLegacyValue;

    private static bool _clearing;

    private static void WriteLegacyText(Text component, int id, string value)
    {
        bool prevActive = _suppressLegacyActive;
        int prevId = _suppressLegacyId;
        string prevVal = _suppressLegacyValue;
        _suppressLegacyActive = true;
        _suppressLegacyId = id;
        _suppressLegacyValue = value;
        try { component.text = value; }
        finally
        {
            _suppressLegacyActive = prevActive;
            _suppressLegacyId = prevId;
            _suppressLegacyValue = prevVal;
        }
    }

    private static void EnterSnapshot(int id)
    {
        _activeSnapshots[id] = _activeSnapshots.TryGetValue(id, out var depth) ? depth + 1 : 1;
    }

    private static void ExitSnapshot(int id)
    {
        if (!_activeSnapshots.TryGetValue(id, out var depth)) return;
        if (depth <= 1) _activeSnapshots.Remove(id);
        else _activeSnapshots[id] = depth - 1;
    }

    internal static void NotifyExternalWrite(TMP_Text text)
    {
        if (text == null) return;
        int id = text.GetInstanceID();
        if (_generations.Count >= 8192 && !_generations.ContainsKey(id))
        {
            foreach (int key in _generations.Keys.ToArray())
                if (!_activeSnapshots.ContainsKey(key)) _generations.Remove(key);
        }
        _generations[id] = ++_nextGeneration;
    }

    private static long CurrentGeneration(int id) => _generations.TryGetValue(id, out var g) ? g : 0L;

    internal static void Publish(Dictionary<string, string> entries)
    {
        _translations = entries == null ? new(StringComparer.Ordinal) : new(entries, StringComparer.Ordinal);
        // Japanese compact labels sometimes apply extreme negative tracking.
        // Keep the native spacing for long labels and the original Japanese buffer.
        foreach (var (jp, ko) in _translations)
            if (ko != null && ko.Contains("<cspace=-", StringComparison.Ordinal))
                _translations[jp] = ShortTracking.Replace(ko, "$1");
        TextConfigPatch.Publish();
        Plugin.Log.LogInfo($"UI dictionary ready ({_translations.Count} entries)");
    }

    public static bool TryTranslate(string original, out string translated)
    {
        return UiTextLookup.TryTranslate(_translations, original, out translated, unlockName: UnlockName);
    }

    private static string UnlockName(string key, bool episode)
    {
        if (Plugin.Trans == null) return null;
        if (episode)
            return Plugin.Trans.TryField("mNovels", "ml_title", key, out var title) ? title : null;
        return Plugin.Trans.TryField("mItems", "ml_name", key, out var item) ? item : null;
    }

    private static readonly HashSet<string> Reported = new();
    internal static void WarnOnce(string operation, Exception error)
    {
        if (Reported.Add(operation)) Plugin.Log.LogWarning($"[UI] {operation}: {error.Message}");
    }

    private static bool ContainsLabelCharacters(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '\uFF01' and <= '\uFF60'
                or >= '\uFF66' and <= '\uFF9D' or >= '\u3040' and <= '\u30ff'
                or >= '\u3400' and <= '\u9fff' or >= '\uac00' and <= '\ud7a3')
                return true;
        }
        return false;
    }

    private static bool TryTranslateDisplay(TMP_Text text, int id, string original, out string translated)
    {
        translated = null;
        // A mismatched typed slot must not fall through to an unrelated name.
        if (TypedItemPatch.TryGet(text, id, out var item))
            return Plugin.Trans != null && UiTextLookup.TryTypedItem(original, item.Type, item.Name,
                item.Mode, item.Rarity, Plugin.Trans.TryField, out translated);
        if (ElementLabelPatch.TryTranslate(text, original, out translated) ||
            MasterBindings.TryTranslate(text, original, out translated) ||
            TextConfigPatch.TryGet(text, original, out translated)) return true;
        if (Plugin.Trans != null && Plugin.Trans.Names.TryGetValue(original, out var name))
        {
            var frame = text.GetComponentInParent<EventMessageParentFrame>(true);
            if (frame != null && frame.MessageName == text)
            {
                translated = name;
                return true;
            }
        }
        if (TryLabel(original, out translated)) return true;
        string baseName = original.TrimEnd('+', '＋');
        if (baseName.Length != original.Length && baseName.Length > 0
            && TryTranslateDisplay(text, id, baseName, out var enhancedName))
        {
            translated = enhancedName + original.Substring(baseName.Length);
            return true;
        }
        var raidLog = text.GetComponentInParent<Il2CppGc.EventRaid.EventRaidLiveMessageLog>(true);
        if (raidLog != null &&
            (raidLog._leaderSection?.Line1Text == text || raidLog._supportSection?.Line1Text == text
             || text.transform.parent?.name == "TextLine1"))
            return UiTextLookup.TryTranslateRaidScoreLine(original, Labels.Field, out translated);
        return false;
    }

    // The database and story popup can both inline the entire Setup call.
    // Match the actual reading label, never the reading as a global JP key.
    private static bool HideGlossaryReading(TMP_Text text)
    {
        var detail = text.GetComponentInParent<NovelKeyWordDetailParts>(true);
        if (detail == null || detail.titleRubyText != text || detail.titleText == null) return false;
        string title = ReadBuffer(detail.titleText) ?? detail.titleText.text;
        return GlossaryIndex.HasHangul(title) ||
            (!string.IsNullOrEmpty(title) && TryLabel(title, out var ko) && GlossaryIndex.HasHangul(ko));
    }

    private static readonly Regex ShortTracking = new(@"<cspace=-0\.[2-9]\d*em>([가-힣]{1,3}(?:\n[가-힣]{1,3})?)</cspace>");
    // Slot roles disambiguate identical Japanese labels without globally
    // changing the approved translations used in other views.
    private static string ShopName(string key, bool cost)
    {
        if (Plugin.Trans == null) return null;
        string table = cost ? "mCurrencies" : "slim_mShopProducts";
        if (Plugin.Trans.TryField(table, "ml_name", key, out var label) && label != key)
            return label;
        return Plugin.Trans.TryName(key, out label) ? label : null;
    }

    private static readonly UiTextLookup.LabelSources Labels = new(DisplayForms.TryGet, ShopName,
        (string table, string field, string name, out string value) =>
        {
            value = null;
            return Plugin.Trans?.TryField(table, field, name, out value) == true;
        },
        (string source, out string value) =>
        {
            value = null;
            return Plugin.Trans?.TryForwardLookupMaster(source, out value) == true;
        });

    private static bool TryLabel(string source, out string target) =>
        UiTextLookup.TryTranslate(_translations, source, out target, unlockName: UnlockName, labels: Labels);

    internal static bool TryTranslateRevealerMessage(string source, out string target)
    {
        target = null;
        if (string.IsNullOrEmpty(source)) return false;
        if (Plugin.Trans != null &&
            (Plugin.Trans.TryField("slim_mLoginBonusCharacterActions", "ml_word", source, out target) ||
             Plugin.Trans.TryField("mTextConfig", "ml_value", source, out target)))
            return !string.IsNullOrEmpty(target);
        return TryLabel(source, out target);
    }

    private static bool BufferEquals(TMP_Text text, string expected)
    {
        if (expected == null) return false;
        var backing = text.m_TextBackingArray;
        int count = backing.m_Index;
        if (count == 0) return expected.Length == 0;
        var array = backing.m_Array;
        if (count < 0 || array == null || count > array.Length) return false;
        int pos = 0;
        for (int i = 0; i < count; i++)
        {
            uint cp = array[i];
            if (cp > 0x10FFFF) return false;
            if (cp > 0xFFFF)
            {
                if (pos + 1 >= expected.Length || !char.IsSurrogatePair(expected[pos], expected[pos + 1]) ||
                    (uint)char.ConvertToUtf32(expected[pos], expected[pos + 1]) != cp)
                    return false;
                pos += 2;
            }
            else
            {
                if (pos >= expected.Length || expected[pos] != (char)cp) return false;
                pos++;
            }
        }
        return pos == expected.Length;
    }

    internal static string ReadBuffer(TMP_Text text) => ReadBuffer(text, 6000);

    private static string ReadBuffer(TMP_Text text, int maxLength)
    {
        var backing = text.m_TextBackingArray;
        int count = backing.m_Index;
        if (count == 0) return string.Empty;
        var array = backing.m_Array;
        if (count < 0 || count > maxLength || array == null || count > array.Length) return null;
        var value = new System.Text.StringBuilder(count);
        for (int i = 0; i < count; i++)
        {
            uint cp = array[i];
            if (cp > 0x10FFFF) return null;
            if (cp > 0xFFFF) value.Append(char.ConvertFromUtf32((int)cp));
            else value.Append((char)cp);
        }
        return value.ToString();
    }

    internal static int TrackTmp(TMP_Text text)
    {
        int id = text.GetInstanceID();
        if (_trackedTmp.Count >= 4096 && !_trackedTmp.ContainsKey(id))
        {
            PruneTrackedTmp();
        }
        _trackedTmp[id] = text;
        return id;
    }

    internal static void ForgetTmp(int id)
    {
        RestoreMission(id);
        _trackedTmp.Remove(id);
        _generations.Remove(id);
        TextConfigPatch.Forget(id);
        TypedItemPatch.Forget(id);
    }

    private static void AlignMission(TMP_Text text, int id, string source)
    {
        if (!source.Contains("ミッション", StringComparison.Ordinal)
            || text.transform.name != "Text" || text.transform.parent?.name != "BtMission")
        {
            RestoreMission(id);
            return;
        }
        var rect = text.rectTransform;
        var position = rect.anchoredPosition;
        MissionOriginalX.TryAdd(id, position.x);
        if (position.x != 0f)
        {
            position.x = 0f;
            rect.anchoredPosition = position;
        }
    }

    private static void RestoreMission(int id)
    {
        if (!MissionOriginalX.Remove(id, out float x) || !_trackedTmp.TryGetValue(id, out var text) || text == null) return;
        var rect = text.rectTransform;
        var position = rect.anchoredPosition;
        position.x = x;
        rect.anchoredPosition = position;
    }

    private static void RestoreMissions()
    {
        foreach (int id in MissionOriginalX.Keys.ToArray()) RestoreMission(id);
    }

    private static void PruneTrackedTmp()
    {
        var dead = new List<int>();
        foreach (var pair in _trackedTmp)
        {
            if (pair.Value == null) dead.Add(pair.Key);
        }
        foreach (int id in dead) ForgetTmp(id);
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.PopulateTextProcessingArray))]
    [HarmonyPrefix]
    public static void PopulatePrefix(TMP_Text __instance, out RestoreState __state)
    {
        __state = default;
        if (_clearing || __instance == null || UiTextScope.IsProtected(__instance)) return;
        int instId = __instance.GetInstanceID();
        if (instId == _translatingTmpId) return;

        try
        {
            string source = ReadBuffer(__instance);
            if (string.IsNullOrEmpty(source) || (!ContainsLabelCharacters(source) && !_translations.ContainsKey(source)))
            {
                if (MissionOriginalX.Count != 0) RestoreMission(instId);
                return;
            }

            int id = TrackTmp(__instance);

            if (!TranslationState.IsEnabled) { RestoreMission(id); return; }
            string target;
            if (HideGlossaryReading(__instance)) target = string.Empty;
            else if (!TryTranslateDisplay(__instance, id, source, out target) ||
                string.IsNullOrEmpty(target) || StringComparer.Ordinal.Equals(source, target))
            {
                RestoreMission(id);
                if (TranslationDiagnostics.Enabled) ReportUntranslated(__instance, id, source);
                return;
            }
            long gen = CurrentGeneration(id);
            EnterSnapshot(id);
            target = PanelSlot.Fit(__instance, target);
            target = BattlePanel.Display(__instance, target);
            __state = new RestoreState(source, target, gen, id);
            int prevTarget = _translatingTmpId;
            _translatingTmpId = id;
            try
            {
                __instance.PopulateTextBackingArray(target);
                AlignMission(__instance, id, source);
            }
            finally
            {
                _translatingTmpId = prevTarget;
            }
        }
        catch (Exception ex)
        {
            WarnOnce("Populate", ex);
            if (__state.Source != null)
            {
                int id = __state.TargetId;
                ExitSnapshot(id);
                if (__instance != null && CurrentGeneration(id) == __state.Generation &&
                    BufferEquals(__instance, __state.Written))
                {
                    int prevTarget = _translatingTmpId;
                    _translatingTmpId = id;
                    try { __instance.PopulateTextBackingArray(__state.Source); }
                    catch (Exception restoreError) { WarnOnce("Restore buffer", restoreError); }
                    finally { _translatingTmpId = prevTarget; }
                }
                __state = default;
            }
        }
    }


    private static void ReportUntranslated(TMP_Text text, int id, string source)
    {
        if (!TranslationDiagnostics.ShouldInspect(source)) return;
        try
        {
            bool typed = TypedItemPatch.TryGet(text, id, out var item);
            TranslationDiagnostics.Report(source, text.GetIl2CppType().Name, text.transform.name,
                Plugin.Trans?.IsConflict(source) == true, typed ? item.Type : null,
                TextConfigPatch.UntranslatedKey(text, id, source), static line => Plugin.Log.LogInfo(line),
                receipt: item.Mode == ItemLabelMode.ReceiptRarity);
        }
        catch (Exception) { /* A pooled component may have been destroyed. */ }
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.PopulateTextProcessingArray))]
    [HarmonyFinalizer]
    public static Exception PopulateFinalizer(TMP_Text __instance, RestoreState __state, Exception __exception)
    {
        if (__state.Source != null)
        {
            int id = __state.TargetId;
            try
            {
                if (__instance != null && CurrentGeneration(id) == __state.Generation &&
                    BufferEquals(__instance, __state.Written))
                {
                    int prevTarget = _translatingTmpId;
                    _translatingTmpId = id;
                    try { __instance.PopulateTextBackingArray(__state.Source); }
                    catch (Exception restoreError) { WarnOnce("Restore buffer", restoreError); }
                    finally { _translatingTmpId = prevTarget; }
                }
            }
            finally
            {
                ExitSnapshot(id);
            }
        }
        return __exception;
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.GetPreferredValues), new[] { typeof(string) })]
    [HarmonyPrefix]
    public static void MeasureSinglePrefix(TMP_Text __instance, string __0, out RestoreState __state)
    {
        __state = BeginMeasure(__instance, __0);
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.GetPreferredValues), new[] { typeof(string) })]
    [HarmonyFinalizer]
    public static void MeasureSingleFinalizer(TMP_Text __instance, RestoreState __state) => RestoreMeasureBuffer(__instance, __state);

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.GetPreferredValues), new[] { typeof(string), typeof(float), typeof(float) })]
    [HarmonyPrefix]
    public static void MeasureSizedPrefix(TMP_Text __instance, string __0, out RestoreState __state)
    {
        __state = BeginMeasure(__instance, __0);
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.GetPreferredValues), new[] { typeof(string), typeof(float), typeof(float) })]
    [HarmonyFinalizer]
    public static void MeasureSizedFinalizer(TMP_Text __instance, RestoreState __state) => RestoreMeasureBuffer(__instance, __state);

    private static RestoreState BeginMeasure(TMP_Text instance, string trial)
    {
        if (instance == null) return default;
        string source = ReadBuffer(instance, int.MaxValue);
        if (source == null) return default;
        int id = instance.GetInstanceID();
        EnterSnapshot(id);
        return new RestoreState(source, trial ?? string.Empty, CurrentGeneration(id), id);
    }

    private static void RestoreMeasureBuffer(TMP_Text instance, RestoreState state)
    {
        if (state.Source == null) return;
        int id = state.TargetId;
        try
        {
            if (instance == null || CurrentGeneration(id) != state.Generation) return;
            if (BufferEquals(instance, state.Source)) return;
            if (!BufferEquals(instance, state.Written)) return;
            int prevTarget = _translatingTmpId;
            _translatingTmpId = id;
            try { instance.PopulateTextBackingArray(state.Source); }
            catch (Exception restoreError) { WarnOnce("Restore buffer", restoreError); }
            finally { _translatingTmpId = prevTarget; }
        }
        finally
        {
            ExitSnapshot(id);
        }
    }

    [HarmonyPatch(typeof(Text), "text", MethodType.Setter)]
    [HarmonyPrefix]
    public static void SetLegacyTextPrefix(Text __instance, ref string value)
    {
        if (__instance == null) return;
        int id = __instance.GetInstanceID();
        if (_suppressLegacyActive && id == _suppressLegacyId && string.Equals(value, _suppressLegacyValue, StringComparison.Ordinal))
        {
            _suppressLegacyActive = false;
            _suppressLegacyId = 0;
            _suppressLegacyValue = null;
            return;
        }
        long gen = ++_nextLegacyGeneration;
        _legacyGenerations[id] = gen;
        if (_clearing)
        {
            _legacyOriginals.Remove(id);
            _legacyGenerations.Remove(id);
            return;
        }
        TextConfigPatch.Bind(__instance, value);
        if (UiTextScope.IsProtected(__instance) || string.IsNullOrEmpty(value))
        {
            _legacyOriginals.Remove(id);
            _legacyGenerations.Remove(id);
            return;
        }

        string original = value;
        if (TranslationState.IsEnabled && (TextConfigPatch.TryGet(__instance, original, out var translated) ||
            TryLabel(original, out translated))) value = translated;
        _legacyOriginals[id] = new LegacyEntry(__instance, original, value, gen);
    }

    public static void RefreshActiveTexts()
    {
        if (!TranslationState.IsEnabled) RestoreMissions();
        var deadTmp = new List<int>();
        foreach (var pair in _trackedTmp.ToArray())
        {
            var text = pair.Value;
            if (text == null) { deadTmp.Add(pair.Key); continue; }
            if (UiTextScope.IsProtected(text)) continue;
            try
            {
                if (text.m_inputSource is TMP_Text.TextInputSources.TextString or TMP_Text.TextInputSources.TextInputBox)
                    text.ParseInputText();
                else
                    text.PopulateTextProcessingArray();
                text.havePropertiesChanged = true;
                text.SetVerticesDirty();
                text.SetLayoutDirty();
            }
            catch (Exception ex) { WarnOnce("TMP refresh", ex); }
        }
        foreach (int id in deadTmp) ForgetTmp(id);

        var deadLegacy = new List<(int Id, long Generation)>();
        bool enabled = TranslationState.IsEnabled;
        var legacySnapshots = new List<(int Id, LegacyEntry Entry, string BeforeText)>(_legacyOriginals.Count);
        foreach (var pair in _legacyOriginals)
        {
            string before = null;
            if (pair.Value.Component != null)
            {
                try { before = pair.Value.Component.text; } catch { /* destroyed component */ }
            }
            legacySnapshots.Add((pair.Key, pair.Value, before));
        }
        foreach (var (id, snapshot, beforeText) in legacySnapshots)
        {
            var component = snapshot.Component;
            if (component == null) { deadLegacy.Add((id, snapshot.Generation)); continue; }
            if (UiTextScope.IsProtected(component)) { deadLegacy.Add((id, snapshot.Generation)); continue; }
            // Revalidate ownership and live text in case an earlier callback or unhooked write reassigned this component.
            if (!_legacyOriginals.TryGetValue(id, out var live) || live.Generation != snapshot.Generation || live.Component != component)
                continue;
            try
            {
                string current = component.text;
                if (!string.Equals(current, beforeText, StringComparison.Ordinal) ||
                    !string.Equals(current, live.Applied, StringComparison.Ordinal))
                {
                    // An unhooked write modified this component externally; drop stale ownership.
                    deadLegacy.Add((id, live.Generation));
                    continue;
                }
                string next = live.Original;
                if (enabled && (TextConfigPatch.TryGet(component, live.Original, out var translated) ||
                    TryLabel(live.Original, out translated))) next = translated;
                WriteLegacyText(component, id, next);
                if (_legacyOriginals.TryGetValue(id, out var after) && after.Generation == live.Generation)
                {
                    if (string.Equals(component.text, next, StringComparison.Ordinal))
                        _legacyOriginals[id] = after with { Applied = next };
                    else
                        deadLegacy.Add((id, live.Generation));
                }
            }
            catch (Exception ex) { WarnOnce("Legacy refresh", ex); }
        }
        // Post-loop check across all live legacy entries (including newly registered generations):
        // drop stale ownership if any unhooked mutation left component.text != Applied.
        foreach (var pair in _legacyOriginals.ToArray())
        {
            int id = pair.Key;
            var cur = pair.Value;
            var component = cur.Component;
            if (component == null || UiTextScope.IsProtected(component))
            {
                deadLegacy.Add((id, cur.Generation));
                continue;
            }
            try
            {
                if (!string.Equals(component.text, cur.Applied, StringComparison.Ordinal))
                    deadLegacy.Add((id, cur.Generation));
            }
            catch { deadLegacy.Add((id, cur.Generation)); }
        }
        foreach (var (id, gen) in deadLegacy)
        {
            if (_legacyOriginals.TryGetValue(id, out var cur) && cur.Generation == gen) _legacyOriginals.Remove(id);
            if (_legacyGenerations.TryGetValue(id, out var curGen) && curGen == gen) _legacyGenerations.Remove(id);
            if (!_legacyOriginals.ContainsKey(id)) TextConfigPatch.Forget(id);
        }
    }

    public static void Clear()
    {
        BattlePanel.Clear();
        RestoreMissions();
        var tracked = _trackedTmp.Values.ToArray();
        var legacies = new List<(int Id, LegacyEntry Entry, string BeforeText)>(_legacyOriginals.Count);
        foreach (var pair in _legacyOriginals)
        {
            string before = null;
            if (pair.Value.Component != null)
            {
                try { before = pair.Value.Component.text; } catch { /* destroyed component */ }
            }
            legacies.Add((pair.Key, pair.Value, before));
        }
        Reported.Clear();
        TranslationDiagnostics.Clear();
        _trackedTmp.Clear();
        _generations.Clear();
        _activeSnapshots.Clear();
        TypedItemPatch.Clear();
        _legacyOriginals.Clear();
        _translations.Clear();

        _clearing = true;
        try
        {
            // Rebuild tracked TMP displays so visible screens revert to original JP immediately.
            foreach (var text in tracked)
            {
                if (text == null || UiTextScope.IsProtected(text)) continue;
                try
                {
                    if (text.m_inputSource is TMP_Text.TextInputSources.TextString or TMP_Text.TextInputSources.TextInputBox)
                        text.ParseInputText();
                    else
                        text.PopulateTextProcessingArray();
                    text.havePropertiesChanged = true;
                    text.SetVerticesDirty();
                    text.SetLayoutDirty();
                }
                catch (Exception ex) { WarnOnce("TMP restore", ex); }
            }
            foreach (var (id, snapshot, beforeText) in legacies)
            {
                var component = snapshot.Component;
                if (component == null || UiTextScope.IsProtected(component)) continue;
                if (_legacyGenerations.TryGetValue(id, out var curGen) && curGen != snapshot.Generation) continue;
                try
                {
                    string current = component.text;
                    if (!string.Equals(current, beforeText, StringComparison.Ordinal)) continue;
                    if (!string.Equals(current, snapshot.Applied, StringComparison.Ordinal)) continue;
                    if (string.Equals(current, snapshot.Original, StringComparison.Ordinal)) continue;
                    WriteLegacyText(component, id, snapshot.Original);
                }
                catch (Exception ex) { WarnOnce("Legacy restore", ex); }
            }
        }
        finally
        {
            _legacyGenerations.Clear();
            _clearing = false;
        }
    }
}
