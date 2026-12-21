using HarmonyLib;
using Il2CppGcObfuscate.Service;

namespace GCCanvas.Patches;

/// <summary>
/// Restores the original Android APK signature digest expected by the game server
/// when running a locally re-signed KoPatcher/LemonLoader build.
/// </summary>
[HarmonyPatch]
public static class SignaturePatch
{
    private const string OriginalSignatureSha256 =
        "e1c9497149f8f2096fe428641ccea1840b03217cf579c9f9d95d32dc5b665c01";

    [HarmonyPostfix]
    [HarmonyPatch(typeof(AndroidSignature), nameof(AndroidSignature.sha256))]
    public static void PatchSignature(ref string __result)
    {
        __result = OriginalSignatureSha256;
    }
}
