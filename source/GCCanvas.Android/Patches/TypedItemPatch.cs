using System;
using System.Collections.Generic;
using Il2CppGc;
using Il2CppGc.BoxGacha;
using Il2CppGc.Gacha;
using Il2CppGc.Item;
using Il2CppGc.ResponseData;
using HarmonyLib;
using Il2CppTMPro;
using UnityEngine;

namespace GCCanvas.Patches;

[HarmonyPatch]
internal static class TypedItemPatch
{
    internal readonly record struct Item(int Type, string Name, ItemLabelMode Mode, int Rarity = 0);
    private sealed record Binding(int RowId, int SlotIndex, Item Item, Func<TMP_Text, int, bool> Owns);
    private static readonly Dictionary<int, Binding> Items = new();
    private static readonly Dictionary<(int RowId, int SlotIndex), int> Labels = new();

    // Keep only the scalar snapshot and a shared field selector. Do not retain
    // an IL2CPP row or its data across scrolling, popup pages or language toggles.
    private sealed class Slot<TRow, TData>(Func<TRow, TMP_Text> select, Func<TData, Item?> read, int slotIndex = 0)
        where TRow : Component where TData : class
    {
        private bool Owns(TMP_Text label, int rowId)
        {
            var row = label.GetComponentInParent<TRow>(true);
            return row != null && row.GetInstanceID() == rowId && select(row) == label;
        }

        internal void Bind(TRow row, TData data)
        {
            if (row == null) return;
            try
            {
                int rowId = row.GetInstanceID();
                if (Labels.TryGetValue((rowId, slotIndex), out int previous)) Forget(previous);
                var label = select(row);
                if (label == null) return;
                int id = label.GetInstanceID();
                Forget(id);
                if (data == null || read(data) is not Item item || string.IsNullOrEmpty(item.Name)) return;

                UiPatch.TrackTmp(label);
                Items[id] = new(rowId, slotIndex, item, Owns);
                Labels[(rowId, slotIndex)] = id;
                // The native setter can skip an identical name for a different type.
                label.havePropertiesChanged = true;
                label.SetVerticesDirty();
                label.SetLayoutDirty();
            }
            catch (Exception ex) { UiPatch.WarnOnce(typeof(TRow).Name, ex); }
        }
    }

    // TMP virtual set_text updates label.text immediately but defers rebuilding m_TextBackingArray
    // until parse, so on recycled rows ReadBuffer still holds the previous row's string.
    private static string ReadLabel(TMP_Text label) =>
        label == null ? null : (!string.IsNullOrEmpty(label.text) ? label.text : UiPatch.ReadBuffer(label));

    private static readonly Slot<PluralReceiptRow, ElementData> Receipt = new(row => row.itemText,
        data => new Item(data.ItemType, data.ItemName, ItemLabelMode.ReceiptRarity, data.Rarity));

    // Setup constructs ElementData from IPresent slot 2. OriginalItemData.Name
    // uses the same ItemMaster.GetItemName(type, id) as ElementData.ItemName.
    private static readonly Slot<PresentScrollCell, IPresent> Present = new(row => row._itemNameText,
        data => data.ItemDataToDisplayIcon is { } icon
            ? new Item(icon.ItemType, icon.Name, ItemLabelMode.QuantitySuffix) : null);

    // RewardListScrollCellData.ItemName is already formatted with the quantity.
    private static readonly Slot<RewardListScrollCell, RewardListScrollCellData> Reward = new(
        row => row._itemNameText, data => Quantity(data.IconData));
    private static readonly Slot<BoxGachaDetailScrollCellView, BoxGachaDetailScrollCellData> Box = new(
        row => row._itemNameText, data => Quantity(data.ItemData));
    private static Item? Quantity(ElementData data) => data == null ? null :
        new Item(data.ItemType, data.ItemName, ItemLabelMode.QuantitySuffix);

    // The native _data getter always indexes zero. Setup reads the active page.
    private static readonly Slot<ItemDetailPopup, ItemDetailPopup> Popup = new(row => row._nameText,
        row => row._currentIndex >= 0 && row._dataList?[row._currentIndex] is { IconData: { } icon } data
            ? new Item(icon.ItemType, data.ItemName, ItemLabelMode.Exact) : null);
    private static readonly Slot<ItemDetailView, ItemDetailViewData> Detail = new(row => row._itemNameText,
        data => new Item((int)data.ItemType, data.ItemName, ItemLabelMode.Exact));
    private static readonly Slot<ExchangeInfoView, ExchangeInfoViewData> Exchange = new(row => row._nameText,
        data => data.ExchangedData is { } icon
            ? new Item(icon.ItemType, icon.ItemName, ItemLabelMode.Exact) : null);
    // H35 inlining bypass: ExchangeLayerPieceConfirmPopup.Setup writes directly to _exchangeInfoView._nameText.
    private static readonly Slot<ExchangeLayerPieceConfirmPopup, ExchangeLayerPieceConfirmPopupData> ExchangePiece = new(
        row => row._exchangeInfoView?._nameText,
        data => data.ExchangedData is { } icon
            ? new Item(icon.ItemType, icon.ItemName, ItemLabelMode.Exact) : null);

    // Gacha rate table and history rows display either SubUnits (301: name + roots) or Units/Layers (201/202).
    private static readonly Slot<GachaRateTableUnit, GachaRateRarityUnitData> RateMain = new(
        row => row._unitName,
        data => !string.IsNullOrEmpty(data.Name) && data.ItemType is 201 or 202 or 301
            ? new Item(data.ItemType == 301 ? 301 : 201, data.Name, ItemLabelMode.Exact) : null, slotIndex: 0);
    private static readonly Slot<GachaRateTableUnit, GachaRateRarityUnitData> RateSub = new(
        row => row._layerName,
        data => !string.IsNullOrEmpty(data.SubName) && data.ItemType is 201 or 202 or 301
            ? new Item(data.ItemType == 301 ? 301 : 202, data.SubName,
                data.ItemType == 301 ? ItemLabelMode.SubUnitRoots : ItemLabelMode.Exact) : null, slotIndex: 1);

