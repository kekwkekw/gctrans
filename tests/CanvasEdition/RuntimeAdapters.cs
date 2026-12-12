using GCCanvas.Services;

// Only the Unity-facing boundaries are replaced. The real session, cache,
// manager and template dictionaries run inside the offline CI process.
namespace GCCanvas
{
    internal static class Plugin
    {
        internal static void NotifyLoadFailure() => throw new Exception("Load failure");
    }

    internal static class Config
    {
        internal static class AsyncMode { internal static bool Value => false; }
        internal static class MasterDataTables { internal static string[] Value => ["*"]; }
    }

    internal static class TranslationState
    {
        internal static void ApplyNow(bool changed) { }
    }
}

namespace GCCanvas.Patches
{
    internal static class ImagePatch
    {
        internal static ImagePayloadStore Store;
        internal static void Initialize(string root, string language, ImagePayloadStore store)
        {
            Store?.Dispose();
            Store = store;
        }
    }

    internal static class UiPatch
    {
        internal static void Publish(Dictionary<string,string> entries) { }
    }
}
