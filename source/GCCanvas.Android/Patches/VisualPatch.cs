using Il2CppDMM.OLG.Unity.Extensions.Novel;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
using GCCanvas.Services;

namespace GCCanvas.Patches;

[HarmonyPatch]
public static class VisualPatch
{
	private sealed class Backgrounds
	{
		public EventMessage Owner;
		public readonly List<Image> Normal = new();
		public readonly List<Image> Cg = new();
	}
	private sealed class TrackedAlpha
	{
		public Image Image;
		public float OriginalAlpha;
		public float LastAppliedAlpha;
	}
	private static readonly Dictionary<int, Backgrounds> BackgroundOwners = new();
	private static readonly Dictionary<int, TrackedAlpha> OriginalAlphas = new();

	public static void ApplyBackgrounds(float normal, float cg)
	{
		var expired = new List<int>();
		float clampedNormal = AlphaController.ClampAlpha(normal);
		float clampedCg = AlphaController.ClampAlpha(cg);
		foreach (var pair in BackgroundOwners)
		{
			var frames = pair.Value;
			if (frames.Owner == null) { expired.Add(pair.Key); continue; }
			foreach (var image in frames.Normal) ApplyTrackedAlpha(image, clampedNormal);
			foreach (var image in frames.Cg) ApplyTrackedAlpha(image, clampedCg);
		}
		foreach (var id in expired) BackgroundOwners.Remove(id);
		if (expired.Count > 0 || OriginalAlphas.Count > 256) PruneDeadAlphas();
	}

	private static void PruneDeadAlphas()
	{
		foreach (var pair in new List<KeyValuePair<int, TrackedAlpha>>(OriginalAlphas))
			if (pair.Value.Image == null) OriginalAlphas.Remove(pair.Key);
	}

	public static void ClearBackgrounds()
	{
		foreach (var pair in OriginalAlphas)
		{
			var entry = pair.Value;
			if (entry.Image == null) continue;
			try
			{
				if (Mathf.Approximately(((Graphic)entry.Image).color.a, entry.LastAppliedAlpha))
					ApplyImageAlpha(entry.Image, entry.OriginalAlpha);
			}
			catch { /* Destroyed native image during teardown. */ }
		}
		OriginalAlphas.Clear();
		BackgroundOwners.Clear();
	}

	private static void TrackOriginalAlpha(Image image)
	{
		if (image == null) return;
		int id = image.GetInstanceID();
		if (OriginalAlphas.TryGetValue(id, out var existing))
		{
			if (existing.Image == image) return;
		}
		float current = ((Graphic)image).color.a;
		OriginalAlphas[id] = new TrackedAlpha { Image = image, OriginalAlpha = current, LastAppliedAlpha = current };
	}

	private static void ApplyTrackedAlpha(Image image, float alpha)
	{
		if (image == null) return;
		ApplyImageAlpha(image, alpha);
		int id = image.GetInstanceID();
		if (OriginalAlphas.TryGetValue(id, out var entry) && entry.Image == image)
			entry.LastAppliedAlpha = alpha;
	}

	private static void ApplyImageAlpha(Image image, float alpha)
	{
		if (!((Object)(object)image == (Object)null))
		{
			Color color = ((Graphic)image).color;
			color.a = alpha;
			((Graphic)image).color = color;
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch(typeof(EventMessage), "Init")]
	public static void SaveTextBackground(EventMessage __instance)
	{
		if (__instance == null) return;
		var frames = new Backgrounds { Owner = __instance };
		foreach (var image in __instance.GetComponentsInChildren<Image>(true))
		{
			// The CG frame also owns a BaseName image. Classify by frame ancestry
			// so changing normal opacity cannot change the CG speaker background.
			string frame = FindFrame(image.transform, __instance.transform);
			if (frame == "NormalFrame" && (image.name == "Normal" || image.name == "BaseName")) { TrackOriginalAlpha(image); frames.Normal.Add(image); }
			else if (frame == "CgModeFrame" && (image.name == "MessageWindow" || image.name == "BaseName")) { TrackOriginalAlpha(image); frames.Cg.Add(image); }
		}
		bool first = !BackgroundOwners.TryGetValue(__instance.GetInstanceID(), out var prior)
			|| prior.Normal.Count != frames.Normal.Count || prior.Cg.Count != frames.Cg.Count;
		BackgroundOwners[__instance.GetInstanceID()] = frames;
		if (first)
		{
			Plugin.Log.LogInfo($"[Opacity] Bound message {__instance.GetInstanceID()}: normal={frames.Normal.Count}, cg={frames.Cg.Count}");
			foreach (var image in frames.Normal) Plugin.Log.LogInfo("[Opacity] Normal target: " + ImagePath(image.transform));
			foreach (var image in frames.Cg) Plugin.Log.LogInfo("[Opacity] CG target: " + ImagePath(image.transform));
		}
		DialogueSettings.Apply();
	}

	private static string FindFrame(Transform transform, Transform owner)
	{
		while (transform != null && transform != owner)
		{
			if (transform.name == "NormalFrame" || transform.name == "CgModeFrame") return transform.name;
			transform = transform.parent;
		}
		return null;
	}

	private static string ImagePath(Transform transform)
	{
		var path = transform.name;
		for (int i = 0; i < 8 && transform.parent != null; i++)
		{ transform = transform.parent; path = transform.name + "/" + path; }
		return path;
	}

	[HarmonyPostfix, HarmonyPatch(typeof(EventMessage), "OnEnable")]
	public static void BackgroundEnabled(EventMessage __instance) => SaveTextBackground(__instance);
	[HarmonyPostfix, HarmonyPatch(typeof(EventMessage), "ChangeParentFrameType")]
	public static void ParentFrameChanged(EventMessage __instance) => SaveTextBackground(__instance);
	[HarmonyPostfix, HarmonyPatch(typeof(EventMessage), "ChangeFrameType")]
	public static void FrameChanged(EventMessage __instance) => SaveTextBackground(__instance);
}
