using System.Text;
using GCCanvas.Patches;
using GCCanvas.Services;
using GCCanvas;
using DMM.OLG.Unity.Extensions.Novel;
using UnityEngine;
using System.Text.Json;

string uiPath = args.Length > 0 ? args[0] : Path.Combine("translations", "ko", "ui.json");
var dictionary = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(uiPath))!;
string Render(Component text, string value) => !UiTextScope.IsProtected(text) && UiTextLookup.TryTranslate(dictionary,value,out var translated) ? translated : value;
var ordinary = new Component();
{
    var controller = new Gc.Gacha.GachaTopController();
    var titleSlot = new TMPro.TMP_Text { Parent=controller };
    string title = "아테네스 예술제 가챠 ～아르테～";
    if (PanelSlot.Fit(titleSlot, title) != title) throw new Exception("Wrong title slot");
    controller._currentGachaTitle=titleSlot;
    if (PanelSlot.Fit(titleSlot, title) != "아테네스 예술제 가챠\n～아르테～") throw new Exception("Title split");
    titleSlot.Parent=new Gc.Gacha.GachaHistoryScrollCellPartGachaSection { _gachaName=titleSlot };
    if (PanelSlot.Fit(titleSlot, title) != title) throw new Exception("Recycled history title");
}
foreach (var pair in dictionary.Where(p=>p.Key.Length==1))
    if (Render(ordinary,pair.Key)!=pair.Value) throw new Exception("Single-character UI blocked: "+pair.Key);
foreach (var owner in new Component[] {new TMPro.TMP_InputField(),new UnityEngine.UI.InputField(),new EventText(),new EventMessageWindow(),new EventSelectObj()})
{
    var nested = new Component { Parent=new Component { Parent=owner } };
    foreach (var text in new[]{"月","日","雷","前","スキップ","전(前)관장","寝正月",
        "必要熱情\r\n115\r\n(-14)","必要HP\n30%\n(-10%)","残りCT\n2",
        "応援編成\n0/10","スコア倍率×7.0","受け取り期間 2026/11/26 12:59 まで"})
        if(Render(nested,text)!=text)throw new Exception("Protected display altered: "+text);
}
if(Render(new Component {Parent=new Component()},"閉じる")!="닫기")throw new Exception("Menu button blocked");
if(Render(new Component {Parent=new Component()},"必要熱情\r\n115\r\n(-14)")!="필요 열정\r\n115\r\n(-14)")
    throw new Exception("Battle command outside protected ancestry blocked");
var originalOption = new Component { transform = new Transform { name = "Label", parent = new Transform { name = "OriginalSettings", parent = new Transform { name = "GCCanvasOptionsViewport" } } } };
if (UiTextScope.IsProtected(originalOption)) throw new Exception("Native options under mod viewport must remain translatable");
foreach (var panel in new[] { "GCCanvasBackgroundSettings", "GCCanvasTranslationSettings", "GCCanvasFrameRateSettings", "GCCanvasToastError" })
    if (!UiTextScope.IsProtected(new Component { transform = new Transform { parent = new Transform { name = panel } } })) throw new Exception("Mod controls must stay protected");
Console.WriteLine("PASS: 21 single-character keys; input, Novel/choice/ruby ancestry; unrelated menu controls");

// Exercise production buffer hooks around a simulated TMP parse, including F2
// on the same controls after the source data has been loaded asynchronously.
var label = new TMPro.TMP_Text { transform = originalOption.transform };
var tip = new Gc.LoadingTipsPageParts();
var heading = tip.title = new TMPro.TMP_Text { Parent = tip };
var body = tip.desc = new TMPro.TMP_Text { Parent = tip };
var other = new TMPro.TMP_Text { Parent = tip };
var equipment = new TMPro.TMP_Text();
var legacy = new UnityEngine.UI.Text();
void Equal(string actual,string expected)
{
    if (actual!=expected) throw new Exception($"{actual} != {expected}");
}
label.Set("閉じる");
equipment.Set("<color=#FFFFFF>体力15%増加</color>");
string value = "閉じる";
UiPatch.SetLegacyTextPrefix(legacy,ref value);
legacy.text=value;
Equal(label.Visible,"閉じる");
UiPatch.Publish(dictionary); heading.Set("同文");body.Set("同文");other.Set("同文");
DisplayForms.Remember("体力15%増加","체력15% 증가");
for (int i=0; i<12; i++)
{
    bool enabled = TranslationState.IsEnabled = i%2==0;
    UiPatch.RefreshActiveTexts();
    Equal(heading.Visible,enabled?"ml_title":"同文");
    Equal(body.Visible,enabled?"ml_desc":"同文");
    Equal(other.Visible,"同文");
    Equal(UiPatch.ReadBuffer(body),"同文");
    Equal(label.Visible,enabled?"닫기":"閉じる");
    Equal(legacy.text,enabled?"닫기":"閉じる");
    Equal(equipment.Visible,enabled?"<color=#FFFFFF>체력15% 증가</color>":"<color=#FFFFFF>体力15%増加</color>");
    Equal(UiPatch.ReadBuffer(equipment),"<color=#FFFFFF>体力15%増加</color>");
    Equal(UiPatch.ReadBuffer(label),"閉じる");
}
TranslationState.IsEnabled=true;
label.Set("닫기");
equipment.Set("別の文字😀");
TranslationState.IsEnabled=false;
UiPatch.RefreshActiveTexts();
Equal(label.Visible,"닫기");
Equal(equipment.Visible,"別の文字😀");
var element = new Gc.ElementTypeView();
var damage = element._text = new TMPro.TMP_Text { Parent = element };
var weekday = new TMPro.TMP_Text();
TranslationState.IsEnabled=true;
damage.Set("火");
weekday.Set("火");
Equal(damage.Visible,"불");
Equal(weekday.Visible,"화");
TranslationState.IsEnabled=false;
UiPatch.RefreshActiveTexts();
Equal(damage.Visible,"火");
Equal(weekday.Visible,"火");
UiPatch.Clear();
Console.WriteLine("PASS: late publication, TMP buffer, wrapped skill, native settings, legacy Text, 12 language switches, recycled KO and Unicode");

