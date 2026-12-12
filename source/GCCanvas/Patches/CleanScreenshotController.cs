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
    private static bool _capturing;

    public static void Tick(bool textInputFocused)
    {
        if (_capturing || textInputFocused || !Config.ScreenshotHotkeyEnabled.Value) return;
        if (!Input.GetKeyDown(KeyCode.F12)) return;
        if (Plugin.Instance == null) return;

        _capturing = true;
        NotificationService.Hide(true);
        try { Plugin.Instance.StartCoroutine(CollectionExtensions.WrapToIl2Cpp(CaptureRoutine())); }
        catch { NotificationService.Hide(false); _capturing = false; throw; }
    }

    private static IEnumerator CaptureRoutine()
    {
        CanvasGroup windowRoot = null;
        CanvasGroup titleRoot = null;
        float prevWindowAlpha = 1f;
        float prevTitleAlpha = 1f;
        bool hidWindow = false;
        bool hidTitle = false;

        try
        {

        try
        {
            var control = BaseEventControl._Instance_k__BackingField;
            if (control != null && control.isActiveAndEnabled && control.basicObject != null)
            {
                windowRoot = control.basicObject.windowRoot;
                if (windowRoot != null && windowRoot.alpha > 0f)
                {
                    prevWindowAlpha = windowRoot.alpha;
                    windowRoot.alpha = 0f;
                    hidWindow = true;
                }
                titleRoot = control.basicObject.titleRoot;
                if (titleRoot != null && titleRoot.alpha > 0f)
                {
                    prevTitleAlpha = titleRoot.alpha;
                    titleRoot.alpha = 0f;
                    hidTitle = true;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("[Screenshot] UI hide setup failed: " + ex.Message);
        }

        yield return new WaitForEndOfFrame();

        Texture2D texture = null;
        byte[] png = null;
        try
        {
            texture = ScreenCapture.CaptureScreenshotAsTexture();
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
            if (hidWindow && windowRoot != null) windowRoot.alpha = prevWindowAlpha;
            if (hidTitle && titleRoot != null) titleRoot.alpha = prevTitleAlpha;
            NotificationService.Hide(false); _capturing = false;
        }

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
            if (hidWindow && windowRoot != null && windowRoot.alpha == 0f) windowRoot.alpha = prevWindowAlpha;
            if (hidTitle && titleRoot != null && titleRoot.alpha == 0f) titleRoot.alpha = prevTitleAlpha;
            NotificationService.Hide(false); _capturing = false;
        }
    }
}
