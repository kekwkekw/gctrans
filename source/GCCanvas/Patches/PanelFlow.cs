using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GCCanvas.Patches;

// Suggestions belong only to these display slots. Never change a Master lookup,
// registered display form, historical title or skill formatter argument.
internal static class PanelFlow
{
    private static readonly Dictionary<string, string> Titles = LoadTitles();

    private static Dictionary<string, string> LoadTitles()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        using var stream = typeof(PanelFlow).Assembly.GetManifestResourceStream("GCCanvas.TitleBreaks");
        if (stream == null) return result;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is string line)
        {
            var parts = line.Split('\t');
            if (parts.Length == 3 && parts[1].Length > 0 && parts[2].Length > 0)
                result.Add(parts[1] + " " + parts[2], parts[1] + "\n" + parts[2]);
        }
        return result;
    }

    internal static bool TryTitle(string value, out string display) => Titles.TryGetValue(value, out display);

    private static readonly Regex Attack = new(
        @"\A아군 전원에게 공격\s*(?:35|42|49|56|63|70)% 증가＜6턴＞\(해제 불가・중첩 가능\)/자신에게 분기・진안 부여\z");
    private static readonly Regex Shield = new(
        @"\A계통：예도에 대한 피해 (?:50|60|70|80|90|100)% 상승/명중 대상의 물 실드 해제/자신에게 기염 부여/아이보리 아군 전원에게 불변 부여\z");

    private static readonly Regex Recovery = new(
        @"\A아군 전원에게 체력20000 회복/바이올렛 아군 전원에게 공격30% 증가＜6턴＞\(중첩 가능\)/명중 대상에게 확률로 물리 각인 부여＜1턴＞\z");
    private static readonly Regex Gauge = new(
        @"\A적에게 위력 [0-9]{1,3}(?:\.[0-9])?%의 물리 피해[（(]물리엘리먼트[）)]/계통：공예에 대한 피해 [0-9]{1,3}% 상승/자신의 입혼 게이지 30 증가\z");

    internal static bool Candidate(string s) =>
        s.Length is > 24 and < 1536 && !s.Contains('\n') && !s.Contains('\r') &&
        ((s.Contains("중첩 가능") && s.Contains("진안")) ||
         (s.Contains("물 실드") && s.Contains("아이보리")) ||
         (s.Contains("입혼 게이지") && s.Contains("공예")) ||
         (s.Contains("바이올렛") && s.Contains("물리 각인")));

    internal static string Skill(string s, bool preview)
    {
        if (!Candidate(s)) return s;
        // Keep offsets into the rich text. A closing tag or link target
        // containing '/' must never be treated as an effect separator.
        var text = new StringBuilder(s.Length);
        var offsets = new List<int>();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '<')
            {
                int end = s.IndexOf('>', i + 1);
                if (end < 0 || s.IndexOf('<', i + 1, end - i - 1) >= 0) return s;
                string tag = s.Substring(i + 1, end - i - 1);
                if (!Regex.IsMatch(tag, @"\A/?(?:b|u|color|size|link|help|material|gradient|mark|style)(?:=[^<>]*)?\z|\A#[0-9A-Fa-f]{6,8}\z")) return s;
                i = end;
                continue;
            }
            if (s[i] == '\u200b') continue; // formatting hint before a highlighted number
            offsets.Add(i);
            text.Append(s[i]);
        }
        string plain = text.ToString();
        bool attack = Attack.IsMatch(plain);
        if (attack && preview) return s.Insert(offsets[plain.IndexOf('(')], "\n");
        if (!attack && !Shield.IsMatch(plain) &&
            !(preview && (Recovery.IsMatch(plain) || Gauge.IsMatch(plain)))) return s;

        // Replace only the reviewed separators. Do not shift link offsets.
        var output = s.ToCharArray();
        output[offsets[plain.IndexOf('/')]] = '\n';
        output[offsets[plain.LastIndexOf('/')]] = '\n';
        return new string(output);
    }
}
