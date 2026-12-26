using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace GCCanvas.Services;

/// <summary>
/// Raw AndroidJNI bridge to embedded GCCanvas.receipt.dex (kr.gccanvas.android.ReceiptBridge).
/// Tracks pending / queued / acknowledged / retryable_failure with bounded queue timeouts.
/// </summary>
internal static partial class ReceiptBridge
{
    private const string DexResource = "GCCanvas.receipt.dex";
    private const string JavaClassName = "kr.gccanvas.android.ReceiptBridge";

    private static readonly string ModuleId = typeof(AndroidCore).Module.ModuleVersionId.ToString("D");
    private static readonly ReceiptQueue Queue = new(ModInfo.Version, ModuleId);

    private static IntPtr _bridgeClass;

    internal static void SetCdnState(string cdnState) => Queue.SetCdnState(cdnState);

    internal static void Initialized(bool success) =>
        Queue.Initialized(success, Environment.TickCount64, InvokeReport, PollNativeStatus);

    internal static void Tick() =>
        Queue.Tick(Environment.TickCount64, InvokeReport, PollNativeStatus);

    internal static void Shutdown()
    {
        if (_bridgeClass != IntPtr.Zero)
        {
            try { AndroidJNI.DeleteGlobalRef(_bridgeClass); } catch { }
            _bridgeClass = IntPtr.Zero;
        }
        Queue.Shutdown();
    }

    private static string PollNativeStatus(string queued)
    {
        if (_bridgeClass == IntPtr.Zero)
            return "__err:bridge-disposed";

        bool frame = false;
        try
        {
            if (!TryPushLocalFrame(8))
                return null;
            frame = true;

            IntPtr method = AndroidJNI.GetStaticMethodID(_bridgeClass, "getLastState", "()Ljava/lang/String;");
            Check("getLastState method");
            IntPtr ret = AndroidJNI.CallStaticObjectMethod(_bridgeClass, method, Args());
            Check("getLastState");
            string state = ret != IntPtr.Zero ? AndroidJNI.GetStringUTFChars(ret) : "null";
            Check("getLastState decode");
            return state;
        }
        catch (Exception ex)
        {
            return "__err:poll-exception:" + ex.Message;
        }
        finally
        {
            if (frame) AndroidJNI.PopLocalFrame(IntPtr.Zero);
        }
    }

    private static bool InvokeReport(string payload)
    {
        bool frame = false;
        try
        {
            if (!TryPushLocalFrame(48))
                throw new InvalidOperationException("JNI local frame unavailable");
            frame = true;

            IntPtr player = AndroidJNI.FindClass("com/unity3d/player/UnityPlayer");
            Check("UnityPlayer");
            IntPtr field = AndroidJNI.GetStaticFieldID(player, "currentActivity", "Landroid/app/Activity;");
            Check("currentActivity field");
            IntPtr activity = AndroidJNI.GetStaticObjectField(player, field);
            Check("currentActivity");
            if (activity == IntPtr.Zero)
                throw new InvalidOperationException("Unity currentActivity is null");

            if (_bridgeClass == IntPtr.Zero)
                LoadBridgeClass(activity);

            IntPtr text = AndroidJNI.NewStringUTF(payload);
            Check("payload string");
            IntPtr fn = AndroidJNI.GetStaticMethodID(_bridgeClass, "report", "(Landroid/app/Activity;Ljava/lang/String;)V");
            Check("report method");
            AndroidJNI.CallStaticVoidMethod(_bridgeClass, fn, Args(activity, text));
            Check("report call");
            return true;
        }
        catch (Exception ex)
        {
            AndroidCore.Log?.Warning($"[GCCanvas] Receipt bridge unavailable: {ex.Message}");
            return false;
        }
        finally
        {
            if (frame) AndroidJNI.PopLocalFrame(IntPtr.Zero);
        }
    }

