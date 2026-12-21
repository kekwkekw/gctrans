using System;

namespace GCCanvas;

/// <summary>
/// Platform-agnostic logger facade matching PC GCCanvas.Logger so linked shared Services compile unmodified
/// in both GCCanvas.Android and offline unit tests.
/// </summary>
public static class Logger
{
    public static Action<string> InfoSink;
    public static Action<string> WarnSink;
    public static Action<string> ErrorSink;

    public static void Info(string msg) => InfoSink?.Invoke(msg);
    public static void Warn(string msg) => WarnSink?.Invoke(msg);
    public static void Error(string msg) => ErrorSink?.Invoke(msg);
}
