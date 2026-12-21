using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppGc;
using Il2CppGc.Option;
using GCCanvas.Services;
using HarmonyLib;

namespace GCCanvas.Patches;

// Translates progressive typewriter messages (Login Bonus, NaviChara, Box Gacha,
// Options speed preview) before native code slices them character-by-character via
// Substring, while preserving original Japanese text for live language toggling.
[HarmonyPatch]
public static class MessageRevealerPatch
{
    private sealed class Entry
    {
        public MessageRevealer Owner;
        public string Source;
        public string LastTranslated;
        public long Sequence;
    }

    private sealed class SampleEntry
    {
        public MessageSpeedOptionUI View;
        public string Source;
        public string LastTranslated;
        public long Sequence;
    }

    private static readonly Dictionary<IntPtr, Entry> Active = new();
    private static readonly Dictionary<int, SampleEntry> SampleViews = new();
    private static long _clock;
    [ThreadStatic] private static IntPtr _replayingOwner;
    [ThreadStatic] private static string _replayingText;

    [HarmonyPatch(typeof(MessageSpeedOptionUI), nameof(MessageSpeedOptionUI.Setup))]
    [HarmonyPostfix]
    public static void SampleSetupPostfix(MessageSpeedOptionUI __instance)
    {
        if (__instance == null) return;
        try
        {
            PruneSamples();
            string src = __instance.sampleTextSrc;
            if (string.IsNullOrEmpty(src)) return;
            int id = __instance.GetInstanceID();
            if (SampleViews.TryGetValue(id, out var prior) && src == prior.LastTranslated && prior.Source != prior.LastTranslated)
                src = prior.Source;
            if (!UiPatch.TryTranslateRevealerMessage(src, out var ko) || string.IsNullOrEmpty(ko) || ko == src)
                return;
            if (SampleViews.Count >= 16 && !SampleViews.ContainsKey(id))
                SampleViews.Remove(SampleViews.OrderBy(x => x.Value.Sequence).First().Key);
            SampleViews[id] = new SampleEntry { View = __instance, Source = src, LastTranslated = ko, Sequence = ++_clock };
            if (TranslationState.IsEnabled)
                __instance.sampleTextSrc = ko;
        }
        catch (Exception ex) { UiPatch.WarnOnce("MessageSpeedSample", ex); }
    }

    [HarmonyPatch(typeof(MessageRevealer), nameof(MessageRevealer.SetNewMessage))]
    [HarmonyPrefix]
    public static void SetNewMessagePrefix(MessageRevealer __instance, ref string newMessage)
        => Rewrite(__instance, ref newMessage);

    [HarmonyPatch(typeof(MessageRevealer), nameof(MessageRevealer.SetNewMessageInstantly))]
    [HarmonyPrefix]
    public static void SetNewMessageInstantlyPrefix(MessageRevealer __instance, ref string newMessage)
        => Rewrite(__instance, ref newMessage);

    [HarmonyPatch(typeof(MessageRevealer), nameof(MessageRevealer.StopMessage))]
    [HarmonyPostfix]
    public static void StopPostfix(MessageRevealer __instance) => Forget(__instance);

    [HarmonyPatch(typeof(MessageRevealer), nameof(MessageRevealer.ResetMessageReveal))]
    [HarmonyPostfix]
    public static void ResetPostfix(MessageRevealer __instance) => Forget(__instance);

    private static void Rewrite(MessageRevealer instance, ref string text)
    {
        if (instance == null) return;
        IntPtr key = instance.Pointer;
        if (_replayingOwner == key && string.Equals(text, _replayingText, StringComparison.Ordinal))
            return;
        try
        {
            PruneDeadOwners();
            if (string.IsNullOrEmpty(text))
            {
                Active.Remove(key);
                return;
            }
            if (Active.TryGetValue(key, out var prior) && text == prior.LastTranslated && prior.Source != prior.LastTranslated)
                text = prior.Source;

            if (!UiPatch.TryTranslateRevealerMessage(text, out var ko) || string.IsNullOrEmpty(ko) || ko == text)
            {
                Active.Remove(key);
                return;
            }

            if (Active.Count >= 128 && !Active.ContainsKey(key))
                Active.Remove(Active.OrderBy(x => x.Value.Sequence).First().Key);
            Active[key] = new Entry { Owner = instance, Source = text, LastTranslated = ko, Sequence = ++_clock };
            if (TranslationState.IsEnabled)
                text = ko;
        }
        catch (Exception ex) { UiPatch.WarnOnce("MessageRevealer", ex); }
    }

    public static void Refresh(bool enabled)
    {
        foreach (var pair in Active.ToArray())
        {
            var entry = pair.Value;
            try
            {
                var owner = entry.Owner;
                if (owner == null || owner.Pointer == IntPtr.Zero || owner.coroutineOwner == null)
                {
                    Active.Remove(pair.Key);
                    continue;
                }
                string current = owner.message;
                if (current != entry.Source && current != entry.LastTranslated)
                {
                    Active.Remove(pair.Key);
                    continue;
                }
                string fresh = enabled && UiPatch.TryTranslateRevealerMessage(entry.Source, out var ko) && !string.IsNullOrEmpty(ko)
                    ? ko : entry.Source;
                if (enabled && fresh != entry.Source) entry.LastTranslated = fresh;
                if (current == fresh) continue;
                var prevOwner = _replayingOwner;
                var prevText = _replayingText;
                _replayingOwner = pair.Key;
                _replayingText = fresh;
                try { owner.SetNewMessageInstantly(fresh); }
                finally { _replayingOwner = prevOwner; _replayingText = prevText; }
            }
            catch (Exception ex)
            {
                UiPatch.WarnOnce("MessageRevealer refresh", ex);
                Active.Remove(pair.Key);
            }
        }
        foreach (var pair in SampleViews.ToArray())
        {
            var entry = pair.Value;
            if (entry.View == null) { SampleViews.Remove(pair.Key); continue; }
            try
            {
                string current = entry.View.sampleTextSrc;
                if (current != entry.Source && current != entry.LastTranslated)
                {
                    SampleViews.Remove(pair.Key);
                    continue;
                }
                string fresh = enabled && UiPatch.TryTranslateRevealerMessage(entry.Source, out var ko) && !string.IsNullOrEmpty(ko)
                    ? ko : entry.Source;
                if (enabled && fresh != entry.Source) entry.LastTranslated = fresh;
                entry.View.sampleTextSrc = fresh;
            }
            catch { SampleViews.Remove(pair.Key); }
        }
    }

    public static void Clear()
    {
        Refresh(false);
        Active.Clear();
        SampleViews.Clear();
    }

    private static void Forget(MessageRevealer instance)
    {
        if (instance != null) Active.Remove(instance.Pointer);
    }

    private static void PruneDeadOwners()
    {
        foreach (var pair in Active.ToArray())
        {
            try
            {
                if (pair.Value.Owner == null || pair.Value.Owner.Pointer == IntPtr.Zero || pair.Value.Owner.coroutineOwner == null)
                    Active.Remove(pair.Key);
            }
            catch { Active.Remove(pair.Key); }
        }
    }

    private static void PruneSamples()
    {
        foreach (var pair in SampleViews.ToArray())
        {
            try { if (pair.Value.View == null) SampleViews.Remove(pair.Key); }
            catch { SampleViews.Remove(pair.Key); }
        }
    }
}
