using System;
using System.Collections.Generic;
using DMM.OLG.Unity.Extensions.Novel;
using Gc;
using GCCanvas.Services;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace GCCanvas.Patches;

// Intercept only the active Novel wheel sample. Other native keyboard actions stay in the game.
// Standalone MemoryViewerLightPopup additionally supports wheel zoom.
[HarmonyPatch]
public static class CgZoomController
{
    private sealed class TargetState
    {
        public RectTransform Rect;
        public Vector3 BaseScale;
        public Vector2 BasePosition;
    }

    private const float MinZoom = 1f;
    private const float MaxZoom = 3.5f;
    private const float ZoomFactor = 1.15f;


    private static readonly List<TargetState> Targets = new();
    private static UnityEngine.Object _owner;
    private static float _zoom = 1f;
    private static int _lastScreenWidth, _lastScreenHeight;
    private static Vector2 _pan;
    private static readonly CgDragGesture Drag = new();
    private static Vector2 _dragStartMouse;
    private static Vector2 _dragStartPan;

    private static MemoryViewerLightPopup _memoryViewer;
    private static MemoryViewerLightPopup _dismissalOwner;
    private static Il2CppSystem.Collections.Generic.List<GameObject> _tapRoots;
    private static bool _closeButtonEnabled;
    private static GameObject _memoryInputShield;
    [ThreadStatic] private static ScriptObjectManager _reading;
    [ThreadStatic] private static bool _forwarding;
    private static readonly WheelGesture Wheel = new();
    private static EventBasicParameter _pressOwner;
    private static int _pointerId;
    private static bool _cancelled;
    private static bool _observedWheel;

