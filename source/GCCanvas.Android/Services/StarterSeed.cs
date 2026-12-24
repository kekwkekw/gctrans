using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace GCCanvas.Services;

/// <summary>
/// Extracts and verifies the embedded core offline starter seed (data-stable sequence snapshot)
/// into a content-addressed directory suitable as the root for shared TranslationCache.
/// Always uses the embedded ZIP as the sole trust anchor and rejects symlink/reparse-point traversal.
/// </summary>
internal static class StarterSeed
{
    internal const string ResourceName = "GCCanvas.starter.zip";
    private const int MaxEntries = 16;
    private const int MaxEntryBytes = 32 * 1024 * 1024;
    private const long MaxTotalBytes = 32L * 1024 * 1024;

    private sealed record VerifiedArchive(string ZipHash, Dictionary<string, byte[]> Files, Dictionary<string, DataFile> Expected);

    internal static string Resolve(string userDataRoot, Assembly resourceAssembly = null)
    {
        Assembly asm = resourceAssembly ?? typeof(StarterSeed).Assembly;
        using Stream stream = asm.GetManifestResourceStream(ResourceName)
            ?? throw new FileNotFoundException("Missing embedded starter seed: " + ResourceName);
        return ResolveFromStream(userDataRoot, stream);
    }

    internal static string ResolveFromStream(string userDataRoot, Stream zipStream)
    {
        byte[] zipBytes = ReadStreamBounded(zipStream, MaxTotalBytes);
        VerifiedArchive trusted = ParseAndVerifyArchive(zipBytes);
        string seedRoot = Path.Combine(userDataRoot, "seed", trusted.ZipHash[..16]);

        EnsureNoReparsePointAlongPath(userDataRoot, seedRoot);
        if (MatchesTrustedManifest(seedRoot, trusted.Expected))
        {
            PruneOldSeeds(Path.Combine(userDataRoot, "seed"), trusted.ZipHash[..16]);
            return seedRoot;
        }

        ExtractTrusted(trusted, userDataRoot, seedRoot);
        if (!MatchesTrustedManifest(seedRoot, trusted.Expected))
            throw new InvalidDataException("Extracted starter seed failed integrity verification");
        PruneOldSeeds(Path.Combine(userDataRoot, "seed"), trusted.ZipHash[..16]);
        return seedRoot;
    }

    private static void PruneOldSeeds(string seedsRoot, string activeDirName)
    {
        try
        {
            if (!Directory.Exists(seedsRoot) || IsReparsePoint(seedsRoot)) return;
            foreach (string dir in Directory.EnumerateDirectories(seedsRoot))
            {
                string name = Path.GetFileName(dir);
                if (string.Equals(name, activeDirName, StringComparison.OrdinalIgnoreCase) || !IsHex16(name))
                    continue;
                if (IsReparsePoint(dir)) continue;
                try { Directory.Delete(dir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Logger.Warn("[StarterSeed] old seed GC skipped: " + ex.Message); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Logger.Warn("[StarterSeed] old seed GC unavailable: " + ex.Message); }
    }

    private static bool IsHex16(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 16) return false;
        foreach (char c in value)
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')) return false;
        return true;
    }

    internal static bool VerifyAgainstStream(string seedRoot, Stream zipStream)
    {
        try
        {
            byte[] zipBytes = ReadStreamBounded(zipStream, MaxTotalBytes);
            VerifiedArchive trusted = ParseAndVerifyArchive(zipBytes);
            return MatchesTrustedManifest(seedRoot, trusted.Expected);
        }
        catch
        {
            return false;
        }
    }

    private static byte[] ReadStreamBounded(Stream stream, long maxBytes)
    {
        using var ms = new MemoryStream();
        byte[] buffer = new byte[65536];
        long total = 0;
        int n;
        while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += n;
            if (total > maxBytes)
                throw new InvalidDataException("Starter seed stream exceeds size limit");
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    private static VerifiedArchive ParseAndVerifyArchive(byte[] zipBytes)
    {
        string zipHash = EditionFormat.Hash(zipBytes);
        var staged = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long totalBytes = 0;
        int entryCount = 0;

        using (var ms = new MemoryStream(zipBytes, writable: false))
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name) || entry.FullName.EndsWith('/'))
                    continue;
                if (++entryCount > MaxEntries)
                    throw new InvalidDataException("Starter seed exceeds maximum entry count");

                string normalized = entry.FullName.Replace('\\', '/');
                if (!normalized.StartsWith("ko/", StringComparison.Ordinal) ||
                    normalized.Contains("..", StringComparison.Ordinal) ||
                    normalized.Contains("//", StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Unsafe starter seed entry: " + entry.FullName);
                }

                if (entry.Length is <= 0 or > MaxEntryBytes)
                    throw new InvalidDataException("Starter seed entry size out of range: " + entry.FullName);

                byte[] data;
                using (Stream entryStream = entry.Open())
                    data = ReadStreamBounded(entryStream, MaxEntryBytes);

                if (data.Length != entry.Length)
                    throw new InvalidDataException("Truncated starter seed entry: " + entry.FullName);

                totalBytes += data.Length;
                if (totalBytes > MaxTotalBytes)
                    throw new InvalidDataException("Starter seed total uncompressed size exceeds limit");

                if (!staged.TryAdd(normalized, data))
                    throw new InvalidDataException("Duplicate starter seed entry: " + normalized);
            }
        }

        if (!staged.TryGetValue("ko/edition.json", out byte[] editionBytes) ||
            !staged.TryGetValue("ko/inventory.json", out byte[] invBytes))
        {
            throw new InvalidDataException("Starter seed missing edition.json or inventory.json");
        }

        Edition edition = EditionFormat.Parse(editionBytes, published: true);
        if (EditionFormat.Hash(invBytes) != edition.Digest)
            throw new InvalidDataException("Starter seed inventory hash mismatch");

        Dictionary<string, DataFile> files = EditionFormat.Inventory(invBytes, out string imageIndex);
        var expected = new Dictionary<string, DataFile>(StringComparer.Ordinal)
        {
            ["ko/edition.json"] = new DataFile(EditionFormat.Hash(editionBytes), editionBytes.Length),
            ["ko/inventory.json"] = new DataFile(edition.Digest, invBytes.Length),
        };

        foreach (string rel in new[] { "names.json", "ui.json", "master.json", imageIndex })
        {
            if (!files.TryGetValue(rel, out DataFile meta))
                throw new InvalidDataException("Starter seed inventory missing core entry: " + rel);
            string key = "ko/" + rel;
            if (!staged.TryGetValue(key, out byte[] payload) || !meta.Matches(payload))
                throw new InvalidDataException("Starter seed payload mismatch: " + rel);
            expected[key] = meta;
        }

        if (staged.Count != expected.Count)
            throw new InvalidDataException("Starter seed contains unexpected extra entries");

        return new VerifiedArchive(zipHash, staged, expected);
    }

