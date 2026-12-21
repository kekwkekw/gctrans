using Il2CppGc;
using Il2CppTMPro;

namespace GCCanvas.Patches;

// The same 火/水 are weekdays in calendars (화/수) and damage elements in element widgets (불/물).
// Never put the enum helper's unqualified result in the global source dictionary.
internal static class ElementLabelPatch
{
    private static bool IsElementTitle(string title) =>
        !string.IsNullOrEmpty(title) &&
        !title.Contains("曜日", System.StringComparison.Ordinal) &&
        (title.Contains("エレメント", System.StringComparison.Ordinal) ||
         title.Contains("属性", System.StringComparison.Ordinal));

    private static bool IsKnownElementOrAll(string name) =>
        name is "物理" or "火" or "水" or "風" or "雷" or "炎" or "光" or "闇" or "ALL" or "すべて" or "全て";

    private static bool IsElementOptionSet(string title, System.Collections.Generic.IEnumerable<string> names, string source)
    {
        if (!string.IsNullOrEmpty(title) && title.Contains("曜日", System.StringComparison.Ordinal)) return false;
        bool hasNonWeekdayElement = false;
        bool containsSource = false;
        bool hasAnyOption = false;
        foreach (string name in names)
        {
            if (string.IsNullOrEmpty(name)) continue;
            hasAnyOption = true;
            if (name == source) containsSource = true;
            if (name is "月" or "木" or "金" or "土" or "日") return false;
            // Reject mixed non-element option sets consistently, even under a generic 属性 title.
            if (!IsKnownElementOrAll(name)) return false;
            if (name is "物理" or "風" or "雷" or "炎" or "光" or "闇") hasNonWeekdayElement = true;
        }
        if (!hasAnyOption || !containsSource) return false;
        if (IsElementTitle(title)) return true;
        // Without an explicit element title, require an unambiguous non-weekday element
        // so a 2-day weekday subset {火, 水} is never misclassified as elements.
        return hasNonWeekdayElement;
    }

    private static bool IsElementFilter(TMP_Text label, string source)
    {
        var toggle = label.GetComponentInParent<UnityEngine.UI.InertToggle>(true);
        if (toggle == null) return false;
        var cb = toggle.GetComponentInParent<CheckBoxFilterGroup>(true);
        if (cb != null)
        {
            var setting = cb._setting;
            var opts = setting?.NameAndValues;
            if (opts == null) return false;
            var names = new System.Collections.Generic.List<string>(opts.Length);
            foreach (var opt in opts) names.Add(opt?.Name);
            return IsElementOptionSet(setting.Title, names, source);
        }
        var tg = toggle.GetComponentInParent<ToggleFilterGroup>(true);
        if (tg != null)
        {
            var setting = tg._setting;
            var opts = setting?.NameAndValues;
            if (opts == null) return false;
            var names = new System.Collections.Generic.List<string>(opts.Length);
            foreach (var opt in opts) names.Add(opt?.Name);
            return IsElementOptionSet(setting.Title, names, source);
        }
        return false;
    }

    public static bool TryTranslate(TMP_Text label, string source, out string translated)
    {
        translated = null;
        string target = source switch
        {
            "火" => "불",
            "水" => "물",
            _ => null
        };
        if (target == null) return false;
        var element = label.GetComponentInParent<ElementTypeView>(true);
        if (element == null || element._text != label)
        {
            var equipment = label.GetComponentInParent<RewardEquipmentParameterView>(true);
            if ((equipment == null || equipment._reduceType != label) && !IsElementFilter(label, source)) return false;
        }
        translated = target;
        return true;
    }
}
