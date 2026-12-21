using System.Collections.Generic;
using Il2CppDMM.OLG.Unity.Extensions.Novel;
using Il2CppGc;
using GCCanvas.Services;
using HarmonyLib;
using Il2CppTMPro;
using UnityEngine;

namespace GCCanvas.Patches;

// Use TMP's per-component material instance. TMP owns its lifetime and fallback references.
[HarmonyPatch]
public static class TextStylePatch
{
    private sealed class TextState
    {
        public TextMeshProUGUI Text;
        public SpacingState Body;
        public bool NameCg;
        public readonly ValueOverride<Color> Color = new(DialogueMaterialStyle.SameColor);
        public DialogueMaterialStyle Style;
    }
    private sealed class SpacingState
    {
        public EventText Owner;
        public bool Cg;
        public readonly ValueOverride<float> Spacing = new();
    }
    private static readonly Dictionary<int, TextState> Texts = new();
    private static readonly Dictionary<int, SpacingState> Spacing = new();

    private static Color Rgb(Color value) => new(value.r, value.g, value.b, 1f);

    private static void Apply(TextState state)
    {
        var text = state.Text;
        if (text == null) return;
        if (!DialogueSettings.IsReadabilityEnabled(state.Body?.Cg ?? state.NameCg)) { Restore(state); return; }
        if (state.Style != null && state.Style.Material != text.fontSharedMaterial)
        {
            // The game assigned a different font/material. Release our old property overrides.
            state.Style.Restore();
            state.Style = null;
        }
        if (text.fontSharedMaterial == null) return;
        state.Style ??= new DialogueMaterialStyle(GetInstance(text));
        state.Style.Apply(Config.FaceDilate.Value, Config.OutlineColor, Config.OutlineWidth.Value, Config.OutlineSoftness.Value);
        // Alpha belongs to the native typewriter/fade animation. Preserve it on both paths.
        var color = text.color;
        var styled = state.Color.Apply(Rgb(color), Rgb(state.Body == null ? Config.NameTextColor : Config.MessageTextColor));
        styled.a = color.a;
        text.color = styled;
        RefreshMesh(text);
    }

    private static Material GetInstance(TextMeshProUGUI text)
    {
        var source = text.fontSharedMaterial;
        var instance = text.m_fontMaterial;
        if (instance != null && instance != source)
        {
            // Native glyph pooling can reassign the shared preset. Reuse TMP's existing
            // private instance instead of asking fontMaterial to allocate another each time.
            instance.shader = source.shader;
            instance.CopyPropertiesFromMaterial(source);
            text.fontSharedMaterial = instance;
            return instance;
        }
        // First use: TMP creates and registers its own private instance. GCCanvas never destroys it.
        return text.fontMaterial;
    }

    private static void Restore(TextState state)
    {
        state.Style?.Restore();
        if (state.Text != null)
        {
            var color = state.Text.color;
            var restored = state.Color.Restore(Rgb(color));
            restored.a = color.a;
            state.Text.color = restored;
            RefreshMesh(state.Text);
        }
    }

    private static void RefreshMesh(TextMeshProUGUI text)
    {
        // Rebuild on the next normal canvas pass, including fallback-material property updates.
        // Do not reparse EventText, advance the dialogue, or reset the typewriter/fade.
        text.UpdateMeshPadding();
        text.havePropertiesChanged = true;
        text.SetVerticesDirty();
        text.SetMaterialDirty();
    }

    private static void Track(TextMeshProUGUI text, SpacingState body, bool nameCg = false)
    {
        if (text == null) return;
        int id = text.GetInstanceID();
        if (!Texts.TryGetValue(id, out var state))
            Texts[id] = state = new TextState { Text = text };
        state.Body = body;
        state.NameCg = nameCg;
        Apply(state);
    }

    public static void ApplyTracked()
    {
        var expired = new List<int>();
        // Resolve once per parser before applying the same mode to all of its glyphs and ruby.
        foreach (var pair in Spacing)
        {
            if (pair.Value.Owner == null) expired.Add(pair.Key);
            else ApplySpacing(pair.Value);
        }
        foreach (var id in expired) Spacing.Remove(id);
        expired.Clear();
        foreach (var pair in Texts)
        {
            if (pair.Value.Text == null || (pair.Value.Body != null && pair.Value.Body.Owner == null))
            { Restore(pair.Value); expired.Add(pair.Key); }
            else Apply(pair.Value);
        }
        foreach (var id in expired) Texts.Remove(id);
    }

