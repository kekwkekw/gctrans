using System;

namespace GCCanvas.Services;

// Ownership belongs to one HWND and one edition. Seeing Korean text alone
// never grants permission to restore it, even if it matches our translation.
internal sealed class WindowTitleState
{
    private readonly string _original;
    private readonly string _korean;
    private bool _applied;

    private WindowTitleState(string original, string korean)
    {
        _original = original;
        _korean = korean;
    }

    internal static WindowTitleState FromOriginal(string title) => title switch
    {
        "ガールズクリエイションR -少女藝術綺譚-" => new(title, "걸즈 크리에이션R -소녀예술기담-"),
        "ガールズクリエイション -少女藝術綺譚-" => new(title, "걸즈 크리에이션 -소녀예술기담-"),
        _ => null
    };

    internal string Replacement(string current, bool enabled)
    {
        if (current == _korean) return _applied && !enabled ? _original : null;
        _applied = false;
        return enabled && current == _original ? _korean : null;
    }

    internal void Written(string title) => _applied = title == _korean;
}

// Called only on the Unity thread. GameSystem.Awake may set the title after Load.
internal static class WindowTitleService
{
    private static bool _active, _warned;
    private static long _nextCheck, _startupUntil;
    private static IntPtr _window;
    private static WindowTitleState _state;

    internal static void Initialize()
    {
        _active = true;
        _warned = false;
        _startupUntil = Environment.TickCount64 + 10000;
        Refresh();
    }

    internal static void Tick()
    {
        if (_active && Environment.TickCount64 >= _nextCheck) Refresh();
    }

    internal static void Refresh()
    {
        if (!_active) return;
        long now = Environment.TickCount64;
        _nextCheck = now + 1500;
        try
        {
            if (_state == null || !WindowTitleNative.IsGameWindow(_window))
            {
                _state = null;
                _window = IntPtr.Zero;
                if (!TryBind())
                {
                    if (now < _startupUntil) _nextCheck = now + 250;
                    return;
                }
            }
            Apply(TranslationState.IsEnabled);
        }
        catch (Exception ex) { WarnOnce(ex); }
    }

    private static bool TryBind()
    {
        IntPtr found = IntPtr.Zero;
        WindowTitleState state = null;
        foreach (IntPtr window in WindowTitleNative.Enumerate())
        {
            if (!WindowTitleNative.IsGameWindow(window)) continue;
            var candidate = WindowTitleState.FromOriginal(WindowTitleNative.Read(window));
            if (candidate == null) continue;
            if (state != null) return false; // Ambiguous during a window transition.
            found = window;
            state = candidate;
        }
        _window = found;
        _state = state;
        return state != null;
    }

    private static void Apply(bool enabled)
    {
        string current = WindowTitleNative.Read(_window);
        string target = _state.Replacement(current, enabled);
        if (target != null && WindowTitleNative.TrySet(_window, current, target))
            _state.Written(target);
    }

    internal static void Shutdown()
    {
        _active = false;
        try
        {
            if (_state != null && WindowTitleNative.IsGameWindow(_window)) Apply(false);
        }
        catch (Exception ex) { WarnOnce(ex); }
        finally
        {
            _window = IntPtr.Zero;
            _state = null;
        }
    }

    private static void WarnOnce(Exception ex)
    {
        if (_warned) return;
        _warned = true;
        Plugin.Log?.LogWarning("[WindowTitle] " + ex.Message);
    }
}
