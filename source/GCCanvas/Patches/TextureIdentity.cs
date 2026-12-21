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
        if (string.IsNullOrEmpty(name))
        {
            if (raw == null) return null;
            var popup = raw.GetComponentInParent<CanvasNewsPopup>();
            if (popup == null || popup._newsImage != raw) return null;
            var paths = popup._imagePaths;
            var textures = popup._listTexture;
            int index = popup._textureIndex;
            if (paths == null || textures == null || paths.Length != textures.Count ||
                index < 0 || index >= paths.Length || textures[index] != source) return null;
            name = NoticeName(paths[index]);
            if (name == null) return null;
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
        if (file.Length < 8 || file.Length > 164 ||
            !file.StartsWith("apl", StringComparison.Ordinal) ||
            !file.EndsWith(".png", StringComparison.Ordinal)) return null;
        foreach (char c in file[3..^4])
            if (c < '0' || c > '9') return null;
        return file[..^4].ToString();
    }
}
