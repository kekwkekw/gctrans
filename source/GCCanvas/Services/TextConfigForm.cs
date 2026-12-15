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
        int i = 0, start = 0;
        while (i < text.Length)
        {
            if (text[i] == '}') return false;
            if (text[i] != '{') { i++; continue; }
            if (tokens.Count == 12) return false;
            literals.Add(text[start..i]);
            int first = i;
            do
            {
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

    internal static TextConfigForm Bind(string template, string source)
    {
        if (string.IsNullOrEmpty(template) || template.Length > 1024 ||
            string.IsNullOrEmpty(source) || source.Length > 4096 ||
            source.Contains('{') || source.Contains('}')) return null;

        if (template == source) return new TextConfigForm(template, source, new(), new());
        if (!Split(template, out var literals, out var tokens) ||
            !literals.Any(x => x.Any(c => c is >= 'ぁ' and <= 'ヿ' or >= '一' and <= '鿿')) ||
            !source.StartsWith(literals[0], StringComparison.Ordinal) ||
            !source.EndsWith(literals[^1], StringComparison.Ordinal)) return null;

        var parts = new Dictionary<string,string>(StringComparer.Ordinal);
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
            if (!parts.TryAdd(group, value) && parts[group] != value) return null;
            pos = end + separator.Length;
        }
        return new TextConfigForm(template, source, parts, tokens);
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
