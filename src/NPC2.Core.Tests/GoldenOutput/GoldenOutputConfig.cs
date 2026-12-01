using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NPC2.Core.Tests.GoldenOutput;

/// <summary>
/// Machine-specific configuration for the patcher golden-output tests, deserialized from the gitignored
/// <c>src/NPC2.Core.Tests/TestData/EnvironmentMap.local.json</c> (a committed <c>EnvironmentMap.example.json</c> documents
/// the schema). It maps the abstract test fixture - "USSEP", "RS Children Overhaul", the reference outputs -
/// onto concrete on-disk locations for the machine that generated the reference set, so the tests
/// <b>skip gracefully</b> on any machine where the file (or a referenced path) is absent.
/// </summary>
internal sealed class GoldenOutputConfig
{
    /// <summary>Root folder holding the 12 reference output sub-folders ("NPC 01 - ...", etc.). Gitignored (assets).</summary>
    public string ReferenceOutputRoot { get; set; } = string.Empty;

    /// <summary>Game Data folder holding vanilla, DLC and Creation Club plugins. Required: the environment is never resolved from a Steam/Proton install.</summary>
    public string GameDataFolder { get; set; } = string.Empty;

    /// <summary>The MO2 profile load-order file (full order, incl. inactive plugins). Optional; used to order the env.</summary>
    public string? LoadOrderFile { get; set; }

    /// <summary>The MO2 profile plugins file (active plugins marked with '*'). Optional; used to pick the active set.</summary>
    public string? PluginsFile { get; set; }

    /// <summary>The profile's Skyrim.ini, whose archive list the environment uses. Optional; unset selects the vanilla archive list.</summary>
    public string? SkyrimIniPath { get; set; }

    public string? SkyrimIniOrNull => string.IsNullOrWhiteSpace(SkyrimIniPath) ? null : SkyrimIniPath;

    /// <summary>
    /// The active, non-vanilla plugins that must be present in the patch-time environment but live in mod-manager
    /// folders rather than the game Data folder (USSEP, AI Overhaul + addons). Listed in load order. The prior
    /// <c>NPC.esp</c> output is deliberately NOT listed here - it must be trimmed out of the environment.
    /// </summary>
    public List<EnvironmentPluginEntry> EnvironmentPlugins { get; set; } = new();

