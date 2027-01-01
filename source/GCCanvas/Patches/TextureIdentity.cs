using System;
using System.Collections.Generic;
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

    // Bind identity to a native source for the popup's lifetime. A presentation
    // binding is shorter lived (language changes, page recycling, disable).
    // Store only instance IDs and notice keys, never textures or URLs.
    private sealed class NoticeSources
    {
        internal CanvasNewsPopup Popup;
        internal readonly Dictionary<int, string> Keys = new();
    }

    private static readonly List<NoticeSources> Notices = new();

    internal static void ClearNotices() => Notices.Clear();

    private static string Verify(CanvasNewsPopup popup, Texture source, string key)
    {
        NoticeSources found = null;
        for (int i = Notices.Count - 1; i >= 0; --i)
        {
            var item = Notices[i];
            if (item.Popup == null) Notices.RemoveAt(i);
            else if (item.Popup == popup) found = item;
        }
        if (found == null)
        {
            if (Notices.Count >= 16) return null;
            found = new NoticeSources { Popup = popup };
            Notices.Add(found);
        }
        int id = source.GetInstanceID();
        if (found.Keys.TryGetValue(id, out string prior)) return prior == key ? key : null;
        if (found.Keys.Count >= 256) return null;
        found.Keys.Add(id, key);
        return key;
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
                return Verify(popup, source, previousKey);
            string candidate = "texture:" + notice.ToString() + ":" + source.width + "x" + source.height;
            // Source identity is independent of translation availability.
            // An untranslated notice also owns its original while metadata changes.
            return Verify(popup, source, candidate) != null && store.Registered(candidate, notice.ToString()) ? candidate : null;
        }
        string key = "texture:" + name + ":" + source.width + "x" + source.height;
        if (store.Entries.ContainsKey(key)) return key;
        // The same mission artwork ships at two import sizes. Only full-UV RawImage
        // can borrow it. Never rescale sprites, partial UVs or unrelated textures.
        if (raw != null && raw.uvRect == new Rect(0, 0, 1, 1) && ImagePayloadStore.Numbered(name, "mpb"))
        {
            string other = (source.width, source.height) switch
            {
                (1736, 120) => "1024x71",
                (1024, 71) => "1736x120",
                _ => null
            };
            if (other != null)
            {
                string alternate = "texture:" + name + ":" + other;
                if (store.Entries.ContainsKey(alternate))
                {
                    store.ReportOnce("Mission variant " + key + " -> " + alternate);
                    return alternate;
                }
            }
        }
        store.Registered(key, name);
        return null;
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
