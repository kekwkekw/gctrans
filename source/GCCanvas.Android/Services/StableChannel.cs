using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GCCanvas.Services;

// Observe the same bounded channel response consumed by TranslationCache.
// RetryUpdate alone cannot distinguish a stale/conflicting pointer from success.
internal sealed class StableChannel(HttpMessageHandler handler) : DelegatingHandler(handler)
{
    private const string Pointer = MyPluginInfo.Channel + "/v1/ko.json";
    private byte[] _advertised;

    // The manager opens at most one edition at a time. Story and image requests
    // may run in parallel but never access the channel pointer.
    internal void BeginCheck() => _advertised = null;

    // A higher runtime is still deferred for the receipt, but polling cannot upgrade this process.
    internal static bool ShouldRetry(string state, TranslationCache cache) =>
        state == "deferred" && cache.RequiredRuntime == null;

    internal string State(TranslationCache cache, string cacheRoot, bool localOnly = false)
    {
        if (!cache.Online) return "local";
        if (localOnly) return "pending";
        if (cache.RetryUpdate || _advertised == null) return "deferred";

        // TranslationCache writes the exact pointer only after verifying the
        // edition. Include minRuntime, which isn't exposed by TranslationCache.
        try
        {
            string path = Path.Combine(cacheRoot, cache.Language, "stable", "active.json");
            using var selected = File.OpenRead(path);
            if (selected.Length != _advertised.Length) return "deferred";
            Span<byte> bytes = stackalloc byte[4096];
            var raw = bytes[.._advertised.Length];
            selected.ReadExactly(raw);
            if (!raw.SequenceEqual(_advertised)) return "deferred";
            var remote = EditionFormat.Parse(_advertised, true);
            return remote.Sequence == cache.Sequence && remote.Commit == cache.Commit &&
                remote.Digest == cache.Identity && remote.Minimum <= Version.Parse(MyPluginInfo.PLUGIN_VERSION)
                ? "current" : "deferred";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "deferred";
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var response = await base.SendAsync(request, token).ConfigureAwait(false);
        if (response.IsSuccessStatusCode && request.RequestUri.AbsoluteUri == Pointer)
        {
            try
            {
                await response.Content.LoadIntoBufferAsync(4096, token).ConfigureAwait(false);
                _advertised = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
        return response;
    }
}