    /// <summary>The appearance source mods the patcher reads from disk (by folder), keyed by ModSetting DisplayName.</summary>
    public Dictionary<string, AppearanceModEntry> AppearanceMods { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mod folders of the NIF specimens (installed mods read by <c>NifHandlerSpecimenTests</c>); independent of the golden reference set.</summary>
    public SpecimenPaths? Specimens { get; set; }

    internal sealed class SpecimenPaths
    {
        public string FoxGloveAuri { get; set; } = string.Empty;
        public string HphResources { get; set; } = string.Empty;
        public string Hpno { get; set; } = string.Empty;
    }

    internal sealed class EnvironmentPluginEntry
    {
        public string Plugin { get; set; } = string.Empty;
        public string Folder { get; set; } = string.Empty;
        public string? ExpectedVersion { get; set; }
    }

    internal sealed class AppearanceModEntry
    {
        public List<string> Folders { get; set; } = new();
        public List<string> Plugins { get; set; } = new();
        public bool IsFaceGenOnly { get; set; }
        public string? ExpectedVersion { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Tries to load and validate the local map. Returns false with a human-readable <paramref name="skipReason"/>
    /// when the map file is absent, malformed, or references paths that do not exist on this machine.
    /// </summary>
    public static bool TryLoad(out GoldenOutputConfig? config, out string skipReason)
    {
        config = null;
        if (!TryReadMap(out GoldenOutputConfig? parsed, out skipReason))
        {
            return false;
        }

        if (!Directory.Exists(parsed.ReferenceOutputRoot))
        {
            skipReason = $"ReferenceOutputRoot '{parsed.ReferenceOutputRoot}' does not exist.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(parsed.GameDataFolder))
        {
            skipReason = $"'{GoldenPaths.LocalMapPath}' has no GameDataFolder key.";
            return false;
        }
        if (!Directory.Exists(parsed.GameDataFolder))
        {
            skipReason = $"GameDataFolder '{parsed.GameDataFolder}' does not exist.";
            return false;
        }
        if (!string.IsNullOrWhiteSpace(parsed.PluginsFile) && !File.Exists(parsed.PluginsFile))
        {
            skipReason = $"PluginsFile '{parsed.PluginsFile}' does not exist.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(parsed.SkyrimIniPath) && !File.Exists(parsed.SkyrimIniPath))
        {
            skipReason = $"SkyrimIniPath '{parsed.SkyrimIniPath}' does not exist.";
            return false;
        }

        foreach (EnvironmentPluginEntry env in parsed.EnvironmentPlugins)
        {
            string path = Path.Combine(env.Folder, env.Plugin);
            if (!File.Exists(path))
            {
                skipReason = $"Environment plugin '{env.Plugin}' not found at '{path}'.";
                return false;
            }
        }

        config = parsed;
        return true;
    }

    /// <summary>Loads only the <c>Specimens</c> section; unlike <see cref="TryLoad"/> it needs no golden reference set and leaves each root's existence to the caller.</summary>
    public static bool TryLoadSpecimens(out SpecimenPaths? specimens, out string skipReason)
    {
        specimens = null;
        if (!TryReadMap(out GoldenOutputConfig? parsed, out skipReason))
        {
            return false;
        }

        if (parsed.Specimens == null)
        {
            skipReason = $"'{GoldenPaths.LocalMapPath}' has no Specimens section.";
            return false;
        }

        specimens = parsed.Specimens;
        return true;
    }

    private static bool TryReadMap([NotNullWhen(true)] out GoldenOutputConfig? parsed, out string skipReason)
    {
        parsed = null;
        skipReason = string.Empty;
        string? mapPath = GoldenPaths.LocalMapPath;
        if (mapPath == null)
        {
            skipReason = "Could not locate the src/NPC2.Core.Tests/TestData directory.";
            return false;
        }

        if (!File.Exists(mapPath))
        {
            skipReason = $"Local environment map not found at '{mapPath}'. " +
                         "Copy EnvironmentMap.example.json to EnvironmentMap.local.json and fill in your paths to run this test.";
            return false;
        }

        try
        {
            parsed = JsonSerializer.Deserialize<GoldenOutputConfig>(File.ReadAllText(mapPath), JsonOptions)
                     ?? throw new JsonException("Deserialized to null.");
            return true;
        }
        catch (Exception ex)
        {
            skipReason = $"Failed to parse '{mapPath}': {ex.Message}";
            return false;
        }
    }

    /// <summary>Appearance mods the golden selections use whose folder is absent on this machine.</summary>
    public List<string> MissingSelectionMods() =>
        GoldenComboSettingsBuilder.Selections.Select(x => x.Mod).Distinct().Where(m => m != "Base Game")
            .Where(m => !AppearanceMods.TryGetValue(m, out AppearanceModEntry? e) || e.Folders.Count == 0 || e.Folders.Any(f => !Directory.Exists(f)))
            .ToList();

    /// <summary>Mods whose installed version (Amethyst meta.ini) differs from the reference's, and mods whose version could not be read.</summary>
    public (List<string> Different, List<string> Unknown) VersionDrift()
    {
        var different = new List<string>();
        var unknown = new List<string>();
        IEnumerable<(string Name, string Folder, string? ExpectedVersion)> mods = EnvironmentPlugins.DistinctBy(x => x.Folder).Select(e => (Name: Path.GetFileName(e.Folder), e.Folder, e.ExpectedVersion))
            .Concat(AppearanceMods.Where(m => m.Value.Folders.Count > 0).Select(m => (m.Key, m.Value.Folders[0], m.Value.ExpectedVersion)));
        foreach ((string name, string folder, string? expected) in mods)
        {
            if (expected == null)
            {
                continue;
            }

            string metaPath = Path.Combine(folder, "meta.ini");
            string? line = File.Exists(metaPath)
                ? File.ReadLines(metaPath).FirstOrDefault(l => l.StartsWith("version", StringComparison.Ordinal) && l.Contains('=', StringComparison.Ordinal))
                : null;
            if (line == null)
            {
                unknown.Add($"{name}: installed version unreadable, reference built with {expected}");
                continue;
            }

            string installed = line[(line.IndexOf('=', StringComparison.Ordinal) + 1)..].Trim();
            if (Normalize(installed) != Normalize(expected))
            {
                different.Add($"{name}: installed {installed}, reference built with {expected}");
            }
        }

        return (different, unknown);
    }

    private static string Normalize(string version) => version.Replace("alpha", "a", StringComparison.OrdinalIgnoreCase);

    /// <summary>Absolute path to a named reference combo folder (e.g. "NPC 02 - CreateAndPatch - Include").</summary>
    public string ReferenceComboDir(string comboFolderName) => Path.Combine(ReferenceOutputRoot, comboFolderName);
}
