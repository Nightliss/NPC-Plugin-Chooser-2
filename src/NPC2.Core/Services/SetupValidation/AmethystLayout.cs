using System.Text.Json;
using System.Text.Json.Nodes;

namespace NPC2.Core.Services.SetupValidation;

public sealed record AmethystProfile(string Directory, string ModlistPath, string PluginsPath, string ModsFolder, string? VfsDataFolder);

public static class AmethystLayout
{
    public const string VfsViewRelativePath = ".amethyst-vfs/view";

    private const string VfsManifestRelativePath = ".amethyst-vfs/manifest.json";
    private const string GameName = "Skyrim Special Edition";
    private const string VfsKey = "vfs_enabled";
    private const string LegacyVfsKey = "skyrim_vfs_enabled";

    public static AmethystProfile? TryReadProfile(string profileDirectory)
    {
        string modlist = Path.Combine(profileDirectory, "modlist.txt");
        string plugins = Path.Combine(profileDirectory, "plugins.txt");
        string mods = Path.Combine(profileDirectory, "mods");
        if (!UserRoots.FileExists(modlist) || !UserRoots.FileExists(plugins) || !UserRoots.DirectoryExists(mods))
        {
            return null;
        }

        string viewData = Path.Combine(profileDirectory, VfsViewRelativePath, "Data");
        bool viewPublished = UserRoots.FileExists(Path.Combine(profileDirectory, VfsManifestRelativePath)) && UserRoots.DirectoryExists(viewData);
        return new AmethystProfile(profileDirectory, modlist, plugins, mods,
            viewPublished && VfsEnabled(profileDirectory) ? viewData : null);
    }

    /// <summary>Amethyst's <c>vfs_enabled</c> for Skyrim SE: <c>game_settings.json</c> in its config directory, overridden for a
    /// non-default profile by <c>profile_settings</c> in the profile's <c>profile_state.json</c>; the legacy key counts only when the new one is absent.</summary>
    private static bool VfsEnabled(string profileDirectory)
    {
        string configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        JsonObject? global = ReadObject(Path.Combine(configHome, "AmethystModManager", "games", GameName, "game_settings.json"));
        JsonObject? overrides = Path.GetFileName(Path.TrimEndingDirectorySeparator(profileDirectory)) == "default"
            ? null
            : ReadProfileSettings(profileDirectory);

        bool? Flag(string key) => overrides != null && overrides.ContainsKey(key) ? IsTrue(overrides[key])
            : global != null && global.ContainsKey(key) ? IsTrue(global[key])
            : null;

        return Flag(VfsKey) ?? Flag(LegacyVfsKey) ?? false;
    }

    private static bool IsTrue(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool flag) && flag;

    private static JsonObject? ReadProfileSettings(string profileDirectory)
    {
        if (ReadObject(Path.Combine(profileDirectory, "profile_state.json"))?["profile_settings"] is JsonObject inState)
        {
            return inState;
        }

        return ReadObject(Path.Combine(profileDirectory, "profile_settings.json"));
    }

    private static JsonObject? ReadObject(string path)
    {
        try
        {
            return UserRoots.FileExists(path) ? JsonNode.Parse(UserRoots.ReadAllText(path)) as JsonObject : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static bool IsInstance(string directory) =>
        UserRoots.DirectoryExists(Path.Combine(directory, "profiles")) &&
        UserRoots.DirectoryExists(Path.Combine(directory, "mods")) &&
        UserRoots.DirectoryExists(Path.Combine(directory, "overwrite"));

    public static List<AmethystProfile> FindProfiles(string instanceDirectory)
    {
        string profiles = Path.Combine(instanceDirectory, "profiles");
        if (!UserRoots.DirectoryExists(profiles))
        {
            return new();
        }

        return UserRoots.EnumerateDirectories(profiles)
            .Select(TryReadProfile)
            .OfType<AmethystProfile>()
            .OrderBy(p => p.Directory, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The profile whose <c>mods</c> folder is <paramref name="modsFolder"/> as the user typed it (not symlink-resolved).</summary>
    public static AmethystProfile? ProfileOwningModsFolder(string modsFolder)
    {
        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(modsFolder));
        return parent == null ? null : TryReadProfile(parent);
    }
}
