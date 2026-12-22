using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Actions;

/// <summary>Reads and writes user preferences in %LocalAppData%\Actions\settings.json.</summary>
/// <remarks>
/// Values come back trimmed and in lower case. Compare and parse them without case.
/// </remarks>
internal static class UserSettings
{
    static string? SettingsPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
            return Path.Combine(appData, "Actions", "settings.json");
        var root = AppPaths.ProjectRoot() ?? AppContext.BaseDirectory;
        return Path.Combine(root, ".settings.json");
    }

    public static string? LoadSavedShortcut() => ReadSetting("shortcut");

    public static void SaveShortcut(string shortcutId) => WriteSetting("shortcut", shortcutId);

    public static bool LoadAutoListen() => !string.Equals(ReadSetting("autoListen"), "false", StringComparison.OrdinalIgnoreCase);

    public static void SaveAutoListen(bool enabled) => WriteSetting("autoListen", enabled ? "true" : "false");

    public static bool LoadDoubleAltEnabled() => !string.Equals(ReadSetting("doubleAltEnabled"), "false", StringComparison.OrdinalIgnoreCase);

    public static void SaveDoubleAltEnabled(bool enabled) => WriteSetting("doubleAltEnabled", enabled ? "true" : "false");

    public static bool ShowFiles => !string.Equals(ReadSetting("showFiles"), "false", StringComparison.OrdinalIgnoreCase);
    public static void SaveShowFiles(bool value) => WriteSetting("showFiles", value ? "true" : "false");
    public static string LoadPins() => ReadSetting("pins") ?? "";
    public static void SavePins(string ids) => WriteSetting("pins", ids);

    public static string LoadVoiceModel() => ReadSetting("voiceModel") ?? "base";

    public static void SaveVoiceModel(string modelId) => WriteSetting("voiceModel", modelId);

    public static string? LoadSearchEngine() => ReadSetting("searchEngine");

    public static void SaveSearchEngine(string engineId) => WriteSetting("searchEngine", engineId);

    public static int LoadMicDeviceIndex() =>
        int.TryParse(ReadSetting("micDevice"), out int idx) ? idx : -1;

    public static void SaveMicDeviceIndex(int deviceId) => WriteSetting("micDevice", deviceId.ToString());

    public static string? LoadTheme() => ReadSetting("theme");

    public static void SaveTheme(string theme) => WriteSetting("theme", theme);

    public static string? LoadLanguage() => ReadSetting("language");

    public static void SaveLanguage(string code) => WriteSetting("language", code);

    static string? ReadSetting(string key)
    {
        try
        {
            var path = SettingsPath();
            if (path == null || !File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty(key, out var prop) && prop.GetString() is string val)
                return val.Trim().ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return null;
    }

    static void WriteSetting(string key, string value)
    {
        try
        {
            var path = SettingsPath();
            if (path == null) return;
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(path))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path));
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is string s)
                            values[prop.Name] = s;
                    }
                }
                catch (JsonException) { }
            }
            values[key] = value;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, JsonSerializer.Serialize(values));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