    private static bool MatchesTrustedManifest(string seedRoot, Dictionary<string, DataFile> expected)
    {
        try
        {
            if (!Directory.Exists(seedRoot))
                return false;
            if (IsReparsePoint(seedRoot))
                return false;

            foreach (KeyValuePair<string, DataFile> kv in expected)
            {
                string fullPath = ResolveSafePath(seedRoot, kv.Key);
                EnsureNoReparsePointAlongPath(seedRoot, fullPath);
                if (!File.Exists(fullPath))
                    return false;
                var info = new FileInfo(fullPath);
                if (info.Length != kv.Value.Size)
                    return false;
                byte[] actual = File.ReadAllBytes(fullPath);
                if (!kv.Value.Matches(actual))
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ExtractTrusted(VerifiedArchive trusted, string userDataRoot, string seedRoot)
    {
        EnsureNoReparsePointAlongPath(userDataRoot, seedRoot);
        Directory.CreateDirectory(seedRoot);
        if (IsReparsePoint(seedRoot))
            throw new InvalidDataException("Seed root is a symlink/reparse point");

        foreach (KeyValuePair<string, byte[]> kv in trusted.Files)
        {
            string target = ResolveSafePath(seedRoot, kv.Key);
            string parentDir = Path.GetDirectoryName(target)!;
            EnsureNoReparsePointAlongPath(seedRoot, parentDir);
            Directory.CreateDirectory(parentDir);
            EnsureNoReparsePointAlongPath(seedRoot, target);

            string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    fs.Write(kv.Value, 0, kv.Value.Length);
                if (IsReparsePoint(target))
                    throw new InvalidDataException("Target path became a symlink/reparse point");
                File.Move(temp, target, true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
    }

    private static string ResolveSafePath(string rootDir, string relativePath)
    {
        string fullRoot = Path.GetFullPath(rootDir);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            fullRoot += Path.DirectorySeparatorChar;
        string target = Path.GetFullPath(Path.Combine(rootDir, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!target.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Path traversal detected: " + relativePath);
        return target;
    }

    private static void EnsureNoReparsePointAlongPath(string anchorRoot, string targetPath)
    {
        string anchor = Path.GetFullPath(anchorRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string current = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (IsReparsePoint(anchor))
            throw new InvalidDataException("Anchor root is a symlink/reparse point: " + anchor);

        var chain = new List<string>();
        while (!string.IsNullOrEmpty(current))
        {
            chain.Add(current);
            if (string.Equals(current, anchor, StringComparison.OrdinalIgnoreCase))
                break;
            string parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                break;
            current = parent;
        }

        for (int i = chain.Count - 1; i >= 0; i--)
        {
            if (IsReparsePoint(chain[i]))
                throw new InvalidDataException("Symlink/reparse point forbidden in starter seed path: " + chain[i]);
        }
    }

    private static bool IsReparsePoint(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
            return false;
        FileAttributes attrs = File.GetAttributes(path);
        return (attrs & FileAttributes.ReparsePoint) != 0;
    }
}
