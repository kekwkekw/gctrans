using System;

namespace GCCanvas.Services;

internal readonly record struct DialogueSettingsSnapshot(
    float Normal,
    float Cg,
    bool ModifyText,
    bool AutoReadability,
    int FrameRate,
    bool Translation);

/// <summary>
/// Pure C# transactional commit coordinator for OptionPopup dialogue settings.
/// Guarantees atomic persistence or full 6-field rollback while preserving dirty edit state.
/// </summary>
internal static class DialogueSettingsCommitter
{
    internal static bool Commit(
        DialogueEditSession edit,
        Func<DialogueSettingsSnapshot> readCurrent,
        Action<DialogueSettingsSnapshot> writeCurrent,
        Action saveAtomic,
        Action<bool> onSaved,
        Action<Exception> onError,
        Action onFinally)
    {
        if (edit == null || !edit.IsDirty) return true;
        DialogueSettingsSnapshot prior = readCurrent();
        bool changeDefault = edit.TranslationEnabled != edit.SavedTranslationEnabled;
        var next = new DialogueSettingsSnapshot(
            edit.Normal,
            edit.Cg,
            edit.Readability != ReadabilityMode.Off,
            edit.Readability == ReadabilityMode.Auto,
            edit.FrameRate,
            changeDefault ? edit.TranslationEnabled : prior.Translation);
        bool persisted = false;
        try
        {
            writeCurrent(next);
            saveAtomic();
            persisted = true;
            edit.Accept();
        }
        catch (Exception ex)
        {
            if (!persisted)
                writeCurrent(prior);
            onError?.Invoke(ex);
            onFinally?.Invoke();
            return false;
        }

        try
        {
            onSaved?.Invoke(changeDefault);
        }
        catch (Exception ex)
        {
            // Persistence and edit.Accept() already succeeded; never roll back
            // in-memory values to a stale snapshot if a post-save toast/log throws.
            Logger.Warn("[DialogueSettings] Post-save callback failed: " + ex.Message);
        }
        finally
        {
            onFinally?.Invoke();
        }
        return true;
    }
}
