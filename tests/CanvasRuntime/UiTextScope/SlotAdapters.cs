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
    public class ExchangeLayerPieceConfirmPopupData { public ElementData ExchangedData; }
    public class ExchangeLayerPieceConfirmPopup : Component
    {
        public ExchangeInfoView _exchangeInfoView;
        public ExchangeLayerPieceConfirmPopupData _data;
        public void Setup() => TypedItemPatch.AfterExchangePiece(this);
    }
    public class FavoriteCharacterContentViewData { public object UserLayer; public object UserSubUnit; }
    public class FavoriteCharacterContentView : Component
    {
        public TMP_Text _firstName, _secondName;
        public FavoriteCharacterContentViewData Data;
    }
    public class ExchangeCharacterNameAnimation : Component { public TMP_Text _text; }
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
    public class QuestSymbol : Component { public TMP_Text symbolNameText; }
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
    public class SubUnitChangeButtonView : Component { public TMP_Text _nameText, _subNameText; }
}
namespace Gc.Database { public class NovelKeyWordCell : Component { public TMP_Text keywordText; } }
namespace Gc.ResponseData
{
    public class GachaHistoryResponseData
    {
        public class ReceivedItem { public int ItemType; public int ItemId; }
    }
}
namespace Gc.Museum
{
    public class MuseumOpenConditionPopup : Component { public TMP_Text _itemNameText; }
    public class MuseumCuratorScrollCell : Component { public TMP_Text _curatorNameText; }
}
namespace Gc.Shop
{
    public class ShopExchangeCharacterScrollCellData
    {
        public ElementData ProductData;
        public string FirstProductName, SecondProductName;
    }
    public class ShopExchangeCharacterScrollCell : Component
    {
        public ExchangeCharacterNameAnimation _nameAnimation;
        public ShopExchangeCharacterScrollCellData _data;
    }
}
namespace Gc.Gacha
{
    public class GachaSlidePartsSkillOrAdultDetail : Component { public TMP_Text _storyName, _skillDetail; }
    public class GachaFactorScrollCell : Component
    {
        public class TopView { public TMP_Text _subunitName; }
        public TopView _top;
    }
    public class GachaRateRarityUnitData { public int ItemType; public string Name, SubName; }
    public class GachaRateTableUnit : Component
    {
        public TMP_Text _unitName, _layerName;
        public void Setup(GachaRateRarityUnitData data, Color c, int idx, int count) => TypedItemPatch.AfterGachaRateUnit(this, data);
    }
    public class GachaHistoryScrollCellPartUnitInfo : Component
    {
        public TMP_Text _mainName, _subName;
        public void Setup(Gc.ResponseData.GachaHistoryResponseData.ReceivedItem item) => TypedItemPatch.AfterGachaHistoryUnit(this, item);
    }
    public class GachaSlidePartsUnitName : Component
    {
        public TMP_Text[] _mainNameTexts;
        public int _layerId, _subUnitId;
    }
    public class SelectUnitScrollCellData
    {
        public ElementData UnitData;
        public string FirstUnitName, SecondUnitName;
    }
    public class SelectUnitScrollCell : Component
    {
        public ExchangeCharacterNameAnimation _nameAnimation;
        public SelectUnitScrollCellData _data;
    }
    public class GachaTopController : Component { public TMP_Text _currentGachaTitle; }
    public class GachaHistoryScrollCellPartGachaSection : Component { public TMP_Text _gachaName; }
}
namespace Gc.Battle.UI { public class BattleMenuInfoView : Component { public TMP_Text _questName; } }

namespace Gc.SubUnit { public class SubUnitIntimacyView : Component { public TMP_Text _ultimateSkillDescriptionText; } }
namespace GCCanvas { static class Logger { public static void Warn(string s) => throw new Exception(s); } }
