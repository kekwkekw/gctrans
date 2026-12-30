using System;
using GCCanvas.Services;
using GCCanvas.Patches;
using UnityEngine;

namespace CanvasAndroidPortableTests
{
    internal static class FrameRateTests
    {
        internal static void Run()
        {
            FrameRateSettings.Configure(true, true);
            FrameRateSettings.NativeSettingsApplied();
            foreach (int hz in new[] { 60, 120, 60, 59, 59, 120 })
            {
                Screen.currentResolution = new Resolution(hz);
                Time.unscaledTime += 1.1f;
                FrameRateSettings.CheckDisplay();
                if (Application.targetFrameRate != 120 || Il2CppGc.GcOptionData.Calls != 1 ||
                    !FrameRateSettings.Hint(120).Contains($"{hz} Hz · 요청 120 FPS"))
                    throw new Exception($"Refresh rate fed back into target at {hz} Hz");
            }
            if (SettingsUiPatch.Refreshes != 5) throw new Exception("Unexpected refresh count");
            SettingsUiPatch.IsOpen = false;
            Screen.currentResolution = new Resolution(60);
            Time.unscaledTime += 1.1f;
            FrameRateSettings.CheckDisplay();
            if (SettingsUiPatch.Refreshes != 5) throw new Exception("Refreshed closed UI");
            if (FrameRateSettings.Resolve(240, 30, true, true) != 240 ||
                FrameRateSettings.Resolve(0, 15, true, true) != 15)
                throw new Exception("High request or native selection changed");
            FrameRateSettings.Configure(true, false);
            if (Application.targetFrameRate != 60) throw new Exception("Missing loading guard fallback");
            FrameRateSettings.Configure(false, false);
            if (Application.targetFrameRate != 30) throw new Exception("Native FPS not restored");
            Console.WriteLine("[PASS] Android adaptive refresh, loading guard and native restore");
        }
    }
}

// Only the game and Unity boundary is simulated. Both FrameRateSettings parts are linked.
namespace UnityEngine
{
    static class Application { public static int targetFrameRate = 30; }
    static class Time { public static float unscaledTime; }
    readonly record struct Resolution(int refreshRate);
    static class Screen { public static Resolution currentResolution = new(60); }
}
namespace GCCanvas.Services
{
    static class Config { public static class FrameRate { public static int Value => 120; } }
    static class DialogueSettings { public static DialogueEditSession Edit => null; }
}
namespace GCCanvas.Patches
{
    static class SettingsUiPatch
    {
        public static bool IsOpen = true;
        public static int Refreshes;
        public static void Refresh() => Refreshes++;
    }
}
namespace Il2CppGc
{
    static class GcOptionData
    {
        public static int Calls;
        public static void ChangeApplicationTargetFrameRate(int target)
        {
            Application.targetFrameRate = target;
            Calls++;
        }
    }
}
