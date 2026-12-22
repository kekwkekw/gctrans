using System;
using UnityEngine;
using UnityEngine.UI;
using GCCanvas.Services;

namespace GCCanvas.Patches;

// Resolve from the source at each assignment/rebind. Do not rename native textures
// or retain a page number across downloads, language changes or recycled views.
internal static class TextureIdentity
{
    internal static string Resolve(RawImage raw, Texture source, ImagePayloadStore store)
    {
        if (source == null || source.TryCast<RenderTexture>() != null) return null;
        string name = source.name;
        // Registered apl notice IDs are scoped to the popup even if a loader
        // supplies a nonempty name. A URL/name conflict must keep the original.
        if (string.IsNullOrEmpty(name) || IsNoticeId(name.AsSpan()))
        {
            if (raw == null) return null;
            var popup = raw.GetComponentInParent<CanvasNewsPopup>();
            if (popup == null || popup._newsImage != raw) return null;
            var paths = popup._imagePaths;
            var textures = popup._listTexture;
            int index = popup._textureIndex;
            if (paths == null || textures == null || paths.Length != textures.Count ||
                index < 0 || index >= paths.Length || textures[index] != source) return null;
            string notice = NoticeName(paths[index]);
            if (notice == null || (!string.IsNullOrEmpty(name) && name != notice)) return null;
            name = notice;
        }
        string key = "texture:" + name + ":" + source.width + "x" + source.height;
        return store.Entries.ContainsKey(key) ? key : null;
    }

    // Only accept the game's apl<digits>.png convention. Never store signed URLs.
    internal static string NoticeName(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        ReadOnlySpan<char> file = path.AsSpan();
        int end = file.IndexOfAny('?', '#');
        if (end >= 0) file = file[..end];
        file = file[(file.LastIndexOf('/') + 1)..];
        if (!file.EndsWith(".png", StringComparison.Ordinal)) return null;
        return IsNoticeId(file[..^4]) ? file[..^4].ToString() : null;
    }

    private static bool IsNoticeId(ReadOnlySpan<char> name)
    {
        if (name.Length < 4 || name.Length > 160 ||
            !name.StartsWith("apl", StringComparison.Ordinal)) return false;
        foreach (char c in name[3..])
            if (c < '0' || c > '9') return false;
        return true;
    }
}
