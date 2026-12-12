using System;
using System.Collections.Generic;
using System.Linq;

namespace GCCanvas.Services;

// A read-only projection. No game record, cache or JSON field is ever rewritten.
public sealed class MasterDataTranslator
{
    private readonly Dictionary<string, Dictionary<string, Dictionary<string, string>>> _tables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _plain = new(StringComparer.Ordinal);
    private readonly HashSet<(string, string)> _delimited = new();
    private readonly DisplayTemplates _templates = new();

    public static bool IsEnabled(string table, string[] requested) =>
        table != null && requested != null && (Array.IndexOf(requested, "*") >= 0 || Array.IndexOf(requested, table) >= 0);

    public MasterDataTranslator(Dictionary<string, Dictionary<string, Dictionary<string, string>>> source, string[] requested)
    {
        foreach (var (table, fields) in source)
        {
            if (!IsEnabled(table, requested) || fields == null) continue;
            var scoped = _tables[table] = new(StringComparer.Ordinal);
            foreach (var (name, values) in fields)
            {
                if (values == null) continue;
                string field = name.EndsWith("[]", StringComparison.Ordinal) ? name[..^2] : name.TrimEnd('|');
                if (name.EndsWith('|')) _delimited.Add((table, field));
                var map = scoped[field] = new(StringComparer.Ordinal);
                foreach (var (jp, ko) in values)
                {
                    if (string.IsNullOrEmpty(jp) || string.IsNullOrEmpty(ko)) continue;
                    string key = Normalize(jp), value = Normalize(ko);
                    AddUnique(map, key, value);
                    AddUnique(_plain, key, value);
                }
            }
        }
        foreach (var (key, value) in _plain)
            if (!string.IsNullOrEmpty(value) && key != value) _templates.Add(key, value);
    }

    internal static void AddUnique(Dictionary<string, string> table, string key, string value)
    {
        if (!table.TryAdd(key, value) && table[key] != value) table[key] = "";
    }

    internal static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
    internal static string Styled(string result, string source) =>
        source.Contains("\r\n", StringComparison.Ordinal) ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result;

    public bool TryField(string table, string field, string original, out string translated)
    {
        translated = null;
        if (string.IsNullOrEmpty(original) || table == null || field == null ||
            !_tables.TryGetValue(table, out var fields) || !fields.TryGetValue(field, out var entries)) return false;
        int cut = _delimited.Contains((table, field)) ? original.IndexOf('|') : -1;
        string source = cut < 0 ? original : original[..cut];
        if (!entries.TryGetValue(Normalize(source), out var ko) || string.IsNullOrEmpty(ko)) return false;
        translated = Styled(ko, source) + (cut < 0 ? "" : original[cut..]);
        return true;
    }

    public bool TryForwardLookup(string original, out string translated)
    {
        translated = null;
        if (string.IsNullOrEmpty(original)) return false;
        var key = Normalize(original);
        if (!_plain.TryGetValue(key, out var ko) && !_templates.TryRender(key, _plain, out ko)) return false;
        if (string.IsNullOrEmpty(ko) || ko == key) return false;
        translated = Styled(ko, original);
        return true;
    }
}
