using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GCCanvas.Services;

// A session never changes dictionaries in place. Only the main thread publishes a completed session.
internal sealed class TranslationSession
{
    internal TranslationCache Cache { get; }
    internal MasterDataTranslator Master { get; }
    internal string Identity { get; }

    private TranslationSession(TranslationCache cache, string[] enabled, TranslationSession current)
    {
        Cache = cache;
        Identity = cache.Identity + "/" + string.Join(",", enabled);
        Master = current != null && current.Identity == Identity
            ? current.Master : new MasterDataTranslator(cache.Master, enabled);
    }

    internal static async Task<TranslationSession> OpenAsync(TranslationCache cache,
        string[] enabled, bool localOnly, CancellationToken token, TranslationSession current = null)
    {
        try
        {
            await cache.PrepareStartupAsync(token, localOnly).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var session = new TranslationSession(cache, enabled, current);
            token.ThrowIfCancellationRequested();
            return session;
        }
        catch { cache.ImageStore?.Dispose(); throw; }
    }
}