    private sealed record HistoryUnitPair(int ItemType, string MainName, string SubName);
    private static readonly Slot<GachaHistoryScrollCellPartUnitInfo, HistoryUnitPair> HistoryMain = new(
        row => row._mainName,
        data => !string.IsNullOrEmpty(data.MainName) && data.ItemType is 201 or 202 or 301
            ? new Item(data.ItemType == 301 ? 301 : 201, data.MainName, ItemLabelMode.Exact) : null, slotIndex: 0);
    private static readonly Slot<GachaHistoryScrollCellPartUnitInfo, HistoryUnitPair> HistorySub = new(
        row => row._subName,
        data => !string.IsNullOrEmpty(data.SubName) && data.ItemType is 201 or 202 or 301
            ? new Item(data.ItemType == 301 ? 301 : 202, data.SubName,
                data.ItemType == 301 ? ItemLabelMode.SubUnitRoots : ItemLabelMode.Exact) : null, slotIndex: 1);

    [HarmonyPostfix, HarmonyPatch(typeof(PluralReceiptRow), nameof(PluralReceiptRow.Setup), new[] { typeof(ElementData) })]
    internal static void AfterReceipt(PluralReceiptRow __instance, ElementData __0) => Receipt.Bind(__instance, __0);

    [HarmonyPostfix, HarmonyPatch(typeof(PresentScrollCell), nameof(PresentScrollCell.Setup), new[] { typeof(IPresent) })]
    internal static void AfterPresent(PresentScrollCell __instance, IPresent __0) => Present.Bind(__instance, __0);

    [HarmonyPostfix, HarmonyPatch(typeof(RewardListScrollCell), nameof(RewardListScrollCell.Setup), new[] { typeof(RewardListScrollCellData) })]
    internal static void AfterReward(RewardListScrollCell __instance, RewardListScrollCellData __0) => Reward.Bind(__instance, __0);

    [HarmonyPostfix, HarmonyPatch(typeof(BoxGachaDetailScrollCellView), nameof(BoxGachaDetailScrollCellView.Setup), new[] { typeof(BoxGachaDetailScrollCellData) })]
    internal static void AfterBox(BoxGachaDetailScrollCellView __instance, BoxGachaDetailScrollCellData __0) => Box.Bind(__instance, __0);

    [HarmonyPostfix, HarmonyPatch(typeof(ItemDetailPopup), nameof(ItemDetailPopup.Setup), new Type[] { })]
    internal static void AfterPopup(ItemDetailPopup __instance) => Popup.Bind(__instance, __instance);

    [HarmonyPostfix, HarmonyPatch(typeof(ItemDetailView), nameof(ItemDetailView.UpdateView), new[] { typeof(ItemDetailViewData) })]
    internal static void AfterDetail(ItemDetailView __instance, ItemDetailViewData __0) => Detail.Bind(__instance, __0);

    [HarmonyPostfix, HarmonyPatch(typeof(ExchangeInfoView), nameof(ExchangeInfoView.Setup), new[] { typeof(ExchangeInfoViewData) })]
    internal static void AfterExchange(ExchangeInfoView __instance, ExchangeInfoViewData __0) => Exchange.Bind(__instance, __0);

    [HarmonyPostfix, HarmonyPatch(typeof(ExchangeLayerPieceConfirmPopup), nameof(ExchangeLayerPieceConfirmPopup.Setup), new Type[] { })]
    internal static void AfterExchangePiece(ExchangeLayerPieceConfirmPopup __instance) =>
        ExchangePiece.Bind(__instance, __instance?._data);

    [HarmonyPostfix, HarmonyPatch(typeof(GachaRateTableUnit), nameof(GachaRateTableUnit.Setup), new[] { typeof(GachaRateRarityUnitData), typeof(Color), typeof(int), typeof(int) })]
    internal static void AfterGachaRateUnit(GachaRateTableUnit __instance, GachaRateRarityUnitData __0)
    {
        RateMain.Bind(__instance, __0);
        RateSub.Bind(__instance, __0);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(GachaHistoryScrollCellPartUnitInfo), nameof(GachaHistoryScrollCellPartUnitInfo.Setup), new[] { typeof(GachaHistoryResponseData.ReceivedItem) })]
    internal static void AfterGachaHistoryUnit(GachaHistoryScrollCellPartUnitInfo __instance, GachaHistoryResponseData.ReceivedItem __0)
    {
        if (__instance == null) return;
        HistoryUnitPair pair = __0 == null ? null : new HistoryUnitPair(
            __0.ItemType,
            ReadLabel(__instance._mainName),
            ReadLabel(__instance._subName));
        HistoryMain.Bind(__instance, pair);
        HistorySub.Bind(__instance, pair);
    }

    internal static bool TryGet(TMP_Text label, int id, out Item item)
    {
        item = default;
        if (!Items.TryGetValue(id, out var binding)) return false;
        if (!binding.Owns(label, binding.RowId))
        {
            Forget(id);
            return false;
        }
        item = binding.Item;
        return true;
    }

    internal static void Forget(int id)
    {
        if (Items.Remove(id, out var binding)) Labels.Remove((binding.RowId, binding.SlotIndex));
    }

    internal static void Clear()
    {
        Items.Clear();
        Labels.Clear();
    }
}
