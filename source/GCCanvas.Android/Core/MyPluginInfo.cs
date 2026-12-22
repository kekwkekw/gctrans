using System.Reflection;

[assembly: AssemblyCompany("GCCanvas contributors")]
[assembly: AssemblyProduct("GCCanvas")]
[assembly: AssemblyTitle("GCCanvas")]
[assembly: AssemblyVersion("1.0.11.0")]
[assembly: AssemblyFileVersion("1.0.11.0")]
[assembly: AssemblyInformationalVersion("1.0.11")]

namespace GCCanvas;

/// <summary>
/// Product identity contract matching PC GCCanvas 1.0.11 so shared Services (EditionFormat,
/// TranslationCache) compile byte-for-byte unmodified on Android.
/// </summary>
public static class MyPluginInfo
{
    public const string PLUGIN_NAME = "GCCanvas";
    public const string PLUGIN_GUID = "io.github.kekwkekw.gccanvas";
    public const string PLUGIN_VERSION = "1.0.11";
    public const string Build = "1.0.11-android";
    public const string Origin = "https://raw.githubusercontent.com/kekwkekw/gctrans";
    public const string Channel = "https://raw.githubusercontent.com/kekwkekw/gctrans/data-stable";
}
