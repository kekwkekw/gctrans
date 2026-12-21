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
        string dir = Path.Combine(userDataRoot, "cache", "fontpacks", fontHash[..16]);
        Directory.CreateDirectory(dir);

        ExtractVerified(LicenseResource, Path.Combine(dir, "ResourceHanRounded-OFL.txt"), null);
        string bundlePath = Path.Combine(dir, "rhr-medium-android");
        ExtractVerified(FontResource, bundlePath, fontHash);
        return bundlePath;
    }

    private static string ComputeResourceHash(string resourceName)
    {
        using Stream stream = typeof(FontPack).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException("Missing embedded resource: " + resourceName);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void ExtractVerified(string resourceName, string targetPath, string expectedHash)
    {
        using Stream source = typeof(FontPack).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException("Missing embedded resource: " + resourceName);
        string hash = expectedHash ?? Convert.ToHexString(SHA256.HashData(source));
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
