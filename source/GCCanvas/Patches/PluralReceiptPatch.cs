using System;
using System.Collections.Generic;
using Gc;
using HarmonyLib;
using TMPro;

namespace GCCanvas.Patches;

[HarmonyPatch]
internal static class PluralReceiptPatch
{
    internal readonly record struct Item(int RowId, int Type, string Name, int Rarity);
    private static readonly Dictionary<int, Item> Items = new();
    // A recycled row can lose or replace itemText before the next postfix.
    private static readonly Dictionary<int, int> Labels = new();

    [HarmonyPostfix, HarmonyPatch(typeof(PluralReceiptRow), nameof(PluralReceiptRow.Setup), new[] { typeof(ElementData) })]
    internal static void AfterSetup(PluralReceiptRow __instance, ElementData __0)
    {
        if (__instance == null) return;
        try
        {
            int rowId = __instance.GetInstanceID();
            if (Labels.TryGetValue(rowId, out int previous)) Forget(previous);
            var label = __instance.itemText;
            if (label == null || __0 == null) return;

            int id = UiPatch.TrackTmp(label);
            Forget(id);
            Items[id] = new(rowId, __0.ItemType, __0.ItemName, __0.Rarity);
            Labels[rowId] = id;
            // Setup may have assigned the same string for a different item type.
            label.havePropertiesChanged = true;
            label.SetVerticesDirty();
            label.SetLayoutDirty();
        }
        catch (Exception ex) { UiPatch.WarnOnce("Receipt setup", ex); }
    }

    internal static bool TryGet(TMP_Text label, int id, out Item item)
    {
        if (!Items.TryGetValue(id, out item)) return false;
        var row = label.GetComponentInParent<PluralReceiptRow>(true);
        return row != null && row.GetInstanceID() == item.RowId && row.itemText == label;
    }

    internal static void Forget(int id)
    {
        if (Items.Remove(id, out var item)) Labels.Remove(item.RowId);
    }

    internal static void Clear()
    {
        Items.Clear();
        Labels.Clear();
    }
}
