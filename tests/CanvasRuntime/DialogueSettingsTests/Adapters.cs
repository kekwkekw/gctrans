using BepInEx.Configuration;

// Real BepInEx configuration and production service; only Unity rendering/toasts are adapters.
namespace GCCanvas
{
    public static class Plugin
    {
        public static ConfigFile ConfigFile;
        public static TestLog Log = new();
        public static TestTrans Trans = new();
    }
    public sealed class TestTrans
    {
        public void Tick() { }
        public int EnsureLoadedCalls;
        public void EnsureLoaded() => EnsureLoadedCalls++;
    }
    public sealed class TestLog
    {
        public readonly List<string> Errors = new();
        public readonly List<string> Warnings = new();
        public void LogInfo(string value) { }
        public void LogWarning(string value) => Warnings.Add(value);
        public void LogError(string value) => Errors.Add(value);
    }
}
namespace UnityEngine
{
    public static class ColorUtility
    {
        public static bool TryParseHtmlString(string hex, out Color color) { color = Color.white; return true; }
    }
    public class MonoBehaviour { }
    public static class Application { public static int targetFrameRate = 30; }
}
namespace Gc
{
    public static class GcOptionData
    {
        public static readonly List<int> Calls = new();
        public static void ChangeApplicationTargetFrameRate(int value)
        {
            Calls.Add(value);
            UnityEngine.Application.targetFrameRate = value;
        }
    }
}
namespace GCCanvas.Services
{
    internal static class TranslationDiagnostics { internal static bool Enabled; }
    public static class AlphaController
    {
        public static float ClampAlpha(float value) => DialogueEditSession.Normalize(value);
    }

}
namespace GCCanvas.Patches
{
    public static class SettingsUiPatch
    {
        public static int LifetimeChecks;
        public static Action OnCheckLifetime;
        public static void Refresh() { }
        public static void CheckLifetime() { LifetimeChecks++; OnCheckLifetime?.Invoke(); }
    }
    public static class VisualPatch
    {
        public static float Normal, Cg;
        public static void ApplyBackgrounds(float normal, float cg) { Normal = normal; Cg = cg; }
    }
    public static class ImagePatch
    {
        public static int Ticks;
        public static void Tick() => Ticks++;
    }
    public static class UiPatch
    {
        public static int RefreshCalls;
        public static void RefreshActiveTexts() => RefreshCalls++;
    }
    public static class TranslationPatch
    {
        public static bool LastKorean = true;
        public static int RefreshCalls;
        public static void RefreshActiveNovel(bool korean) { LastKorean = korean; RefreshCalls++; }
    }
}
namespace GCCanvas
{
    public static class NotificationService
    {
        public static void Tick() {} public static int Errors, Infos;
        public static void Language(bool korean) => Infos++;
        public static void Error(string title, string text) => Errors++;
        public static void Info(string title, string text) => Infos++;
    }
}

namespace GCCanvas.Patches { public static class GlossaryPatch { public static void Refresh(bool korean) { } } public static class MessageRevealerPatch { public static void Refresh(bool korean) { } } }

namespace GCCanvas.Services { internal static class FontService { internal static bool Ready = true; public static void Tick() {} } }
