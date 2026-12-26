using System;
using System.Globalization;

namespace GCCanvas.Services;

internal sealed class WindowTitleFpsCounter
{
    internal const long SampleIntervalMs = 500;
    private long _windowStartMs = long.MinValue;
    private int _frames;
    internal string CurrentSuffix { get; private set; }
    internal bool HasSample => CurrentSuffix != null;

    internal bool RecordFrame(long nowMs)
    {
        if (_windowStartMs == long.MinValue)
        {
            _windowStartMs = nowMs;
            _frames = 0;
            return false;
        }
        _frames++;
        long elapsedMs = nowMs - _windowStartMs;
        if (elapsedMs < 0)
        {
            _windowStartMs = nowMs;
            _frames = 0;
            return false;
        }
        if (elapsedMs < SampleIntervalMs) return false;
        double fps = Math.Clamp(_frames * 1000.0 / elapsedMs, 0.0, 999.9);
        string next = " · " + fps.ToString("0.0", CultureInfo.InvariantCulture) + " FPS";
        _windowStartMs = nowMs;
        _frames = 0;
        if (next == CurrentSuffix) return false;
        CurrentSuffix = next;
        return true;
    }

    internal void Reset()
    {
        _windowStartMs = long.MinValue;
        _frames = 0;
        CurrentSuffix = null;
    }
}

// Ownership belongs to one HWND and one edition. Seeing Korean text alone
// never grants permission to restore it, even if it matches our translation.
internal sealed class WindowTitleState
{
    private readonly string _original;
    private readonly string _korean;
    private string _lastWritten;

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

    private string Desired(bool enabled, string fpsSuffix)
    {
        string baseTitle = enabled ? _korean : _original;
        return string.IsNullOrEmpty(fpsSuffix) ? baseTitle : baseTitle + fpsSuffix;
    }

    internal string Replacement(string current, bool enabled, string fpsSuffix = null)
    {
        string target = Desired(enabled, fpsSuffix);
        if (current == _original || (_lastWritten != null && current == _lastWritten))
            return current == target ? null : target;
        _lastWritten = null;
        return null;
    }

    internal void Written(string title) => _lastWritten = title == _original ? null : title;
}

// Called only on the Unity thread. GameSystem.Awake may set the title after Load.
internal static class WindowTitleService
{
    private static bool _active, _warned;
    private static long _nextCheck, _startupUntil;
    private static IntPtr _window;
    private static WindowTitleState _state;
    private static readonly WindowTitleFpsCounter _fps = new();
    internal static Func<long> Now = static () => Environment.TickCount64;
    internal static Func<bool> ShowFpsProvider = static () => DialogueSettings.ShowFpsInTitleEnabled;

    private static bool ShowFps()
    {
        try { return ShowFpsProvider?.Invoke() == true; }
        catch { return false; }
    }

    internal static void Initialize()
    {
        _active = true;
        _warned = false;
        _fps.Reset();
        _startupUntil = Now() + 10000;
        Refresh();
    }

    internal static void Tick()
    {
        if (!_active) return;
        long now = Now();
        bool showFps = ShowFps();
        bool fpsChanged = false;
        if (showFps)
        {
            fpsChanged = _fps.RecordFrame(now);
        }
        else if (_fps.HasSample)
        {
            _fps.Reset();
            fpsChanged = true;
        }
        if (fpsChanged || now >= _nextCheck) Refresh();
    }

    internal static void Refresh()
    {
        if (!_active) return;
        long now = Now();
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
            bool showFps = ShowFps();
            if (!showFps) _fps.Reset();
            Apply(TranslationState.IsEnabled, showFps ? _fps.CurrentSuffix : null);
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

    private static void Apply(bool enabled, string fpsSuffix)
    {
        string current = WindowTitleNative.Read(_window);
        string target = _state.Replacement(current, enabled, fpsSuffix);
        if (target != null && WindowTitleNative.TrySet(_window, current, target))
            _state.Written(target);
    }

    internal static void Shutdown()
    {
        _active = false;
        _fps.Reset();
        try
        {
            if (_state != null && WindowTitleNative.IsGameWindow(_window)) Apply(false, null);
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