{
    TMPro.TMP_Text Mission(string name, string parent, float x = -10) => new()
    {
        transform = new Transform { name = name, parent = new Transform { name = parent } },
        rectTransform = new RectTransform { anchoredPosition = (x, 8) }
    };
    var normal = Mission("Text", "BtMission");
    var otherNormal = Mission("Text", "BtMission", -12);
    var panel = Mission("Text", "BtMission");
    var progress = Mission("Progress", "BtMission");
    var bar = Mission("Text", "ProgressBar");
    var reused = Mission("Text", "BtMission");
    TranslationState.IsEnabled = true;
    normal.Set("ミッション");
    if (normal.rectTransform.anchoredPosition != (-10, 8)) throw new Exception("Untranslated mission moved");
    UiPatch.Publish(new() { ["ミッション"] = "미션", ["AP 1040 消費"] = "AP 1040 소모" });
    normal.Set("ミッション");
    otherNormal.Set("ミッション");
    panel.Set("<color=red>ミッション</color>");
    progress.Set("ミッション");
    bar.Set("ミッション");
    reused.Set("AP 1040 消費");
    Equal(normal.Visible, "미션");
    Equal(reused.Visible, "AP 1040 소모");
    if (normal.rectTransform.anchoredPosition != (0, 8) || otherNormal.rectTransform.anchoredPosition != (0, 8)
        || panel.rectTransform.anchoredPosition != (0, 8) || progress.rectTransform.anchoredPosition != (-10, 8)
        || bar.rectTransform.anchoredPosition != (-10, 8) || reused.rectTransform.anchoredPosition != (-10, 8))
        throw new Exception("Mission alignment leaked outside translated BtMission/Text");
    normal.rectTransform.anchoredPosition = (0, 17);
    UiPatch.RefreshActiveTexts();
    TranslationState.IsEnabled = false;
    UiPatch.RefreshActiveTexts();
    Equal(normal.Visible, "ミッション");
    if (normal.rectTransform.anchoredPosition != (-10, 17) || otherNormal.rectTransform.anchoredPosition != (-12, 8))
        throw new Exception("F2 failed to restore per-instance X with latest Y");
    TranslationState.IsEnabled = true;
    UiPatch.RefreshActiveTexts();
    UiPatch.ForgetTmp(otherNormal.GetInstanceID());
    if (otherNormal.rectTransform.anchoredPosition != (-12, 8)) throw new Exception("Forget failed to restore X");
    normal.Set("AP 1040 消費");
    if (normal.rectTransform.anchoredPosition != (-10, 17)) throw new Exception("Recycled mission retained adjustment");
    UiPatch.Clear();
    if (panel.rectTransform.anchoredPosition != (-10, 8)) throw new Exception("Clear failed to restore panel X");
    Console.WriteLine("PASS: translated mission labels, progress isolation, F2, reuse, ForgetTmp and Clear");
}

