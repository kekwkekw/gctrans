using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GCCanvas.Services;

public sealed class ImageCatalog
{
    public const int IndexMaxBytes = 2 * 1024 * 1024;
    [JsonPropertyName("schema")] public string Schema { get; set; }
    [JsonPropertyName("entries")] public List<ImageEntry> Entries { get; set; }
    [JsonPropertyName("prefetch")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string> Prefetch { get; set; }

    public static string Hash(string json) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json))).ToLowerInvariant();

    public static ImageCatalog Parse(string json)
    {
        return Validate(json, false);
    }

    public static ImageCatalog ParseIndex(string json) => Validate(json, true);

    private static ImageCatalog Validate(string json, bool extended)
    {
        if (json == null || (extended && System.Text.Encoding.UTF8.GetByteCount(json) > IndexMaxBytes))
            throw new FormatException("Image index exceeds size limit");
        if (extended)
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new FormatException("Invalid image index object");
            var fields = document.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
            if (fields.Length != 3 || !fields.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "schema", "entries", "prefetch" }))
                throw new FormatException("Invalid image index fields");
            if (document.RootElement.GetProperty("entries").ValueKind != JsonValueKind.Array ||
                document.RootElement.GetProperty("prefetch").ValueKind != JsonValueKind.Array)
                throw new FormatException("Invalid image index arrays");
            foreach (var item in document.RootElement.GetProperty("entries").EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) throw new FormatException("Invalid image entry object");
                var names = item.EnumerateObject().Select(p => p.Name).ToArray();
                if (names.Length != 7 || !names.ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "kind", "name", "width", "height", "file", "sha256", "bytes" }))
                    throw new FormatException("Invalid image entry fields");
            }
        }
        var catalog = JsonSerializer.Deserialize<ImageCatalog>(json, new JsonSerializerOptions { MaxDepth = 16 });
        if (catalog?.Schema != (extended ? "gc-images-v2" : "gc-images-v1") || catalog.Entries == null ||
            catalog.Entries.Count > (extended ? 4096 : 256))
            throw new FormatException("Invalid image catalog");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var payloads = new Dictionary<string, ImageEntry>(StringComparer.Ordinal);
        long total = 0;
        foreach (var entry in catalog.Entries)
        {
            if (entry == null || (entry.Kind != "sprite" && entry.Kind != "texture") ||
                string.IsNullOrWhiteSpace(entry.Name) || entry.Name.Length > 160 ||
                entry.Width < 1 || entry.Height < 1 || entry.Width > 4096 || entry.Height > 4096 ||
                entry.Bytes < 33 || entry.Bytes > 8 * 1024 * 1024 ||
                entry.Sha256 == null || !Regex.IsMatch(entry.Sha256, "^[0-9a-f]{64}$") ||
                entry.File != "images/" + entry.Sha256 + ".png" || !keys.Add(entry.Key))
                throw new FormatException("Invalid or duplicate image target");
            if (payloads.TryGetValue(entry.File, out var peer))
            {
                if (extended && (peer.Bytes != entry.Bytes || peer.Width != entry.Width || peer.Height != entry.Height))
                    throw new FormatException("Shared image identity mismatch");
            }
            else { payloads.Add(entry.File, entry); if (extended) total += entry.Bytes; }
            if (!extended) total += entry.Bytes;
        }
        if (total > (extended ? 512L : 64L) * 1024 * 1024) throw new FormatException("Image catalog exceeds size limit");
        if (extended && (catalog.Prefetch == null || catalog.Prefetch.Count > 64 ||
            catalog.Prefetch.Distinct(StringComparer.Ordinal).Count() != catalog.Prefetch.Count ||
            catalog.Prefetch.Any(key => key == null || !keys.Contains(key))))
            throw new FormatException("Invalid image prefetch targets");
        return catalog;
    }
}

public sealed class ImageEntry
{
    [JsonPropertyName("kind")] public string Kind { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; }
    [JsonPropertyName("width")] public int Width { get; set; }
    [JsonPropertyName("height")] public int Height { get; set; }
    [JsonPropertyName("file")] public string File { get; set; }
    [JsonPropertyName("sha256")] public string Sha256 { get; set; }
    [JsonPropertyName("bytes")] public int Bytes { get; set; }
    [JsonIgnore] public string Key => Kind + ":" + Name + ":" + Width + "x" + Height;

    public bool Matches(byte[] bytes)
    {
        if (bytes == null || bytes.Length != Bytes || bytes.Length < 33 ||
            !bytes.Take(8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) ||
            bytes[12] != 73 || bytes[13] != 72 || bytes[14] != 68 || bytes[15] != 82) return false;
        int ReadInt(int offset) => (bytes[offset] << 24) | (bytes[offset+1] << 16) | (bytes[offset+2] << 8) | bytes[offset+3];
        return ReadInt(16) == Width && ReadInt(20) == Height &&
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() == Sha256;
    }
}
