using System;
using System.IO;
using System.Security.Cryptography;

namespace GCCanvas.Services;

/// <summary>
/// Extracts the embedded Unity 6000.3.8f1 Android TMP font bundle and license into a
/// content-addressed cache directory without overwriting loose user fonts.
/// </summary>
internal static class FontPack
{
    private const string FontResource = "GCCanvas.fonts.rhr-medium-android";
    private const string LicenseResource = "GCCanvas.fonts.ResourceHanRounded-OFL.txt";

    internal static string Resolve(string userDataRoot)
    {
        string fontHash = ComputeResourceHash(FontResource);
        string activeDir = fontHash[..16];
        string parentDir = Path.Combine(userDataRoot, "cache", "fontpacks");
        string dir = Path.Combine(parentDir, activeDir);
        Directory.CreateDirectory(dir);

        // Read the mandatory embedded notice before entering the optional disk-copy path.
        using (Stream resource = OpenResource(LicenseResource))
        using (var notice = new MemoryStream())
        {
            resource.CopyTo(notice);
            if (notice.Length == 0) throw new InvalidDataException("Empty embedded font notice");
            notice.Position = 0;
            string hash = Convert.ToHexString(SHA256.HashData(notice));
            try { ExtractVerified(notice, LicenseResource, Path.Combine(dir, "ResourceHanRounded-OFL.txt"), hash); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Warn("[FontPack] OFL disk copy unavailable, retry on next start: " + ex.GetType().Name);
            }
        }
        string bundlePath = Path.Combine(dir, "rhr-medium-android");
        using (Stream bundle = OpenResource(FontResource))
            ExtractVerified(bundle, FontResource, bundlePath, fontHash);
        PruneOldFontPacks(parentDir, activeDir);
        return bundlePath;
    }

    private static void PruneOldFontPacks(string parentDir, string activeDir)
    {
        try
        {
            if (!Directory.Exists(parentDir)) return;
            foreach (string dir in Directory.EnumerateDirectories(parentDir))
            {
                string name = Path.GetFileName(dir);
                if (string.Equals(name, activeDir, StringComparison.OrdinalIgnoreCase) || name.Length != 16)
                    continue;
                bool hex = true;
                foreach (char c in name)
                    if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')) { hex = false; break; }
                if (!hex || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                try { Directory.Delete(dir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Logger.Warn("[FontPack] old pack GC skipped: " + ex.Message); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Logger.Warn("[FontPack] old pack GC unavailable: " + ex.Message); }
    }

    private static Stream OpenResource(string resourceName) =>
        typeof(FontPack).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException("Missing embedded resource: " + resourceName);

    private static string ComputeResourceHash(string resourceName)
    {
        using Stream stream = OpenResource(resourceName);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void ExtractVerified(Stream source, string resourceName, string targetPath, string hash)
    {
        if (File.Exists(targetPath) && FileMatches(targetPath, hash))
            return;

        source.Position = 0;
        string temp = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                source.CopyTo(output);
            if (!FileMatches(temp, hash))
                throw new InvalidDataException("Extracted font asset hash mismatch: " + resourceName);
            File.Move(temp, targetPath, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    private static bool FileMatches(string path, string expectedUpperHex)
    {
        using FileStream fs = File.OpenRead(path);
        return string.Equals(Convert.ToHexString(SHA256.HashData(fs)), expectedUpperHex, StringComparison.OrdinalIgnoreCase);
    }
}
