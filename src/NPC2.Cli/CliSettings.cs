using NPC2.Core.Models;
using NPC2.Core.Services;

namespace NPC2.Cli;

internal static class CliSettings
{
    /// <summary>Loads the settings file and prints every load warning; null (with the reason printed) when it is missing or could not be read.</summary>
    public static Settings? TryLoad(string? path, string verb, out string fullPath)
    {
        fullPath = Path.GetFullPath(path ?? DefaultSettingsPath());
        AppData.Directory = Path.GetDirectoryName(fullPath)!;
        if (!File.Exists(fullPath))
        {
            Console.Error.WriteLine($"ERROR: settings file not found: {fullPath}");
            return null;
        }

        FormKeyTypeConverter.Register();
        var notifier = new RecordingUserNotifier();
        UserNotification.Current = notifier;
        Settings settings = SettingsLoader.Load(fullPath, out _);
        if (notifier.Count > 0)
        {
            Console.Error.WriteLine($"ERROR: could not load {fullPath}; refusing to {verb} with default settings.");
            return null;
        }

        return settings;
    }

    private static string DefaultSettingsPath()
    {
        string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(dataHome))
        {
            dataHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        }

        return Path.Combine(dataHome, "npc2", "Settings.json");
    }

    public static void ApplyOverrides(Settings settings, CommonOptions options)
    {
        if (options.DataFolder != null)
        {
            settings.SkyrimGamePath = Path.GetFullPath(options.DataFolder);
        }

        if (options.Release != null)
        {
            settings.SkyrimRelease = options.Release.Value;
        }
    }

    public static bool Save(Settings settings, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SettingsFile.Save(settings, path, out bool saved, out string error);
        if (!saved)
        {
            Console.Error.WriteLine($"ERROR: could not save {path}: {error}");
        }

        return saved;
    }
}
