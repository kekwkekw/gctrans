using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GCCanvas.Services;

public static class ImageCache
{
    internal static TimeSpan HeaderTimeout = TimeSpan.FromSeconds(10);
    internal static TimeSpan ReadIdleTimeout = TimeSpan.FromSeconds(10);
    internal static Func<int, TimeSpan> TotalTimeout = DefaultTotalTimeout;
    private const int MaxRedirects = 2;

    private static bool IsAllowedRedirectHost(string host) =>
        host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase);

    internal static TimeSpan DefaultTotalTimeout(int maxBytes) =>
        TimeSpan.FromSeconds(Math.Clamp(15 + Math.Max(0, maxBytes) / (256 * 1024), 15, 45));

    internal static async Task<byte[]> Download(HttpClient client, string url, int maxBytes, CancellationToken token)
    {
        using var total = CancellationTokenSource.CreateLinkedTokenSource(token);
        total.CancelAfter(TotalTimeout(maxBytes));
        var current = new Uri(url);
        for (int hops = 0; ; hops++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
            async Task<HttpResponseMessage> SendAsync()
            {
                using var headers = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
                headers.CancelAfter(HeaderTimeout);
                return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headers.Token).ConfigureAwait(false);
            }
            using var response = await SendAsync().ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 307 or 308)
            {
                var location = response.Headers.Location;
                if (hops >= MaxRedirects || location == null || !Uri.TryCreate(current, location, out var nextUri) ||
                    nextUri.Scheme != Uri.UriSchemeHttps || !IsAllowedRedirectHost(nextUri.Host))
                    throw new HttpRequestException("Invalid or excessive download redirect");
                current = nextUri;
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > maxBytes) throw new IOException("Download exceeds size limit");
            using var stream = await response.Content.ReadAsStreamAsync(total.Token).ConfigureAwait(false);
            using var output = new MemoryStream();
            byte[] buffer = new byte[32768];
            while (true)
            {
                int count;
                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(total.Token))
                {
                    idle.CancelAfter(ReadIdleTimeout);
                    count = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), idle.Token).ConfigureAwait(false);
                }
                if (count <= 0) break;
                if (output.Length + count > maxBytes) throw new IOException("Download exceeds size limit");
                output.Write(buffer, 0, count);
            }
            return output.ToArray();
        }
    }

    internal static async Task Save(string path, byte[] bytes, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
