using GCCanvas;
using GCCanvas.Patches;
using GCCanvas.Services;
using TMPro;
using UnityEngine;

internal static class TextConfigTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    internal static void Run()
    {
        var matcher = new TextConfigMatcher();
        const string source = "本日あと3回";
        void Wins(string expected) =>
            Check(matcher.Match(10, source)?.Key == expected, "Expected winner " + expected);

        matcher.Observe(10, "本日あと{0}回", null, "specific");
        matcher.Observe(10, "本日{0}回", null, "broad");
        Wins("specific");
        matcher.Observe(10, "本日あと{0}{1}回", null, "adjacent");
        Wins("specific");
        matcher.Observe(10, "本日あと{1}回", null, "recent");
        Wins("recent");
        matcher.Observe(10, source, "오늘 3회 남음", "literal");
        matcher.Observe(10, "本日あと{0}回", null, "later");
        Wins("literal");
        Check(matcher.Match(10, "1,000") == null, "Counter hijacked");
        Check(matcher.Match(16, source)?.Key == "literal", "Expired on last valid frame");
        Check(matcher.Match(17, source) == null && matcher.Count == 0, "Expired entries retained");

        foreach (var (template, value) in new[] {
            ("{0}", "任意"), ("{0}{1}", "任意"), ("{0} / {1}", "1 / 3"),
            ("{0}の{1}", "草上の昼食"), ("{0}日{1}", "記念日"), ("{0}人", "芸術家の友人"),
            ("{0}回", "あと4回"), ("{0}位", "順位"), ("残り" + string.Concat(Enumerable.Repeat("{0}", 13)), "残り1") })
        {
            matcher.Clear();
            matcher.Observe(10, template, null, "weak");
            Check(matcher.Match(10, value) == null, "Matched weak template " + template);
        }
        matcher.Clear();
        for (int i = 0; i <= TextConfigMatcher.Capacity; i++)
            matcher.Observe(20, "候補" + i, "후보" + i, i.ToString());
        Check(matcher.Count == 32 && matcher.Match(20, "候補0") == null &&
            matcher.Match(20, "候補1")?.Key == "1" && matcher.Match(20, "候補32")?.Key == "32", "Ring eviction");
        matcher.Observe(27, "新規", null, "only");
        Check(matcher.Count == 1, "Observe did not prune expired entries");
        matcher.Clear();
        Check(matcher.Match(27, "新規") == null, "Clear retained observations");

        const string templateA = "あと{0}回", templateB = "本日あと{0}回";
        static MasterDataTranslator Edition(string prefix) => new(new()
        {
            ["mTextConfig"] = new() { ["ml_value[]"] = new()
            {
                [templateA] = prefix + "{0}회", [templateB] = prefix + "오늘 {0}회", [source] = prefix + "세 번"
            } }
        }, ["mTextConfig"]);
        Plugin.Trans.Mapper = Edition("A");
        TranslationState.IsEnabled = true;
        TextConfigPatch.Initialize();
        TextConfigPatch.Observe(templateA, "A");
        var labels = Enumerable.Range(0, 5).Select(_ => new TMP_Text()).ToArray();
        for (int i = 0; i < labels.Length; i++)
        {
            var label = labels[i];
            label.SetText($"あと{i}回");
            Check(TextConfigPatch.TryGet(label, label.text, out var result) && result == $"A{i}회" &&
                label.Visible == result && label.text == $"あと{i}回", "Repeated assignment " + i);
            Time.frameCount++;
        }
        TextConfigPatch.Observe(source, "literal");
        TextConfigPatch.Observe(templateB, "B");
        TextConfigPatch.Observe("本日{0}回", "broad");
        labels[0].Set(source);
        labels[1].Set("本日あと4回");
        labels[2].Set("1,000");
        Check(labels[0].Visible == "A세 번" && labels[1].Visible == "A오늘 4회" &&
            !TextConfigPatch.TryGet(labels[2], "あと2回", out _), "Precedence or recycled label");
        TextConfigPatch.Forget(labels[3].GetInstanceID());
        Plugin.Trans.Mapper = Edition("B");
        UiPatch.Publish(new());
        UiPatch.RefreshActiveTexts();
        Check(!TextConfigPatch.TryGet(labels[3], "あと3回", out _), "Publish revived a forgotten binding");
        Check(labels[0].Visible == "B세 번" && labels[1].Visible == "B오늘 4회" &&
            labels[2].Visible == "1,000" && labels[4].Visible == "B4회",
            "Publish produced " + string.Join(", ", labels.Select(t => t.Visible)));
        labels[2].Set(source);
        Check(!TextConfigPatch.TryGet(labels[2], source, out _), "Publish retained pending observations");
        TranslationState.IsEnabled = false;
        UiPatch.RefreshActiveTexts();
        Check(labels.All(t => t.Visible == t.text) && labels[0].text == source, "F2 changed native source");
        TranslationState.IsEnabled = true;
        TextConfigPatch.Clear();
        UiPatch.Clear();
        Check(!TextConfigPatch.TryGet(labels[0], source, out _), "Clear retained binding");
        Console.WriteLine("PASS TextConfig ring, specificity, weak anchors, five cells, replacement, Forget, Publish and F2");
    }
}
