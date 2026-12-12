using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace GCCanvas.Services;

// Some native presenters send only the formatted label to TMP. Bind a template
// only when its static text and placeholders identify a single complete label.
internal sealed class DisplayTemplates
{
    private static readonly Regex Slot = new(@"(?<!\{)\{\d+(?:[^{}\n]*)\}(?!\})|\[\[[^\[\]\n]+\][^\[\]\n]*\]");
    private sealed record Rule(Regex Pattern, string Target, Dictionary<string, int> Indices);
    private readonly Dictionary<char, List<Rule>> _byAnchor = new();
    private readonly HashSet<char> _suffix = new();

    public void Add(string jp, string ko)
    {
        if (jp.Length > 1024 || !(jp.Contains('{') || jp.Contains("[[", StringComparison.Ordinal))) return;
        var slots = Slot.Matches(jp).Cast<Match>().ToArray();
        if (slots.Length == 0 || slots.Length > 12) return;
        var tokens = slots.Select(m => m.Value).ToArray();
        if (!tokens.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(
            Slot.Matches(ko).Cast<Match>().Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal))) return;
        string literal = Slot.Replace(jp, "");
        if (!Regex.IsMatch(literal, @"[ぁ-ヿ一-鿿]")) return;
        bool start = slots[0].Index != 0;
        if (!start && slots[^1].Index + slots[^1].Length == jp.Length) return;
        char anchor = start ? jp[0] : jp[^1];
        int pos = 0;
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        var pattern = new StringBuilder(@"\A");
        foreach (var m in slots)
        {
            if (pos != 0 && m.Index == pos) return;
            pattern.Append(Regex.Escape(jp[pos..m.Index]));
            if (indices.TryGetValue(m.Value, out int group))
                pattern.Append(@"\k<").Append(group).Append('>');
            else
            {
                indices.Add(m.Value, indices.Count + 1);
                // Preserve native rich-text markup; never treat a whole sentence as a number.
                pattern.Append(m.Value.StartsWith("[[", StringComparison.Ordinal)
                    ? @"([+\-−０-９0-9.,%％/〜~×]{1,40})" : @"([^\r\n]{1,128}?)");
            }
            pos = m.Index + m.Length;
        }
        pattern.Append(Regex.Escape(jp[pos..])).Append(@"\z");
        if (!_byAnchor.TryGetValue(anchor, out var bucket)) _byAnchor[anchor] = bucket = new();
        if (!start) _suffix.Add(anchor);
        bucket.Add(new Rule(new Regex(pattern.ToString(), RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(4)), ko, indices));
    }

    public bool TryRender(string text, Dictionary<string, string> values, out string translated)
    {
        translated = null;
        if (text.Length == 0 || text.Length > 1536) return false;
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1 && (text[^1] == text[0] || !_suffix.Contains(text[^1]))) break;
            if (!_byAnchor.TryGetValue(pass == 0 ? text[0] : text[^1], out var rules)) continue;
            foreach (var r in rules)
            {
                Match hit;
                try { hit = r.Pattern.Match(text); }
                catch (RegexMatchTimeoutException) { translated = null; return false; }
                if (!hit.Success) continue;
                var candidate = Slot.Replace(r.Target, m =>
                {
                    string arg = hit.Groups[r.Indices[m.Value]].Value;
                    return values.TryGetValue(arg, out var val) && !string.IsNullOrEmpty(val) ? val : arg;
                });
                if (translated != null && translated != candidate) { translated = null; return false; }
                translated = candidate;
            }
        }
        return translated != null;
    }
}
