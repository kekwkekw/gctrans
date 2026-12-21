using Il2CppGc;
using Il2CppGc.Master;
using HarmonyLib;

namespace GCCanvas.Patches;

// A single producer is shared by battle and unit previews. Its two descriptions
// have independent levels and are joined BEFORE TinyHelp sees the whole string.
// Keep the game result intact and replay only this read-only formatter.
[HarmonyPatch]
public static class UltimateDescriptionPatch
{
    [HarmonyPostfix, HarmonyPatch(typeof(SkillDescriptionHelper), nameof(SkillDescriptionHelper.GetUltimateDescription))]
    public static void AfterUltimate(ActiveSkillMaster __0, ActiveSkillMaster __1, int __2, int __3, bool __4, string __result)
    {
        if (__0 == null || __1 == null || Plugin.Trans == null) return;
        SkillDescriptionPatch.Capture(__result, () =>
        {
            Plugin.Trans.RememberUltimateTitle(__0.Name1, __1.Name2);
            var main = LocalizedCopy(__0);
            var sub = LocalizedCopy(__1);
            if (main == null || sub == null) return null;
            return SkillDescriptionHelper.GetUltimateDescription(main, sub, __2, __3, __4);
        }, nameof(UltimateDescriptionPatch), nameof(SkillDescriptionHelper.GetUltimateDescription));
    }

    private static ActiveSkillMaster LocalizedCopy(ActiveSkillMaster original)
    {
        string jp = original.Description;
        if (!Plugin.Trans.TryField("mActiveSkills", "ml_description", jp, out var ko)) return null;
        // MemberwiseClone is shallow: never write an element in a shared array.
        var source = original.ml_description;
        if (source == null || source.Length == 0) return null;
        var slots = new string[source.Length];
        for (int i = 0; i < slots.Length; i++)
        {
            string value = source[i];
            slots[i] = value == jp ? ko : value;
        }
        var copy = original.MemberwiseClone().Cast<ActiveSkillMaster>();
        copy.ml_description = slots;
        return copy.Description == ko ? copy : null;
    }
}
