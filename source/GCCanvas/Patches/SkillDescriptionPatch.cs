using System;
using Gc;
using GCCanvas.Services;
using HarmonyLib;

namespace GCCanvas.Patches;

// The native result is always Japanese. Construct a private set of formatting
// arguments for Korean and let the original game handle numbers and markup.
[HarmonyPatch]
public static class SkillDescriptionPatch
{
    [ThreadStatic] private static bool _formatting;
    private static bool _reported;

    private static void Capture(string original, Func<string> render)
    {
        _formatting = true;
        try { DisplayForms.Remember(original, render()); }
        catch (Exception ex)
        {
            if (!_reported) { _reported = true; Logger.Warn("[Skill] Keeping original description: " + ex); }
        }
        finally { _formatting = false; }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(SkillDescriptionHelper), nameof(SkillDescriptionHelper.ReplaceDescriptionWithParameter))]
    public static void AfterReplaceDescription(SkillDescriptionHelper.DescriptionSettings __0, string __result)
    {
        if (_formatting || __0 == null || string.IsNullOrEmpty(__result) || Plugin.Trans == null ||
            !Plugin.Trans.TryForwardLookupMaster(__0.Description, out var ko)) return;
        Capture(__result, () =>
        {
            // IL2CPP may box an empty Nullable<int> as a null reference. Copy the
            // native value fields as-is, without reading PrevLevel via interop.
            var copy = __0.MemberwiseClone().Cast<SkillDescriptionHelper.DescriptionSettings>();
            copy.Description = ko;
            return SkillDescriptionHelper.ReplaceDescriptionWithParameter(copy);
        });
    }

    [HarmonyPostfix, HarmonyPatch(typeof(TinyHelpHelper), nameof(TinyHelpHelper.GetConvertedDescription))]
    public static void AfterTinyHelpConvert(string __0, string __result) => ObserveHelp(__0, __result, true);

    [HarmonyPostfix, HarmonyPatch(typeof(TinyHelpHelper), nameof(TinyHelpHelper.GetDeletedDescription))]
    public static void AfterTinyHelpDelete(string __0, string __result) => ObserveHelp(__0, __result, false);

    private static void ObserveHelp(string jp, string rendered, bool convert)
    {
        if (_formatting || string.IsNullOrEmpty(rendered) || Plugin.Trans == null) return;
        if (!DisplayForms.TryGet(jp, out var ko) && !Plugin.Trans.TryForwardLookupMaster(jp, out ko)) return;
        Capture(rendered, () => convert ? TinyHelpHelper.GetConvertedDescription(ko) : TinyHelpHelper.GetDeletedDescription(ko));
    }
}
