using System;

namespace GCCanvas.Services;

// Observations belong to a short formatting window, not to the next setter.
// Bound labels live independently of this window and survive its expiry.
internal sealed class TextConfigMatcher
{
    internal const int Capacity = 32;
    internal const long MaxAgeMs = 150;
    private readonly record struct Pending(long TimestampMs, TextConfigForm.Pattern Pattern, string Target, string Key);
    internal readonly record struct Result(TextConfigForm Form, string Target, string Key);
    private readonly Pending[] _ring = new Pending[Capacity];
    private int _head;
    internal int Count { get; private set; }

    private void Expire(long nowMs)
    {
        while (Count > 0 && unchecked((ulong)(nowMs - _ring[_head].TimestampMs)) > (ulong)MaxAgeMs)
        {
            _ring[_head] = default;
            _head = (_head + 1) % Capacity;
            Count--;
        }
    }

    internal void Observe(long nowMs, string template, string target, string key)
    {
        Expire(nowMs);
        var pattern = TextConfigForm.Parse(template);
        if (pattern == null) return;
        _ring[(_head + Count) % Capacity] = new(nowMs, pattern, target, key);
        if (Count == Capacity) _head = (_head + 1) % Capacity;
        else Count++;
    }

    internal Result? Match(long nowMs, string source)
    {
        Expire(nowMs);
        Result? best = null;
        TextConfigForm.Pattern winner = null;
        // Newest first breaks ties, including multiple observations in one frame.
        for (int i = Count - 1; i >= 0; i--)
        {
            ref readonly var candidate = ref _ring[(_head + i) % Capacity];
            var pattern = candidate.Pattern;
            if (winner != null && pattern.Placeholders > 0 &&
                (pattern.FixedLength < winner.FixedLength ||
                 pattern.FixedLength == winner.FixedLength && pattern.Placeholders >= winner.Placeholders)) continue;
            var form = TextConfigForm.Bind(pattern, source);
            if (form == null) continue;
            best = new Result(form, candidate.Target, candidate.Key);
            if (pattern.Placeholders == 0) break;
            winner = pattern;
        }
        return best;
    }

    internal void Clear()
    {
        Array.Clear(_ring);
        _head = Count = 0;
    }
}
