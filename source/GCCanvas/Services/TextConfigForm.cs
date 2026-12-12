using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace GCCanvas.Services;

// A native formatter has already chosen the culture, rich text and padding.
// Keep those fragments verbatim. Adjacent slots are indivisible: never guess
// where an optional prefix ends and a number starts.
internal sealed class TextConfigForm
{
    private static readonly Regex Group = new(@"(?:\{\d+(?:,[ -]?\d+)?(?::[^{}\r\n]+)?\})+",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(10));

    private readonly Dictionary<string,string> _parts;
    internal string Template { get; }
    internal string Source { get; }

    private TextConfigForm(string template, string source, Dictionary<string,string> parts)
        => (Template, Source, _parts) = (template, source, parts);

    internal static TextConfigForm Bind(string template, string source)
    {
        if (string.IsNullOrEmpty(template) || template.Length > 1024 ||
            string.IsNullOrEmpty(source) || source.Length > 4096 || source == template ||
            source.Contains('{') || source.Contains('}')) return null;

        var literals = Group.Split(template);
        if (literals.Length < 2 || literals.Length > 13 ||
            literals.Any(x => x.Contains('{') || x.Contains('}')) ||
            !literals.Any(x => x.Any(c => c is >= 'ぁ' and <= 'ヿ' or >= '一' and <= '鿿')) ||
            !source.StartsWith(literals[0], StringComparison.Ordinal) ||
            !source.EndsWith(literals[^1], StringComparison.Ordinal)) return null;

        var parts = new Dictionary<string,string>(StringComparer.Ordinal);
        int pos = literals[0].Length, limit = source.Length - literals[^1].Length;
        if (pos > limit) return null;
        // A separator may occur multiple times in the template. Both parses
        // (earliest and latest possible boundaries) must give identical cuts.
        Span<int> latest = stackalloc int[literals.Length];
        int right = limit;
        for (int i = literals.Length - 2; i > 0; i--)
        {
            int at = source.AsSpan(pos, right - pos).LastIndexOf(literals[i].AsSpan());
            if (at < 0) return null;
            latest[i] = right = pos + at;
        }
        int index = 0;
        foreach (Match group in Group.Matches(template))
        {
            if (pos > limit) return null;
            string separator = literals[++index];
            int end = limit;
            if (index < literals.Length - 1)
            {
                end = source.IndexOf(separator, pos, limit - pos, StringComparison.Ordinal);
                if (end != latest[index]) return null;
            }
            string value = source[pos..end];
            if (!parts.TryAdd(group.Value, value) && parts[group.Value] != value) return null;
            pos = end + separator.Length;
        }
        return new TextConfigForm(template, source, parts);
    }

    internal bool TryRender(string target, out string result, Func<string,string,string> slot = null)
    {
        result = null;
        if (string.IsNullOrEmpty(target) || target.Length > 2048 || target == Template ||
            Group.Split(target).Any(x => x.Contains('{') || x.Contains('}'))) return false;
        static IEnumerable<string> Tokens(string text) =>
            Group.Matches(text).Cast<Match>().Select(x => x.Value).OrderBy(x => x, StringComparer.Ordinal);
        if (!Tokens(Template).SequenceEqual(Tokens(target))) return false;
        result = Group.Replace(target, m => slot?.Invoke(m.Value, _parts[m.Value]) ?? _parts[m.Value]);
        return !string.IsNullOrEmpty(result) && result != Source;
    }
}
