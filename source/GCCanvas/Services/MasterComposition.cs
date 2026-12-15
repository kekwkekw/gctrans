using System;
using System.Collections.Generic;
using System.Linq;

namespace GCCanvas.Services;

// A composition belongs to a dictionary edition. Keep field boundaries (not
// rendered Korean or game objects) so that another language never becomes input.
internal sealed class MasterJoin
{
    private readonly Dictionary<string, string> _left;
    private readonly Dictionary<string, string> _right;
    private readonly Dictionary<char, int[]> _lengths;
    private readonly int _maximumLength;
    private readonly string _separator;
    private readonly Dictionary<string, int> _observed = new(StringComparer.Ordinal);

    internal MasterJoin(Dictionary<string, string> left, Dictionary<string, string> right, string separator)
    {
        _left = left;
        _right = right;
        _separator = separator;
        _lengths = left.Keys.GroupBy(s => s[0]).ToDictionary(
            group => group.Key, group => group.Select(s => s.Length).Distinct().ToArray());
        _maximumLength = left.Keys.Max(s => s.Length) + right.Keys.Max(s => s.Length);
    }

    internal void Observe(string left, string right)
    {
        if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right) ||
            !_left.ContainsKey(left) || !_right.ContainsKey(right)) return;
        var key = left + right;
        lock (_observed)
        {
            if (_observed.TryGetValue(key, out int previous))
            {
                if (previous != left.Length) _observed[key] = -1;
            }
            else if (_observed.Count < 2048) _observed.Add(key, left.Length);
        }
    }

    // Native producers may have run before the edition loaded, or been inlined.
    // Require two complete fields, in order. Never scan an arbitrary sentence
    // for embedded words and never enumerate the cartesian product.
    internal bool TryRender(string key, out string target)
    {
        target = null;
        if (key.Length < 2 || key.Length > _maximumLength ||
            !_lengths.TryGetValue(key[0], out var lengths)) return false;
        int known;
        lock (_observed) _observed.TryGetValue(key, out known);
        if (known < 0) return false;
        foreach (var cut in lengths)
        {
            if (cut >= key.Length || (known > 0 && cut != known)) continue;
            if (!_left.TryGetValue(key[..cut], out var a) || !_right.TryGetValue(key[cut..], out var b)) continue;
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) { target = null; return false; }
            string candidate = a.TrimEnd() + _separator + b.TrimStart();
            if (target != null && candidate != target) { target = null; return false; }
            target = candidate;
        }
        return target != null;
    }
}

public sealed partial class MasterDataTranslator
{
    private readonly MasterJoin _ultimate;

    internal string ResolveSkillArgument(bool activeSkill, string value)
    {
        if (activeSkill)
            return TryField("mActiveSkills", "ml_name1", value, out var skill) ? skill : null;
        bool obj = TryField("mQuestObjects", "name", value, out var objectName);
        bool boss = TryField("mBossEnemies", "ml_name", value, out var bossName);
        if (obj && boss && objectName != bossName) return null;
        return obj ? objectName : bossName;
    }

    private MasterJoin Join(string table, string first, string second, string separator)
    {
        if (!_tables.TryGetValue(table, out var fields) ||
            !fields.TryGetValue(first, out var a) || !fields.TryGetValue(second, out var b) ||
            a.Count == 0 || b.Count == 0) return null;
        return new MasterJoin(a, b, separator);
    }

    internal void RememberUltimateTitle(string main, string partner) => _ultimate?.Observe(main, partner);

    private bool TryCompose(string source, out string result)
    {
        result = null;
        if (_ultimate?.TryRender(source, out result) == true) return true;
        // Two independent formatter calls have separate slot environments.
        // Only an exact pair of complete active-skill descriptions is eligible.
        if (source.Length > 2048 || !_templates.CanStart(source, 0)) return false;
        // Reject repeated prefixes before allocating either half of any split.
        Span<int> cuts = stackalloc int[64];
        int count = 0;
        for (int cut = 2; cut + 1 < source.Length; cut++)
        {
            if (!_templates.CanStart(source, cut)) continue;
            if (count == cuts.Length) return false;
            cuts[count++] = cut;
        }
        foreach (int cut in cuts[..count])
        {
            if (!Part(source[cut..], out var second) || !Part(source[..cut], out var first)) continue;
            string combined = first + second;
            if (result != null && result != combined) { result = null; return false; }
            result = combined;
        }
        return result != null;

        bool Part(string value, out string ko) =>
            TryField("mActiveSkills", "ml_description", value, out ko) ||
            _templates.TryStripped(value, out ko) ||
            _templates.TryRender(value, _plain, out ko, activeOnly: true);
    }
}