{
// Drive the actual TextConfig and UI patches with the published field, not a
// reconstructed UI dictionary. Japanese backing buffers must survive toggles.
var master = JsonSerializer.Deserialize<Dictionary<string,Dictionary<string,Dictionary<string,string>>>>(
    File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(uiPath)!, "master.json")))!;
{
    var cell = new TMPro.TMP_Text();
    TranslationState.IsEnabled = true;
    Plugin.Trans.Mapper = new MasterDataTranslator(master, ["*"]);
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
        }

        var messages = master["mLayers"]["ml_rare_get_message[]"];
        Check(messages.Count == 228, $"Expected 228 rare messages, found {messages.Count}");
        Check(messages.ContainsKey("夜は妖怪の世界だよ\n一緒に冒険に行かないかい？"), "Missing adventure message");
        Check(messages.ContainsKey("もし、わたしがひな人形なら\n館長に隣にいてほしいな"), "Missing doll message");
        int lines = 0;
        foreach (var (jp, ko) in messages)
        {
            var jpLines = jp.Replace("\r\n", "\n").Trim().Split('\n');
            var koLines = ko.Replace("\r\n", "\n").Trim().Split('\n');
            var effect = new Gc.UnitGetEffect.FirstGetUnitEffect();
            effect.messageTexts = jpLines.Select(line => new TMPro.TMP_Text { Parent = effect, text = line }).ToArray();
            for (int i = 0; i < jpLines.Length; i++)
            {
                string expected = i < koLines.Length ? koLines[i] : "";
                Check(MasterBindings.TryTranslate(effect.messageTexts[i], jpLines[i], out var actual) &&
                    actual == expected, $"Rare message {jp}, slot {i}: {actual} != {expected}");
                lines++;
            }
        }

        var synthetic = new Dictionary<string, Dictionary<string, Dictionary<string, string>>>
        {
            ["mLayers"] = new()
            {
                ["ml_rare_get_message[]"] = new()
                {
                    ["共通\n甲"] = "첫째\n가",
                    ["共通\n乙"] = "둘째\n나",
                    ["単独\r\n末尾"] = "한 줄"
                }
            }
        };
        var mapper = new MasterDataTranslator(synthetic, ["mLayers"]);
        Check(mapper.TryRareGetLine(0, "共通", ["共通", "甲"], out var first) && first == "첫째",
            "First complete rare message");
        Check(mapper.TryRareGetLine(0, "共通", ["共通", "乙", null], out var second) && second == "둘째",
            "Second complete rare message");
        foreach (string pendingLine in new string[] { null, "" })
        {
            Check(!mapper.TryRareGetLine(0, "共通", ["共通", pendingLine], out _), "Ambiguous rare line");
            Check(mapper.TryRareGetLine(0, "単独", ["単独", pendingLine], out var unique) && unique == "한 줄",
                "Unique rare line during assignment");
        }
        Check(mapper.TryRareGetLine(1, "末尾", ["単独", "末尾"], out var blank) && blank == "",
            "Short Korean rare message");
        Check(mapper.TryRareGetLine(1, "末尾", null, out var fallback) && fallback == "",
            "Short Korean rare message without context");
        Check(!new MasterDataTranslator(synthetic, []).TryRareGetLine(0, "単独", ["単独", "末尾"], out _),
            "Disabled mLayers");
        Console.WriteLine($"PASS {messages.Count} rare messages, {lines} slots, context, conflicts, mid-loop and blank lines");
    }
    UiPatch.Publish(dictionary);
    BioFlowTests.Check(master);
    SlotTests.CheckBindings(Plugin.Trans.Mapper);
    SlotTests.CheckReceipts(Plugin.Trans.Mapper);
    SlotTests.CheckTypedItems();
    {
        var notice = master["mGachaNotes"]["note"].First(p => p.Key.Contains("<br>\n") && p.Key.EndsWith("<br>"));
        foreach (var (jp, ko) in new[] {
            (notice.Key, notice.Value),
            (notice.Key.Replace("<br>\n", "\n"), notice.Value.Replace("<br>\n", "\n")),
            ("狙われたデスクランプ の閲覧が必要", "노려진 데스크 램프 열람 필요"),
            ("天ぷら 22個で解放", "덴푸라 22개로 해제"),
            ("★4美術品創作確率50%", "★4 미술품 창작 확률 50%"),
            ("美術品創作確率100%", "미술품 창작 확률 100%"),
            ("★5イマージュ創作確率100%", "★5 이마쥬 창작 확률 100%"),
            ("イマージュ創作確率50%", "이마쥬 창작 확률 50%"),
            ("★4創作確率100%", "★4 창작 확률 100%"),
            ("創作時間50%減", "창작 시간 50% 감소") })
        {
            cell.Set(jp);
            Equal(cell.Visible, ko);
            Equal(UiPatch.ReadBuffer(cell), jp);
            TranslationState.IsEnabled = false;
            UiPatch.RefreshActiveTexts();
            Equal(cell.Visible, jp);
            TranslationState.IsEnabled = true;
            UiPatch.RefreshActiveTexts();
            Equal(cell.Visible, ko);
            Equal(UiPatch.ReadBuffer(cell), jp);
        }
        foreach (string jp in new[] { "未登録 の閲覧が必要", "未登録 22個で解放", "銀貨 22個で解放",
            "天ぷら の閲覧が必要", "狙われたデスクランプ 1個で解放", "天ぷら 123456個で解放",
            "★45美術品創作確率50%", "創作時間-10%減", "★5創作確率99999%", "創作時間50%減\n" })
        {
            cell.Set(jp);
            Equal(cell.Visible, jp);
        }
        Console.WriteLine("PASS: native notices, scoped unlocks, six atelier formats and F2");
    }
    {
        var flavors = master["mLayers"]["ml_flavor_text[]"];
        var loading = master["slim_mLoadingTips"]["ml_desc[]"];
        int shared = 0;
        var profile = new Gc.UnitScene.UnitProfileLayerScrollCell { _flavorText = cell };
        var popup = new Gc.UnitDetailPopup.LayerDetailPopupTabContentDescription { _description = cell };
        var otherTab = new Gc.UnitDetailPopup.LayerDetailPopupTabContentDescription();
        foreach (var (jp, ko) in flavors)
        {
            if (!loading.TryGetValue(jp, out var otherKo) || ko == otherKo) continue;
            shared++;
            cell.Parent = new Gc.LoadingTipsPageParts { desc = cell };
            cell.Set(jp);
            Equal(cell.Visible, otherKo);
            cell.Parent = profile;
            cell.Set(jp);
            var flowed = ko.Replace("\r\n", "\n").Replace('\n', ' ');
            Equal(cell.Visible, flowed);
            Equal(UiPatch.ReadBuffer(cell), jp);
            if (shared == 1)
            {
                TranslationState.IsEnabled = false;
                UiPatch.RefreshActiveTexts();
                Equal(cell.Visible, jp);
                TranslationState.IsEnabled = true;
                UiPatch.RefreshActiveTexts();
                Equal(cell.Visible, flowed);
            }
            cell.Parent = popup;
            cell.SetText(jp);
            Equal(cell.Visible, ko);
            if (shared == 1)
            {
                TranslationState.IsEnabled = false;
                UiPatch.RefreshActiveTexts();
                Equal(cell.Visible, jp);
                TranslationState.IsEnabled = true;
                UiPatch.RefreshActiveTexts();
                Equal(cell.Visible, ko);
            }
            cell.Parent = otherTab;
            if (MasterBindings.TryTranslate(cell, jp, out _)) throw new Exception("Unrelated tab captured");
        }
        if (shared == 0) throw new Exception("Missing shared layer/tip cases");
        int biographies = 0, reduced = 0;
        foreach (var table in new[] { "mUnits", "mSubunits" })
        {
            cell.Parent = table == "mUnits" ? new Gc.UnitScene.UnitProfileInfoView { _flavor = cell } :
                new Gc.SubUnit.SubUnitDetailBasicProfileView { _flavorText = cell };
            foreach (var (jp, ko) in master[table]["ml_flavor_text[]"])
            {
                cell.SetText(jp);
                var visible = cell.Visible;
                if (visible.StartsWith("<size=88%>") && visible.EndsWith("</size>"))
                {
                    reduced++;
                    visible = visible["<size=88%>".Length..^"</size>".Length];
                }
                Equal(visible, ko.ReplaceLineEndings(" "));
                Equal(UiPatch.ReadBuffer(cell), jp);
                biographies++;
            }
        }
        if (reduced == 0 || reduced == biographies) throw new Exception("profile sizing");
        Console.WriteLine($"PASS {biographies} biographies, {reduced} long, native buffers unchanged");
        var root = new Gc.SubUnit.SubUnitDetailBasicProfileView { _rootsText = cell };
        foreach (var jp in new[] { "火", "叫び" })
        {
            cell.Parent = root;
            cell.Set(jp);
            Equal(cell.Visible, master["mSubunits"]["ml_roots[]"][jp]);
            cell.Parent = null;
            if (MasterBindings.TryTranslate(cell, jp, out _)) throw new Exception("Recycled roots captured");
        }
        cell.Parent = null;
        int variants = 0;
        foreach (var (jp, ko) in master["mSubunits"]["ml_name[]"])
        {
            if (!jp.Contains('(') || !ko.Contains('(')) continue;
            variants++;
            foreach (string newline in new[] { "\n", "\r\n" })
            {
                var wrapped = jp.Replace("(", newline + "(");
                cell.Set(wrapped);
                Equal(cell.Visible, ko.Replace("(", newline + "("));
                Equal(UiPatch.ReadBuffer(cell), wrapped);
                TranslationState.IsEnabled = false;
                UiPatch.RefreshActiveTexts();
                Equal(cell.Visible, wrapped);
                TranslationState.IsEnabled = true;
                UiPatch.RefreshActiveTexts();
                Equal(cell.Visible, ko.Replace("(", newline + "("));
            }
        }
        if (variants == 0) throw new Exception("Missing two-line variant names");
        cell.Set("(はじけてサマー！)");
        Equal(cell.Visible, "(はじけてサマー！)");
        Console.WriteLine($"PASS: {variants} two-line subunit names, LF/CRLF and F2");
        var rank = new Gc.DungeonBattleRankConditionScrollCell { _data = new() };
        cell.Parent = rank;
        foreach (var jp in new[] { "味方が3人戦闘不能時敗北", "インスピレーションのダメージ減少" })
        {
            rank._data.EffectName = jp;
            rank._normalList = new() { _effectNameText = cell };
            cell.Set(jp);
            Equal(cell.Visible, master["mPassiveSkills"]["ml_name[]"][jp]);
            rank._normalList = null;
            rank._grayOutList = new() { _effectNameText = cell };
            cell.Set(jp);
            Equal(cell.Visible, master["mPassiveSkills"]["ml_name[]"][jp]);
            rank._data.EffectName = "";
            if (MasterBindings.TryTranslate(cell, jp, out _)) throw new Exception("Stale dungeon cell captured");
            rank._grayOutList = null;
        }
        cell.Parent = null;
        Console.WriteLine($"PASS: {shared} profile conflicts, F2, roots and dungeon passive bindings");
    }

    {
        var temp = new Gc.Battle.UI.Detail.TemporaryScrollCell { _mainText = cell };
        cell.Parent = temp;
        foreach (var (jp, ko) in master["mSkillEffectVisualConfigs"]["ml_name[]"])
        {
            foreach (string suffix in new[] { " +25.0%", " -15.0%", "<color=#9EE6FAFF>+30.0%</color>" })
            {
                temp._mainText = cell;
                temp._fullText = null;
                cell.SetText(jp + suffix);
                Equal(cell.Visible, ko + suffix);
                Equal(UiPatch.ReadBuffer(cell), jp + suffix);
                temp._mainText = null;
                temp._fullText = cell;
                cell.Set("<sprite=1> " + jp + suffix);
                Equal(cell.Visible, "<sprite=1> " + ko + suffix);
            }
        }
        cell.Set("攻撃アップ +25.0%");
        TranslationState.IsEnabled = false;
        UiPatch.RefreshActiveTexts();
        Equal(cell.Visible, "攻撃アップ +25.0%");
        TranslationState.IsEnabled = true;
        UiPatch.RefreshActiveTexts();
        Equal(cell.Visible, "공격 상승 +25.0%");
        foreach (string bad in new[] { "攻撃アップ +25.0% extra", "攻撃アップ +15.0%</color>",
            "攻撃アップ +1 +2", "攻撃アップ +1.2.3%", "攻撃アップ +1\nextra" })
            if (MasterBindings.TryTranslate(cell, bad, out _)) throw new Exception("Partial value matched");
        temp._fullText = null;
        cell.Set("攻撃アップ +25.0%");
        Equal(cell.Visible, "攻撃アップ +25.0%");
        cell.Parent = new Gc.Battle.UI.Detail.PassiveScrollCell { _nameText = cell };
        cell.Set("攻撃アップ");
        Equal(cell.Visible, "공격 증가");
        cell.Parent = new Gc.RaceTypeView { _type = cell };
        foreach (var (jp, ko) in master["mTribes"]["ml_name[]"])
        {
            cell.Set(jp);
            Equal(cell.Visible, ko);
        }
        cell.Set("ならず者");
        Equal(cell.Visible, "불한당");
        cell.Parent = new Gc.Battle.UI.Detail.SharedEnemyInfoView { _name = cell };
        cell.Set("ならず者");
        Equal(cell.Visible, "무뢰한");
        cell.Parent = new Gc.Battle.UI.Detail.SharedEnemyInfoView();
        cell.Set("ならず者");
        Equal(cell.Visible, "ならず者");
        cell.Parent = null;
        cell.Set("ならず者");
        Equal(cell.Visible, "ならず者");
        cell.Set("テンポラリ");
        Equal(cell.Visible, "일시 효과");

        foreach (var (a,b) in new[] { ("万能人の","スイカ割り"), ("浮世絵","一刀"), ("咲きこぼれる","善行"),
                   ("溶け合う","護盾"), ("虚構の先にある","ホロスコープ") })
        {
            var skills = master["mActiveSkills"];
            var ko = skills["ml_name1[]"][a] + " " + skills["ml_name2[]"][b];
            var jp = a+b;
            cell.Set(jp);
            Equal(cell.Visible, ko);
            TranslationState.IsEnabled = false;
            UiPatch.RefreshActiveTexts();
            Equal(cell.Visible, jp);
            Plugin.Trans.Mapper.RememberUltimateTitle(a,b);
            TranslationState.IsEnabled = true;
            UiPatch.RefreshActiveTexts();
            Equal(cell.Visible, ko);
            cell.Set("<color=#123456>" + jp + "</color>");
            Equal(cell.Visible, "<color=#123456>" + ko + "</color>");
            cell.Set("未登録 " + jp);
            Equal(cell.Visible, "未登録 " + jp);
        }
        DisplayForms.Remember("同じ出力", "첫 번째");
        cell.Set("同じ出力");
        Equal(cell.Visible,"첫 번째");
        DisplayForms.Remember("同じ出力","두 번째");
        UiPatch.RefreshActiveTexts();
        Equal(cell.Visible,"同じ出力");
        DisplayForms.Clear();
        Console.WriteLine("PASS: battle values, rebinds, tribe, ultimate title pairs, F2 and conflicting forms");
    }
    {
        foreach (string jp in new[]{"クピド", "叫び", "草上の昼食"})
        {
            cell.Parent = new Gc.Museum.MuseumCatalogPageRow { _artPieceName = cell };
            cell.Set(jp);
            Equal(cell.Visible, master["mArtPieces"]["ml_name[]"][jp]);
            cell.Parent = new Gc.Shop.ShopProductInfoView { _productNameText = cell };
            cell.Set(jp);
            Equal(cell.Visible, master["slim_mShopProducts"]["ml_name[]"][jp]);
        }
        cell.Parent = new Gc.Shop.ShopCategoryFrame { _cellText = cell };
        cell.Set("調度品");
        Equal(cell.Visible, "비품");
        cell.Parent = null;
        TextConfigPatch.Initialize();
        {
            // Ordinary UI translation can mask a missing binding.
            var first = new TMPro.TMP_Text();
            var second = new TMPro.TMP_Text();
            const string a = "あと3回", b = "あと5日";
            void LookupBoth()
            {
                TextConfigPatch.Observe("あと{0}回", "A");
                TextConfigPatch.Observe("あと{0}日", "B");
            }
            void Binding(TMPro.TMP_Text owner, string source, string expected)
            {
                bool bound = TextConfigPatch.TryGet(owner, source, out var result);
                if (bound != (expected != null) || result != expected)
                    throw new Exception("Unexpected TextConfig binding: " + source);
            }

            LookupBoth();
            first.Set(a);
            second.Set(b);
            Binding(first, a, "남은 횟수 3회");
            Binding(second, b, "5일 남음");

            LookupBoth();
            second.Set(b);
            first.Set(a);
            Binding(first, a, "남은 횟수 3회");
            Binding(second, b, "5일 남음");

            // A field-specific literal can override the ordinary UI translation.
            first.Set("調度品");
            Equal(first.Visible, "비품");
            TextConfigPatch.Observe("調度品", "Filter_Present_ProfileDecoration");
            first.Set("調度品");
            Binding(first, "調度品", "가구");
            Equal(first.Visible, "가구");

            first.Parent = new Gc.Shop.ShopCategoryFrame { _cellText = first };
            TextConfigPatch.Observe("調度品", "Filter_Present_ProfileDecoration");
            first.Set("調度品");
            Binding(first, "調度品", "가구");
            Equal(first.Visible, "비품");
            first.Parent = null;

            var prevNow = TextConfigPatch.Now;
            long fakeNow = 10_000;
            TextConfigPatch.Now = () => fakeNow;
            try
            {
                TextConfigPatch.Observe("あと{0}回", "A");
                first.Set("1,000");
                Binding(first, a, null);
                // 240 FPS resilience: 12 frames within 50 ms must still match.
                Time.frameCount += 12;
                fakeNow += 50;
                first.SetText(a);
                Binding(first, a, "남은 횟수 3회");
                // Wall-clock expiry beyond MaxAgeMs (150 ms) must drop the entry.
                fakeNow += 200;
                first.Set(a);
                Binding(first, a, null);
            }
            finally
            {
                TextConfigPatch.Now = prevNow;
            }

            Binding(second, b, "5일 남음");
            second.SetText("閉じる");
            Binding(second, b, null);
            Equal(second.Visible, "닫기");
            Console.WriteLine("PASS: TextConfig both orders, intervening counter, delayed assignment, master priority, expiry and reuse");
        }
        var settings = new Gc.TestFilterSettings { NameAndValues = new Gc.TestFilterOption[] { new() { Name = "調度品" } } };
        foreach (var group in new Component[] { new Gc.ToggleFilterGroup { _setting = settings }, new Gc.CheckBoxFilterGroup { _setting = settings } })
        {
            cell.Parent = new UnityEngine.UI.InertToggle { Parent = group };
            cell.Set("調度品");
            Equal(cell.Visible, "가구");
            TranslationState.IsEnabled = false;
            UiPatch.RefreshActiveTexts();
            Equal(cell.Visible, "調度品");
            TranslationState.IsEnabled = true;
            UiPatch.RefreshActiveTexts();
            Equal(cell.Visible, "가구");
            settings.NameAndValues[0].Name = "別";
            cell.Set("調度品");
            Equal(cell.Visible, "비품");
            settings.NameAndValues[0].Name = "調度品";
            cell.Parent = group;
            cell.Set("調度品");
            Equal(cell.Visible, "비품");
        }
        cell.Parent = null;
        long nowMs = 1000;
        TextConfigPatch.Now = () => nowMs;
        TextConfigPatch.Observe("調度品", "Filter_Present_ProfileDecoration");
        cell.Set("調度品");
        Equal(cell.Visible, "가구");
        nowMs += 100; // 24 frames at 240 FPS — still within 150ms time window
        cell.Set("調度品");
        Equal(cell.Visible, "가구");
        nowMs += TextConfigMatcher.MaxAgeMs + 1;
        cell.Set("調度品");
        Equal(cell.Visible, "비품");
        TextConfigPatch.Now = static () => Environment.TickCount64;
        TextConfigPatch.Clear();
        Console.WriteLine("PASS: separate artwork, shop category, static TextConfig and recycled source");
    }
    foreach (string nl in new[] { "\n", "\r\n" })
    {
        string color(string name) => "<color=#F64873FF>" + name + "</color>";
        foreach (var (jp, ko) in new (string,string)[] {
            ("購入回数", "구매 횟수"),
            ("銀貨を" + nl + "カーマイン原石に交換しますか？", "은화를" + nl + "카민 원석으로 교환하시겠습니까?"),
            (color("銀貨")+"を"+nl+color("セルリアン原石")+"に交換しますか？",
             color("은화")+"를"+nl+color("세룰리안 원석")+"으로 교환하시겠습니까?"),
            ("藝晶石で"+nl+"探求のクロノメーターを購入しますか？", "예정석으로"+nl+"탐구의 크로노미터를 구매하시겠습니까?"),
            ("ギアの結晶・虹を"+nl+"聖なる日の素敵な巡り合わせに交換しますか？",
             "기어의 결정·무지개를"+nl+"성스러운 날의 멋진 인연으로 교환하시겠습니까?"),
            ("銀貨と交換します。"+nl+"よろしいですか？", "은화와 교환합니다."+nl+"진행하시겠습니까?"),
            ("キングスクロスの振袖 ×1と交換しました", "킹스크로스의 후리소데 ×1 교환 완료"),
            ("イマージュの書Ⅴ ×10と交換しました", "이마쥬의 서Ⅴ ×10 교환 완료"),
            ("은화 ×1,200と交換しました", "은화 ×1,200 교환 완료"),
            ("交換に必要な「リサーチコイン」が足りません", "교환에 필요한 「리서치 코인」이 부족합니다."),
            ("＜毎日＞AP回復薬（大）×1", "＜매일＞ AP 회복약（대） ×1"),
            ("＜毎日＞藝晶石×200", "＜매일＞ 예정석 ×200"),
            ("アイテムと交換しました","아이템으로 교환했습니다"),
            ("在庫不足により購入できませんでした。","재고가 부족하여 구매할 수 없습니다."),
            ("交換に必要な「未登録XYZ」が足りません", "交換に必要な「未登録XYZ」が足りません"),
            ("未登録XYZで"+nl+"銀貨を購入しますか？","未登録XYZで"+nl+"銀貨を購入しますか？"),
            ("銀貨を"+nl+"未登録XYZに交換しますか？","銀貨を"+nl+"未登録XYZに交換しますか？")
        }.Concat(MaterialExchangeCases.ForNewline(nl)))
        {
            cell.Set(jp);
            Equal(cell.Visible, ko);
            TranslationState.IsEnabled = false;
            UiPatch.RefreshActiveTexts();
            Equal(cell.Visible, jp);
            Equal(UiPatch.ReadBuffer(cell), jp);
            TranslationState.IsEnabled = true;
            UiPatch.RefreshActiveTexts();
            Equal(cell.Visible, ko);
        }
    }
    foreach (var id in new[] { "叫び", "草上の昼食", "クピド" })
    {
        cell.Parent = new Gc.Shop.ShopProductInfoView { _productNameText = cell };
        cell.Set(id);
        Equal(cell.Visible, master["slim_mShopProducts"]["ml_name[]"][id]);
        cell.Parent = new Gc.Shop.ShopProductInfoView();
        cell.Set(id);
        Equal(cell.Visible, id);
    }
    cell.Parent = null;
    Console.WriteLine("PASS shop names, transactions, unknown slots, pooled fields and language switches");
    foreach (var stat in new[]{"体力","攻撃","精神","防御","器用","敏捷","幸運"})
    {
        string jp = stat + "アップ";
        string effect = master["mSkillEffectVisualConfigs"]["ml_name[]"][jp];
        string passive = master["mPassiveSkills"]["ml_name[]"][jp];
        cell.Parent = new Gc.Battle.Object.BattleSkillEffectText();
        cell.Set(jp);
        Equal(cell.Visible, effect);
        cell.Set("<sprite=1> " + jp);
        Equal(cell.Visible, "<sprite=1> " + effect);
        TranslationState.IsEnabled=false;
        UiPatch.RefreshActiveTexts();
        Equal(cell.Visible,"<sprite=1> " + jp);
        TranslationState.IsEnabled=true;
        cell.Parent = new Gc.LayerPassiveSkillCellView { _skillNameText = cell };
        cell.Set(jp);
        Equal(cell.Visible, passive);
        cell.Parent = null;
        cell.Set(jp);
        Equal(cell.Visible, jp);
    }
    string style(string value) => "\u200b<material=GameFont_OutLineGachaSkillStrong><gradient=Gradient-Strong-Vertical><size=120%>" + value + "</size></gradient></material>";
    // Screw Storm (20512001, level 20). The log ends inside the first percentage;
    // exercise both formatter layouts using the rest of the master description.
    string screw = $"範囲内の敵に威力{style("400.6%")}の物理ダメージ（物理エレメント）/熱情消費{style("25")}/位置移動（直線）" +
        $"/自身に移動{style("1")}増加＜{style("6ターン")}＞・必殺{style("25")}増加＜{style("3ターン")}＞（解除不可・重複可）" +
        $"/{style("100%")}の確率で再行動（上限{style("1回")}）/敵撃破時に入魂ゲージ{style("100%")}以上ならば入魂発動";
    string storm = $"범위 내 적에게 위력{style("400.6%")}의 물리 피해（물리엘리먼트）/열정 소비{style("25")}/위치 이동（직선）" +
        $"/자신에게 이동{style("1")} 증가＜{style("6턴")}＞・필살{style("25")} 증가＜{style("3턴")}＞（해제 불가・중첩 가능）" +
        $"/{style("100%")}의 확률로 재행동（상한 {style("1회")}）/적 격파 시 입혼 게이지가 {style("100%")} 이상이면 입혼 발동";
    string skillLines(string s) => s.Replace("/", "\n").Replace("<\n", "</").Replace("</material>", "</material>\u200b");
    foreach (string unknown in new[] { screw[..120], screw + "追記", screw.Replace("6ターン", "6秒"),
             screw.Replace("GachaSkillStrong", "Unknown"), screw.Replace("400.6%", "威力"), screw.Replace("</material>", "") })
    {
        cell.Set(unknown);
        Equal(cell.Visible, unknown);
    }
    string power = style("192.8%"), debuff = style("40%");
    foreach (var (source, expected) in new (string,string)[]{
        (screw, storm), (skillLines(screw), skillLines(storm)),
        (screw.Replace(style("6ターン"), style("6")+"ターン"), storm.Replace(style("6턴"), style("6")+"턴")),
        ("藝晶石 ×500","예정석 ×500"),
        ("藝晶石 x 1","예정석 x 1"),
        ("銀貨 x 1,000","은화 x 1,000"),
        ("銀貨 × 1,000","은화 × 1,000"),
        ("Box x 1","Box x 1"),
        ("EX x 1,000","EX x 1,000"),
        ("未登録 x 1","未登録 x 1"),
        ("★5×1体確定10連ガチャチケット ×1","★5×1명 확정 10연속 가챠 티켓 ×1"),
        ("ガチャ[アテネス藝術祭ガチャ ～ルノワール～]報酬","가챠 [아테네스 예술제 가챠 ～르누아르～] 보상"),
        ("[虚飾を乗り越える純真な想いログインボーナス]報酬","[허식을 뛰어넘는 순수한 마음 로그인 보너스] 보상"),
        ("[スキッピオ祭ログインボーナス]報酬","[스키피오 축제 로그인 보너스] 보상"),
        ("フェルメールの命鏡・大 ×1","페르메르의 명경・대 ×1"),
        ("フェルメール生誕祭プレゼント","페르메르 탄생제 선물"),
        ("[奇跡の出会いは聖なる日にログインボーナス]報酬","[기적의 만남은 성스러운 날에 로그인 보너스] 보상"),
        ("2026年12月20日 12:59:59　まで","2026년 12월 20일 12:59:59까지"),
        ("<cspace=-0.3em>ミッション</cspace>","미션"),
        ("未登録 ×500","未登録 ×500"),
        ($"範囲内の敵に威力{power}の特殊ダメージ（炎エレメント）/命中対象に精神{debuff}減少＜3ターン＞",
         $"범위 내 적에게 위력 {power}의 특수 피해（불엘리먼트）/명중 대상에게 정신{debuff} 감소＜3턴＞")
    }) {
        cell.Set(source);
        Equal(cell.Visible,expected);
        TranslationState.IsEnabled=false;
        UiPatch.RefreshActiveTexts();
        Equal(cell.Visible,source);
        TranslationState.IsEnabled=true;
        UiPatch.RefreshActiveTexts();
        Equal(cell.Visible,expected);
    }
    UiPatch.Clear();
    Plugin.Trans.Mapper = null;
    Console.WriteLine("PASS: compound rewards, calendar, Korean spacing, styled skill and pooled F2 round trips");
}
var fields = master["mTextConfig"]["ml_value[]"];
SlotTests.CheckGachaBonus(new MasterDataTranslator(master, ["mTextConfig","mItems","mSubunits","mArtPieces"]));
var scope = new MasterDataTranslator(master, ["mTextConfig"]);
TextConfigPatch.Initialize();
var text = new TMPro.TMP_Text();
TranslationState.IsEnabled = true;
TextConfigPatch.Observe("あと{0}回", "Fixture");
text.Set("あと3回");
Equal(text.Visible, "あと3回");
Plugin.Trans.Mapper = scope;
UiPatch.Publish(new());
UiPatch.RefreshActiveTexts();
Equal(text.Visible, "남은 횟수 3회");
foreach (string point in new[] { "Ap", "Bp" })
{
    var kind = point.ToUpperInvariant();
    var template = "「{0}」{1:#,0}個につき、" + kind + "を{2:#,0}回復できます。";
    var item = kind + "回復薬（小）";
    var jp = string.Format(template, item, 1, 30);
    var raw = string.Format(fields[template], item, 1, 30);
    var ko = string.Format(fields[template], kind + " 회복약（소）", 1, 30);
    Plugin.Trans.Mapper = scope;
    TextConfigPatch.Observe(template, "Recovery_" + point + "_ItemCount_MessageFormat");
    text.Set(jp);
    Equal(text.Visible, raw);
    Plugin.Trans.Mapper = new MasterDataTranslator(master, ["mTextConfig","mItems"]);
    UiPatch.Publish(new());
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, ko);
    Equal(UiPatch.ReadBuffer(text), jp);
    TranslationState.IsEnabled = false;
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, jp);
    TranslationState.IsEnabled = true;
    TextConfigPatch.Observe(template, "Unknown");
    text.Set(jp);
    Equal(text.Visible, raw);
}
Plugin.Trans.Mapper = scope;
// An inlined popup can assign every label without calling Setup or OnCreated.
var detail = new Gc.NovelKeyWordDetailParts();
detail.titleText = new() { Parent=detail };
detail.titleRubyText = new() { Parent=new Component { Parent=detail } };
var sibling = new TMPro.TMP_Text { Parent=detail };
UiPatch.Publish(new() { ["アテネス"]=master["mNovelKeyWords"]["ml_keyword[]"]["アテネス"] });
detail.titleText.SetText("アテネス");
detail.titleRubyText.SetText("あてねす");
sibling.Set("あてねす");
foreach (bool enabled in new[] {true,false,true,false,true})
{
    TranslationState.IsEnabled = enabled;
    UiPatch.RefreshActiveTexts();
    Equal(detail.titleText.Visible, enabled ? "아테네스" : "アテネス");
    Equal(detail.titleRubyText.Visible ?? "", enabled ? "" : "あてねす");
    Equal(UiPatch.ReadBuffer(detail.titleRubyText), "あてねす");
    Equal(sibling.Visible, "あてねす");
}
detail.titleText.Set("未訳");
detail.titleRubyText.Set("みやく");
Equal(detail.titleRubyText.Visible,"みやく");
UiPatch.Publish(new());
Console.WriteLine("PASS glossary title, reading, F2, shared source, recycled untranslated detail");
var examples=new (string template,object[] args)[]{
 ("あと{0}回",[3]),("あと{0}/{1}回",[1,3]),("本日あと{0}回",[2]),("1日{0}回限定",[1]),
 ("出撃済み {0}人",[2]),("装具を選択してください（装備数：{0}/{1}）",[1,3]),
 ("{0}日{1}",[2,""]),("{1}{0}時間",[3,""]),("{0}{1}時間{2}分",["",2,35]),
 ("{0:yyyy/MM/dd HH:mm} まで",[new DateTime(2026,12,20,12,59,0)]),
 ("開催期間：{0}年{1}月{2}日 {3:00}:{4:00}まで",[2026,12,20,12,59]),
 ("「{0}」{1:#,0}個につき、APを{2:#,0}回復できます。",["A",1,50]),
 ("★{0}以上メンバー{1}人確定",[4,1]),("★{0}以上装備{1}枠確定",[4,1]),
 ("<color=#{0}>本日最終日</color>",["FB293D"])
};
foreach (var (template, values) in examples)
{
    var culture = System.Globalization.CultureInfo.InvariantCulture;
    TextConfigPatch.Observe(template, "Fixture");
    var jp = string.Format(culture, template, values);
    var ko = string.Format(culture, fields[template], values);
    TranslationState.IsEnabled = false;
    text.Set(jp);
    Equal(text.Visible, jp);
    TranslationState.IsEnabled = true;
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, ko);
    Equal(UiPatch.ReadBuffer(text), jp);
    TranslationState.IsEnabled = false;
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, jp);
}
TranslationState.IsEnabled = true;
foreach (var (template, jp, ko) in new[] {
    ("{1}{0}時間","あと7時間","7시간 남음"),
    ("{1}{0:0;0;1}分","あと25分","25분 남음"),
    ("{0}{1:0;0;1}秒","あと9秒","9초 남음"),
    ("{0}{1}時間{2}分","あと3時間10分","3시간 10분 남음"),
    ("{0}{1}分{2}秒","残り3分45秒","3분 45초 남음") })
{
    TextConfigPatch.Observe(template, "Utility_FormatText_Hour2");
    text.SetText(jp);
    Equal(text.Visible, ko);
    Equal(UiPatch.ReadBuffer(text), jp);
    TranslationState.IsEnabled = false;
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, jp);
    TranslationState.IsEnabled = true;
    UiPatch.RefreshActiveTexts();
    Equal(text.Visible, ko);
}
const string key = "あと{0}回";
TextConfigPatch.Observe(key, "Fixture");
text.SetText("あと4回");
Equal(text.Visible, "남은 횟수 4회");
var repeated = new TMPro.TMP_Text();
repeated.Set("あと4回");
Equal(repeated.Visible, "남은 횟수 4회");
text.Set("再使用");
if (TextConfigPatch.TryGet(text, "あと4回", out _)) throw new Exception("Stale recycled binding");
text.Set("あと4回");
Equal(text.Visible, "남은 횟수 4회");
TextConfigPatch.Observe(key, "Fixture");
Time.frameCount++;
text.Set("あと4回");
Equal(text.Visible, "남은 횟수 4회");
TextConfigPatch.Observe(key, "Fixture");
var protectedText = new TMPro.TMP_Text { Parent = new EventMessageWindow() };
protectedText.Set("あと4回");
Equal(protectedText.Visible, "あと4回");
TextConfigPatch.Observe(key, "Fixture");
string line = "あと7回";
UiPatch.SetLegacyTextPrefix(legacy, ref line);
legacy.text = line;
Equal(line,"남은 횟수 7회");
TranslationState.IsEnabled = false;
UiPatch.RefreshActiveTexts();
Equal(legacy.text,"あと7回");
TranslationState.IsEnabled = true;
Plugin.Trans.Mapper = new MasterDataTranslator(master, []);
UiPatch.Publish(new());
UiPatch.RefreshActiveTexts();
Equal(legacy.text,"あと7回");
Plugin.Trans.Mapper = scope;
UiPatch.Publish(new());
UiPatch.RefreshActiveTexts();
Equal(legacy.text,"남은 횟수 7회");
if (TextConfigForm.Bind("残{0}/{1}個","残1/2/3個") != null ||
    TextConfigForm.Bind("残{0}と{0}個","残1と2個") != null ||
    TextConfigForm.Bind("残{0}{1}個","残123個")!.TryRender("{1}개 {0}",out _))
    throw new Exception("Ambiguous or inconsistent argument assignment");
