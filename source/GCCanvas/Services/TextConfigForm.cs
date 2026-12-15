using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace GCCanvas.Services;

// A native formatter has already chosen the culture, rich text and padding.
// Keep those fragments verbatim. Adjacent slots are indivisible: never guess
// where an optional prefix ends and a number starts.
internal sealed class TextConfigForm
{
    // Linear scan of the bounded native format grammar. A wall-clock regex
    // deadline can expire during a GC pause even for a single short slot.
    private static bool Split(string text, out List<string> literals, out List<string> tokens)
    {
        literals = new();
        tokens = new();
        int i = 0, start = 0, placeholders = 0;
        while (i < text.Length)
        {
            if (text[i] == '}') return false;
            if (text[i] != '{') { i++; continue; }
            literals.Add(text[start..i]);
            int first = i;
            do
            {
                if (++placeholders > 12) return false;
                i++;
                if (!Digits(text, ref i)) return false;
                if (i < text.Length && text[i] == ',')
                {
                    i++;
                    if (i < text.Length && text[i] is ' ' or '-') i++;
                    if (!Digits(text, ref i)) return false;
                }
                if (i < text.Length && text[i] == ':')
                {
                    int format = ++i;
                    while (i < text.Length && text[i] is not ('{' or '}' or '\r' or '\n')) i++;
                    if (i == format) return false;
                }
                if (i >= text.Length || text[i++] != '}') return false;
            } while (i < text.Length && text[i] == '{');
            tokens.Add(text[first..i]);
            start = i;
        }
        literals.Add(text[start..]);
        return tokens.Count > 0;
    }

    private static bool Digits(string text, ref int i)
    {
        int first = i;
        while (i < text.Length && char.IsDigit(text[i])) i++;
        return i > first;
    }

    private readonly List<string> _tokens;
    private readonly Dictionary<string,string> _parts;
    internal string Template { get; }
    internal string Source { get; }

    private TextConfigForm(string template, string source, Dictionary<string,string> parts, List<string> tokens)
        => (Template, Source, _parts, _tokens) = (template, source, parts, tokens);

    // Parse once per lookup. A TMP setter may check every pending template.
    internal sealed record Pattern(string Template, List<string> Literals, List<string> Tokens,
        int FixedLength, int Placeholders, bool Counter);

    internal static Pattern Parse(string template)
    {
        if (string.IsNullOrEmpty(template) || template.Length > 1024) return null;
        if (!template.Contains('{'))
            return template.Contains('}') ? null : new(template, new(), new(), template.Length, 0, false);
        if (!Split(template, out var literals, out var tokens)) return null;
        int anchors = literals.Sum(x => x.Count(c => c is >= 'ぁ' and <= 'ヿ' or >= '一' and <= '鿿'));
        if (anchors == 0) return null;
        // A single unit such as 日 must not attach to an arbitrary title ending in 日.
        if (anchors == 1 && template is not ("{0}位" or "{0:#,0}位" or "{0}回" or "{0}人" or
            "{0}日{1}" or "{1}{0}日" or "{0:0;0;0}分{1}" or "{1}{0:0;0;1}分" or "{0}{1:0;0;1}秒"))
            return null;
        bool counter = anchors == 1 || template is "{0}時間{1}" or "{1}{0}時間" or "{0}{1}分{2}秒";
        return new(template, literals, tokens, literals.Sum(x => x.Length), template.Count(c => c == '{'), counter);
    }

    internal static TextConfigForm Bind(string template, string source) => Bind(Parse(template), source);

    internal static TextConfigForm Bind(Pattern pattern, string source)
    {
        if (pattern == null || string.IsNullOrEmpty(source) || source.Length > 4096 ||
            source.Contains('{') || source.Contains('}')) return null;
        var (template, literals, tokens, _, _, counter) = pattern;
        if (tokens.Count == 0)
            return template == source ? new TextConfigForm(template, source, new(), tokens) : null;
        if (!source.StartsWith(literals[0], StringComparison.Ordinal) ||
            !source.EndsWith(literals[^1], StringComparison.Ordinal)) return null;

        int pos = literals[0].Length, limit = source.Length - literals[^1].Length;
        if (pos > limit) return null;
        // A separator may occur multiple times in the template. Both parses
        // (earliest and latest possible boundaries) must give identical cuts.
        Span<int> latest = stackalloc int[literals.Count];
        int right = limit;
        for (int i = literals.Count - 2; i > 0; i--)
        {
            int at = source.AsSpan(pos, right - pos).LastIndexOf(literals[i].AsSpan());
            if (at < 0) return null;
            latest[i] = right = pos + at;
        }
        var parts = new Dictionary<string,string>(StringComparer.Ordinal);
        int index = 0;
        foreach (string group in tokens)
        {
            if (pos > limit) return null;
            string separator = literals[++index];
            int end = limit;
            if (index < literals.Count - 1)
            {
                end = source.IndexOf(separator, pos, limit - pos, StringComparison.Ordinal);
                if (end != latest[index]) return null;
            }
            string value = source[pos..end];
            if (counter && !CounterValue(value, group, index == 1)) return null;
            if (!parts.TryAdd(group, value) && parts[group] != value) return null;
            pos = end + separator.Length;
        }
        return new TextConfigForm(template, source, parts, tokens);
    }

    private static bool CounterValue(ReadOnlySpan<char> value, string group, bool first)
    {
        if (!first && value.IsEmpty) return true;
        // Only an adjacent prefix slot can carry the native countdown prefix.
        if (first && group.Contains("}{") && (value.StartsWith("あと") || value.StartsWith("残り")))
            value = value[2..];
        if (value.IsEmpty || value.Length > 16) return false;
        int comma = value.IndexOf(',');
        if (comma is 0 or > 3) return false;
        for (int i = 0; i < value.Length; i++)
        {
            if (comma >= 0 && (value.Length - i) % 4 == 0)
            {
                if (value[i] != ',') return false;
            }
            else if (value[i] is < '0' or > '9') return false;
        }
        return true;
    }

    internal bool TryRender(string target, out string result, Func<string,string,string> slot = null)
    {
        result = null;
        if (string.IsNullOrEmpty(target) || target.Length > 2048 || target == Template) return false;
        if (_tokens.Count == 0)
        {
            if (target.Contains('{') || target.Contains('}')) return false;
            result = target;
            return true;
        }
        if (!Split(target, out var literals, out var tokens) || tokens.Count != _tokens.Count) return false;
        // Compare the complete multiset including duplicates before invoking any renderer.
        var pending = new List<string>(_tokens);
        foreach (var token in tokens)
            if (!pending.Remove(token)) return false;
        var builder = new StringBuilder(literals[0]);
        for (int i = 0; i < tokens.Count; i++)
        {
            string token = tokens[i], value = _parts[token];
            builder.Append(slot?.Invoke(token, value) ?? value).Append(literals[i + 1]);
        }
        result = builder.ToString();
        return !string.IsNullOrEmpty(result) && result != Source;
    }
}
