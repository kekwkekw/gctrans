using System;
using System.Text;

namespace GCCanvas.Services;

internal static class BioFlow
{
    // Resource Han Rounded KR Medium, 70 pt. Ascent minus descent is 70.
    // CJK and Latin advances from the game's other fonts are estimates.
    private const float Hangul = 64.40625f / 70f;
    private const float LinePitch = 96.55173f / 70f;

    internal static string Fit(string value, float rectWidth, float rectHeight, float fontSize,
        float lineSpacing, float characterSpacing)
    {
        if (string.IsNullOrEmpty(value) || value.Contains('<')) return value;
        string body = value.ReplaceLineEndings(" ");
        if (!(rectWidth > 10 && rectHeight > 10 && fontSize > 0) ||
            !float.IsFinite(rectWidth) || !float.IsFinite(rectHeight) || !float.IsFinite(fontSize) ||
            !float.IsFinite(lineSpacing) || !float.IsFinite(characterSpacing))
        {
            int units = 0;
            foreach (char ch in body) units += ch < 128 ? 1 : 2;
            return units > 240 ? "<size=88%>" + body + "</size>" : body;
        }

        // TMP spacing is in hundredths of an em. The first line has no leading.
        float pitch = Math.Max(0.1f, LinePitch + lineSpacing / 100f);
        bool Fits(float scale)
        {
            float size = fontSize * scale;
            float maxLines = 1 + MathF.Floor((rectHeight / size - 1) / pitch);
            return maxLines >= 1 && Wraps(body, rectWidth / size, maxLines, characterSpacing / 100f);
        }

        if (Fits(1)) return body;
        if (Fits(.94f)) return "<size=94%>" + body + "</size>";
        if (Fits(.88f)) return "<size=88%>" + body + "</size>";
        // Keep all text at the readability floor even when the box is too small.
        return "<size=82%>" + body + "</size>";
    }

    private static bool Wraps(string body, float width, float maxLines, float spacing)
    {
        int lines = 1;
        float used = 0, word = 0;
        foreach (var rune in body.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune))
            {
                if (used > 0) used += Math.Max(0, (rune.Value == 0x3000 ? 1f : .3f) + spacing);
                word = 0;
                continue;
            }
            float advance = rune.Value switch
            {
                >= 0xAC00 and <= 0xD7A3 => Hangul,
                '.' or ',' or '!' or ':' or ';' or 'i' or 'l' => .3f,
                'W' or 'M' => .9f,
                < 128 => .55f,
                _ => 1f
            };
            advance = Math.Max(.01f, advance + spacing);
            if (advance > width) return false;
            word += advance;
            used += advance;
            if (used <= width) continue;
            if (++lines > maxLines) return false;
            // Wrap at the preceding space, splitting only overlong words.
            if (word > width) word = advance;
            used = word;
        }
        return true;
    }
}
