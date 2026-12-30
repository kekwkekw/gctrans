using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;

namespace GCCanvas.Services;

public static class ConfigFileSnapshot
{
    // BepInEx saves directly to ConfigFilePath. Serialize a sibling copy first so
    // failed writes or sharing violations cannot truncate the live configuration.
    public static void SaveAtomic(ConfigFile file)
    {
        string path = file.ConfigFilePath;
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // Loading the existing copy lets BepInEx retain unbound keys as orphaned entries.
            // If the live file was deleted externally, recreate it from bound entries instead of failing.
            if (File.Exists(path)) File.Copy(path, temp);
            var metadata = (BepInPlugin)Attribute.GetCustomAttribute(typeof(Plugin), typeof(BepInPlugin));
            var staged = new ConfigFile(temp, false, metadata)
            {
                SaveOnConfigSet = false,
                GenerateSettingDescriptions = file.GenerateSettingDescriptions
            };
            void Copy<T>(ConfigEntry<T> entry) =>
                staged.Bind(entry.Definition, (T)entry.DefaultValue, entry.Description).Value = entry.Value;

            foreach (var entry in file.Values)
            {
                switch (entry)
                {
                    case ConfigEntry<WindowResizeMode> mode: Copy(mode); break;
                    case ConfigEntry<bool> flag: Copy(flag); break;
                    case ConfigEntry<int> integer: Copy(integer); break;
                    case ConfigEntry<float> number: Copy(number); break;
                    case ConfigEntry<string> text: Copy(text); break;
                    case ConfigEntry<string[]> list: Copy(list); break;
                }
            }
            staged.Save();
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
