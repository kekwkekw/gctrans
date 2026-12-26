namespace GCCanvas.Services;

// Simulate only the Win32 boundary. The updater and language changes use the real service.
internal static class WindowTitleNative
{
    internal static readonly Dictionary<IntPtr, string> Windows = new();
    internal static bool Fail, RejectWrite;
    internal static int Writes;

    internal static IEnumerable<IntPtr> Enumerate() =>
        Fail ? throw new InvalidOperationException("Simulated Win32 failure") : Windows.Keys;
    internal static bool IsGameWindow(IntPtr window) => Windows.ContainsKey(window);
    internal static string Read(IntPtr window) => Windows[window];
    internal static bool TrySet(IntPtr window, string expected, string target)
    {
        if (RejectWrite || Windows[window] != expected) return false;
        Windows[window] = target;
        Writes++;
        return true;
    }
}

internal static class WindowTitleServiceTests
{
    internal const string Japanese = "ガールズクリエイションR -少女藝術綺譚-";
    internal const string Korean = "걸즈 크리에이션R -소녀예술기담-";

    internal static void Run(Action<bool, string> check)
    {
        var windows = WindowTitleNative.Windows;
        foreach (var (jp, ko) in new[] { (Japanese, Korean),
            ("ガールズクリエイション -少女藝術綺譚-", "걸즈 크리에이션 -소녀예술기담-") })
        {
            windows[1] = jp;
            WindowTitleService.Initialize();
            check(windows[1] == ko, "Translate the exact original for each edition");
            int writes = WindowTitleNative.Writes;
            WindowTitleService.Refresh();
            check(WindowTitleNative.Writes == writes, "Do not rewrite an unchanged title");
            windows[1] = jp;
            WindowTitleService.Refresh();
            check(windows[1] == ko, "Recover after the game resets the title");
            WindowTitleService.Shutdown();
            check(windows[1] == jp, "Unload restores the captured original");
            WindowTitleService.Refresh();
            check(windows[1] == jp, "Refresh after shutdown is inert");
        }

        foreach (string foreign in new[] { "", Japanese + " ", "Another plugin", Korean })
        {
            windows[1] = foreign;
            WindowTitleService.Initialize();
            WindowTitleService.Shutdown();
            check(windows[1] == foreign, "Never claim an unrecognized or pretranslated title");
        }

        windows[1] = "Unity";
        WindowTitleService.Initialize();
        windows[1] = Japanese;
        windows[2] = Japanese;
        WindowTitleService.Refresh();
        check(windows[1] == Japanese && windows[2] == Japanese, "Wait for an unambiguous game window");
        windows.Remove(2);
        WindowTitleService.Refresh();
        check(windows[1] == Korean, "Discover a delayed GameSystem title");
        windows.Remove(1);
        windows[2] = Japanese;
        WindowTitleService.Refresh();
        check(windows[2] == Korean, "Bind a recreated HWND from its own original");
        windows[2] = "External title";
        WindowTitleService.Refresh();
        check(windows[2] == "External title", "External changes take priority");
        windows[2] = Korean;
        WindowTitleService.Shutdown();
        check(windows[2] == Korean, "Do not reclaim a translation after external changes");
        windows.Clear();

        windows[1] = Japanese;
        WindowTitleNative.RejectWrite = true;
        WindowTitleService.Initialize();
        WindowTitleNative.RejectWrite = false;
        windows[1] = Korean;
        WindowTitleService.Shutdown();
        check(windows[1] == Korean, "A failed write cannot grant ownership");

        int warnings = Plugin.Log.Warnings.Count;
        WindowTitleNative.Fail = true;
        WindowTitleService.Initialize();
        WindowTitleService.Refresh();
        WindowTitleNative.Fail = false;
        WindowTitleService.Shutdown();
        check(Plugin.Log.Warnings.Count == warnings + 1, "Repeated native failures warn once");
        windows.Clear();

        // Real-time FPS title display tests
        long fakeNow = 10000;
        bool showFps = true;
        WindowTitleService.Now = () => fakeNow;
        WindowTitleService.ShowFpsProvider = () => showFps;
        try
        {
            windows[1] = Japanese;
            WindowTitleService.Initialize();
            check(windows[1] == Korean, "Initial title avoids 0.0 FPS flicker before first sample");
            WindowTitleService.Tick(); // initializes sample start at 10000
            for (int f = 0; f < 30; f++)
            {
                fakeNow = 10000 + (f + 1) * 500 / 30;
                WindowTitleService.Tick();
            }
            check(windows[1] == Korean + " · 60.0 FPS", "Title appends 60.0 FPS after 500ms window: " + windows[1]);
            int writesAfter60 = WindowTitleNative.Writes;
            for (int f = 0; f < 30; f++)
            {
                fakeNow = 10500 + (f + 1) * 500 / 30;
                WindowTitleService.Tick();
            }
            check(WindowTitleNative.Writes == writesAfter60, "Unchanged 60.0 FPS does not rewrite Win32 title");
            // 120 frames in 500ms -> 240.0 FPS
            for (int f = 0; f < 120; f++)
            {
                fakeNow = 11000 + (f + 1) * 500 / 120;
                WindowTitleService.Tick();
            }
            check(windows[1] == Korean + " · 240.0 FPS", "Title updates to 240.0 FPS: " + windows[1]);
            // F2 toggle to JP keeps FPS display on the Japanese title
            TranslationState.ToggleSession();
            check(windows[1] == Japanese + " · 240.0 FPS", "JP title retains FPS suffix: " + windows[1]);
            TranslationState.ToggleSession();
            check(windows[1] == Korean + " · 240.0 FPS", "KO title restores with FPS suffix: " + windows[1]);
            // Turning ShowFpsInTitle off strips suffix immediately
            showFps = false;
            WindowTitleService.Refresh();
            check(windows[1] == Korean, "Disabling FPS display strips suffix immediately: " + windows[1]);
            // Turning back on resumes after next 500ms sample
            showFps = true;
            fakeNow = 12000;
            WindowTitleService.Tick();
            for (int f = 0; f < 60; f++)
            {
                fakeNow = 12000 + (f + 1) * 500 / 60;
                WindowTitleService.Tick();
            }
            check(windows[1] == Korean + " · 120.0 FPS", "Re-enabled FPS display resumes cleanly: " + windows[1]);
            // Shutdown restores exact Japanese original without FPS suffix
            WindowTitleService.Shutdown();
            check(windows[1] == Japanese, "Shutdown strips FPS and restores exact Japanese title: " + windows[1]);
            // External title override during FPS display yields ownership
            windows[1] = Japanese;
            WindowTitleService.Initialize();
            WindowTitleService.Tick();
            for (int f = 0; f < 30; f++) { fakeNow += 17; WindowTitleService.Tick(); }
            check(windows[1].StartsWith(Korean + " · "), "Expected active FPS title");
            windows[1] = "External tool title";
            fakeNow += 600;
            WindowTitleService.Tick();
            check(windows[1] == "External tool title", "External title override yields FPS ownership");
            WindowTitleService.Shutdown();
            check(windows[1] == "External tool title", "Shutdown does not overwrite external title");
            windows.Clear();
        }
        finally
        {
            WindowTitleService.Now = static () => Environment.TickCount64;
            WindowTitleService.ShowFpsProvider = static () => DialogueSettings.ShowFpsInTitleEnabled;
        }
        Console.WriteLine("PASS window title mapping, FPS display, ownership, recreation, shutdown and failure handling");
    }
}