    // Never skip the native input handler: it also owns Space, A and arrow keys.
    [HarmonyPrefix, HarmonyPatch(typeof(ScriptObjectManager), nameof(ScriptObjectManager.GetInputKeyForTextMessage))]
    public static void EnterInput(ScriptObjectManager __instance, out ScriptObjectManager __state)
    {
        __state = _reading;
        _reading = __instance;
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(ScriptObjectManager), nameof(ScriptObjectManager.GetInputKeyForTextMessage))]
    public static void LeaveInput(ScriptObjectManager __state) => _reading = __state;

    [HarmonyPostfix, HarmonyPatch(typeof(Input), nameof(Input.GetAxis), new[] { typeof(string) })]
    public static void ReadWheel(string __0, ref float __result)
    {
        var reader = _reading;
        if (ReferenceEquals(reader, null) || __0 != "Mouse ScrollWheel") return;
        _reading = null; // only the first axis sample of this scoped call
        if (Mathf.Abs(__result) <= 0.01f || !PatchManager.ZoomReady) return;
        try
        {
            var novel = reader.BaseEvent;
            if (novel == null || reader.IsVisiblePopup() || reader.IsMessageWindowForceClosing ||
                novel != ResolveActiveOwner() || !AllowNovel(novel.basicObject)) return;
            if (_owner != novel) { Reset(); _owner = novel; }
            EnsureTargets(novel);
            if (!Targets.Exists(t => t.Rect != null && t.Rect.gameObject.activeInHierarchy)) return;
            float amount = Wheel.Consume(Time.frameCount, ref __result);
            if (amount != 0) Zoom(amount);
            if (!_observedWheel) { _observedWheel = true; Logger.Info("[CG] Native Novel wheel route active"); }
        }
        catch (Exception ex) { Logger.Warn("[CG] Wheel skipped: " + ex.Message); }
    }

    private static bool AllowNovel(EventBasicParameter basic)
    {
        if (basic == null || !Application.isFocused || !Config.CgZoomEnabled.Value ||
            SettingsUiPatch.IsOpen || HotkeyAndQolController.IsTextInputFocused() ||
            (AdvLogController.Instance != null && AdvLogController.Instance.IsVisibleLog)) return false;
        var select = basic.eventSelect;
        return select == null || select._selectList == null || select._selectList.Count == 0;
    }

    public static bool IsZoomed => _zoom > 1.001f;

    [HarmonyPostfix]
    [HarmonyPatch(typeof(MemoryViewerLightPopup), "OnLoadComplete")]
    public static void TrackMemoryViewer(MemoryViewerLightPopup __instance)
    {
        _memoryViewer = __instance;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(MemoryViewerLightPopup), "Close")]
    public static bool UntrackMemoryViewer(MemoryViewerLightPopup __instance)
    {
        if (_owner == __instance && BlockDragRelease()) return false;
        if (_memoryViewer == __instance)
        {
            if (_owner == __instance) Reset();
            _memoryViewer = null;
        }
        return true;
    }

    // OnOutSide duplicates Close natively instead of calling Close(), bypassing UntrackMemoryViewer.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(MemoryViewerLightPopup), nameof(MemoryViewerLightPopup.OnOutSide))]
    public static bool UntrackMemoryViewerOutside(MemoryViewerLightPopup __instance) =>
        UntrackMemoryViewer(__instance);

    [HarmonyPrefix]
    [HarmonyPatch(typeof(MemoryViewerLightPopup), nameof(MemoryViewerLightPopup.ChangeImage))]
    public static void BeforeMemoryImageChange(MemoryViewerLightPopup __instance)
    {
        if (_owner == __instance) Reset();
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(ScriptObjectManager), "Create")]
    public static void OnNovelCreate() => Reset();

    // Prevent left-drag panning a zoomed CG from accidentally advancing dialogue on mouse-up.
    [HarmonyPrefix, HarmonyPatch(typeof(EventBasicParameter), nameof(EventBasicParameter.OnPointerDown))]
    public static bool Down(EventBasicParameter __instance, PointerEventData __0)
    {
        if (_forwarding || __0 == null || __0.button != PointerEventData.InputButton.Left) return true;
        _pressOwner = null;
        if (!IsZoomed || _owner is not BaseEventControl owner || owner.basicObject != __instance ||
            owner != ResolveActiveOwner() || !AllowNovel(__instance)) return true;
        _pressOwner = __instance;
        _pointerId = __0.pointerId;
        _cancelled = false;
        _dragStartMouse = __0.position;
        _dragStartPan = _pan;
        Drag.Begin(_dragStartMouse.x, _dragStartMouse.y);
        // Native Down immediately advances and arms hold-to-skip.
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(EventBasicParameter), nameof(EventBasicParameter.OnPointerUp))]
    public static bool Up(EventBasicParameter __instance, PointerEventData __0)
    {
        if (_forwarding || __0 == null || __0.button != PointerEventData.InputButton.Left ||
            _pressOwner != __instance || _pointerId != __0.pointerId) return true;
        _pressOwner = null;
        try
        {
            if (_cancelled || !IsZoomed || _owner is not BaseEventControl owner ||
                owner.basicObject != __instance || owner != ResolveActiveOwner() || !AllowNovel(__instance)) return false;
            if (Drag.Observe(__0.position.x, __0.position.y))
            {
                _pan = _dragStartPan + (__0.position - _dragStartMouse);
                ApplyTransform();
                return false;
            }
            _forwarding = true;
            __instance.OnPointerDown(__0);
            return __instance != null && owner != null && owner == ResolveActiveOwner() && owner.basicObject == __instance;
        }
        finally { _forwarding = false; Drag.Reset(); }
    }

    public static void Tick(bool textInputFocused)
    {
        int width = Screen.width, height = Screen.height;
        if (IsZoomed && (width != _lastScreenWidth || height != _lastScreenHeight)) ResetTransformOnly();
        _lastScreenWidth = width;
        _lastScreenHeight = height;
        if (textInputFocused || !Application.isFocused) { EndDrag(); return; }
        if (!Config.CgZoomEnabled.Value)
        {
            if (IsZoomed || Targets.Count > 0) Reset();
            return;
        }

        // Do not intercept scroll/drag while Options or Backlog popup is open.
        if (SettingsUiPatch.IsOpen || (AdvLogController.Instance != null && AdvLogController.Instance.IsVisibleLog))
        {
            EndDrag();
            return;
        }

        var activeOwner = ResolveActiveOwner();
        if (activeOwner == null)
        {
            if (_owner != null || Targets.Count > 0) Reset();
            return;
        }

        if (_owner != activeOwner)
        {
            Reset();
            _owner = activeOwner;
        }

        if (IsZoomed && activeOwner is MemoryViewerLightPopup memory && Input.GetKeyDown(KeyCode.Escape))
        {
            Reset();
            memory.Close();
            return;
        }

        // Reset shortcut: Middle mouse button or R key (when zoomed).
        if (IsZoomed && (Input.GetMouseButtonDown(2) || (!textInputFocused && Input.GetKeyDown(KeyCode.R))))
        {
            ResetTransformOnly();
            return;
        }

        // Novel input is sampled inside the native handler. The memory popup has no such handler.
        float scroll = activeOwner is MemoryViewerLightPopup ? Input.mouseScrollDelta.y : 0f;
        if (!textInputFocused)
        {
            if (Input.GetKeyDown(KeyCode.KeypadPlus)) scroll += 1f;
            if (Input.GetKeyDown(KeyCode.KeypadMinus)) scroll -= 1f;
        }
        if (scroll != 0f) Zoom(scroll);
        if (!IsZoomed)
        {
            EndDrag();
            return;
        }

        if (!Drag.Active)
        {
            if (activeOwner is MemoryViewerLightPopup && Input.GetMouseButtonDown(0))
            {
                _dragStartMouse = Input.mousePosition;
                _dragStartPan = _pan;
                Drag.Begin(_dragStartMouse.x, _dragStartMouse.y);
            }
        }
        else
        {
            UpdateDragPosition();
            if (activeOwner is MemoryViewerLightPopup && !Input.GetMouseButton(0))
            {
                Drag.Release(Input.mousePosition.x, Input.mousePosition.y, Time.frameCount);
            }
        }
    }

    private static void Zoom(float scroll)
    {
        if (Mathf.Abs(scroll) > 0.01f)
        {
            EnsureTargets(_owner);
            if (Targets.Count > 0)
            {
                float oldZoom = _zoom;
                float nextZoom = scroll > 0f ? oldZoom * ZoomFactor : oldZoom / ZoomFactor;
                if (nextZoom <= 1.03f)
                {
                    ResetTransformOnly();
                }
                else
                {
                    nextZoom = Mathf.Clamp(nextZoom, MinZoom, MaxZoom);
                    if (!Mathf.Approximately(nextZoom, oldZoom))
                    {
                        Vector2 screenCenter = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                        Vector2 cursorFromCenter = (Vector2)Input.mousePosition - screenCenter;
                        float ratio = nextZoom / oldZoom;
                        _pan = (_pan - cursorFromCenter) * ratio + cursorFromCenter;
                        _zoom = nextZoom;
                        ApplyTransform();
                    }
                }
            }
        }

        // Left-drag pan while zoomed (Right-click stays free for native UI hide).
    }

    private static void UpdateDragPosition()
    {
        var mouse = Input.mousePosition;
        if (Drag.Observe(mouse.x, mouse.y))
        {
            _pan = _dragStartPan + ((Vector2)mouse - _dragStartMouse);
            ApplyTransform();
        }
    }

    private static bool BlockDragRelease()
    {
        // Native pointer-up/Close can run before this MonoBehaviour's Update.
        // Observe the release position here too, so that last-frame movement is
        // neither lost nor treated as a click that closes/advances the scene.
        if (IsZoomed && Drag.Active) UpdateDragPosition();
        return Drag.BlockRelease(Input.mousePosition.x, Input.mousePosition.y, Time.frameCount);
    }

    private static void EndDrag()
    {
        if (_pressOwner != null) _cancelled = true;
        Drag.Reset();
    }

    private static UnityEngine.Object ResolveActiveOwner()
    {
        if (_memoryViewer != null && _memoryViewer.isActiveAndEnabled)
            return _memoryViewer;

        var novel = BaseEventControl._Instance_k__BackingField;
        if (novel != null && novel.isActiveAndEnabled && novel.basicObject != null)
            return novel;

        return null;
    }

    private static void EnsureTargets(UnityEngine.Object owner)
    {
        if (Targets.Count > 0)
        {
            Targets.RemoveAll(t => t.Rect == null);
            if (Targets.Count > 0) return;
        }

        var candidates = new List<RectTransform>();
        if (owner is BaseEventControl novel && novel.basicObject != null)
        {
            var basic = novel.basicObject;
            var windowRoot = basic.windowRoot != null ? basic.windowRoot.transform : null;
            var titleRoot = basic.titleRoot != null ? basic.titleRoot.transform : null;

            AddCandidate(candidates, basic.backGroundImage?.rectTransform, windowRoot, titleRoot);
            AddCandidate(candidates, basic.imageRoot?.TryCast<RectTransform>(), windowRoot, titleRoot);
            AddCandidate(candidates, novel.multiViewPlayer?.transform?.TryCast<RectTransform>(), windowRoot, titleRoot);
        }
        else if (owner is MemoryViewerLightPopup viewer)
        {
            foreach (var raw in viewer.GetComponentsInChildren<RawImage>(true))
            {
                if (raw == null || !raw.isActiveAndEnabled) continue;
                var rt = raw.rectTransform;
                if (rt != null && rt.rect.width >= 400f && rt.rect.height >= 250f && !ContainsRect(candidates, rt))
                {
                    candidates.Add(rt);
                }
            }
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            var rt = candidates[i];
            if (IsDescendantOfAny(rt.transform, candidates, i)) continue;
            Targets.Add(new TargetState
            {
                Rect = rt,
                BaseScale = rt.localScale,
                BasePosition = rt.anchoredPosition
            });
        }
    }

    private static bool ContainsRect(List<RectTransform> list, RectTransform rt)
    {
        if (rt == null) return false;
        int id = rt.GetInstanceID();
        for (int i = 0; i < list.Count; i++)
            if (list[i] != null && list[i].GetInstanceID() == id) return true;
        return false;
    }

    private static void AddCandidate(List<RectTransform> list, RectTransform rt, Transform excludeA, Transform excludeB)
    {
        if (rt == null) return;
        if (excludeA != null && rt.transform.IsChildOf(excludeA)) return;
        if (excludeB != null && rt.transform.IsChildOf(excludeB)) return;
        if (!ContainsRect(list, rt)) list.Add(rt);
    }

    private static bool IsDescendantOfAny(Transform target, List<RectTransform> candidates, int selfIndex)
    {
        for (int i = 0; i < candidates.Count; i++)
        {
            if (i == selfIndex) continue;
            var other = candidates[i];
            if (other != null && target.IsChildOf(other.transform)) return true;
        }
        return false;
    }

    private static void ApplyTransform()
    {
        if (IsZoomed && _owner is MemoryViewerLightPopup viewer) SuppressMemoryDismissal(viewer);
        float maxX = Mathf.Max(0f, Screen.width * 0.5f * (_zoom - 1f));
        float maxY = Mathf.Max(0f, Screen.height * 0.5f * (_zoom - 1f));
        _pan.x = Mathf.Clamp(_pan.x, -maxX, maxX);
        _pan.y = Mathf.Clamp(_pan.y, -maxY, maxY);

        for (int i = 0; i < Targets.Count; i++)
        {
            var t = Targets[i];
            if (t.Rect == null) continue;
            float scaleFactor = 1f;
            var canvas = t.Rect.GetComponentInParent<Canvas>();
            if (canvas != null && canvas.scaleFactor > 0.01f) scaleFactor = canvas.scaleFactor;

            t.Rect.localScale = t.BaseScale * _zoom;
            t.Rect.anchoredPosition = t.BasePosition + (_pan / scaleFactor);
        }
    }

    private static void ResetTransformOnly()
    {
        try { RestoreMemoryDismissal(); }
        catch (Exception ex) { Plugin.Log.LogWarning("[CgZoom] Dismissal restore skipped: " + ex.Message); }
        _zoom = 1f;
        _pan = Vector2.zero;
        EndDrag();
        for (int i = 0; i < Targets.Count; i++)
        {
            var t = Targets[i];
            if (t.Rect == null) continue;
            try
            {
                t.Rect.localScale = t.BaseScale;
                t.Rect.anchoredPosition = t.BasePosition;
            }
            catch { /* Destroyed target during scene unload. */ }
        }
    }

    private static void SuppressMemoryDismissal(MemoryViewerLightPopup viewer)
    {
        if (_dismissalOwner == viewer) return;
        RestoreMemoryDismissal();
        _dismissalOwner = viewer;
        _tapRoots = new Il2CppSystem.Collections.Generic.List<GameObject>();
        var previousRoots = viewer.EnableTapObjectRoots;
        if (previousRoots != null)
            for (int i = 0; i < previousRoots.Count; i++) _tapRoots.Add(previousRoots[i]);
        _closeButtonEnabled = viewer._closeButton != null && viewer._closeButton.enabled;
        if (viewer._closeButton != null) viewer._closeButton.enabled = false;
        // An enabled, empty Button receives the image's pointer events. Merely
        // disabling the native close button lets the raycast fall through to the
        // detail popup, which the game's outside-tap controller treats as close.
        _memoryInputShield = new GameObject("GCCanvas_CgPanInput");
        var rect = _memoryInputShield.AddComponent<RectTransform>();
        rect.SetParent(viewer.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        var image = _memoryInputShield.AddComponent<Image>();
        image.color = Color.clear;
        image.raycastTarget = true;
        var button = _memoryInputShield.AddComponent<Button>();
        button.targetGraphic = image;
        button.transition = Selectable.Transition.None;
        rect.SetAsLastSibling();
        // Native outside-tap and button callbacks may inline Close(). Keep taps
        // inside this popup while zoomed, without patching global input/buttons.
        var roots = new Il2CppSystem.Collections.Generic.List<GameObject>();
        roots.Add(viewer.gameObject);
        viewer.SetEnableTapObjectRoots(roots.Cast<Il2CppSystem.Collections.Generic.IEnumerable<GameObject>>());
    }

    private static void RestoreMemoryDismissal()
    {
        if (_memoryInputShield != null)
        {
            _memoryInputShield.SetActive(false);
            UnityEngine.Object.Destroy(_memoryInputShield);
            _memoryInputShield = null;
        }
        try
        {
            if (_dismissalOwner != null)
            {
                if (_dismissalOwner._closeButton != null) _dismissalOwner._closeButton.enabled = _closeButtonEnabled;
                _dismissalOwner.SetEnableTapObjectRoots(_tapRoots?.Cast<Il2CppSystem.Collections.Generic.IEnumerable<GameObject>>());
            }
        }
        finally
        {
            _dismissalOwner = null;
            _tapRoots = null;
        }
    }

    public static void Reset()
    {
        ResetTransformOnly();
        Targets.Clear();
        // Retain _pressOwner with _cancelled=true across operational resets so an already-suppressed
        // pointer-down still absorbs its matching pointer-up instead of leaking a stray click.
        if (_pressOwner != null) _cancelled = true;
        Drag.Reset();
        _owner = null;
        Wheel.Reset();
    }

    public static void Clear()
    {
        Reset();
        _pressOwner = null;
        _cancelled = false;
        _memoryViewer = null;
        _reading = null;
    }
}
