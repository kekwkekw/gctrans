using System;
using System.Collections.Generic;
using System.Linq;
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
    private static readonly Dictionary<int, (Text Component, string Original)> _legacyOriginals = new();

    private static readonly Dictionary<int, (string Source, string Result)> _forms = new();

    [ThreadStatic]
    private static bool _isTranslating;

    internal static void Publish(Dictionary<string, string> entries)
    {
        _forms.Clear();
        _translations = entries ?? new(StringComparer.Ordinal);
        Plugin.Log.LogInfo($"UI dictionary ready ({_translations.Count} entries)");
    }

    public static bool TryTranslate(string original, out string translated)
    {
        return UiTextLookup.TryTranslate(_translations, original, out translated);
    }

    private static readonly HashSet<string> Reported = new();
    private static void WarnOnce(string operation, Exception error)
    {
        if (Reported.Add(operation)) Plugin.Log.LogWarning($"[UI] {operation}: {error.Message}");
    }

    private static bool ContainsLabelCharacters(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' || (c >= '\u3040' && c <= '\u30ff') || (c >= '\u3400' && c <= '\u9fff') || (c >= '\uac00' && c <= '\ud7a3'))
                return true;
        }
        return false;
    }

    private static bool TryTranslateDisplay(TMP_Text text, string original, out string translated)
    {
        translated = null;
        if (ElementLabelPatch.TryTranslate(text, original, out translated) ||
            TryScopedMaster(text, original, out translated)) return true;
        if (Plugin.Trans != null && Plugin.Trans.Names.TryGetValue(original, out var name))
        {
            var frame = text.GetComponentInParent<EventMessageParentFrame>(true);
            if (frame != null && frame.MessageName == text)
            {
                translated = name;
                return true;
            }
        }
        int id = text.GetInstanceID();
        if (DisplayForms.TryGet(original, out translated))
        {
            _forms[id] = (original, translated);
            return true;
        }
        if (_forms.TryGetValue(id, out var form) && form.Source == original)
        {
            translated = form.Result;
            return true;
        }
        if (TryLabel(original, out translated)) return true;
        string baseName = original.TrimEnd('+', '＋');
        if (baseName.Length != original.Length && baseName.Length > 0
            && TryTranslateDisplay(text, baseName, out var enhancedName))
        {
            translated = enhancedName + original.Substring(baseName.Length);
            return true;
        }
        if (text.transform.parent != null && text.transform.parent.name == "TextLine1"
            && text.GetComponentInParent<Gc.EventRaid.EventRaidLiveMessageLog>(true) != null)
            return UiTextLookup.TryTranslateRaidScoreLine(original, out translated);
        return false;
    }

    private static bool TryScopedMaster(TMP_Text text, string source, out string target)
    {
        target = null;
        if (Plugin.Trans == null) return false;
        // The same Japanese sentence may have distinct approved translations in
        // a loading tip, a layer profile and a shop. Bind the actual owner and
        // field before the globally unique lookup, never the text or object name.
        var tip = text.GetComponentInParent<LoadingTipsPageParts>(true);
        if (tip != null)
        {
            string field = tip.title == text ? "ml_title" : tip.desc == text ? "ml_desc" : null;
            if (field != null && Plugin.Trans.TryField("slim_mLoadingTips", field, source, out target))
                return true;
        }
        var passive = text.GetComponentInParent<LayerPassiveSkillCellView>(true);
        return passive != null && passive._skillNameText == text
            && Plugin.Trans.TryField("mPassiveSkills", "ml_name", source, out target);
    }

    private static bool TryLabel(string source, out string target, int depth = 0)
    {
        target = null;
        if (string.IsNullOrEmpty(source) || depth > 5) return false;
        if (DisplayForms.TryGet(source, out target) || TryTranslate(source, out target) ||
            (Plugin.Trans != null && Plugin.Trans.TryForwardLookupMaster(source, out target))) return true;
        string core = source.Trim();
        if (core.Length != source.Length && TryLabel(core, out var inner, depth + 1))
        {
            int start = source.Length - source.TrimStart().Length;
            target = source[..start] + inner + source[(start + core.Length)..];
            return true;
        }
        int end = source.IndexOf('>');
        if (source[0] == '<' && end > 1 && source.EndsWith('>'))
        {
            string tag = source[1..end].Split('=', ' ')[0];
            string close = "</" + tag + ">";
            if (source.Length > end + 1 + close.Length && source.EndsWith(close, StringComparison.Ordinal) &&
                TryLabel(source[(end + 1)..^close.Length], out var body, depth + 1))
            {
                target = source[..(end + 1)] + body + close;
                return true;
            }
        }
        if (depth == 0 && source.Contains('\n'))
        {
            var lines = MasterDataTranslator.Normalize(source).Split('\n');
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
                if (TryLabel(lines[i], out var line, depth + 1)) { lines[i] = line; changed = true; }
            if (changed) { target = MasterDataTranslator.Styled(string.Join("\n", lines), source); return true; }
        }
        return false;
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

    private static void TrackTmp(TMP_Text text)
    {
        int id = text.GetInstanceID();
        if (_trackedTmp.Count >= 4096 && !_trackedTmp.ContainsKey(id))
        {
            PruneTrackedTmp();
        }
        if (_trackedTmp.TryGetValue(id, out var previous) && previous != text) _forms.Remove(id);
        _trackedTmp[id] = text;
    }

    private static void PruneTrackedTmp()
    {
        var dead = new List<int>();
        foreach (var pair in _trackedTmp)
        {
            if (pair.Value == null) dead.Add(pair.Key);
        }
        foreach (int id in dead) { _trackedTmp.Remove(id); _forms.Remove(id); }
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
            if (string.IsNullOrEmpty(source) || (!ContainsLabelCharacters(source) && !_translations.ContainsKey(source))) return;

            TrackTmp(__instance);

            if (!TranslationState.IsEnabled || !TryTranslateDisplay(__instance, source, out var target) ||
                string.IsNullOrEmpty(target) || StringComparer.Ordinal.Equals(source, target)) return;
            __state = source;
            _isTranslating = true;
            try
            {
                __instance.PopulateTextBackingArray(target);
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
        if (_isTranslating || __instance == null || UiTextScope.IsProtected(__instance)) return;

        int id = __instance.GetInstanceID();
        if (string.IsNullOrEmpty(value))
        {
            _legacyOriginals.Remove(id);
            return;
        }

        _legacyOriginals[id] = (__instance, value);
        if (TranslationState.IsEnabled && TryLabel(value, out var translated)) value = translated;
    }

    public static void RefreshActiveTexts()
    {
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
        foreach (int id in deadTmp) { _trackedTmp.Remove(id); _forms.Remove(id); }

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
                if (enabled && TryLabel(original, out var translated)) next = translated;
                _isTranslating = true;
                try { component.text = next; }
                finally { _isTranslating = false; }
            }
            catch (Exception ex) { WarnOnce("Legacy refresh", ex); }
        }
        foreach (int id in deadLegacy) _legacyOriginals.Remove(id);
    }

    public static void Clear()
    {
        Reported.Clear();
        _trackedTmp.Clear();
        _legacyOriginals.Clear();
        _forms.Clear();
        _translations.Clear();
    }
}