foreach (string bad in new[]{"{", "}", "{0", "{:X}", "{0:}", "{0,}", "{0,-}", "{0:X\n}", "{{0}}", "{0}}", "{0:{1}}", new string('{', 1019)})
    if (TextConfigForm.Bind("残" + bad, "残7") != null) throw new Exception("Invalid format accepted");
var padded = TextConfigForm.Bind("残{0,-4:N0}個", "残7   個");
if (padded == null || !padded.TryRender("남은 수량 {0,-4:N0}개", out var countText) ||
    countText != "남은 수량 7   개" || padded.TryRender("{0,-4:N0}개}",out _))
    throw new Exception("Native padding lost or malformed target accepted");
if (TextConfigForm.Bind("残{0}/{0}/{1}個", "残1/1/2個")!.TryRender("{0}/{1}/{1}개", out _))
    throw new Exception("Duplicate token count changed");
var swapped = TextConfigForm.Bind("残{0}と{1}個","残3と4個")!;
if (!swapped.TryRender("{1}개 {0}",out var pair) || pair!="4개 3") throw new Exception("Argument order");
int tested = 0, passed = 0;
foreach (var (jp,ko) in fields.Where(kv=>System.Text.RegularExpressions.Regex.IsMatch(kv.Key,@"\{\d")))
{
    object[] values = Enumerable.Range(1,12).Cast<object>().ToArray();
    string source = string.Format(System.Globalization.CultureInfo.InvariantCulture,jp,values);
    string expected = string.Format(System.Globalization.CultureInfo.InvariantCulture,ko,values);
    TextConfigPatch.Observe(jp, "Fixture");
    text.Set(source);
    Equal(UiPatch.ReadBuffer(text),source);
    tested++;
    if (text.Visible == expected) passed++;
    else Console.WriteLine("Unbound template: " + jp);
}
if (passed != tested || tested == 0) throw new Exception($"TextConfig coverage {passed}/{tested}");
Console.WriteLine($"PASS {examples.Length} dynamic labels, F2, late publication, scope, pooling and legacy. Synthetic projections {passed}/{tested}.");
TextConfigPatch.Clear();
UiPatch.Clear();
TextConfigTests.Run();
TextConfigTests.RunSlotCoverage(master, dictionary);
DiagnosticTests.Run();

}
namespace Gc.Shop { public class ShopProductInfoView:Component { public TMPro.TMP_Text _productNameText, _productDescriptionText; } }
namespace Gc.Battle.Object { public class BattleSkillEffectText:Component { } }
namespace Gc.Master { public static class TextConfigCache { public static string GetValue(string key) => key; } }
namespace UnityEngine { public static class Time { public static int frameCount; } }

