using Gc;
using Gc.Gacha;
using Gc.Quest;
using Gc.SubUnit;
using Gc.UnitScene;
using GCCanvas.Patches;
using GCCanvas.Services;
using TMPro;
using UnityEngine;

internal static class SlotTests
{
    private static void Equal(string actual, string expected)
    {
        if (actual != expected) throw new Exception($"Expected '{expected}', got '{actual}'");
    }

    internal static void CheckGachaBonus(MasterDataTranslator master)
    {
        TextConfigPatch.Initialize();
        TranslationState.IsEnabled = true;
        GCCanvas.Plugin.Trans.Mapper = master;
        var popup = new GachaConfirmationPopup { _execData = new() { GachaMaster = new() { BonusGroupId = 7 } } };
        var label = popup._omakeText = new TMP_Text { Parent = popup };
        void Check(int type, int id, string jp, string ko, string key = "Gacha_Omake_Format")
        {
            Gc.Master.GachaBonusMaster.Sample = new() { ItemType = type, ItemId = id, ItemCount = 12 };
            TextConfigPatch.Observe("おまけ：{0} ×{1}", key);
            label.Set($"おまけ：{jp} ×12");
            Equal(label.Visible, $"덤：{ko} ×12");
            Equal(label.text, $"おまけ：{jp} ×12");
        }
        Check(101, 11, "AP回復薬（小）", "AP 회복약（소）");
        Check(301, 10, "クピド", "쿠피도");
        Check(501, 10, "クピド", "큐피드");
        TranslationState.IsEnabled = false;
        UiPatch.RefreshActiveTexts();
        Equal(label.Visible, "おまけ：クピド ×12");
        TranslationState.IsEnabled = true;
        UiPatch.Publish(new());
        UiPatch.RefreshActiveTexts();
        Equal(label.Visible, "덤：큐피드 ×12");
        Check(301, 10, "クピド", "クピド", "Unrelated");
        Check(301, 11, "クピド", "クピド");
        Check(9999, 10, "クピド", "クピド");
        popup._omakeText = new TMP_Text();
        Check(501, 10, "クピド", "クピド");
        TextConfigPatch.Clear();
        UiPatch.Clear();
        GCCanvas.Plugin.Trans.Mapper = null;
        Console.WriteLine("PASS Gacha_Omake_Format typed names, owner, key, stale sample, F2 and publication");
    }

    internal static void CheckBindings(MasterDataTranslator master)
    {
        var label = new TMP_Text();
        var sibling = new TMP_Text();
        void Check(string jp, string table, string field, string target, params Component[] owners)
        {
            if (master.TryForwardLookup(jp, out _) || !master.TryField(table, field, jp, out var ko))
                throw new Exception($"Expected scoped lookup only for {table}.{field} / {jp}");
            Equal(ko, target);
            foreach (var owner in owners)
            {
                label.Parent = sibling.Parent = owner;
                label.Set(jp);
                Equal(label.Visible, target);
                Equal(UiPatch.ReadBuffer(label), jp);
                sibling.Set(jp);
                Equal(sibling.Visible, jp);
            }
        }

        var episode = new EpisodeContentCellView.CellObject { _titleText = label };
        Check("草上の昼食", "mNovels", "ml_title", "풀밭 위의 점심",
            new Gc.Novel.ContentScrollCell { _title = label },
            new NovelContentView { _title = label },
            new Gc.Profile.NaviCharaNovelScrollCell { _title = label },
            new NovelOpenConfirmPopup { _novelTitle = label },
            new GachaSlidePartsSkillOrAdultDetail { _storyName = label },
            new EpisodeContentCellView { _normalObject = episode },
            new EpisodeContentCellView { _r18Object = episode },
            new EpisodeContentCellView { _lockCloseObject = episode },
            new EpisodeContentCellView { _lockObject = episode });
        Check("草上の昼食", "mQuestStages", "ml_name", "풀밭 위의 점심",
            new StageSelectNovelView { _titles = [null, new TMP_Text(), label] },
            new StageSelectBattleView { _title = label },
            new QuestTitleView { _title = label },
            new DayOfWeekQuestSkipStageScrollCell { _title = label },
            new ChallengeQuestScrollCell { _title = label });
        Check("クピド", "mSubunits", "ml_name", "쿠피도",
            new SubUnitDetailStatusView { _nameText = label },
            new SubUnitEnhanceInheritanceScrollCell { _nameText = label },
            new SubUnitInfoFrame { _nameText = label },
            new EnhanceCheckSubUnitFrame { _nameText = label },
            new SelectedSubUnitParameterView { _name = label },
            new SubUnitPaletteView { _name = label },
            new UnitUltimateSubUnitConfigurationView { _subUnitName = label },
            new GachaFactorScrollCell { _top = new() { _subunitName = label } },
            new ShopTimeSaleChoiceProductView { _subUnitNameText = label });
        Check("体力アップ", "mPassiveSkills", "ml_name", "체력 증가",
            new EquipmentPassiveView { _skillNameText = label },
            new LayerEnhanceLayerPassiveSkillContentView { _skillNameText = label },
            new RewardPassiveSkillView { _name = label },
            new MemorySkillDetailFrame { _nameText = label },
            new SelectedEquipmentView { _passiveSkillName = label },
            new CustomPassiveIconView { _skillNameText = label },
            new CustomPassiveEffectListCell { _effectName = label });
        Check("叫び", "mActiveSkills", "ml_name2", "외침", new UnitUltimatePerformanceView { _name = label });
        Check("叫び", "slim_mShopProducts", "ml_name", "절규", new ShopTimeSalePopup { _productNameText = label });
        Console.WriteLine("PASS dedicated title and name slots, unbound siblings and global collisions");
    }

