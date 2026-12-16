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
        Console.WriteLine("PASS window title mapping, ownership, recreation, shutdown and failure handling");
    }
}
