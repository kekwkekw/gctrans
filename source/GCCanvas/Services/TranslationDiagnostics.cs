using System;
using System.Collections.Generic;
using System.Text;

namespace GCCanvas.Services;

// TMP calls this on the UI thread. Keep the policy independent of Unity and the logger.
internal static class TranslationDiagnostics
{
    private const int Limit = 512;
    private static readonly HashSet<string> Seen = new(StringComparer.Ordinal);
    internal static bool Enabled { get; set; }

    internal static bool ShouldInspect(string source)
    {
        if (!Enabled || Seen.Count >= Limit || string.IsNullOrEmpty(source)) return false;
        foreach (char c in source)
            if (c is >= '\u3041' and <= '\u3096' or >= '\u309d' and <= '\u309f'
                or >= '\u30a1' and <= '\u30fa' or >= '\u30fd' and <= '\u30ff'
                or >= '\u3400' and <= '\u9fff' or >= '\uff66' and <= '\uff9d') return true;
        return false;
    }

    private static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value)) return "-";
        var result = new StringBuilder(Math.Min(value.Length, 120));
        foreach (var rune in value.EnumerateRunes())
        {
            string escape = rune.Value switch
            {
                '\r' => "\\r", '\n' => "\\n", '\t' => "\\t", '\\' => "\\\\",
                0x85 or 0x2028 or 0x2029 => "\\n",
                < 32 => "?", _ => null
            };
            if (result.Length + (escape?.Length ?? rune.Utf16SequenceLength) > 120) break;
            if (escape != null) result.Append(escape);
            else result.Append(rune);
        }
        return result.ToString();
    }

    internal static void Report(string source, string owner, string name, bool conflict,
        int? itemType, string configKey, Action<string> log, bool receipt = false)
    {
        if (!ShouldInspect(source)) return;
        var (reason, detail) = itemType.HasValue ?
            (receipt ? "receipt_mismatch" : "typed_item_mismatch", $"itemType={itemType}") :
            configKey != null ? ("textconfig_untranslated", configKey) :
            conflict ? ("conflict", "master") : ("unmatched", "-");
        string line = $"[Diag] reason={reason} owner={Escape(owner)}/{Escape(name)} detail={Escape(detail)} text={Escape(source)}";
        if (!Seen.Add(line)) return;
        try { log(line); }
        catch (Exception) { /* A failing log sink must never interrupt TMP. */ }
    }

    internal static void Clear() => Seen.Clear();
}