namespace GCCanvas
{
    public static class MyPluginInfo { public static string Build = "rc"; public const string PLUGIN_VERSION = "test"; }
    public static class Plugin { public static TranslationManager Trans = new(), Log = new(); }
}
namespace GCCanvas.Services
{
    public class TranslationManager
    {
        public Dictionary<string,string> Names = new();
        public readonly List<string> Messages = new();
        public void LogInfo(string msg) => Messages.Add(msg);
        public bool IsConflict(string source) => Mapper?.IsConflict(source) == true;
        public void LogWarning(string msg) => throw new Exception(msg);
        public bool TryForwardLookupMaster(string s,out string text) { text=null;return Mapper != null && Mapper.TryForwardLookup(s,out text); }
        public bool TryName(string s,out string text) { text=null;return Mapper != null && Mapper.TryName(s,out text); }
        public MasterDataTranslator Mapper;
        public bool TryRareGetLine(int index, string source, string[] lines, out string target)
        {
            target = null;
            return Mapper?.TryRareGetLine(index, source, lines, out target) == true;
        }
        public bool TryField(string t,string f,string s,out string text) {
            if (Mapper != null && s!="同文") return Mapper.TryField(t,f,s,out text);
            text=t=="slim_mLoadingTips" && s=="同文" ? f : null;return text!=null; }
    }
}
namespace GCCanvas.Services { public static class TranslationState { public static bool IsEnabled=true; } }
namespace Gc.UnitGetEffect
{
    public class FirstGetUnitEffect : Component { public TMPro.TMP_Text[] messageTexts; }
    public class GetUnitAppearanceMessage : Component { public TMPro.TMP_Text unitAppearanceMessage; }
    public class UnitGetEffectCardData { public bool IsLayer; }
    public class GetUnitInformation : Component
    {
        public UnitGetEffectCardData _cardData;
        public TMPro.TMP_Text _mainNameText, _subNameText;
    }
}
namespace Gc
{
    public class NovelKeyWordDetailParts:Component { public TMPro.TMP_Text titleText, titleRubyText, detailText; }
    public class ElementTypeView:Component { public TMPro.TMP_Text _text; }
    public class RewardEquipmentParameterView:Component { public TMPro.TMP_Text _reduceType; }
    public class LoadingTipsPageParts:Component { public TMPro.TMP_Text title,desc; } public class LayerPassiveSkillCellView:Component { public TMPro.TMP_Text _skillNameText; }
    public class EventMessageParentFrame:Component { public TMPro.TMP_Text MessageName; }
}
namespace Gc.EventRaid { public class EventRaidLiveMessageLog:Component { public class Message { public TMPro.TMP_Text Line1Text; } public Message _leaderSection, _supportSection; } }
namespace TMPro
{
    public class TMP_Text : Component
    {
        public RectTransform rectTransform;
        public float fontSize, lineSpacing, characterSpacing;
        public enum TextInputSources { TextString, TextInputBox }
        public TextInputSources m_inputSource;
        public bool havePropertiesChanged;
        public (int m_Index,uint[] m_Array) m_TextBackingArray;
        private string _nativeText;
        public string text { get => _nativeText ?? UiPatch.ReadBuffer(this); set => _nativeText = value; }
        public string Visible;
        public void PopulateTextBackingArray(string source)
        {
            var cps=source.EnumerateRunes().Select(cp=>(uint)cp.Value).ToArray();
            m_TextBackingArray=(cps.Length,cps);
        }
        public void SetText(string value) { TextConfigPatch.SetText(this,value); _nativeText = value; PopulateTextBackingArray(value); ParseInputText(); }
        public void Set(string value) { TextConfigPatch.Assign(this,value); _nativeText = value; PopulateTextBackingArray(value); ParseInputText(); }
        public void SetDeferred(string value) { TextConfigPatch.Assign(this,value); _nativeText = value; }
        public void SetNoOp(string value) { TextConfigPatch.Assign(this,value); if (string.Equals(_nativeText, value, StringComparison.Ordinal)) return; _nativeText = value; PopulateTextBackingArray(value); }
        public void GetPreferredValues(string s) { }
        public void ParseInputText()
        {
            if (_nativeText != null) PopulateTextBackingArray(_nativeText);
            PopulateTextProcessingArray();
        }
        public void PopulateTextProcessingArray()
        {
            UiPatch.PopulatePrefix(this,out var source);
            Visible=UiPatch.ReadBuffer(this);
            UiPatch.PopulateFinalizer(this,source,null);
        }
        public void SetVerticesDirty() { }
        public void SetLayoutDirty() { }
    }
}
namespace HarmonyLib
{
    public enum MethodType { Setter }
    public class HarmonyPatch:Attribute { public HarmonyPatch(params object[] data) { } }
    public class HarmonyPostfix:Attribute { }
    public class HarmonyPrefix:Attribute { }
    public class HarmonyFinalizer:Attribute { }
}
namespace UnityEngine.UI
{
    public class Text:Component
    {
        private string _text;
        public Action<string> OnSet;
        public string text { get => _text; set { _text = value; OnSet?.Invoke(value); } }
    }
}

