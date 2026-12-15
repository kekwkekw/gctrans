using GCCanvas.Patches;
using GCCanvas.Services;
using TMPro;

internal static class BioFlowTests
{
    private static void Equal(string actual, string expected)
    {
        if (actual != expected) throw new Exception($"Expected '{expected}', got '{actual}'");
    }

    internal static void Check(Dictionary<string, Dictionary<string, Dictionary<string, string>>> master)
    {
        static string Fit(string value) => BioFlow.Fit(value, 352, 131, 20, 0, 0);
        Equal(Fit("첫 줄\r\n둘째 줄"), "첫 줄 둘째 줄");
        string tagged = "<b>원래\n서식</b>";
        Equal(Fit(tagged), tagged);
        string longText = new('가', 121);
        Equal(BioFlow.Fit(longText, 600, 131, 20, 0, 0), longText);
        Equal(BioFlow.Fit(longText, 0, 0, 20, 0, 0), $"<size=88%>{longText}</size>");
        Equal(BioFlow.Fit(longText[..120], 0, 0, 20, 0, 0), longText[..120]);
        // Five lines hold 19, 20, 21 or 23 Hangul syllables each.
        Equal(Fit(longText[..95]), longText[..95]);
        foreach (var (count, scale) in new[] { (96, 94), (101, 88), (106, 82) })
            Equal(Fit(longText[..count]), $"<size={scale}%>{longText[..count]}</size>");
        Equal(Fit(new string('a', 120)), new string('a', 120));
        Equal(Fit(new string('字', 86)), $"<size=94%>{new string('字', 86)}</size>");
        Equal(BioFlow.Fit("가가가 가가가 가가가", 111, 48, 20, 0, 0), "<size=94%>가가가 가가가 가가가</size>");
        Equal(BioFlow.Fit(longText[..95], 352, 131, 20, 5, 0), $"<size=94%>{longText[..95]}</size>");
        Equal(BioFlow.Fit(longText[..95], 352, 131, 20, 0, 4), $"<size=94%>{longText[..95]}</size>");

        var label = new TMP_Text { rectTransform = new() { rect = (160, 131) }, fontSize = 20 };
        label.Parent = new Gc.UnitScene.UnitProfileInfoView { _flavor = label };
        var pair = master["mUnits"]["ml_flavor_text[]"].MaxBy(p => p.Value.Length);
        label.Set(pair.Key);
        Equal(label.Visible, $"<size=82%>{pair.Value.ReplaceLineEndings(" ")}</size>");
        Equal(label.text, pair.Key);
        TranslationState.IsEnabled = false;
        UiPatch.RefreshActiveTexts();
        Equal(label.Visible, pair.Key);
        label.rectTransform.rect = (1200, 300);
        TranslationState.IsEnabled = true;
        UiPatch.RefreshActiveTexts();
        Equal(label.Visible, pair.Value.ReplaceLineEndings(" "));
        Equal(label.text, pair.Key);

        foreach (string table in new[] { "mUnits", "mSubunits" })
        {
            label.Parent = table == "mUnits" ? new Gc.UnitScene.UnitProfileInfoView { _cv = label }
                : new Gc.SubUnit.SubUnitDetailVoiceProfileView { _cvNameText = label };
            var sibling = new TMP_Text { Parent = label.Parent };
            foreach (var (jp, ko) in master[table]["ml_cv_name[]"])
            {
                if (!MasterBindings.TryTranslate(label, jp, out var target) ||
                    MasterBindings.TryTranslate(sibling, jp, out _)) throw new Exception(table + " CV slot");
                Equal(target, ko);
                label.Set(jp);
                Equal(label.Visible, ko);
                Equal(label.text, jp);
            }
            string sample = table == "mUnits" ? "蒼依ハル" : "乃葉奈";
            sibling.Set(sample);
            Equal(sibling.Visible, sample);
        }
        label.Parent = new Gc.Profile.NaviCharaInfoView { _cv = label };
        if (!MasterBindings.TryTranslate(label, "佐倉江美", out var navi) ||
            MasterBindings.TryTranslate(label, "奏雨", out _)) throw new Exception("Navi literal");
        Equal(navi, "사쿠라 에미");
        Console.WriteLine("PASS BioFlow metrics, scales, wrapping, fallback, F2, profile voice slots");
    }
}
