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
    private readonly Func<bool, string, string> _resolveName;
    internal DisplayTemplates(Func<bool, string, string> resolveName = null) => _resolveName = resolveName;

    private static bool IsName(string token) =>
        token.StartsWith("[[ml_name_", StringComparison.Ordinal) ||
        token.StartsWith("[[Askill_name_", StringComparison.Ordinal);

    private static readonly Regex Slot = new(@"(?<!\{)\{\d+(?:[^{}\n]*)\}(?!\})|\[\[[^\[\]\n]+\][^\[\]\n]*\]");
    private sealed record Rule(Regex Pattern, string Required, string Target, Dictionary<string, int> Indices, bool Active);
    private readonly Dictionary<char, List<Rule>> _byAnchor = new();
    private readonly HashSet<char> _suffix = new();

    private readonly HashSet<int> _activeStarts = new();
    private readonly Dictionary<string, string> _stripped = new(StringComparer.Ordinal);

    // A cold join is considered only at a known active description start.
    // Index literals instead of relying on a particular language or separator.
    private static int Start(string text, int at) => (text[at] << 16) | text[at + 1];

    internal bool CanStart(string text, int at) =>
        at + 1 < text.Length && _activeStarts.Contains(Start(text, at));

    internal bool TryStripped(string text, out string result) =>
        _stripped.TryGetValue(text, out result) && !string.IsNullOrEmpty(result);

    private static readonly Regex Help = new(@"</?help(?:=[A-Za-z0-9_]+)?>");
    private static readonly Regex Turns = new(@"(\[\[[a-zA-Z0-9_]+\])(?:ターン|턴)\]");
    // Only a number may carry style tags. Keep every byte of the formatter's
    // markup, including the optional zero-width break, inside that argument.
    private const string Number = @"[+\-−]?[０-９0-9][０-９0-9.,]{0,19}";
    private const string Styled = @"\u200B?<material=[\w-]{1,80}><gradient=[\w-]{1,80}><size=\d{1,3}%>";
    private const string EndStyle = @"</size></gradient></material>";

    public void Add(string jp, string ko, bool active = false)
    {
        if (jp.Contains("[[", StringComparison.Ordinal))
        {
            jp = Turns.Replace(jp, "$1]ターン");
            ko = Turns.Replace(ko, "$1]턴");
        }
        // TinyHelp removes tags even from a fragment without numeric slots.
        if (jp.Contains("<help=", StringComparison.Ordinal))
        {
            var bare = Help.Replace(jp, "");
            var target = Help.Replace(ko, "");
            if (active && !bare.Contains("[[", StringComparison.Ordinal))
                MasterDataTranslator.AddUnique(_stripped, bare, target);
            Register(bare, target, active);
        }
        Register(jp, ko, active);
    }

    private void Register(string jp, string ko, bool active)
    {
        if (active && jp.Length >= 2) _activeStarts.Add(Start(jp, 0));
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
                if (IsName(m.Value))
                    pattern.Append(@"([^<>\r\n/]{1,80}?)");
                else if (m.Value.StartsWith("[[", StringComparison.Ordinal))
                {
                    string number = Number + (m.Value.EndsWith("%]", StringComparison.Ordinal) ? "[%％]" : "");
                    pattern.Append('(').Append(number).Append('|').Append(Styled)
                        .Append(number).Append(EndStyle).Append(')');
                }
                else pattern.Append(@"([^\r\n]{1,128}?)");
            }
            pos = m.Index + m.Length;
        }
        pattern.Append(Regex.Escape(jp[pos..])).Append(@"\z");
        if (!_byAnchor.TryGetValue(anchor, out var bucket)) _byAnchor[anchor] = bucket = new();
        if (!start) _suffix.Add(anchor);
        string required = Slot.Split(jp).OrderByDescending(x => x.Length).First();
        bucket.Add(new Rule(new Regex(pattern.ToString(), RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25)), required, ko, indices, active));
    }

    public bool TryRender(string text, Dictionary<string, string> values, out string translated, bool activeOnly = false)
    {
        translated = null;
        if (text.Length == 0 || text.Length > 1536) return false;
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1 && (text[^1] == text[0] || !_suffix.Contains(text[^1]))) break;
            if (!_byAnchor.TryGetValue(pass == 0 ? text[0] : text[^1], out var rules)) continue;
            foreach (var r in rules)
            {
                if (activeOnly && !r.Active) continue;
                if (!text.Contains(r.Required, StringComparison.Ordinal)) continue;
                Match hit;
                try { hit = r.Pattern.Match(text); }
                catch (RegexMatchTimeoutException) { translated = null; return false; }
                if (!hit.Success) continue;
                bool missing = false;
                var candidate = Slot.Replace(r.Target, m =>
                {
                    string arg = hit.Groups[r.Indices[m.Value]].Value;
                    if (IsName(m.Value))
                    {
                        string name = _resolveName?.Invoke(m.Value.StartsWith("[[Askill_name_", StringComparison.Ordinal), arg);
                        if (name == null) missing = true;
                        return name ?? arg;
                    }
                    if (m.Value.StartsWith("[[", StringComparison.Ordinal)) return arg;
                    return values.TryGetValue(arg, out var val) && !string.IsNullOrEmpty(val) ? val : arg;
                });
                if (missing) continue;
                if (translated != null && translated != candidate) { translated = null; return false; }
                translated = candidate;
            }
        }
        return translated != null;
    }
}
