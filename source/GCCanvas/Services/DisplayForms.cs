using System;
using System.Collections.Generic;

namespace GCCanvas.Services;

// Forward hints from the native formatter. They are never the source of truth
// for JP and never share capacity with static Master dictionaries.
internal static class DisplayForms
{
    private const int Limit = 4096;
    private static readonly Dictionary<string, string> Map = new(StringComparer.Ordinal);
    private static readonly Queue<string> Keys = new();
    public static void Remember(string original, string translated)
    {
        if (string.IsNullOrEmpty(original) || string.IsNullOrEmpty(translated) || original == translated) return;
        string key = MasterDataTranslator.Normalize(original);
        lock (Map)
        {
            if (!Map.ContainsKey(key))
            {
                if (Keys.Count >= Limit) Map.Remove(Keys.Dequeue());
                Keys.Enqueue(key);
            }
            MasterDataTranslator.AddUnique(Map, key, MasterDataTranslator.Normalize(translated));
        }
    }
    public static bool TryGet(string original, out string translated)
    {
        translated = null;
        if (string.IsNullOrEmpty(original)) return false;
        lock (Map)
        {
            if (!Map.TryGetValue(MasterDataTranslator.Normalize(original), out var value) || string.IsNullOrEmpty(value)) return false;
            translated = MasterDataTranslator.Styled(value, original);
            return true;
        }
    }
    public static void Clear() { lock (Map) { Map.Clear(); Keys.Clear(); } }
}
