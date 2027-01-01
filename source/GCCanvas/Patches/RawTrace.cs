using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace GCCanvas.Patches;

// Bounded metadata, no native references or texture content retained.
// Independent patch owner: failure to install diagnostics must not disable translation.
[HarmonyPatch]
internal static class RawTrace
{
    [ThreadStatic] internal static bool Writing;
    [ThreadStatic] private static int active;
    internal struct Entry
    {
        internal IntPtr Pointer;
        internal int Frame, Id, From, To, Seq, Previous, Output;
        internal bool Own, Dead, Observed, Changed;
        internal string Event;
    }
    private static readonly Entry[] History = new Entry[64];
    private static int next, reports;

    private static int Id(UnityEngine.Object o) => o == null ? 0 : o.GetInstanceID();

    private static Entry Record(RawImage raw, Texture incoming, string action)
    {
        var e = new Entry { Frame = Time.frameCount, Event = action, Own = Writing,
            Dead = raw == null, Pointer = ReferenceEquals(raw,null) ? IntPtr.Zero : raw.Pointer };
        if (!e.Dead)
        {
            e.Id = raw.GetInstanceID();
            e.From = Id(raw.texture);
        }
        e.To = Id(incoming);
        e.Seq = ++next;
        History[e.Seq & 63] = e;
        return e;
    }

    [HarmonyPatch(typeof(Graphic), "OnDisable"), HarmonyPrefix]
    private static void Disabled(Graphic __instance, System.Reflection.MethodBase __originalMethod) => Leaving(__instance,__originalMethod);

    [HarmonyPatch(typeof(Graphic), "OnDestroy")]
    [HarmonyPrefix]
    private static void Leaving(Graphic __instance, System.Reflection.MethodBase __originalMethod)
    {
        try
        {
            var raw = __instance?.TryCast<RawImage>();
            if (raw != null) Record(raw, null, __originalMethod.Name);
        }
        catch { /* never interfere with Unity cleanup */ }
    }

    [HarmonyPatch(typeof(RawImage), "texture", MethodType.Setter)]
    [HarmonyPrefix, HarmonyPriority(Priority.First)]
    private static void Before(RawImage __instance, Texture __0, out Entry __state)
    {
        int previous = active;
        active = 0;
        __state = default;
        try
        {
            __state = Record(__instance, __0, "set");
            active = __state.Seq;
        }
        catch { }
        __state.Previous = previous;
    }

    // The image prefix may be absent, skipped, or nested. Only annotate its own call.
    internal static int Current => active;
    internal static void Substitution(int seq, RawImage raw, Texture input, Texture output)
    {
        if (seq == 0 || active != seq || ReferenceEquals(raw, null)) return;
        try
        {
            int before = Id(input), after = Id(output);
            ref Entry e = ref History[seq & 63];
            if (e.Seq != seq || e.Pointer != raw.Pointer) return;
            e.Output = after;
            e.Changed = before != after;
            e.Observed = true;
        }
        catch { /* diagnostics cannot affect texture writes */ }
    }

    [HarmonyPatch(typeof(RawImage), "texture", MethodType.Setter)]
    [HarmonyFinalizer]
    private static Exception After(Entry __state, Exception __exception)
    {
        if (__state.Seq != 0 && active == __state.Seq) active = __state.Previous;
        if (__exception == null) return null;
        try
        {
            if (++reports <= 8)
            {
                var e = __state;
                var result = History[e.Seq & 63];
                bool observed = e.Seq != 0 && result.Seq == e.Seq && result.Observed;
                string output = observed ? result.Output.ToString() : "unknown";
                string changed = observed ? result.Changed.ToString() : "unknown";
                string trail = "";
                for (int i = 1, hits = 0; i < History.Length && hits < 5 && i < e.Seq; i++)
                {
                    var p = History[(e.Seq-i) & 63];
                    if (p.Seq != e.Seq-i || e.Pointer == IntPtr.Zero || p.Pointer != e.Pointer) continue;
                    trail += $" {p.Event}@{p.Frame}#{p.Id}({p.From}>{p.To})";
                    hits++;
                }
                Logger.Warn($"[RawTrace] {__exception.GetType().Name} frame={e.Frame} id={e.Id} dead={e.Dead} write={e.Own} previous={e.From} input={e.To} canvas={output} changed={changed} recent={trail}");
            }
        }
        catch { }
        return __exception;
    }
}
