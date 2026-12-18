using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Gc;
using GCCanvas.Services;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GCCanvas.Patches;

// Non-destructive TMP buffer localization (inspired by Rlyeh.Localizer):
// TMP_Text.text keeps its original Japanese string; only m_TextBackingArray is
// swapped around PopulateTextProcessingArray and restored in Finalizer.
[HarmonyPatch]
public static class UiPatch
{
    private static Dictionary<string, string> _translations = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, TMP_Text> _trackedTmp = new();
    private static readonly Dictionary<int, float> MissionOriginalX = new();
    private static readonly Dictionary<int, (Text Component, string Original)> _legacyOriginals = new();


    [ThreadStatic]
    private static bool _isTranslating;

    internal static void Publish(Dictionary<string, string> entries)
    {
        _translations = entries == null ? new(StringComparer.Ordinal) : new(entries, StringComparer.Ordinal);
        // Japanese compact labels sometimes apply extreme negative tracking.
        // Keep the native spacing for long labels and the original F2 buffer.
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
        var raidLog = text.GetComponentInParent<Gc.EventRaid.EventRaidLiveMessageLog>(true);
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

    internal static string ReadBuffer(TMP_Text text)
    {
        var backing = text.m_TextBackingArray;
        int count = backing.m_Index;
        var array = backing.m_Array;
        if (count <= 0 || count > 6000 || array == null || count > array.Length) return null;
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
    public static void PopulatePrefix(TMP_Text __instance, out string __state)
    {
        __state = null;
        if (_isTranslating || __instance == null || UiTextScope.IsProtected(__instance)) return;

        try
        {
            string source = ReadBuffer(__instance);
            if (string.IsNullOrEmpty(source) || (!ContainsLabelCharacters(source) && !_translations.ContainsKey(source)))
            {
                if (MissionOriginalX.Count != 0) RestoreMission(__instance.GetInstanceID());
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
            __state = source;
            _isTranslating = true;
            try
            {
                __instance.PopulateTextBackingArray(target);
                AlignMission(__instance, id, source);
            }
            finally
            {
                _isTranslating = false;
            }
        }
        catch (Exception ex)
        {
            WarnOnce("Populate", ex);
            if (__state != null && __instance != null)
            {
                _isTranslating = true;
                try { __instance.PopulateTextBackingArray(__state); }
                catch (Exception restoreError) { WarnOnce("Restore buffer", restoreError); }
                finally { _isTranslating = false; }
                __state = null;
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
    public static Exception PopulateFinalizer(TMP_Text __instance, string __state, Exception __exception)
    {
        if (__state != null && __instance != null)
        {
            _isTranslating = true;
            try { __instance.PopulateTextBackingArray(__state); }
            catch (Exception restoreError) { WarnOnce("Restore buffer", restoreError); }
            finally { _isTranslating = false; }
        }
        return __exception;
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.GetPreferredValues), new[] { typeof(string) })]
    [HarmonyPrefix]
    public static void MeasureSinglePrefix(TMP_Text __instance, out string __state)
    {
        __state = __instance != null ? ReadBuffer(__instance) : null;
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.GetPreferredValues), new[] { typeof(string) })]
    [HarmonyFinalizer]
    public static void MeasureSingleFinalizer(TMP_Text __instance, string __state) => RestoreMeasureBuffer(__instance, __state);

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.GetPreferredValues), new[] { typeof(string), typeof(float), typeof(float) })]
    [HarmonyPrefix]
    public static void MeasureSizedPrefix(TMP_Text __instance, out string __state)
    {
        __state = __instance != null ? ReadBuffer(__instance) : null;
    }

    [HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.GetPreferredValues), new[] { typeof(string), typeof(float), typeof(float) })]
    [HarmonyFinalizer]
    public static void MeasureSizedFinalizer(TMP_Text __instance, string __state) => RestoreMeasureBuffer(__instance, __state);

    private static void RestoreMeasureBuffer(TMP_Text instance, string state)
    {
        if (state == null || instance == null) return;
        _isTranslating = true;
        try { instance.PopulateTextBackingArray(state); }
        catch (Exception restoreError) { WarnOnce("Restore buffer", restoreError); }
        finally { _isTranslating = false; }
    }

    [HarmonyPatch(typeof(Text), "text", MethodType.Setter)]
    [HarmonyPrefix]
    public static void SetLegacyTextPrefix(Text __instance, ref string value)
    {
        if (_isTranslating) return;
        TextConfigPatch.Bind(__instance, value);
        if (__instance == null || UiTextScope.IsProtected(__instance)) return;

        int id = __instance.GetInstanceID();
        if (string.IsNullOrEmpty(value))
        {
            _legacyOriginals.Remove(id);
            return;
        }

        _legacyOriginals[id] = (__instance, value);
        if (TranslationState.IsEnabled && (TextConfigPatch.TryGet(__instance, value, out var translated) ||
            TryLabel(value, out translated))) value = translated;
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

        var deadLegacy = new List<int>();
        bool enabled = TranslationState.IsEnabled;
        foreach (var pair in _legacyOriginals.ToArray())
        {
            var (component, original) = pair.Value;
            if (component == null) { deadLegacy.Add(pair.Key); continue; }
            if (UiTextScope.IsProtected(component)) continue;
            try
            {
                string next = original;
                if (enabled && (TextConfigPatch.TryGet(component, original, out var translated) ||
                    TryLabel(original, out translated))) next = translated;
                _isTranslating = true;
                try { component.text = next; }
                finally { _isTranslating = false; }
            }
            catch (Exception ex) { WarnOnce("Legacy refresh", ex); }
        }
        foreach (int id in deadLegacy) { _legacyOriginals.Remove(id); TextConfigPatch.Forget(id); }
    }

    public static void Clear()
    {
        RestoreMissions();
        Reported.Clear();
        TranslationDiagnostics.Clear();
        _trackedTmp.Clear();
        TypedItemPatch.Clear();
        _legacyOriginals.Clear();
        _translations.Clear();
    }
}
