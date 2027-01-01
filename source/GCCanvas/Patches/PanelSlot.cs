using System;
#if GCCANVAS_ANDROID
using Il2CppTMPro;
using Il2CppGc.Gacha;
using Il2CppGc.SubUnit;
using Il2CppGc.Battle.UI;
#else
using TMPro;
using Gc.Gacha;
using Gc.SubUnit;
using Gc.Battle.UI;
#endif

namespace GCCanvas.Patches;

internal static class PanelSlot
{
    private static bool warned;

    internal static string Fit(TMP_Text label, string target)
    {
        try
        {
            if (string.IsNullOrEmpty(target)) return target;
            if (PanelFlow.TryTitle(target, out var title) &&
                label.GetComponentInParent<GachaTopController>(true)?._currentGachaTitle == label)
                return title;

#if PANEL_QA
            if (target.Length > 20 && target.Contains('/'))
            {
                if (label.GetComponentInParent<SkillInfo>(true)?._detailText?._text == label)
                    Trace("battle", target);
                if (label.GetComponentInParent<GachaSlidePartsSkillOrAdultDetail>(true)?._skillDetail == label)
                    Trace("slide", target);
                if (label.GetComponentInParent<SubUnitIntimacyView>(true)?._ultimateSkillDescriptionText == label)
                    Trace("detail", target);
            }
#endif
            if (!PanelFlow.Candidate(target)) return target;
            if (label.GetComponentInParent<GachaSlidePartsSkillOrAdultDetail>(true)?._skillDetail == label)
                return PanelFlow.Skill(target, true);
            if (label.GetComponentInParent<SubUnitIntimacyView>(true)?._ultimateSkillDescriptionText == label)
                return PanelFlow.Skill(target, false);
        }
        catch (Exception ex)
        {
            if (!warned) { warned = true; Logger.Warn("[Layout] Kept translation: " + ex.GetType().Name); }
        }
        return target;
    }
#if PANEL_QA
    private static readonly System.Collections.Generic.HashSet<string> seen = new();
    private static void Trace(string slot, string value)
    {
        string line = slot + " " + value.Replace("\n", "↵");
        if (seen.Count < 100 && seen.Add(line)) Logger.Info("[PanelQA] " + line);
    }
#endif
}
