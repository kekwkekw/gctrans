using System;
using UnityEngine;
using UnityEngine.UI;
using GCCanvas.Services;

namespace GCCanvas.Patches;

// Resolve from the source at each assignment/rebind. Do not rename native textures
// or retain a page number across downloads, language changes or recycled views.
internal static class TextureIdentity
{
    internal static bool IsNoticeKey(string key)
    {
        const string prefix = "texture:";
        if (key == null || !key.StartsWith("texture:apl", StringComparison.Ordinal)) return false;
        var rest = key.AsSpan(prefix.Length);
        int end = rest.IndexOf(':');
        return end > 0 && IsNoticeId(rest[..end]);
    }

    // A metadata change cannot turn the same native source into a different
    // registered notice. Remember its first verified key for this binding only.
    internal struct NoticeSource
    {
        private int _instance;
        private string _key;

        internal string Verify(Texture original, string resolved, bool slot)
        {
            if (!slot || original == null) return resolved;
            int id = original.GetInstanceID();
            if (id != _instance) { _instance = id; _key = null; }
            _key ??= resolved;
            return resolved == _key ? resolved : null;
        }
    }

    internal static string Resolve(RawImage raw, Texture source, ImagePayloadStore store)
        => Resolve(raw, source, store, out _);

    internal static string Resolve(RawImage raw, Texture source, ImagePayloadStore store,
        out bool noticeSlot, string previousKey = null)
    {
        noticeSlot = false;
        if (source == null || source.TryCast<RenderTexture>() != null) return null;
        string name = source.name;
        // Registered apl notice IDs are scoped to the popup even if a loader
        // supplies a nonempty name. A URL/name conflict must keep the original.
        if (string.IsNullOrEmpty(name) || IsNoticeId(name.AsSpan()))
        {
            if (raw == null) return null;
            var popup = raw.GetComponentInParent<CanvasNewsPopup>();
            if (popup == null || popup._newsImage != raw) return null;
            // Keep only the popup's own slot observable while asynchronous metadata
            // arrives. No key is returned until every identity check has passed.
            noticeSlot = true;
            var paths = popup._imagePaths;
            var textures = popup._listTexture;
            int index = popup._textureIndex;
            if (paths == null || textures == null || paths.Length != textures.Count ||
                index < 0 || index >= paths.Length || textures[index] != source) return null;
            var notice = NoticeId(paths[index]);
            if (notice.IsEmpty || (!string.IsNullOrEmpty(name) && !notice.SequenceEqual(name.AsSpan()))) return null;
            if (previousKey != null && store.Entries.TryGetValue(previousKey, out var prior) &&
                notice.SequenceEqual(prior.Name.AsSpan()) && source.width == prior.Width && source.height == prior.Height)
                return previousKey;
            name = notice.ToString();
        }
        string key = "texture:" + name + ":" + source.width + "x" + source.height;
        return store.Entries.ContainsKey(key) ? key : null;
    }

    // Only accept the game's apl<digits>.png convention. Never store signed URLs.
    internal static string NoticeName(string path)
    {
        var id = NoticeId(path);
        return id.IsEmpty ? null : id.ToString();
    }

    private static ReadOnlySpan<char> NoticeId(string path)
    {
        if (string.IsNullOrEmpty(path)) return default;
        ReadOnlySpan<char> file = path.AsSpan();
        int end = file.IndexOfAny('?', '#');
        if (end >= 0) file = file[..end];
        file = file[(file.LastIndexOf('/') + 1)..];
        if (!file.EndsWith(".png", StringComparison.Ordinal)) return default;
        return IsNoticeId(file[..^4]) ? file[..^4] : default;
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
