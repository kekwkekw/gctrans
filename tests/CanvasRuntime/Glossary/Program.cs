using GCCanvas.Patches;
using GCCanvas.Services;
using Gc;
using Gc.Database;
using Rows = Il2CppSystem.Collections.Generic.List<Gc.Database.NovelKeyWordCellData>;
using Sections = Il2CppSystem.Collections.Generic.List<Gc.Database.NovelIndexCellData>;

static void Check(bool ok, string reason)
{
    if (!ok) throw new Exception(reason);
}

var page = new DatabaseTopController();
var selected = new NovelKeyWordCellData("花", true);
var first = new NovelKeyWordCellData("歌");
var rows = new Rows { selected, first, new("絵") };
page.keywordList.Items = rows;
var detail = new NovelKeyWordDetailParts("花", "はな", 1);
var original = new NovelKeyWordDetailParts("未訳", "みやく", 2);
GlossaryPatch.SortKeywords(page, rows);
GlossaryPatch.HideJapaneseRuby(detail);
GlossaryPatch.HideJapaneseRuby(original);
Check(rows[0] == first && detail.titleRubyText.text == "", "Initial Korean view");
for (int i = 0; i < 6; i++)
{
    bool ko = TranslationState.IsEnabled = i % 2 == 1;
    GlossaryPatch.Refresh(ko);
    Sections result = null;
    Check(GlossaryPatch.CreateIndices(rows, ref result) == !ko, "Native JP index");
    if (ko)
        Check(result.SequenceEqual(new Sections { new("가", 0), new("사", 1), new("하", 2) }),
            "Initial groups and offsets");
    Check(page.keywordList.Position == (ko ? 2 : 0) && rows[page.keywordList.Position] == selected,
        "Preserve the selected instance and scroll to it");
    Check(detail.titleRubyText.text == (ko ? "" : "はな") && original.titleRubyText.text == "みやく",
        "Restore the source ruby only where hidden");
}
GlossaryPatch.Leave(new DatabaseTopController());
GlossaryPatch.Refresh(false);
Check(rows[0] == selected, "Unrelated owner");
GlossaryPatch.Leave(page);
int count = page._sortAndOrderButtonSet.Calls;
GlossaryPatch.Refresh(true);
Check(count == page._sortAndOrderButtonSet.Calls && rows[0] == selected, "Closed page retained");
GlossaryPatch.Clear();
Console.WriteLine("PASS glossary order, indices, ruby, selected item, owner and close");
