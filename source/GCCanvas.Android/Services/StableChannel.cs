using System;
using System.IO;

namespace GCCanvas.Services;

internal static class StableChannel
{
    // A higher runtime is still deferred for the receipt, but polling cannot upgrade this process.
    internal static bool ShouldRetry(string state, TranslationCache cache) =>
        state == "deferred" && cache.RequiredRuntime == null;

    internal static string State(TranslationCache cache, string cacheRoot, bool localOnly = false)
    {
        if (!cache.Online) return "local";
        if (localOnly) return "pending";
        var advertised = cache.SelectedRemotePointer;
        if (cache.RetryUpdate || advertised == null) return "deferred";

        // TranslationCache writes the exact pointer only after verifying the
        // edition. Include minRuntime, which isn't exposed by TranslationCache.
        try
        {
            string path = Path.Combine(cacheRoot, cache.Language, "stable", "active.json");
            using var selected = File.OpenRead(path);
            if (selected.Length != advertised.Length) return "deferred";
            Span<byte> bytes = stackalloc byte[4096];
            var raw = bytes[..advertised.Length];
            selected.ReadExactly(raw);
            if (!raw.SequenceEqual(advertised)) return "deferred";
            var remote = EditionFormat.Parse(advertised, true);
            return remote.Sequence == cache.Sequence && remote.Commit == cache.Commit &&
                remote.Digest == cache.Identity && remote.Minimum <= Version.Parse(MyPluginInfo.PLUGIN_VERSION)
                ? "current" : "deferred";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "deferred";
        }
    }
}
