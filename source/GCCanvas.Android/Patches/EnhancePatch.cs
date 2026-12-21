using Il2CppGc;
using GCCanvas.Services;
using HarmonyLib;

namespace GCCanvas.Patches;

[HarmonyPatch]
public static class EnhancePatch
{
	[HarmonyPostfix]
	[HarmonyPatch(typeof(GcOptionData), "SetPowerSaving")]
	public static void ChangeFrameRate() => FrameRateSettings.NativeSettingsApplied();

}
