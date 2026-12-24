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

    internal static TimeSpan DefaultTotalTimeout(int maxBytes) =>
        TimeSpan.FromSeconds(Math.Clamp(15 + Math.Max(0, maxBytes) / (256 * 1024), 15, 45));

    internal static async Task<byte[]> Download(HttpClient client, string url, int maxBytes, CancellationToken token)
    {
        using var total = CancellationTokenSource.CreateLinkedTokenSource(token);
        total.CancelAfter(TotalTimeout(maxBytes));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        HttpResponseMessage response;
        using (var headers = CancellationTokenSource.CreateLinkedTokenSource(total.Token))
        {
            headers.CancelAfter(HeaderTimeout);
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headers.Token).ConfigureAwait(false);
        }
        using (response)
        {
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
