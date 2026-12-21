using System;
using Il2CppGc;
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
    internal static bool InPrivateReplay => _formatting;

    internal static void Capture(string original, Func<string> render,
        string producer = nameof(SkillDescriptionPatch), string role = nameof(SkillDescriptionHelper.ReplaceDescriptionWithParameter))
    {
        if (_formatting || string.IsNullOrEmpty(original)) return;
        _formatting = true;
        try { DisplayForms.Remember(original, render(), producer, role, Plugin.Trans?.Edition); }
        catch (Exception ex)
        {
            if (!_reported) { _reported = true; Logger.Warn("[Skill] Keeping original description: " + ex); }
        }
        finally { _formatting = false; }
    }

    // Restrict a formatter source to its actual domains. For example, rank
    // conditions reference passives; their old catalog descriptions still ship.
    private static bool TryDescription(string source, out string translated)
    {
        var master = Plugin.Trans;
        bool active = master.TryField("mActiveSkills", "ml_description", source, out var a);
        bool passive = master.TryField("mPassiveSkills", "ml_description", source, out var b);
        translated = null;
        if (active && passive && a != b) return false;
        if (!active && !passive) return master.TryForwardLookupMaster(source, out translated);
        translated = active ? a : b;
        return translated != source;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(SkillDescriptionHelper), nameof(SkillDescriptionHelper.ReplaceDescriptionWithParameter))]
    public static void AfterReplaceDescription(SkillDescriptionHelper.DescriptionSettings __0, string __result)
    {
        if (_formatting || __0 == null || string.IsNullOrEmpty(__result) || Plugin.Trans == null ||
            !TryDescription(__0.Description, out var ko)) return;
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
        Capture(rendered, () => convert ? TinyHelpHelper.GetConvertedDescription(ko) : TinyHelpHelper.GetDeletedDescription(ko),
            nameof(SkillDescriptionPatch), convert ? nameof(TinyHelpHelper.GetConvertedDescription) : nameof(TinyHelpHelper.GetDeletedDescription));
    }
}
