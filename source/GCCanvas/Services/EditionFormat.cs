using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GCCanvas.Services;

internal sealed record Edition(long Sequence, string Commit, string Digest, Version Minimum)
{
    internal string Source => Commit == new string('0', 40) ? null : MyPluginInfo.Origin + "/" + Commit + "/content/ko";
}
internal sealed record DataFile(string Digest, int Size)
{
    internal bool Matches(byte[] bytes) => bytes?.Length == Size && EditionFormat.Hash(bytes) == Digest;
}

// No remote-provided URLs, arbitrary paths or executables. Parse before doing any file I/O.
internal static class EditionFormat
{
    internal static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    internal static bool IsHash(string value) => value != null && Regex.IsMatch(value, @"\A[0-9a-f]{64}\z");

    private static void Check(bool ok)
    {
        if (!ok) throw new InvalidDataException("Invalid GCCanvas edition");
    }

    private static void Fields(JsonElement node, params string[] fields)
    {
        var remaining = new HashSet<string>(fields, StringComparer.Ordinal);
        foreach (var p in node.EnumerateObject()) Check(remaining.Remove(p.Name));
        Check(remaining.Count == 0);
    }

    internal static Edition Parse(byte[] bytes, bool published)
    {
        using var doc = JsonDocument.Parse(bytes);
        var node = doc.RootElement;
        Check(node.ValueKind == JsonValueKind.Object);
        Check(node.TryGetProperty("schema", out var schema) && schema.GetInt32() == 1);
        Check(node.TryGetProperty("minRuntime", out var minimum) && minimum.ValueKind == JsonValueKind.String);
        Check(Version.TryParse(minimum.GetString(), out var version));
        Check(node.GetProperty("locale").GetString() == "ko");
        var hash = node.GetProperty("inventorySha256").GetString();
        var commit = node.GetProperty("sourceCommit").GetString();
        var seq = node.GetProperty("sequence").GetInt64();
        Check(seq >= 0 && IsHash(hash) && commit != null && Regex.IsMatch(commit, @"\A[a-f0-9]{40}\z"));
        var result = new Edition(seq, commit, hash, version);
        Check((result.Source != null) == (seq > 0) && (!published || seq > 0));
        return result;
    }

    internal static Dictionary<string,DataFile> Inventory(byte[] bytes, out string index)
    {
        using var doc = JsonDocument.Parse(bytes);
        var node = doc.RootElement;
        Fields(node,"schema","locale","imageIndex","files");
        Check(node.GetProperty("schema").GetInt32() == 1 && node.GetProperty("locale").GetString() == "ko");
        index = node.GetProperty("imageIndex").GetString();
        var files = new Dictionary<string,DataFile>(StringComparer.Ordinal);
        foreach (var row in node.GetProperty("files").EnumerateObject())
        {
            Fields(row.Value,"bytes","sha256");
            string path = row.Name;
            var file = new DataFile(row.Value.GetProperty("sha256").GetString(), row.Value.GetProperty("bytes").GetInt32());
            Check(file.Size is > 0 and <= 32 * 1024 * 1024 && IsHash(file.Digest));
            Check(path is "master.json" or "names.json" or "ui.json" ||
                path == "images/" + file.Digest + ".png" ||
                (path == index && index == "image-indexes/" + file.Digest + ".json") ||
                Regex.IsMatch(path, @"\Anovels/[0-9]{1,16}\.json\z"));
            Check(files.TryAdd(path,file));
        }
        Check(index != null && index.StartsWith("image-indexes/",StringComparison.Ordinal) && files.ContainsKey(index));
        foreach (var key in new[]{"master.json","names.json","ui.json"}) Check(files.ContainsKey(key));
        return files;
    }

    internal static void Validate(ImageCatalog catalog, Dictionary<string,DataFile> files)
    {
        var remaining = files.Keys.Where(p=>p.StartsWith("images/",StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        foreach (var image in catalog.Entries)
        {
            Check(files.TryGetValue(image.File,out var file) && file.Size == image.Bytes && file.Digest == image.Sha256);
            remaining.Remove(image.File);
        }
        Check(remaining.Count == 0);
    }
}