    private static void LoadBridgeClass(IntPtr activity)
    {
        IntPtr dir = CallObject(activity, "getCodeCacheDir", "()Ljava/io/File;");
        IntPtr pathObj = CallObject(dir, "getAbsolutePath", "()Ljava/lang/String;");
        string cacheDir = AndroidJNI.GetStringUTFChars(pathObj);
        Check("codeCacheDir path");

        using Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(DexResource)
            ?? throw new FileNotFoundException("Missing embedded DEX: " + DexResource);
        using var ms = new MemoryStream();
        resource.CopyTo(ms);
        string dexPath = InstallDexReadOnly(cacheDir, ms.ToArray());
        PruneOldDexFiles(cacheDir, Path.GetFileName(dexPath));

        IntPtr dexString = AndroidJNI.NewStringUTF(dexPath);
        Check("dex path string");
        IntPtr fileClass = AndroidJNI.FindClass("java/io/File");
        Check("File class");
        IntPtr fileCtor = AndroidJNI.GetMethodID(fileClass, "<init>", "(Ljava/lang/String;)V");
        Check("File ctor");
        IntPtr fileObj = AndroidJNI.NewObject(fileClass, fileCtor, Args(dexString));
        Check("File instance");

        // Enforce and verify read-only status (Android 14+ Safer Dynamic Code Loading).
        IntPtr ro = AndroidJNI.GetMethodID(fileClass, "setReadOnly", "()Z");
        Check("setReadOnly method");
        bool roOk = AndroidJNI.CallBooleanMethod(fileObj, ro, Args());
        Check("setReadOnly");
        IntPtr canWrite = AndroidJNI.GetMethodID(fileClass, "canWrite", "()Z");
        Check("canWrite method");
        bool writable = AndroidJNI.CallBooleanMethod(fileObj, canWrite, Args());
        Check("canWrite");
        if (!roOk && writable)
            throw new InvalidOperationException("DEX file remains writable after setReadOnly");

        IntPtr parentLoader = CallObject(activity, "getClassLoader", "()Ljava/lang/ClassLoader;");
        IntPtr loaderClass = AndroidJNI.FindClass("dalvik/system/DexClassLoader");
        Check("DexClassLoader");
        IntPtr loaderCtor = AndroidJNI.GetMethodID(loaderClass, "<init>", "(Ljava/lang/String;Ljava/lang/String;Ljava/lang/String;Ljava/lang/ClassLoader;)V");
        Check("DexClassLoader ctor");
        IntPtr loader = AndroidJNI.NewObject(loaderClass, loaderCtor, Args(dexString, pathObj, IntPtr.Zero, parentLoader));
        Check("DexClassLoader instance");

        IntPtr className = AndroidJNI.NewStringUTF(JavaClassName);
        Check("bridge class name");
        IntPtr cls = CallObject(loader, "loadClass", "(Ljava/lang/String;)Ljava/lang/Class;", className);
        _bridgeClass = AndroidJNI.NewGlobalRef(cls);
        Check("bridge global ref");
    }

    private static string InstallDexReadOnly(string directory, byte[] data)
    {
        string hash = Convert.ToHexString(SHA256.HashData(data));
        string target = Path.Combine(directory, "gccanvas-receipt-" + hash[..16] + ".dex");
        if (FileMatches(target, hash))
            return target;

        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                fs.Write(data, 0, data.Length);
            if (!FileMatches(temp, hash))
                throw new InvalidDataException("DEX staging hash mismatch");
            // Apply read-only permissions before atomic rename so the final path is never published writable.
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead);
            else
                File.SetAttributes(temp, FileAttributes.ReadOnly);
            File.Move(temp, target, true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                try
                {
                    if (!OperatingSystem.IsWindows())
                        File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    else
                        File.SetAttributes(temp, FileAttributes.Normal);
                    File.Delete(temp);
                }
                catch { }
            }
        }
        return target;
    }

    private static bool FileMatches(string path, string expectedHash)
    {
        if (!File.Exists(path)) return false;
        using FileStream fs = File.OpenRead(path);
        return string.Equals(Convert.ToHexString(SHA256.HashData(fs)), expectedHash, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryPushLocalFrame(int capacity)
    {
        if (AndroidJNI.PushLocalFrame(capacity) == 0)
            return true;
        // JNI spec: PushLocalFrame failure leaves a pending OutOfMemoryError.
        if (AndroidJNI.ExceptionOccurred() != IntPtr.Zero)
            AndroidJNI.ExceptionClear();
        return false;
    }

    private static void Check(string operation)
    {
        if (AndroidJNI.ExceptionOccurred() == IntPtr.Zero) return;
        AndroidJNI.ExceptionDescribe();
        AndroidJNI.ExceptionClear();
        throw new InvalidOperationException("JNI failed: " + operation);
    }

    private static Il2CppStructArray<jvalue> Args(params IntPtr[] values)
    {
        var args = new jvalue[values.Length];
        for (int i = 0; i < values.Length; i++)
            args[i] = new jvalue { l = values[i] };
        return new Il2CppStructArray<jvalue>(args);
    }

    private static IntPtr CallObject(IntPtr obj, string name, string sig, params IntPtr[] values)
    {
        IntPtr cls = AndroidJNI.GetObjectClass(obj);
        Check(name + " class");
        IntPtr method = AndroidJNI.GetMethodID(cls, name, sig);
        Check(name + " method");
        IntPtr value = AndroidJNI.CallObjectMethod(obj, method, Args(values));
        Check(name);
        return value;
    }
}
