using System;
using System.Collections.Generic;
using System.Linq;

namespace GCCanvas.Services;

// A read-only projection. No game record, cache or JSON field is ever rewritten.
public sealed partial class MasterDataTranslator
{
    private readonly Dictionary<string, Dictionary<string, Dictionary<string, string>>> _tables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _plain = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<(int LineIndex, string SourceLine), string> _rareGetLines = new();
    private readonly HashSet<(string, string)> _delimited = new();
    private readonly DisplayTemplates _templates;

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
                    if (field == "ml_name") AddUnique(_names, key, value);
                    AddUnique(map, key, value);
                    if (table == "mLayers" && field == "ml_rare_get_message")
                    {
                        var jpLines = key.Trim().Split('\n');
                        var koLines = value.Trim().Split('\n');
                        for (int i = 0; i < jpLines.Length; i++)
                        {
                            var slot = (i, jpLines[i]);
                            string koLine = i < koLines.Length ? koLines[i] : "";
                            // Null marks a conflict. An empty translation intentionally clears the slot.
                            if (!_rareGetLines.TryAdd(slot, koLine) && _rareGetLines[slot] != koLine)
                                _rareGetLines[slot] = null;
                        }
                    }
                    // A voice credit can also be an unrelated name or ordinary UI text.
                    if (field == "ml_cv_name") continue;
                    AddUnique(_plain, key, value);
                    // Both gacha notice presenters remove only a break immediately before LF.
                    if (table == "mGachaNotes" && field == "note" && key.Contains("<br>\n", StringComparison.Ordinal))
                    {
                        string shown = key.Replace("<br>\n", "\n", StringComparison.Ordinal);
                        string target = value.Replace("<br>\n", "\n", StringComparison.Ordinal);
                        AddUnique(map, shown, target);
                        AddUnique(_plain, shown, target);
                    }
                    // The compact unit header puts the variant on a second line.
                    // Index only complete pairs, never an isolated parenthetical.
                    if (table == "mSubunits" && field == "ml_name" &&
                        TryWrapVariant(key, out var jpHeader) && TryWrapVariant(value, out var koHeader))
                        AddUnique(_plain, jpHeader, koHeader);
                }
            }
        }
        _templates = new DisplayTemplates(ResolveSkillArgument);
        _ultimate = Join("mActiveSkills", "ml_name1", "ml_name2", " ");
        Dictionary<string, string> skills = null;
        if (_tables.TryGetValue("mActiveSkills", out var active))
            active.TryGetValue("ml_description", out skills);
        foreach (var (key, value) in _plain)
            if (!string.IsNullOrEmpty(value) && key != value)
                _templates.Add(key, value, skills?.ContainsKey(key) == true);
    }

    private static bool TryWrapVariant(string name, out string wrapped)
    {
        wrapped = null;
        int split = name.IndexOf('(');
        if (split <= 0 || split >= name.Length - 2 || !name.EndsWith(')') || name.Contains('\n')) return false;
        wrapped = name.Insert(split, "\n");
        return true;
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

    public bool TryRareGetLine(int lineIndex, string sourceLine, string[] allLines, out string translated)
    {
        translated = null;
        if (lineIndex < 0 || string.IsNullOrEmpty(sourceLine)) return false;
        string normSource = Normalize(sourceLine);
        if (allLines != null && lineIndex < allLines.Length &&
            Normalize(allLines[lineIndex] ?? "") == normSource)
        {
            int count = allLines.Length;
            while (count > lineIndex + 1 && string.IsNullOrEmpty(allLines[count - 1])) count--;
            string fullJoined = string.Join("\n", allLines, 0, count);
            if (TryField("mLayers", "ml_rare_get_message", fullJoined, out var fullKo))
            {
                var koLines = Normalize(fullKo).Trim().Split('\n');
                translated = lineIndex < koLines.Length ? Styled(koLines[lineIndex], sourceLine) : "";
                return true;
            }
        }

        // The first TMP slot can render before its sibling has been assigned.
        if (!_rareGetLines.TryGetValue((lineIndex, normSource), out var koLine) || koLine == null) return false;
        translated = Styled(koLine, sourceLine);
        return true;
    }

    // A name slot must not expand arbitrary display templates or select an
    // unrelated description. A collision still needs an explicit field owner.
    public bool TryName(string source, out string result) =>
        _names.TryGetValue(source, out result) && !string.IsNullOrEmpty(result) && result != source;

    public bool IsConflict(string original) =>
        original != null && _plain.TryGetValue(Normalize(original), out var v) && v.Length == 0;

    public bool TryForwardLookup(string original, out string translated)
    {
        translated = null;
        if (string.IsNullOrEmpty(original)) return false;
        var key = Normalize(original);
        if (!_plain.TryGetValue(key, out var ko) &&
            !TryCompose(key, out ko) && !_templates.TryRender(key, _plain, out ko)) return false;
        if (string.IsNullOrEmpty(ko) || ko == key) return false;
        translated = Styled(ko, original);
        return true;
    }
}
