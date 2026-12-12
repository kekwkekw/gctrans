using System.Linq;
using KeywordList = Il2CppSystem.Collections.Generic.List<Gc.Database.NovelKeyWordCellData>;
using Gc;
using Gc.Database;
using GCCanvas.Services;
using HarmonyLib;

namespace GCCanvas.Patches;

[HarmonyPatch]
public static class GlossaryPatch
{
    private static readonly System.Collections.Generic.Dictionary<int, (NovelKeyWordDetailParts Owner, string Original, bool Translated)> Rubies = new();
    private static bool Enabled => TranslationState.IsEnabled && Config.TranslationLanguage.Value == "ko";

    private static string SortTitle(string jp) =>
        Plugin.Trans != null && Plugin.Trans.TryField("mNovelKeyWords", "ml_keyword", jp, out var ko) ? ko : jp;

    // OnActive captures this list in its sort callback. Keep the original rows
    // (including selection) and reorder the same list before native reindexing.
    private static DatabaseTopController _page;
    private static KeywordList _rows;
    private static NovelKeyWordCellData[] _native;

    [HarmonyPostfix, HarmonyPatch(typeof(DatabaseTopController), "CreateKeywordCellData")]
    public static void SortKeywords(DatabaseTopController __instance, KeywordList __result)
    {
        ForgetPage();
        if (__result == null) return;
        _native = new NovelKeyWordCellData[__result.Count];
        for (int i = 0; i < _native.Length; i++) _native[i] = __result[i];
        _page = __instance;
        _rows = __result;
        if (Enabled) Order(true);
    }

    private static void Order(bool korean)
    {
        var order = korean ? GlossaryIndex.Sort(_native, r => SortTitle(r.KeyWord)).ToArray() : _native;
        for (int i = 0; i < order.Length; i++) _rows[i] = order[i];
    }

    [HarmonyPostfix, HarmonyPatch(typeof(DatabaseTopController), "OnDisActive")]
    public static void Leave(DatabaseTopController __instance)
    {
        if (_page == __instance) ForgetPage();
    }

    private static void ForgetPage()
    {
        _page = null;
        _rows = null;
        _native = null;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(DatabaseTopController), "CreateIndexCellData")]
    public static bool CreateIndices(Il2CppSystem.Collections.Generic.IReadOnlyList<NovelKeyWordCellData> __0,
        ref Il2CppSystem.Collections.Generic.List<NovelIndexCellData> __result)
    {
        if (!Enabled || __0 == null) return true;
        var titles = new System.Collections.Generic.List<string>();
        int count = __0.Cast<Il2CppSystem.Collections.Generic.IReadOnlyCollection<NovelKeyWordCellData>>().Count;
        for (int i = 0; i < count; i++) titles.Add(SortTitle(__0[i].KeyWord));
        var indices = new Il2CppSystem.Collections.Generic.List<NovelIndexCellData>();
        foreach (var section in GlossaryIndex.Sections(titles))
            indices.Add(new NovelIndexCellData(section.Label, section.Position));
        __result = indices;
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(NovelKeyWordDetailParts), "Setup")]
    public static void HideJapaneseRuby(NovelKeyWordDetailParts __instance)
    {
        if (__instance.titleText == null || __instance.titleRubyText == null) return;
        bool translated = GlossaryIndex.HasHangul(__instance.titleText.text)
            || (Plugin.Trans != null && Plugin.Trans.TryForwardLookupMaster(__instance.titleText.text, out _));
        Rubies[__instance.GetInstanceID()] = (__instance, __instance.titleRubyText.text, translated);
        if (Enabled && translated) __instance.titleRubyText.text = "";
    }

    public static void Refresh(bool korean)
    {
        if (_page != null && _page.keywordList != null && _page.keywordList.isActiveAndEnabled &&
            _page._sortAndOrderButtonSet != null && _rows != null && _rows.Count == _native.Length)
        {
            Order(korean && Enabled);
            _page._sortAndOrderButtonSet.SortByCurrentSetting();
            var list = _page.keywordList;
            var data = list.GetData();
            for (int i = 0; data != null && i < data.Count; i++)
            {
                if (!data[i].IsSelected) continue;
                list.SetPosition(i, 0f, 0f);
                break;
            }
        }
        foreach (var pair in Rubies.ToArray())
        {
            var row = pair.Value;
            if (row.Owner == null) { Rubies.Remove(pair.Key); continue; }
            if (row.Owner.titleRubyText != null)
                row.Owner.titleRubyText.text = korean && row.Translated ? "" : row.Original;
        }
    }
    public static void Clear() { ForgetPage(); Rubies.Clear(); }
}
