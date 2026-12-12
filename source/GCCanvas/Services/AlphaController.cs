using UnityEngine;
using UnityEngine.UI;

namespace GCCanvas.Services;

public static class AlphaController
{
	public static float ClampAlpha(float value)
	{
		return DialogueEditSession.Normalize(value);
	}

	public static void ApplyAlpha(float alpha, params Image[] images)
	{
		foreach (Image val in images)
		{
			if (!((Object)(object)val == (Object)null))
			{
				Color color = ((Graphic)val).color;
				color.a = alpha;
				((Graphic)val).color = color;
			}
		}
	}
}