namespace UnityEngine
{
    // CPU scene-tree adapter. The production policy above is compiled unchanged;
    // Native smoke checks the game's actual component ancestry separately.
    public class Transform { public string name = ""; public Transform parent; }
    public struct Color { public float r, g, b, a; }
    public class RectTransform { public (float width, float height) rect; public (float x, float y) anchoredPosition; }
    public class Component
    {
        public int GetInstanceID()=>GetHashCode();
        public Type GetIl2CppType()=>GetType();
        public Transform transform = new();
        public Component Parent;
        public T GetComponentInParent<T>(bool includeInactive) where T:Component
        { for(Component current=this;current!=null;current=current.Parent)if(current is T found)return found;return null; }
    }
}
namespace TMPro { public class TMP_InputField:Component{} }
namespace UnityEngine.UI { public class InputField:Component{} }
namespace DMM.OLG.Unity.Extensions.Novel
{
    public class EventText:Component{}
    public class EventMessageWindow:Component{}
    public class EventSelectObj:Component{}
}

namespace Gc.UnitScene { public class UnitProfileInfoView : UnityEngine.Component { public TMPro.TMP_Text _flavor, _cv; } public class UnitProfileLayerScrollCell : UnityEngine.Component { public TMPro.TMP_Text _flavorText; } }
namespace Gc.Profile { public class NaviCharaInfoView : Component { public TMPro.TMP_Text _cv; } }
namespace Gc.SubUnit { public class SubUnitDetailVoiceProfileView : Component { public TMPro.TMP_Text _cvNameText; } }
namespace Gc.UnitDetailPopup { public class LayerDetailPopupTabContentDescription : UnityEngine.Component { public TMPro.TMP_Text _description; } }
namespace Gc.SubUnit { public class SubUnitDetailBasicProfileView : UnityEngine.Component { public TMPro.TMP_Text _rootsText, _flavorText; } }
namespace Gc
{
    public class DungeonBattleRankConditionScrollCell : UnityEngine.Component
    {
        public class ListObject { public TMPro.TMP_Text _effectNameText; }
        public class Data { public string EffectName; }
        public Data _data;
        public ListObject _normalList, _grayOutList;
    }
}

