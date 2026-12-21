using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Tomlet;
using Tomlet.Models;

namespace GCCanvas;

internal static class SettingsFile
{
    internal const string SectionName = "GCCanvas";

    internal static TomlDocument Read(string path) =>
        File.Exists(path) ? TomlParser.ParseFile(path) : TomlDocument.CreateEmpty();

    internal static bool TryRead(string path, out TomlDocument document, out string error)
    {
        error = null;
        if (!File.Exists(path))
        {
            document = TomlDocument.CreateEmpty();
            return true;
        }
        try
        {
            document = TomlParser.ParseFile(path);
            return true;
        }
        catch (Exception ex)
        {
            document = TomlDocument.CreateEmpty();
            error = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    internal static TomlValue ReadEntry(TomlDocument document, string key)
    {
        if (document == null) return null;
        if (document.TryGetValue(SectionName, out TomlValue sectionVal) && sectionVal is TomlTable sectionTable &&
            sectionTable.TryGetValue(key, out TomlValue nested) && nested is not TomlTable)
        {
            return nested;
        }
        // Backward-compatible fallback for flat root keys, never consuming foreign TOML tables (e.g. [Translation]).
        if (document.TryGetValue(key, out TomlValue rootVal) && rootVal is not TomlTable)
            return rootVal;
        return null;
    }

    internal static void WriteEntries(TomlDocument document, IEnumerable<(string Key, TomlValue Value)> entries)
    {
        TomlTable section;
        if (document.TryGetValue(SectionName, out TomlValue existing) && existing is TomlTable existingTable)
        {
            section = existingTable;
        }
        else
        {
            section = new TomlTable();
            document.PutValue(SectionName, section, false);
        }

        foreach (var (key, value) in entries)
        {
            section.PutValue(key, value, false);
            // Clean up legacy flat root duplicates only when they are NOT foreign TOML tables.
            if (document.TryGetValue(key, out TomlValue rootVal) && rootVal is not TomlTable)
                document.Entries.Remove(key);
        }
    }

    // Preserve any malformed settings file under a unique non-overwriting backup
    // before replacing settings.cfg. Throws if backup creation fails so the
    // caller aborts replacement and rolls back in-memory settings.
    internal static string BackupMalformedFile(string path)
    {
        string baseBackup = path + ".corrupt.bak";
        if (!File.Exists(baseBackup))
        {
            File.Copy(path, baseBackup, overwrite: false);
            return baseBackup;
        }

        string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff");
        for (int i = 0; i < 100; i++)
        {
            string candidate = $"{path}.corrupt.{stamp}.{i}.bak";
            try
            {
                File.Copy(path, candidate, overwrite: false);
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                continue;
            }
        }
        throw new IOException("Unable to allocate unique backup path for malformed settings: " + path);
    }

    internal static string CommitEntries(
        string path,
        IEnumerable<(string Key, TomlValue Value)> entries,
        out string parseError)
    {
        string backupPath = null;
        TomlDocument document;
        if (TryRead(path, out TomlDocument existing, out parseError))
        {
            document = existing;
        }
        else
        {
            if (File.Exists(path))
                backupPath = BackupMalformedFile(path);
            document = TomlDocument.CreateEmpty();
        }

        WriteEntries(document, entries);
        SaveAtomic(path, document);
        return backupPath;
    }

    // A failed write or rename must reach DialogueSettings.Commit so it can
    // restore every preference and keep the unsaved preview editable.
    internal static void SaveAtomic(string path, TomlDocument document)
    {
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(document.SerializedValue));
                stream.Flush(true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