    internal static void CheckReceipts(MasterDataTranslator master)
    {
        foreach (var (type, jp, rarity, ko) in new[] {
            (201, "アルテ", 5, "아르테"), (202, "忘却のパレット", 4, "망각의 팔레트"),
            (301, "アデューテ", 3, "아듀테"), (301, "グラマンシュ", 4, "그라만슈"),
            (301, "クピド", 3, "쿠피도"), (401, "鳥籠のイヤリング", 3, "새장의 귀걸이"),
            (501, "草上の昼食", 0, "풀밭 위의 점심 식사"), (501, "クピド", 0, "큐피드"),
            (402, "熱情一筆 -朱炎-", 0, "열정의 한 획 -주홍 불꽃-"),
            (451, "訳あり令嬢の華麗なる凱旋", 0, "사연 있는 영애의 화려한 개선"),
            (11, "銀貨", 0, "은화"), (101, "AP回復薬（小）", 0, "AP 회복약（소）"),
            (141, "アルテの姿絵", 0, "아르테 초상화"), (999, "DMMポイント", 0, "DMM 포인트"),
            (701, "リリース記念マイレージ", 0, "출시 기념 마일리지") })
        {
            string suffix = rarity == 0 ? "" : $"(★{rarity})";
            if (!UiTextLookup.TryReceipt(jp + suffix, type, jp, rarity, master.TryField, out var value))
                throw new Exception($"Missing receipt {type} / {jp}");
            Equal(value, ko + suffix);
        }
        foreach (var (source, type, name, rarity) in new[] {
            ("アデューテ(★3)", 301, "アデューテ", 4), ("アデューテ(★3)", 301, "グラマンシュ", 3),
            ("アデューテ(★3)", 201, "アデューテ", 3), ("アデューテ(★03)", 301, "アデューテ", 3),
            ("アデューテ", 301, "アデューテ", 3), ("아듀테(★3)", 301, "아듀테", 3),
            ("草上の昼食(★3)", 501, "草上の昼食", 3), ("クピド", 501, "草上の昼食", 0),
            ("銀貨", 9999, "銀貨", 0), ("未登録", 501, "未登録", 0),
            ("体力", 999, "体力", 0), ("アデューテ(★3)\n", 301, "アデューテ", 3) })
            if (UiTextLookup.TryReceipt(source, type, name, rarity, master.TryField, out _))
                throw new Exception($"Unexpected receipt {type} / {source}");

        var row = new PluralReceiptRow();
        var label = row.itemText = new TMP_Text { Parent = row };
        var data = new ElementData { ItemType = 301, ItemName = "アデューテ", Rarity = 3 };
        TranslationState.IsEnabled = false;
        row.Setup(data);
        label.Set("アデューテ(★3)");
        Equal(label.Visible, "アデューテ(★3)");
        TranslationState.IsEnabled = true;
        UiPatch.RefreshActiveTexts();
        Equal(label.Visible, "아듀테(★3)");
        Equal(label.text, "アデューテ(★3)");
        if (DisplayForms.TryGet(label.text, out _)) throw new Exception("Receipt escaped its row");
        TranslationState.IsEnabled = false;
        UiPatch.RefreshActiveTexts();
        Equal(label.Visible, "アデューテ(★3)");
        TranslationState.IsEnabled = true;
        row.itemText = new TMP_Text { Parent = row };
        label.Set("アデューテ(★3)");
        Equal(label.Visible, label.text);
        row.itemText = label;
        row.Setup(new ElementData { ItemType = 501, ItemName = "クピド", Rarity = 4 });
        label.Set("アデューテ(★3)");
        Equal(label.Visible, label.text);
        label.Set("クピド");
        Equal(label.Visible, "큐피드");
        label.Set("銀貨");
        Equal(label.Visible, "銀貨");
        row.Setup(null);
        label.Set("クピド");
        Equal(label.Visible, "クピド");
        row.Setup(data);
        row.itemText = null;
        row.Setup(data);
        row.itemText = label;
        label.Set("アデューテ(★3)");
        Equal(label.Visible, label.text);
        row.Setup(data);
        PluralReceiptPatch.Forget(label.GetInstanceID());
        label.Set("アデューテ(★3)");
        Equal(label.Visible, label.text);
        Console.WriteLine("PASS typed receipts, suffix validation, row reuse, null setup and F2");
    }
}
