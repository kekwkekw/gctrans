using System;
using System.Collections.Generic;
using GCCanvas.Services;
using Gc;
using Gc.Master;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace GCCanvas.Patches;

// Gc.TextConfig getters -> LocalizedTextUiService.GetText -> TextConfigCache.GetValue.
// Observe the field before formatting. Never write to the cache or patch String.Format.
[HarmonyPatch]
internal static class TextConfigPatch
{
    private sealed record Binding(Component Owner, TextConfigForm Form, string Translation, string Key);
    private static readonly Dictionary<int,Binding> Bound = new();
    private static readonly TextConfigMatcher Matcher = new();
    internal static Func<long> Now = static () => Environment.TickCount64;
    private static int _mainThread;
    private static bool _warned;
    private static readonly HashSet<string> Traced = new();

    // Preview builds and opt-in diagnostics. Record only config identifiers.
    private static void Trace(string key, string stage)
    {
        if ((MyPluginInfo.Build == MyPluginInfo.PLUGIN_VERSION && !TranslationDiagnostics.Enabled) || Traced.Count >= 96 ||
            string.IsNullOrEmpty(key) || key.Length > 96) return;
        foreach (char c in key)
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_')) return;
        string entry = stage + " " + key;
        if (!Traced.Add(entry)) return;
        try { Plugin.Log.LogInfo("[TextConfig] " + entry); }
        catch (Exception) { /* Binding must survive a logging failure. */ }
    }

    internal static void Initialize() => _mainThread = Environment.CurrentManagedThreadId;

    private static string Lookup(string template) =>
        Plugin.Trans != null && Plugin.Trans.TryField("mTextConfig", "ml_value", template, out var ko) ? ko : null;

    // SetupOmake and the inlined OnLoad both format GetItemName(type, id), count.
    // Revalidate the popup and sample before selecting a name table on republish.
    private static string GachaBonusName(Component owner, TextConfigForm form, string token, string value)
    {
        if (token != "{0}" || Plugin.Trans == null) return value;
        var popup = owner.GetComponentInParent<GachaConfirmationPopup>(true);
        if (popup == null || popup._omakeText != owner) return value;
        var gacha = popup._execData?.GachaMaster;
        if (gacha == null) return value;
        var bonus = GachaBonusMaster.GetSampleBonusMaster(gacha.BonusGroupId);
        if (bonus == null || form.Source != string.Format(form.Template, value, bonus.ItemCount)) return value;
        string table = UiTextLookup.ItemNameTable(bonus.ItemType);
        if (table == null || ItemMaster.GetItemName(bonus.ItemType, new Il2CppSystem.Nullable<int>(bonus.ItemId)) != value)
            return value;
        return Plugin.Trans.TryField(table, "ml_name", value, out var ko) ? ko : value;
    }

    // Only resolve slots whose native type is known. Neither player names nor
    // formatted values should be translated by an unrestricted master lookup.
    private static string Render(Component owner, TextConfigForm form, string key, string target)
    {
        static string ItemName(string token, string value) =>
            token == "{0}" && Plugin.Trans != null && Plugin.Trans.TryField("mItems", "ml_name", value, out var ko)
                ? ko : value;

        // Utility time formats can take a native "remaining" prefix as a slot.
        // Translate the entire countdown so Korean can reorder that prefix.
        // Never reinterpret free-form arguments from unrelated templates.
        if (form.Template is ("{1}{0}日" or "{1}{0}時間" or "{1}{0:0;0;1}分" or
                "{0}{1:0;0;1}秒" or "{0}{1}時間{2}分" or "{0}{1}分{2}秒") &&
            (form.Source.StartsWith("あと", StringComparison.Ordinal) ||
             form.Source.StartsWith("残り", StringComparison.Ordinal)) &&
            UiPatch.TryTranslate(form.Source, out var remaining))
            return remaining;

        form.TryRender(target, out var translated, key switch
        {
            "Recovery_Ap_ItemCount_MessageFormat" or "Recovery_Bp_ItemCount_MessageFormat" => ItemName,
            "Gacha_Omake_Format" when form.Template == "おまけ：{0} ×{1}" =>
                (token, value) => GachaBonusName(owner, form, token, value),
            _ => Plugin.Trans == null ? null : (token, value) =>
                TextConfigSlots.Resolve(form.Template, token, value, Plugin.Trans.TryField,
                    s => UiPatch.TryTranslate(s, out var ui) ? ui : null)
        });
        return translated;
    }