    private static bool IsCg(EventText owner)
    {
        // A pooled glyph need not be under its window. Match the actual parser,
        // giving the current window priority when both frames share a parser.
        var message = owner.GetComponentInParent<EventMessage>(true);
        var parent = owner.parent;
        if (message == null && parent != null) message = parent.GetComponentInParent<EventMessage>(true);
        var frames = message != null ? message.parentFrames : null;
        if (frames != null && frames.Length > 0)
        {
            var current = message.CurrentParentFrame;
            if (current != null && current.Message?.eventText == owner) return current.name == "CgModeFrame";
            foreach (var frame in frames)
                if (frame != null && frame.Message?.eventText == owner) return frame.name == "CgModeFrame";
        }
        // Auxiliary parsers may only expose their display parent.
        var container = parent != null ? parent.GetComponentInParent<EventMessageParentFrame>(true) : null;
        if (container == null) container = owner.GetComponentInParent<EventMessageParentFrame>(true);
        return container?.name switch
        {
            "CgModeFrame" => true,
            "NormalFrame" => false,
            _ => frames != null && frames.Length > 0 && message.CurrentParentFrame?.name == "CgModeFrame"
        };
    }

    private static void ApplySpacing(SpacingState state)
    {
        state.Cg = IsCg(state.Owner);
        state.Owner.fontSpacing = DialogueSettings.IsReadabilityEnabled(state.Cg)
            ? state.Spacing.Apply(state.Owner.fontSpacing, Config.CharacterSpacing.Value)
            : state.Spacing.Restore(state.Owner.fontSpacing);
    }

    public static void PrepareText(EventText owner)
    {
        if (owner == null) return;
        int id = owner.GetInstanceID();
        if (!Spacing.TryGetValue(id, out var state))
            Spacing[id] = state = new SpacingState { Owner = owner };
        ApplySpacing(state);
    }

    // Return pooled glyphs with original shader properties/color. Their TMP instance stays alive.
    [HarmonyPrefix, HarmonyPatch(typeof(EventText), "UnUseTextObj")]
    public static void ReleaseGlyph(GameObject __0)
    {
        if (__0 == null) return;
        try
        {
            var texts = __0.GetComponentsInChildren<TextMeshProUGUI>(true);
            if (texts == null) return;
            foreach (var text in texts)
            {
                if (text == null) continue;
                int id = text.GetInstanceID();
                if (!Texts.TryGetValue(id, out var state)) continue;
                Texts.Remove(id);
                try { Restore(state); }
                catch (System.Exception ex) { Plugin.Log.LogWarning("[TextStyle] Glyph restore skipped: " + ex.Message); }
            }
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning("[TextStyle] ReleaseGlyph skipped: " + ex.Message); }
    }

    // EventText.UnUseLetters returns glyphs directly to EventPool.UnUse, bypassing UnUseTextObj.
    [HarmonyPrefix, HarmonyPatch(typeof(EventText), "UnUseLetters")]
    public static void ReleaseLetters(Il2CppSystem.Collections.Generic.List<EventText.Letter> __0)
    {
        if (__0 == null) return;
        try
        {
            int count = __0.Count;
            for (int i = 0; i < count; i++)
            {
                try
                {
                    var letter = __0[i];
                    if (letter != null && letter.g != null) ReleaseGlyph(letter.g);
                }
                catch (System.Exception ex) { Plugin.Log.LogWarning("[TextStyle] ReleaseLetters item skipped: " + ex.Message); }
            }
        }
        catch (System.Exception ex) { Plugin.Log.LogWarning("[TextStyle] ReleaseLetters skipped: " + ex.Message); }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EventMessage), "SetName")]
    public static void BeforeName(EventMessage __instance)
    {
        var name = __instance.MessageName;
        if (name != null && Texts.TryGetValue(name.GetInstanceID(), out var state))
        { Restore(state); Texts.Remove(name.GetInstanceID()); }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(EventMessage), "SetName")]
    public static void AfterName(EventMessage __instance) =>
        Track(__instance.MessageName, null, __instance.CurrentParentFrame?.name == "CgModeFrame");

    [HarmonyPostfix, HarmonyPatch(typeof(EventMessage), "ChangeParentFrameType")]
    public static void AfterParentFrame(EventMessage __instance) => AfterFrame(__instance);

    [HarmonyPostfix, HarmonyPatch(typeof(EventMessage), "ChangeFrameType")]
    public static void AfterFrame(EventMessage __instance)
    {
        AfterName(__instance);
        ApplyTracked();
    }

    [HarmonyPostfix, HarmonyPatch(typeof(EventText), "SetRuby")]
    public static void AfterLetter(EventText __instance, GameObject go, TextMeshProUGUI text)
    {
        int id = __instance.GetInstanceID();
        if (!Spacing.TryGetValue(id, out var body))
        {
            PrepareText(__instance);
            body = Spacing[id];
        }
        Track(text, body);
        // Ruby may be a separate TMP child; limit traversal to this one native glyph object.
        if (go != null)
            foreach (var child in go.GetComponentsInChildren<TextMeshProUGUI>(true))
                if (child != text) Track(child, body);
    }

    public static void Clear()
    {
        foreach (var state in Texts.Values) Restore(state);
        Texts.Clear();
        foreach (var state in Spacing.Values)
            if (state.Owner != null) state.Owner.fontSpacing = state.Spacing.Restore(state.Owner.fontSpacing);
        Spacing.Clear();
    }
}
