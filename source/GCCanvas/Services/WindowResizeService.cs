using System;
using System.Runtime.InteropServices;
using UnityEngine;
using static GCCanvas.Services.WindowResizeNative;

namespace GCCanvas.Services;

internal static class WindowResizeService
{
    private const int ResizeStyles = WS_THICKFRAME | WS_MAXIMIZEBOX;
    private static readonly UIntPtr SubclassId = new(1u);
    private static readonly SubclassProc Callback = WindowProc;
    private static IntPtr _window;
    private static bool _active, _subclassed, _warned;
    private static nint _managedStyleApplied;
    private static long _nextCheck;
    private static WindowResizeMode _mode;

    private static bool Windowed => !Screen.fullScreen && Screen.fullScreenMode == FullScreenMode.Windowed;

    internal static void Initialize()
    {
        _active = true;
        _warned = false;
        Refresh();
    }

    internal static void Tick()
    {
        if (_active && Environment.TickCount64 >= _nextCheck) Refresh();
    }

    private static bool FindWindow()
    {
        if (_window != IntPtr.Zero && WindowTitleNative.IsGameWindow(_window)) return true;
        ForgetWindow();
        IntPtr found = IntPtr.Zero;
        foreach (var hwnd in WindowTitleNative.Enumerate())
        {
            if (!WindowTitleNative.IsGameWindow(hwnd)) continue;
            if (found != IntPtr.Zero) return false;
            found = hwnd;
        }
        _window = found;
        return found != IntPtr.Zero;
    }

    private static void ForgetWindow()
    {
        _window = IntPtr.Zero;
        _managedStyleApplied = 0;
        _subclassed = false;
        _mode = WindowResizeMode.Off;
    }

    internal static void Refresh()
    {
        if (!_active) return;
        _nextCheck = Environment.TickCount64 + 250;
        try
        {
            var mode = DialogueSettings.CurrentWindowResizeMode;
            if (mode == WindowResizeMode.Off && _window == IntPtr.Zero) return;
            if (!FindWindow()) return;
            nint style = GetWindowLongPtrW(_window, GWL_STYLE);
            if (!Windowed || (style & WS_CAPTION) == 0)
            {
                // Keep ownership for a return to windowed mode on this HWND.
                Detach();
                return;
            }
            if (mode == WindowResizeMode.Off)
            {
                Disable();
                return;
            }

            if (!_subclassed)
            {
                _subclassed = SetWindowSubclass(_window, Callback, SubclassId, UIntPtr.Zero);
                if (!_subclassed) return;
            }
            _mode = mode;
            nint missing = ResizeStyles & ~style;
            if (missing != 0 && SetWindowLongPtrW(_window, GWL_STYLE, style | missing) != 0)
            {
                _managedStyleApplied |= missing;
                FrameChanged();
            }
        }
        catch (Exception ex) { WarnOnce(ex); }
    }

    private static void FrameChanged() =>
        SetWindowPos(_window, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);

    internal static void RestoreIfMaximized()
    {
        try
        {
            if (_active && Windowed && FindWindow() &&
                (GetWindowLongPtrW(_window, GWL_STYLE) & WS_CAPTION) != 0 && IsZoomed(_window))
                ShowWindow(_window, SW_RESTORE);
        }
        catch (Exception ex) { WarnOnce(ex); }
    }

    private static void Disable()
    {
        _mode = WindowResizeMode.Off;
        RestoreIfMaximized();
        // Restore can synchronously change the style, including WS_MAXIMIZE.
        nint style = GetWindowLongPtrW(_window, GWL_STYLE);
        if (Windowed && (style & WS_CAPTION) != 0 && (style & _managedStyleApplied) != 0)
        {
            if (IsZoomed(_window) || SetWindowLongPtrW(_window, GWL_STYLE, style & ~_managedStyleApplied) == 0)
                return;
            FrameChanged();
        }
        Detach();
        if (!_subclassed) ForgetWindow();
    }

    private static void Detach()
    {
        _mode = WindowResizeMode.Off;
        if (_subclassed && RemoveWindowSubclass(_window, Callback, SubclassId)) _subclassed = false;
    }

    internal static void Shutdown()
    {
        if (!_active) return;
        try
        {
            if (_window != IntPtr.Zero && WindowTitleNative.IsGameWindow(_window))
            {
                if (Windowed && (GetWindowLongPtrW(_window, GWL_STYLE) & WS_CAPTION) != 0) Disable();
                if (_subclassed) Detach();
            }
        }
        catch (Exception ex) { WarnOnce(ex); }
        finally
        {
            _active = false;
            ForgetWindow();
        }
    }

    private static bool TryFrame(IntPtr hwnd, out int width, out int height)
    {
        width = height = 0;
        if (!GetWindowRect(hwnd, out var window) || !GetClientRect(hwnd, out var client)) return false;
        width = Math.Max(0, window.Right - window.Left - (client.Right - client.Left));
        height = Math.Max(0, window.Bottom - window.Top - (client.Bottom - client.Top));
        return true;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam,
        UIntPtr id, UIntPtr reference)
    {
        IntPtr result = IntPtr.Zero;
        bool forwarded = false;
        try
        {
            if (message == WM_NCDESTROY)
            {
                RemoveWindowSubclass(hwnd, Callback, id);
                if (hwnd == _window) ForgetWindow();
            }
            else if (hwnd == _window && _mode != WindowResizeMode.Off && lParam != IntPtr.Zero &&
                (message == WM_GETMINMAXINFO || message == WM_SIZING) && Windowed &&
                (GetWindowLongPtrW(hwnd, GWL_STYLE) & WS_CAPTION) != 0)
            {
                if (message == WM_GETMINMAXINFO)
                {
                    // Let Unity fill in monitor-specific maximize bounds first.
                    result = DefSubclassProc(hwnd, message, wParam, lParam);
                    forwarded = true;
                    if (TryFrame(hwnd, out int frameW, out int frameH))
                    {
                        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                        mmi.ptMinTrackSize.X = WindowResizeMath.MinClientWidth + frameW;
                        mmi.ptMinTrackSize.Y = WindowResizeMath.MinClientHeight + frameH;
                        Marshal.StructureToPtr(mmi, lParam, false);
                    }
                    return result;
                }
                if (_mode == WindowResizeMode.AspectRatio && !IsZoomed(hwnd) &&
                    TryFrame(hwnd, out int width, out int height))
                {
                    var rect = Marshal.PtrToStructure<WindowRect>(lParam);
                    WindowResizeMath.AdjustRectForAspectRatio((int)wParam, ref rect, width, height);
                    Marshal.StructureToPtr(rect, lParam, false);
                    return (IntPtr)1;
                }
            }
        }
        catch { }
        if (!forwarded)
        {
            try { result = DefSubclassProc(hwnd, message, wParam, lParam); }
            catch { }
        }
        return result;
    }

    private static void WarnOnce(Exception ex)
    {
        if (_warned) return;
        _warned = true;
        Plugin.Log?.LogWarning("[WindowResize] " + ex.Message);
    }
}
