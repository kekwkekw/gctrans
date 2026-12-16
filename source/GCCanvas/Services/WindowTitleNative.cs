using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace GCCanvas.Services;

internal static class WindowTitleNative
{
    private const uint GW_OWNER = 4;
    private delegate bool EnumWindowsProc(IntPtr window, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(IntPtr window, StringBuilder buffer, int capacity);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetWindowTextLengthW(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetWindowTextW(IntPtr window, StringBuilder buffer, int capacity);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool SetWindowTextW(IntPtr window, string title);

    internal static List<IntPtr> Enumerate()
    {
        var windows = new List<IntPtr>();
        if (!EnumWindows((window, _) => { windows.Add(window); return true; }, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return windows;
    }

    internal static bool IsGameWindow(IntPtr window)
    {
        if (GetWindowThreadProcessId(window, out uint pid) == 0 || pid != Environment.ProcessId ||
            !IsWindow(window) || GetWindow(window, GW_OWNER) != IntPtr.Zero) return false;
        var name = new StringBuilder(64);
        return GetClassNameW(window, name, name.Capacity) > 0 && name.ToString() == "UnityWndClass";
    }

    internal static string Read(IntPtr window)
    {
        int length = GetWindowTextLengthW(window);
        if (length is <= 0 or > 128) return null;
        // Leave room for one extra character so a growing title cannot match by truncation.
        var title = new StringBuilder(length + 2);
        return GetWindowTextW(window, title, title.Capacity) == length ? title.ToString() : null;
    }

    internal static bool TrySet(IntPtr window, string expected, string target)
    {
        if (!IsGameWindow(window) || Read(window) != expected) return false;
        if (!SetWindowTextW(window, target)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return true;
    }
}
