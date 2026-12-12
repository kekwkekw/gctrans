using Gc;
using TMPro;

namespace GCCanvas.Patches;

// The same 火 is a weekday in calendars and a damage type in element widgets.
// Never put the enum helper's unqualified result in the global source dictionary.
internal static class ElementLabelPatch
{
    public static bool TryTranslate(TMP_Text label, string source, out string translated)
    {
        translated = null;
        if (source != "火") return false;
        var element = label.GetComponentInParent<ElementTypeView>(true);
        if (element == null || element._text != label)
        {
            var equipment = label.GetComponentInParent<RewardEquipmentParameterView>(true);
            if ((equipment == null || equipment._reduceType != label) &&
                label.GetComponentInParent<CheckBoxFilterGroup>(true) == null &&
                label.GetComponentInParent<ToggleFilterGroup>(true) == null) return false;
        }
        translated = "불";
        return true;
    }
}