    private static void Warn(Exception ex)
    {
        if (_warned) return;
        _warned = true;
        Plugin.Log.LogWarning("[TextConfig] Keeping native text: " + ex.GetType().Name);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(TextConfigCache), nameof(TextConfigCache.GetValue))]
    internal static void Observe(string __result, string __0)
    {
        if (Environment.CurrentManagedThreadId != _mainThread) return;
        if (string.IsNullOrEmpty(__result)) return;
        try
        {
            var target = Lookup(__result);
            // A literal TextConfig can conflict with the UI or another table.
            // Retain only literals that need a distinct field translation.
            if (!__result.Contains('{') && (target == null || target == __result ||
                (UiPatch.TryTranslate(__result, out var ui) && ui == target))) return;
            Matcher.Observe(Now(), __result, target, __0);
            Trace(__0, "lookup");
        }
        catch (Exception ex) { Warn(ex); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(TMP_Text), "text", MethodType.Setter)]
    internal static void Assign(TMP_Text __instance, string __0)
    {
        if (Environment.CurrentManagedThreadId != _mainThread) return;
        // Native TMP_Text.set_text returns early without touching m_TextBackingArray when
        // assigned the exact same string. Only bump generation on effective changes.
        if (__instance != null && !string.Equals(__instance.text, __0, StringComparison.Ordinal))
            UiPatch.NotifyExternalWrite(__instance);
        Bind(__instance, __0);
    }

    // This build shares the SetText(string) and SetText(string,bool) native
    // address. Patch only the string entry and consume the common first argument.
    [HarmonyPrefix, HarmonyPatch(typeof(TMP_Text), nameof(TMP_Text.SetText), new[] { typeof(string) })]
    internal static void SetText(TMP_Text __instance, string __0)
    {
        if (Environment.CurrentManagedThreadId != _mainThread) return;
        if (__instance != null) UiPatch.NotifyExternalWrite(__instance);
        Bind(__instance, __0);
    }

    internal static void Bind(Component owner, string source)
    {
        if (Environment.CurrentManagedThreadId != _mainThread) return;
        if (Matcher.Count == 0 && Bound.Count == 0) return;
        try
        {
            if (owner == null) return;
            int id = owner.GetInstanceID();
            Bound.Remove(id);
            if (Matcher.Count == 0 || Matcher.Match(Now(), source) is not { } match ||
                UiTextScope.IsProtected(owner)) return;
            var translated = Render(owner, match.Form, match.Key, match.Target);
            if (Bound.Count >= 4096)
            {
                foreach (int old in new List<int>(Bound.Keys))
                    if (Bound[old].Owner == null) Bound.Remove(old);
                if (Bound.Count >= 4096) return;
            }
            Trace(match.Key, translated == null ? "untranslated" : "bound");
            Bound[id] = new Binding(owner, match.Form, translated, match.Key);
        }
        catch (Exception ex) { Warn(ex); }
    }

    internal static bool TryGet(Component owner, string source, out string result)
    {
        result = null;
        if (Bound.Count == 0 || !Bound.TryGetValue(owner.GetInstanceID(), out var binding) ||
            binding.Owner != owner || binding.Form.Source != source) return false;
        result = binding.Translation;
        return result != null;
    }

    internal static string UntranslatedKey(Component owner, int id, string source) =>
        Bound.TryGetValue(id, out var binding) && binding.Owner == owner && binding.Form.Source == source &&
        (string.IsNullOrEmpty(binding.Translation) || binding.Translation == source) ? binding.Key : null;

    // Late startup and edition changes must also update already-visible labels.
    internal static void Publish()
    {
        Matcher.Clear();
        foreach (var id in new List<int>(Bound.Keys))
        {
            var item = Bound[id];
            Bound.Remove(id);
            if (item.Owner == null) continue;
            try
            {
                var translated = Render(item.Owner, item.Form, item.Key, Lookup(item.Form.Template));
                Bound[id] = item with { Translation = translated };
            }
            catch (Exception ex) { Warn(ex); }
        }
    }

    internal static void Forget(int id) => Bound.Remove(id);
    internal static void Clear()
    {
        _mainThread = 0;
        Matcher.Clear();
        _warned = false;
        Traced.Clear();
        Bound.Clear();
    }
}
