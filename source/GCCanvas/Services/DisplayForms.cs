using System;
using System.Collections.Generic;

namespace GCCanvas.Services;

// Forward hints from the native formatter. They are never the source of truth
// for JP and never share capacity with static Master dictionaries.
internal static class DisplayForms
{
    private const int Limit = 4096;
    private readonly record struct Entry(string Value, string Producer, string Role, string Edition);
    private static readonly Dictionary<string, Entry> Map = new(StringComparer.Ordinal);
    private static readonly Queue<string> Keys = new();
    public static void Remember(string original, string translated, string producer = null, string role = null, string edition = null)
    {
        if (string.IsNullOrEmpty(original) || string.IsNullOrEmpty(translated) || original == translated) return;
        string key = MasterDataTranslator.Normalize(original);
        string value = MasterDataTranslator.Normalize(translated);
        lock (Map)
        {
            if (Map.TryGetValue(key, out var prior))
            {
                if (prior.Value.Length != 0 && prior.Value != value)
                    Map[key] = new("", "conflict", null, prior.Edition == edition ? edition : null);
                return;
            }
            if (Keys.Count >= Limit) Map.Remove(Keys.Dequeue());
            Keys.Enqueue(key);
            Map.Add(key, new(value, producer, role, edition));
        }
    }
    public static bool TryGet(string original, out string translated)
    {
        if (TryGetMeta(original, out translated, out _, out _, out _) && translated.Length != 0) return true;
        translated = null;
        return false;
    }

    // A conflict has metadata but no usable translation.
    public static bool TryGetMeta(string original, out string translated, out string producer, out string role, out string edition)
    {
        translated = producer = role = edition = null;
        if (string.IsNullOrEmpty(original)) return false;
        lock (Map)
        {
            if (!Map.TryGetValue(MasterDataTranslator.Normalize(original), out var entry)) return false;
            translated = MasterDataTranslator.Styled(entry.Value, original);
            (producer, role, edition) = (entry.Producer, entry.Role, entry.Edition);
            return true;
        }
    }
    public static void Clear() { lock (Map) { Map.Clear(); Keys.Clear(); } }
}
