using Il2CppDMM.OLG.Unity.Extensions.Novel;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GCCanvas.Patches;

internal static class UiTextScope
{
    // Protect the renderer, not a character length. This includes untranslated
    // Novel text, retained kanji, ruby and pooled choice glyphs. The surrounding
    // message-frame buttons and speaker name are not part of these renderers.
    public static bool IsProtected(Component text)
    {
        return text == null
            || text.GetComponentInParent<TMP_InputField>(true) != null
            || text.GetComponentInParent<InputField>(true) != null
            || text.GetComponentInParent<EventText>(true) != null
            || text.GetComponentInParent<EventMessageWindow>(true) != null
            || text.GetComponentInParent<EventSelectObj>(true) != null
            || IsModUi(text.transform);
    }

    public static bool IsModUi(Transform transform)
    {
        for (var cur = transform; cur != null; cur = cur.parent)
        {
            string name = cur.name;
            // Never protect GCCanvasOptionsViewport itself: native option controls are reparented
            // under GCCanvasOptionsViewport/Content/OriginalSettings and must stay translatable.
            if (name == "GCCanvasBackgroundSettings"
                || name == "GCCanvasTranslationSettings"
                || name == "GCCanvasFrameRateSettings"
                || name.StartsWith("GCCanvasToast", System.StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }
}
