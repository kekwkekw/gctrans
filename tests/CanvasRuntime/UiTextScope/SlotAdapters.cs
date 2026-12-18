using TMPro;
using UnityEngine;
using GCCanvas.Patches;

namespace Il2CppSystem { public readonly record struct Nullable<T>(T Value); }
namespace Gc.Master
{
    public class GachaMaster { public int BonusGroupId; }
    public class GachaBonusMaster
    {
        public int ItemType, ItemId, ItemCount;
        public static GachaBonusMaster Sample;
        public static GachaBonusMaster GetSampleBonusMaster(int group) => group == 7 ? Sample : null;
    }
    public static class ItemMaster
    {
        public static string GetItemName(int type, Il2CppSystem.Nullable<int> id) =>
            (type, id.Value) switch { (301 or 501, 10) => "クピド", (101, 11) => "AP回復薬（小）", _ => null };
    }
}
namespace Gc.Gacha { public class GachaExecData { public Master.GachaMaster GachaMaster; } }

namespace Gc
{
    public class GachaConfirmationPopup : Component
    {
        public TMP_Text _omakeText;
        public Gacha.GachaExecData _execData;
    }
    public class ElementData { public int ItemType, Rarity; public string ItemName; }
    public class PluralReceiptRow : Component
    {
        public TMP_Text itemText;
        public void Setup(ElementData data) => TypedItemPatch.AfterReceipt(this, data);
    }
    public class OriginalItemData { public int ItemType; public string Name; }
    public class IPresent { public OriginalItemData ItemDataToDisplayIcon; }
    public class PresentScrollCell : Component
    {
        public TMP_Text _itemNameText;
        public void Setup(IPresent data) => TypedItemPatch.AfterPresent(this, data);
    }
    public class RewardListScrollCellData { public ElementData IconData; public string ItemName; }
    public class RewardListScrollCell : Component
    {
        public TMP_Text _itemNameText;
        public void Setup(RewardListScrollCellData data) => TypedItemPatch.AfterReward(this, data);
    }
    public class ItemDetailPopupData { public ElementData IconData; public string ItemName; }
    public class ItemDetailPopup : Component
    {
        public TMP_Text _nameText;
        public IReadOnlyList<ItemDetailPopupData> _dataList;
        public int _currentIndex;
        public void Setup() => TypedItemPatch.AfterPopup(this);
    }
    public class ExchangeInfoViewData { public ElementData ExchangedData; }
    public class ExchangeInfoView : Component
    {
        public TMP_Text _nameText;
        public void Setup(ExchangeInfoViewData data) => TypedItemPatch.AfterExchange(this, data);
    }
    public class NovelContentView : Component { public TMP_Text _title; }
    public class NovelOpenConfirmPopup : Component { public TMP_Text _novelTitle; }
    public class DayOfWeekQuestSkipStageScrollCell : Component { public TMP_Text _title; }
    public class SubUnitInfoFrame : Component { public TMP_Text _nameText; }
    public class EnhanceCheckSubUnitFrame : Component { public TMP_Text _nameText; }
    public class UnitUltimateSubUnitConfigurationView : Component { public TMP_Text _subUnitName; }
    public class ShopTimeSaleChoiceProductView : Component { public TMP_Text _subUnitNameText; }
    public class EquipmentPassiveView : Component { public TMP_Text _skillNameText; }
    public class LayerEnhanceLayerPassiveSkillContentView : Component { public TMP_Text _skillNameText; }
    public class RewardPassiveSkillView : Component { public TMP_Text _name; }
    public class MemorySkillDetailFrame : Component { public TMP_Text _nameText; }
    public class CustomPassiveIconView : Component { public TMP_Text _skillNameText; }
    public class CustomPassiveEffectListCell : Component { public TMP_Text _effectName; }
    public class ItemDetailFactorGemView : Component { public TMP_Text _factorNameText; }
    public class AthenesRecordEffectsScrollCell : Component { public TMP_Text _nameText; }
    public class AthenesRecordSkillNodeReleaseView : Component { public TMP_Text _skillName; }
    public class ShopTimeSalePopup : Component { public TMP_Text _productNameText; }
    public class UnitUltimatePerformanceView : Component { public TMP_Text _name; }
}
namespace Gc.BoxGacha
{
    public class BoxGachaDetailScrollCellData { public ElementData ItemData; }
    public class BoxGachaDetailScrollCellView : Component
    {
        public TMP_Text _itemNameText;
        public void Setup(BoxGachaDetailScrollCellData data) => TypedItemPatch.AfterBox(this, data);
    }
}
namespace Gc.Item
{
    public class ItemDetailViewData { public int ItemType; public string ItemName; }
    public class ItemDetailView : Component
    {
        public TMP_Text _itemNameText;
        public void UpdateView(ItemDetailViewData data) => TypedItemPatch.AfterDetail(this, data);
    }
}
namespace Gc.Novel { public class ContentScrollCell : Component { public TMP_Text _title; } }
namespace Gc.Profile { public class NaviCharaNovelScrollCell : Component { public TMP_Text _title; } }
namespace Gc.Quest
{
    public class StageSelectNovelView : Component { public TMP_Text[] _titles; }
    public class StageSelectBattleView : Component { public TMP_Text _title; }
    public class QuestTitleView : Component { public TMP_Text _title; }
    public class ChallengeQuestScrollCell : Component { public TMP_Text _title; }
}
namespace Gc.UnitScene
{
    public class EpisodeContentCellView : Component
    {
        public class CellObject { public TMP_Text _titleText; }
        public CellObject _normalObject, _r18Object, _lockCloseObject, _lockObject;
    }
    public class SelectedSubUnitParameterView : Component { public TMP_Text _name; }
    public class SubUnitPaletteView : Component { public TMP_Text _name; }
    public class SelectedEquipmentView : Component { public TMP_Text _passiveSkillName; }
    public class UnitPresentReleaseSkillView : Component { public TMP_Text _skillNameText; }
}
namespace Gc.SubUnit
{
    public class SubUnitDetailStatusView : Component { public TMP_Text _nameText; }
    public class SubUnitEnhanceInheritanceScrollCell : Component { public TMP_Text _nameText; }
}
namespace Gc.Gacha
{
    public class GachaSlidePartsSkillOrAdultDetail : Component { public TMP_Text _storyName; }
    public class GachaFactorScrollCell : Component
    {
        public class TopView { public TMP_Text _subunitName; }
        public TopView _top;
    }
}
namespace Gc.Battle.UI { public class BattleMenuInfoView : Component { public TMP_Text _questName; } }
