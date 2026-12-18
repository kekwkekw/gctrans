using System;
using System.Collections;
using System.IO;
using BepInEx;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using DMM.OLG.Unity.Extensions.Novel;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GCCanvas.Patches;

// F12 clean screenshot: temporarily hides Novel/CG dialogue UI for 1 frame,
// captures a PNG into <GameRoot>/Screenshots, restores UI immediately, and shows a toast.
public static class CleanScreenshotController
{
    private const int WatchdogFrames = 30;
    private static bool _capturing;
    private static long _activeToken;
    private static int _captureStartFrame;
    private static Coroutine _activeCoroutine;
    private static CanvasGroup _activeWindowRoot;
    private static CanvasGroup _activeTitleRoot;
    private static float _savedWindowAlpha = 1f;
    private static float _savedTitleAlpha = 1f;
    private static bool _hidWindow;
    private static bool _hidTitle;

    public static void Tick(bool textInputFocused)
    {
        if (_capturing)
        {
            if (unchecked(Time.frameCount - _captureStartFrame) >= WatchdogFrames)
            {
                Plugin.Log.LogWarning("[Screenshot] Watchdog forced UI restore after stalled capture");
                ForceRestore();
            }
            return;
        }
        if (textInputFocused || !Config.ScreenshotHotkeyEnabled.Value) return;
        if (!Input.GetKeyDown(KeyCode.F12)) return;
        if (Plugin.Instance == null) return;

        long token = ++_activeToken;
        _capturing = true;
        _captureStartFrame = Time.frameCount;
        try { NotificationService.Hide(true); } catch { /* ignore notification hide error */ }
        try { _activeCoroutine = Plugin.Instance.StartCoroutine(CollectionExtensions.WrapToIl2Cpp(CaptureRoutine(token))); }
        catch (Exception ex)
        {
            Plugin.Log.LogError("[Screenshot] StartCoroutine failed: " + ex.Message);
            ForceRestore(token);
        }
    }

    public static void ForceRestore() => ForceRestore(expectedToken: 0);

    private static void ForceRestore(long expectedToken)
    {
        // A stale coroutine invalidated by watchdog or uninstall must never touch a newer capture.
        if (expectedToken != 0 && expectedToken != _activeToken) return;
        if (expectedToken == 0)
        {
            ++_activeToken;
            if (_activeCoroutine != null && Plugin.Instance != null)
            {
                try { Plugin.Instance.StopCoroutine(_activeCoroutine); }
                catch { /* ignore coroutine stop errors during teardown */ }
            }
        }
        _activeCoroutine = null;
        if (_hidWindow)
        {
            try
            {
                if (_activeWindowRoot != null && Mathf.Approximately(_activeWindowRoot.alpha, 0f))
                    _activeWindowRoot.alpha = _savedWindowAlpha;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[Screenshot] Window restore failed: " + ex.Message); }
            _hidWindow = false;
            _activeWindowRoot = null;
        }
        if (_hidTitle)
        {
            try
            {
                if (_activeTitleRoot != null && Mathf.Approximately(_activeTitleRoot.alpha, 0f))
                    _activeTitleRoot.alpha = _savedTitleAlpha;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("[Screenshot] Title restore failed: " + ex.Message); }
            _hidTitle = false;
            _activeTitleRoot = null;
        }
        try { NotificationService.Hide(false); }
        catch (Exception ex) { Plugin.Log.LogWarning("[Screenshot] Notification restore failed: " + ex.Message); }
        _capturing = false;
    }

    private static IEnumerator CaptureRoutine(long token)
    {
        try
        {
            if (token != _activeToken) yield break;
            BaseEventControl control = null;
            try
            {
                control = BaseEventControl._Instance_k__BackingField;
                if (control != null && control.isActiveAndEnabled && control.basicObject != null)
                {
                    try
                    {
                        var windowRoot = control.basicObject.windowRoot;
                        if (windowRoot != null && windowRoot.alpha > 0f)
                        {
                            _activeWindowRoot = windowRoot;
                            _savedWindowAlpha = windowRoot.alpha;
                            windowRoot.alpha = 0f;
                            _hidWindow = true;
                        }
                    }
                    catch (Exception ex) { Plugin.Log.LogWarning("[Screenshot] Window hide failed: " + ex.Message); }

                    try
                    {
                        var titleRoot = control.basicObject.titleRoot;
                        if (titleRoot != null && titleRoot.alpha > 0f)
                        {
                            _activeTitleRoot = titleRoot;
                            _savedTitleAlpha = titleRoot.alpha;
                            titleRoot.alpha = 0f;
                            _hidTitle = true;
                        }
                    }
                    catch (Exception ex) { Plugin.Log.LogWarning("[Screenshot] Title hide failed: " + ex.Message); }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("[Screenshot] UI hide setup failed: " + ex.Message);
            }

            yield return new WaitForEndOfFrame();

            // Abort immediately if watchdog or uninstall invalidated this capture while yielding.
            if (token != _activeToken) yield break;

            Texture2D texture = null;
            byte[] png = null;
            try
            {
                texture = ScreenCapture.CaptureScreenshotAsTexture();
                // Restore hidden UI immediately after grabbing pixels, before PNG encoding.
                ForceRestore(token);
                if (texture != null)
                {
                    png = ImageConversion.EncodeToPNG(texture);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Screenshot] Capture failed: " + ex.Message);
            }
            finally
            {
                if (texture != null) Object.Destroy(texture);
                ForceRestore(token);
            }

            if (token != _activeToken) yield break;

            if (png == null || png.Length == 0)
            {
                NotificationService.Error("스크린샷", "스크린샷 캡처에 실패했습니다.");
                yield break;
            }

            try
            {
                string dir = Path.Combine(Paths.GameRootPath, "Screenshots");
                Directory.CreateDirectory(dir);
                string fileName = $"GC_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png";
                string fullPath = Path.Combine(dir, fileName);
                File.WriteAllBytes(fullPath, png);
                Plugin.Log.LogInfo("[Screenshot] Saved: " + fullPath);
                NotificationService.Info("스크린샷 (F12)", "저장됨: Screenshots/" + fileName);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("[Screenshot] Save failed: " + ex.Message);
                NotificationService.Error("스크린샷", "파일 저장에 실패했습니다.");
            }
        }
        finally
        {
            ForceRestore(token);
        }
    }
}
