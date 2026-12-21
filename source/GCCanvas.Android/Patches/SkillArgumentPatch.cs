using Il2CppGc;
using HarmonyLib;

namespace GCCanvas.Patches;

// [[ml_name_N]] is resolved by the native parameter callback from an object
// or boss record. Only substitute the value requested by our private replay.
// The regular game callback always supplies the unmodified native name.
[HarmonyPatch]
public static class SkillArgumentPatch
{
    // Both passive and active descriptions may embed [[Askill_name_ID]].
    [HarmonyPostfix, HarmonyPatch(typeof(SkillDescriptionHelper), nameof(SkillDescriptionHelper.GetActiveSkillName))]
    public static void AfterActiveSkillName(ref string __result)
    {
        if (!SkillDescriptionPatch.InPrivateReplay || string.IsNullOrEmpty(__result) || Plugin.Trans == null) return;
        __result = Plugin.Trans.ResolveSkillArgument(true, __result) ?? __result;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(SkillDescriptionHelper.ActiveSkillSetting),
        nameof(SkillDescriptionHelper.ActiveSkillSetting.GetSideEffectName))]
    public static void AfterSideEffectName(ref string __result)
    {
        if (!SkillDescriptionPatch.InPrivateReplay || string.IsNullOrEmpty(__result) || Plugin.Trans == null) return;
        __result = Plugin.Trans.ResolveSkillArgument(false, __result) ?? __result;
    }
}
