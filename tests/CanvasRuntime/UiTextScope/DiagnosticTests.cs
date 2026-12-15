using DMM.OLG.Unity.Extensions.Novel;
using Gc;
using GCCanvas;
using GCCanvas.Patches;
using GCCanvas.Services;
using TMPro;
using UnityEngine;

internal static class DiagnosticTests
{
    internal static void Run()
    {
        static void Check(bool value, string message)
        {
            if (!value) throw new Exception(message);
        }
        var lines = Plugin.Log.Messages;
        lines.Clear();
        Plugin.Trans.Mapper = new MasterDataTranslator(new()
        {
            ["mItems"] = new() { ["ml_name"] = new() { ["衝突\n例"] = "물품" } },
            ["mUnits"] = new() { ["ml_name"] = new() { ["衝突\n例"] = "인물" } }
        }, ["*"]);
        TextConfigPatch.Initialize();
        MyPluginInfo.Build = MyPluginInfo.PLUGIN_VERSION;
        var text = new TMP_Text { transform = new() { name = "Label" } };
        TranslationState.IsEnabled = true;
        TextConfigPatch.Observe("不明{0}", "Silent");
        text.Set("不明42");
        TranslationDiagnostics.Report("未訳", "type", "name", false, null, null, lines.Add);
        Check(lines.Count == 0, "Disabled diagnostics wrote logs");
        TranslationDiagnostics.Enabled = true;
        foreach (var parent in new Component[] { new TMP_InputField(), new UnityEngine.UI.InputField(),
            new EventText(), new EventMessageWindow(), new EventSelectObj() })
            new TMP_Text { Parent = parent }.Set("秘密");
        TranslationState.IsEnabled = false;
        text.Set("日本語");
        TranslationState.IsEnabled = true;
        text.Set("Hello 한국어 123");
        Check(lines.Count == 0, "Protected, F2 or non-Japanese text logged");

        text.Set("衝突\r\n例");
        text.ParseInputText();
        Check(lines.Single() == @"[Diag] reason=conflict owner=TMP_Text/Label detail=master text=衝突\r\n例",
            "Master conflict, escaping or deduplication");
        var row = new PluralReceiptRow { itemText = text };
        text.Parent = row;
        row.Setup(new ElementData { ItemType = 301, ItemName = "別名", Rarity = 3 });
        text.Set("違う名前");
        Check(lines.Last().Contains("reason=receipt_mismatch owner=TMP_Text/Label detail=itemType=301 "), "Receipt mismatch");
        row.Setup(null);
        var exchange = new ExchangeInfoView { _nameText = text };
        text.Parent = exchange;
        exchange.Setup(new() { ExchangedData = new() { ItemType = 501, ItemName = "別名" } });
        text.Set("違う名前");
        Check(lines.Last().Contains("reason=typed_item_mismatch owner=TMP_Text/Label detail=itemType=501 "), "Typed item mismatch");
        exchange.Setup(null);
        text.Parent = null;
        TextConfigPatch.Observe("不明{0}", "Unknown_Key");
        text.Set("不明42");
        Check(lines.Contains("[TextConfig] untranslated Unknown_Key") &&
            lines.Last().Contains("reason=textconfig_untranslated owner=TMP_Text/Label detail=Unknown_Key "), "Release config trace");
        text.Set("かな\nカナ" + new string('文', 150));
        Check(lines.Last().EndsWith(@"text=かな\nカナ" + new string('文', 114)) &&
            lines.Last().Contains("reason=unmatched "), "Escaped text limit or stale binding");
        Check(lines.Count(x => x.StartsWith("[Diag]")) == 5, "Unexpected diagnostic count");
        TextConfigPatch.Clear();
        UiPatch.Clear();
        lines.Clear();
        for (int i = 0; i < 530; i++)
        {
            TranslationDiagnostics.Report("テスト" + i, "T", "N", false, null, null, lines.Add);
            TranslationDiagnostics.Report("テスト" + i, "T", "N", false, null, null, lines.Add);
        }
        Check(lines.Count == 512 && lines.Last().EndsWith("テスト511"), "Session cap");
        UiPatch.Clear();
        TranslationDiagnostics.Report("テスト0", "T", "N", false, null, null, lines.Add);
        Check(lines.Count == 513, "UiPatch.Clear did not reset diagnostics");
        TranslationDiagnostics.Report("例外", "T", "N", false, null, null, _ => throw new Exception("sink"));
        TranslationDiagnostics.Enabled = false;
        UiPatch.Clear();
        Console.WriteLine("PASS diagnostics opt-in, protected TMP, F2, reasons, release trace, escaping, deduplication and cap");
    }
}
