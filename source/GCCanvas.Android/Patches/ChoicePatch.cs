using System;
using System.Collections.Generic;
using Il2CppDMM.OLG.Unity.Extensions.Novel;
using GCCanvas.Services;
using HarmonyLib;
using UnityEngine.Events;

namespace GCCanvas.Patches;

// Hook the complete choice builder, never EventSelectObj.SetText: IL2CPP may share
// that small setter's native address with unrelated methods of incompatible types.
[HarmonyPatch]
public static class ChoicePatch
{
    private sealed class Label
    {
        public string Jp, Visible;
        public UnityAction Action;
    }
    private sealed class Group
    {
        public EventSelect Owner;
        public readonly List<Label> Labels = new();
    }
    private static readonly Dictionary<int, Group> Groups = new();
    private static bool replaying;

    private static string Display(string jp, bool korean)
    {
        if (!korean) return jp;
        if (Plugin.Trans != null && Plugin.Trans.TryGetNovelTranslation(Plugin.Trans.CurrentNovelId, out var dict)
            && dict != null && dict.TryGetValue(jp, out var novel)) return novel;
        return UiPatch.TryTranslate(jp, out var ui) ? ui : jp;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EventSelect), nameof(EventSelect.AddSelectMessage), new[] { typeof(string), typeof(UnityAction) })]
    public static void BeforeAdd(EventSelect __instance, ref string __0, UnityAction __1, out string __state)
    {
        __state = __0;
        if (replaying || __instance == null || string.IsNullOrEmpty(__0)) return;
        try
        {
            int id = __instance.GetInstanceID();
            if (!Groups.TryGetValue(id, out var group)) Groups[id] = group = new Group { Owner = __instance };
            string visible = Display(__0, TranslationState.IsEnabled);
            group.Labels.Add(new Label { Jp = __0, Action = __1, Visible = visible });
            __0 = visible;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("[Choice] Label localization skipped: " + ex.Message); }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(EventSelect), nameof(EventSelect.AddSelectMessage), new[] { typeof(string), typeof(UnityAction) })]
    public static void AfterAdd(EventSelect __instance, string __state)
    {
        if (replaying) return;
        RestoreIdentity(__instance, __state);
    }

    private static void RestoreIdentity(EventSelect owner, string jp)
    {
        var list = owner?._selectList;
        if (list != null && list.Count > 0 && list[list.Count - 1] != null)
            list[list.Count - 1]._text = jp;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(EventSelect), nameof(EventSelect.Release))]
    public static void AfterRelease(EventSelect __instance)
    {
        if (!replaying && __instance != null) Groups.Remove(__instance.GetInstanceID());
    }

    public static void Refresh(bool korean)
    {
        foreach (var entry in new List<KeyValuePair<int, Group>>(Groups))
        {
            var group = entry.Value;
            if (group.Owner == null) { Groups.Remove(entry.Key); continue; }
            if (!group.Owner.isActiveAndEnabled || group.Owner._selectList == null || group.Owner._selectList.Count == 0) continue;
            if (group.Owner._selectList.Count != group.Labels.Count) continue;
            if (!group.Labels.Exists(item => item.Visible != Display(item.Jp, korean))) continue;
            int selected = -1;
            for (int i = 0; i < group.Owner._selectList.Count; i++)
                if (group.Owner._selectList[i].IsSelect) selected = i;
            replaying = true;
            try
            {
                group.Owner.Release();
                foreach (var label in group.Labels)
                {
                    label.Visible = Display(label.Jp, korean);
                    group.Owner.AddSelectMessage(label.Visible, label.Action);
                    RestoreIdentity(group.Owner, label.Jp);
                }
                group.Owner.Open();
                if (selected >= 0 && selected < group.Owner._selectList.Count)
                    for (int i = 0; i < group.Owner._selectList.Count; i++) group.Owner._selectList[i].SetSelect(i == selected);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[Choice] Refresh skipped: " + ex.Message); }
            finally { replaying = false; }
        }
    }
    public static void Clear() => Groups.Clear();
}