namespace UnityEngine.UI { public class InertToggle : Component { } }
namespace Gc {
    public class TestFilterOption { public string Name; }
    public class TestFilterSettings { public string Title; public TestFilterOption[] NameAndValues; }
    public class ToggleFilterGroup:Component { public TestFilterSettings _setting; }
    public class CheckBoxFilterGroup:Component { public TestFilterSettings _setting; }
}
namespace Gc { public class RaceTypeView:Component { public TMPro.TMP_Text _type; } }
namespace Gc.Battle.UI.Detail {
    public class SharedEnemyInfoView:Component { public TMPro.TMP_Text _name; }
    public class TemporaryScrollCell:Component { public TMPro.TMP_Text _mainText, _fullText; }
    public class PassiveScrollCell:Component { public TMPro.TMP_Text _nameText; }
}

namespace Gc.Shop { public class ShopCategoryFrame:Component { public TMPro.TMP_Text _cellText; } }
namespace Gc.Museum
{
    public class MuseumCatalogPageRow:Component { public TMPro.TMP_Text _artPieceName; }
    public class MuseumCatalogIndexScrollCell:Component { public TMPro.TMP_Text _nameText; }
    public class MuseumArtPieceDetailPopup:Component { public TMPro.TMP_Text _artPieceName; }
    public class MuseumArtLevelUpArtPieceScrollCell:Component { public TMPro.TMP_Text _artPieceNameText; }
}
namespace Gc.Atelier { public class AtelierCraftResultArtPiecePopup:Component { public TMPro.TMP_Text rewardItemName; } }
