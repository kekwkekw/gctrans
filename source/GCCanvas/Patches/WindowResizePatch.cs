using System;
using System.Collections.Generic;
using GCCanvas.Services;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace GCCanvas.Patches;

[HarmonyPatch]
internal static class WindowResizePatch
{
    private static bool _explicitNativeEdit;
    private static InertToggle _clicked;
    // A custom size has no native radio selection. Unity would otherwise select
    // preset zero again when the screen tab is re-enabled.
    private static ToggleGroup _customGroup;

    internal static void ReleaseGroup()
    {
        if (_customGroup != null) _customGroup.allowSwitchOff = false;
        _customGroup = null;
    }
    private static readonly Dictionary<int, ScreenSizeOptionArea> Areas = new();
    private static readonly List<(InertToggle Toggle, UnityAction<bool> Listener)> Listeners = new();

    private static bool Windowed => !Screen.fullScreen && Screen.fullScreenMode == FullScreenMode.Windowed;

    private static bool IsCustomWindowedSize() =>
        DialogueSettings.CurrentWindowResizeMode != WindowResizeMode.Off && Windowed &&
        (Screen.width, Screen.height) is not ((1024, 768) or (1280, 720) or (1600, 900)
            or (1920, 1080) or (2560, 1440));

    // onValueChanged also fires during native synchronization and group deselection.
    // Only accept an event from the toggle currently processing a pointer click.
    [HarmonyPrefix, HarmonyPatch(typeof(InertToggle), nameof(InertToggle.OnPointerClick))]
    private static void BeginClick(InertToggle __instance, out InertToggle __state)
    {
        __state = _clicked;
        _clicked = __instance;
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(InertToggle), nameof(InertToggle.OnPointerClick))]
    private static void EndClick(InertToggle __state) => _clicked = __state;

    private static void Listen(InertToggle toggle)
    {
        if (toggle == null) return;
        UnityAction<bool> listener = (UnityAction<bool>)(Action<bool>)(_ =>
        {
            if (_clicked != toggle) return;
            _explicitNativeEdit = true;
            ReleaseGroup();
        });
        toggle.onValueChanged.AddListener(listener);
        Listeners.Add((toggle, listener));
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ScreenSizeOptionArea), nameof(ScreenSizeOptionArea.SetUp))]
    private static void SetUp(ScreenSizeOptionArea __instance)
    {
        _explicitNativeEdit = false;
        SyncWindowMode(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ScreenSizeOptionArea), nameof(ScreenSizeOptionArea.SyncWindowMode))]
    private static void SyncWindowMode(ScreenSizeOptionArea __instance)
    {
        int id = __instance.GetInstanceID();
        var resolutions = __instance._resolutions;
        if (resolutions == null) return;
        if (!Areas.TryGetValue(id, out var area) || area == null)
        {
            foreach (var pair in Areas)
                if (pair.Value == null) Areas.Remove(pair.Key);
            Listeners.RemoveAll(pair => pair.Toggle == null);
            Listen(__instance._fullScreen);
            Listen(__instance._windowScreen);
            for (int i = 0; i < resolutions.Count; i++) Listen(resolutions[i]);
            Areas[id] = __instance;
        }

        if (_explicitNativeEdit || !IsCustomWindowedSize())
        {
            ReleaseGroup();
            return;
        }
        for (int i = 0; i < resolutions.Count; i++)
        {
            var toggle = resolutions[i];
            if (toggle == null) continue;
            var group = toggle.group;
            if (group != null && !group.allowSwitchOff)
            {
                ReleaseGroup();
                _customGroup = group;
                group.allowSwitchOff = true;
            }
            if (toggle.isOn) toggle.SetIsOnWithoutNotify(false);
        }
        // The native IsValueChanged compares both fields BEFORE IsScreenMatch.
        // Keep the last native preset while the window has no matching preset.
        if (__instance._isWindow && __instance._isWindowPrev)
            __instance._currentResolution = __instance._currentResolutionPrev;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ScreenSizeOptionArea), nameof(ScreenSizeOptionArea.IsScreenMatch))]
    private static void IsScreenMatch(ref bool __result)
    {
        if (!_explicitNativeEdit && IsCustomWindowedSize()) __result = true;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ScreenSizeOptionArea), nameof(ScreenSizeOptionArea.Apply))]
    private static bool BeforeApply()
    {
        if (!_explicitNativeEdit) return !IsCustomWindowedSize();
        WindowResizeService.RestoreIfMaximized();
        return true;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ScreenSizeOptionArea), nameof(ScreenSizeOptionArea.Apply))]
    private static void AfterApply()
    {
        _explicitNativeEdit = false;
        WindowResizeService.Refresh();
    }

    [HarmonyPrefix, HarmonyPatch(typeof(GameSystem), nameof(GameSystem.InitializeScreen))]
    private static bool InitializeScreen()
    {
        if (DialogueSettings.CurrentWindowResizeMode == WindowResizeMode.Off || !Windowed) return true;
        int width = Screen.width, height = Screen.height;
        if (width < WindowResizeMath.MinClientWidth || height < WindowResizeMath.MinClientHeight ||
            (width >= 1024 && height >= 720)) return true;
        foreach (string arg in Environment.GetCommandLineArgs())
        {
            string key = arg.Split('=', 2)[0];
            if (key.Equals("-screen-width", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("-screen-height", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    internal static void Clear()
    {
        _explicitNativeEdit = false;
        ReleaseGroup();
        _clicked = null;
        foreach (var (toggle, listener) in Listeners)
            if (toggle != null) toggle.onValueChanged.RemoveListener(listener);
        Listeners.Clear();
        Areas.Clear();
    }
}
