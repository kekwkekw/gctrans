using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GCMod.Services;

// An index is selected once per plugin session. Payload availability is separate.
public static class ImageIndexCache
{
    public static bool IsHash(string value) => value != null && Regex.IsMatch(value, "^[0-9a-f]{64}$");

    public static async Task<ImageCatalog> PrepareAsync(HttpClient client, string remoteRoot, string bundledRoot,
        string cacheRoot, string expectedHash, CancellationToken token)
    {
        // Removing this optional pointer explicitly disables v2 selection.
        if (!IsHash(expectedHash)) return null;
        try
        {
            string cached = Path.Combine(cacheRoot, "indexes", expectedHash + ".json");
            var index = await ReadAsync(cached, expectedHash, token).ConfigureAwait(false);
            bool cachedValid = index != null;
            index ??= await ReadAsync(Path.Combine(bundledRoot, "image-indexes", expectedHash + ".json"), expectedHash, token).ConfigureAwait(false);
            if (index == null && remoteRoot != null)
            {
                byte[] raw = await ImageCache.Download(client, remoteRoot + "/image-indexes/" + expectedHash + ".json",
                    ImageCatalog.IndexMaxBytes, token).ConfigureAwait(false);
                string json = Encoding.UTF8.GetString(raw);
                if (ImageCatalog.Hash(json) != expectedHash) throw new FormatException("Image index hash mismatch");
                index = ImageCatalog.ParseIndex(json);
                await ImageCache.Save(cached, raw, token).ConfigureAwait(false);
                cachedValid = true;
            }
            if (index != null)
            {
                // Cache even a bundled index so it can be selected as last-known-good.
                if (!cachedValid)
                {
                    string bundled = Path.Combine(bundledRoot, "image-indexes", expectedHash + ".json");
                    await ImageCache.Save(cached, await File.ReadAllBytesAsync(bundled, token).ConfigureAwait(false), token).ConfigureAwait(false);
                }
                string pointer = Path.Combine(cacheRoot, "active-index.sha256");
                string previous = File.Exists(pointer) && new FileInfo(pointer).Length == 64 ?
                    await File.ReadAllTextAsync(pointer, token).ConfigureAwait(false) : null;
                await ImageCache.Save(pointer, Encoding.ASCII.GetBytes(expectedHash), token).ConfigureAwait(false);
                // Bound metadata history as well as PNG storage. Never prune bundled indexes.
                try
                {
                    foreach (string old in Directory.GetFiles(Path.Combine(cacheRoot, "indexes"), "*.json"))
                    {
                        string oldHash = Path.GetFileNameWithoutExtension(old);
                        if (IsHash(oldHash) && oldHash != expectedHash && oldHash != previous) File.Delete(old);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { Logger.Warn("Image index history cleanup deferred: " + ex.Message); }
                Logger.Info("Image index ready: " + index.Entries.Count + " targets; payloads load on demand");
                return index;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException || ex is HttpRequestException || ex is UnauthorizedAccessException ||
            ex is FormatException || ex is System.Text.Json.JsonException || ex is OperationCanceledException)
        { Logger.Warn("Keeping last verified image index: " + ex.Message); }

        try
        {
            string pointer = Path.Combine(cacheRoot, "active-index.sha256");
            if (!File.Exists(pointer) || new FileInfo(pointer).Length != 64) return null;
            string hash = await File.ReadAllTextAsync(pointer, token).ConfigureAwait(false);
            if (!IsHash(hash)) return null;
            return await ReadAsync(Path.Combine(cacheRoot, "indexes", hash + ".json"), hash, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException || ex is System.Text.Json.JsonException)
        { Logger.Warn("Image index fallback unavailable: " + ex.Message); return null; }
    }

    private static async Task<ImageCatalog> ReadAsync(string path, string hash, CancellationToken token)
    {
        if (!File.Exists(path) || new FileInfo(path).Length > ImageCatalog.IndexMaxBytes) return null;
        string json = await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
        return ImageCatalog.Hash(json) == hash ? ImageCatalog.ParseIndex(json) : null;
    }
}
