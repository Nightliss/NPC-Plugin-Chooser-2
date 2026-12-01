using Mutagen.Bethesda;
using Mutagen.Bethesda.Inis;
using Mutagen.Bethesda.Skyrim;

namespace NPC2.Core.Services.SetupValidation;

/// <summary>
/// The setup wizard's per-page checks. Pure apart from reading (and, for writability, probing) the
/// file system, so each check is unit-testable on a temp folder without a game install. The
/// checks target setup mistakes users actually reported on the Nexus page — see
/// docs/SetupWizardPlan-2026-10.md.
/// </summary>
public static class SetupValidators
{
    private static readonly string[] PluginExtensions = { ".esp", ".esm", ".esl" };
    private static readonly string[] ArchiveExtensions = { ".zip", ".7z", ".rar" };

    // ---------------------------------------------------------------- install location

    public static List<SetupFinding> InstallLocation(string dataDirectory, string? dataFolder, string? modsFolder)
    {
        var findings = new List<SetupFinding>();

        string? insideWarning = InstallLocationCheck.GetWarning(dataDirectory, dataFolder, modsFolder);
        if (insideWarning != null)
        {
            findings.Add(SetupFinding.Warning(insideWarning));
        }

        if (!CanWriteTo(dataDirectory))
        {
            findings.Add(SetupFinding.Error(
                $"N.P.C.2 cannot write to its data folder ({dataDirectory}), so it cannot save your settings. " +
                "Fix the folder permissions."));
        }

        if (findings.Count == 0)
        {
            findings.Add(SetupFinding.Info("The install location looks good."));
        }

        return findings;
    }

    // ---------------------------------------------------------------- Skyrim version

    /// <summary>The executable that identifies a release's game folder.</summary>
    public static string ExpectedExecutable(SkyrimRelease release) => release.ToString() switch
    {
        "SkyrimVR" => "SkyrimVR.exe",
        "SkyrimLE" or "EnderalLE" => "TESV.exe",
        _ => "SkyrimSE.exe",
    };

    public static List<SetupFinding> GameVersion(SkyrimRelease release, string? gameFolder)
    {
        var findings = new List<SetupFinding>();
        if (string.IsNullOrWhiteSpace(gameFolder) || !UserRoots.DirectoryExists(gameFolder))
        {
            findings.Add(SetupFinding.Info(
                "No install of this version was found in its default location. That is normal for modlist installs. " +
                "You will point N.P.C.2 at the game's Data folder on the next page."));
            return findings;
        }

        string expected = ExpectedExecutable(release);
        bool hasExpected = CaseInsensitivePath.FileExists(gameFolder, expected);
        bool hasVr = CaseInsensitivePath.FileExists(gameFolder, "SkyrimVR.exe");
        bool hasSe = CaseInsensitivePath.FileExists(gameFolder, "SkyrimSE.exe");

        if (hasVr && expected != "SkyrimVR.exe")
        {
            findings.Add(SetupFinding.Error($"{gameFolder} is a Skyrim VR install, but {release} is selected. Choose SkyrimVR."));
        }
        else if (hasSe && expected == "SkyrimVR.exe")
        {
            findings.Add(SetupFinding.Error($"{gameFolder} is a Skyrim SE/AE install, but SkyrimVR is selected."));
        }
        else if (!hasExpected)
        {
            findings.Add(SetupFinding.Warning($"{expected} was not found in {gameFolder}. Check that the selected version matches your game."));
        }
        else
        {
            findings.Add(SetupFinding.Info($"Found {expected} in {gameFolder}."));
        }
        return findings;
    }

    // ---------------------------------------------------------------- game data path

    /// <summary>Checks the path itself; the trial environment build is <see cref="EnvironmentProbe"/>.</summary>
    public static List<SetupFinding> DataFolderPath(string? dataFolder)
    {
        var findings = new List<SetupFinding>();
        if (string.IsNullOrWhiteSpace(dataFolder))
        {
            findings.Add(SetupFinding.Info("Left blank: N.P.C.2 will use the Data folder of the standard install for the selected version."));
            return findings;
        }
        if (!UserRoots.DirectoryExists(dataFolder))
        {
            findings.Add(SetupFinding.Error($"The folder {dataFolder} does not exist."));
            return findings;
        }
        if (CaseInsensitivePath.FileExists(dataFolder, @"Data\Skyrim.esm"))
        {
            findings.Add(SetupFinding.Error(
                $"This is the game folder, not its Data folder. Select {Path.Combine(dataFolder, "Data")} instead."));
            return findings;
        }
        if (!CaseInsensitivePath.FileExists(dataFolder, "Skyrim.esm"))
        {
            findings.Add(SetupFinding.Error("Skyrim.esm is not in this folder, so it is not a Skyrim Data folder."));
        }
        return findings;
    }

    // ---------------------------------------------------------------- profile plugins.txt

    private static SetupFinding? MissingFile(string path) =>
        UserRoots.FileExists(path) ? null : SetupFinding.Error($"The file {path} does not exist.");

    public static List<SetupFinding> PluginsFile(string? pluginsFile)
    {
        pluginsFile = pluginsFile?.Trim();
        if (string.IsNullOrWhiteSpace(pluginsFile))
        {
            return new() { SetupFinding.Info("Left blank: N.P.C.2 reads the load order the way Mutagen finds it, which a native process cannot do for an Amethyst profile.") };
        }

        return new() { MissingFile(pluginsFile) ?? SetupFinding.Info($"Load order file: {pluginsFile}") };
    }

    // ---------------------------------------------------------------- Skyrim.ini

    public static List<SetupFinding> SkyrimIni(string? skyrimIni, SkyrimRelease release)
    {
        skyrimIni = skyrimIni?.Trim();
        var gameRelease = release.ToGameRelease();
        if (Ini.TryGetTypicalPath(gameRelease) == null)
        {
            return new() { SetupFinding.Error(ArchiveIniListings.NoDocumentsMessage) };
        }

        if (string.IsNullOrWhiteSpace(skyrimIni))
        {
            return new()
            {
                ArchiveIniListings.Vanilla(gameRelease) == null
                    ? SetupFinding.Error(ArchiveIniListings.NoBuiltInListMessage(gameRelease))
                    : SetupFinding.Warning(ArchiveIniListings.NoIniWarning),
            };
        }

        if (MissingFile(skyrimIni) is { } missing)
        {
            return new() { missing };
        }

        try
        {
            return new()
            {
                ArchiveIniListings.HasArchiveList(gameRelease, skyrimIni)
                    ? SetupFinding.Info($"Skyrim.ini: {skyrimIni}")
                    : SetupFinding.Warning(ArchiveIniListings.NoArchiveKeysWarning(skyrimIni)),
            };
        }
        catch (Exception ex)
        {
            return new() { SetupFinding.Error($"The file {skyrimIni} could not be read: {ex.Message}") };
        }
    }

    // ---------------------------------------------------------------- mods folder

    public static List<SetupFinding> ModsFolder(string? modsFolder, string? dataFolder)
    {
        var findings = new List<SetupFinding>();
        if (string.IsNullOrWhiteSpace(modsFolder))
        {
            findings.Add(SetupFinding.Error("Select the folder your appearance mods are installed in."));
            return findings;
        }
        if (!UserRoots.DirectoryExists(modsFolder))
        {
            findings.Add(SetupFinding.Error($"The folder {modsFolder} does not exist."));
            return findings;
        }

        if (!string.IsNullOrWhiteSpace(dataFolder) &&
            InstallLocationCheck.IsInside(modsFolder, dataFolder))
        {
            findings.Add(SetupFinding.Error(
                "This is the game's Data folder. Select the 'mods' folder of your Amethyst profile or instance instead."));
            return findings;
        }
        if (CaseInsensitivePath.FileExists(modsFolder, @"Data\Skyrim.esm") || CaseInsensitivePath.FileExists(modsFolder, "Skyrim.esm"))
        {
            findings.Add(SetupFinding.Error("This is a game folder, not a mods folder."));
            return findings;
        }

        if (LooksLikeSingleMod(modsFolder))
        {
            findings.Add(SetupFinding.Error(
                "This looks like a single mod (it has plugins or a meshes/textures folder directly inside). " +
                $"Select the folder that contains it instead: {Path.GetDirectoryName(modsFolder.TrimEnd('\\', '/'))}"));
            return findings;
        }

        List<string> subfolders;
        try { subfolders = UserRoots.EnumerateDirectories(modsFolder).ToList(); }
        catch (Exception ex)
        {
            findings.Add(SetupFinding.Error($"The folder could not be read: {ex.Message}"));
            return findings;
        }
        if (subfolders.Count == 0)
        {
            findings.Add(SetupFinding.Error("This folder has no subfolders, so it holds no mods."));
            return findings;
        }

        int modLike = subfolders.Count(LooksLikeSingleMod);
        if (modLike == 0)
        {
            findings.Add(SetupFinding.Warning(
                $"None of the {subfolders.Count} subfolders contain plugins or meshes/textures folders. Is this the right folder?"));
        }
        else
        {
            findings.Add(SetupFinding.Info($"Found {subfolders.Count} mod folders; {modLike} contain plugins or meshes/textures."));
        }

        AmethystProfile? profile = AmethystLayout.ProfileOwningModsFolder(modsFolder);
        string? instance = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(modsFolder));
        if (profile != null)
        {
            findings.Add(SetupFinding.Info("Recognized as the mods folder of an Amethyst profile."));
            findings.AddRange(AmethystDataFolder(profile, dataFolder));
        }
        else if (instance != null && AmethystLayout.IsInstance(instance))
        {
            findings.Add(SetupFinding.Info("Recognized as the mods folder of an Amethyst instance."));
        }
        return findings;
    }

    /// <summary>Which Data folder to use for a profile: its VFS view when it has one, else the game's own.</summary>
    public static List<SetupFinding> AmethystDataFolder(AmethystProfile profile, string? dataFolder)
    {
        if (profile.VfsDataFolder == null)
        {
            return new();
        }

        if (!string.IsNullOrWhiteSpace(dataFolder) && PathsEqual(dataFolder, profile.VfsDataFolder))
        {
            return new() { SetupFinding.Info("The Data folder is this profile's VFS view, as it should be.") };
        }

        return new()
        {
            SetupFinding.Warning(
                $"This profile has Amethyst's VFS enabled, so the game's own Data folder is vanilla. Use {profile.VfsDataFolder} " +
                "as the Data folder."),
        };
    }

    private static bool LooksLikeSingleMod(string folder)
    {
        try
        {
            return CaseInsensitivePath.EnumerateFiles(folder, "").Any(f => PluginExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)) ||
                   CaseInsensitivePath.DirectoryExists(folder, "meshes") ||
                   CaseInsensitivePath.DirectoryExists(folder, "textures");
        }
        catch
        {
            return false;
        }
    }

    // ---------------------------------------------------------------- modlist filter

    /// <summary>The modlist.txt of the profile that owns <paramref name="modsFolder"/>, or of each profile of the instance that does.</summary>
    public static List<string> FindProfileModlists(string? modsFolder)
    {
        if (string.IsNullOrWhiteSpace(modsFolder))
        {
            return new();
        }

        try
        {
            string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(modsFolder));
            if (parent == null)
            {
                return new();
            }

            AmethystProfile? own = AmethystLayout.TryReadProfile(parent);
            return own != null
                ? new() { own.ModlistPath }
                : AmethystLayout.FindProfiles(parent).Select(p => p.ModlistPath).ToList();
        }
        catch
        {
            return new();
        }
    }

    public static List<SetupFinding> ModlistFilter(string? modlistPath, string? modsFolder)
    {
        var findings = new List<SetupFinding>();
        if (string.IsNullOrWhiteSpace(modlistPath) || !UserRoots.FileExists(modlistPath))
        {
            findings.Add(SetupFinding.Error("Select a modlist.txt, or turn the filter off."));
            return findings;
        }

        HashSet<string> enabled;
        try { enabled = ModlistParser.ParseEnabledModNames(UserRoots.ReadLines(modlistPath)); }
        catch (Exception ex)
        {
            findings.Add(SetupFinding.Error($"modlist.txt could not be read: {ex.Message}"));
            return findings;
        }

        if (string.IsNullOrWhiteSpace(modsFolder) || !UserRoots.DirectoryExists(modsFolder))
        {
            findings.Add(SetupFinding.Info($"{enabled.Count} mods are enabled in this profile."));
            return findings;
        }

        var folderNames = UserRoots.EnumerateDirectories(modsFolder).Select(Path.GetFileName).ToList();
        int matched = folderNames.Count(n => n != null && enabled.Contains(n));
        if (enabled.Count > 0 && matched == 0)
        {
            findings.Add(SetupFinding.Error(
                "None of the mods enabled in this modlist.txt are in your mods folder. It probably belongs to a different Amethyst instance."));
        }
        else
        {
            findings.Add(SetupFinding.Info($"{matched} of the {folderNames.Count} folders in your mods folder are enabled in this profile and will be scanned."));
        }
        return findings;
    }

    // ---------------------------------------------------------------- curated mugshots

    public static List<SetupFinding> MugshotsFolder(string? mugshotsFolder, string? modsFolder)
    {
        var findings = new List<SetupFinding>();
        if (string.IsNullOrWhiteSpace(mugshotsFolder))
        {
            findings.Add(SetupFinding.Error("Select the folder you extracted your mugshot downloads into."));
            return findings;
        }
        if (!UserRoots.DirectoryExists(mugshotsFolder))
        {
            findings.Add(SetupFinding.Error($"The folder {mugshotsFolder} does not exist."));
            return findings;
        }

        List<string> topFolders;
        List<string> archives;
        try
        {
            topFolders = UserRoots.EnumerateDirectories(mugshotsFolder).ToList();
            archives = UserRoots.EnumerateFiles(mugshotsFolder, "*", SearchOption.AllDirectories)
                .Where(f => ArchiveExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .ToList();
        }
        catch (Exception ex)
        {
            findings.Add(SetupFinding.Error($"The folder could not be read: {ex.Message}"));
            return findings;
        }

        if (archives.Count > 0)
        {
            findings.Add(SetupFinding.Warning(
                $"{archives.Count} archive(s) have not been extracted (for example {Path.GetFileName(archives[0])}). " +
                "N.P.C.2 cannot read mugshots inside .zip/.7z/.rar files — extract them here first."));
        }

        // Expected layout: <Mugshots>\<ModName>\<Plugin.esp>\<FormID>.png
        if (topFolders.Any(IsPluginNamed))
        {
            findings.Add(SetupFinding.Error(
                "This folder holds plugin-named folders (e.g. Something.esp), so it is a single mod's mugshot folder. " +
                $"Select the folder above it: {Path.GetDirectoryName(mugshotsFolder.TrimEnd('\\', '/'))}"));
            return findings;
        }
        if (topFolders.Count == 0)
        {
            if (archives.Count == 0)
            {
                findings.Add(SetupFinding.Error("This folder is empty."));
            }

            return findings;
        }

        var good = new List<string>();
        var nested = new List<string>();
        var empty = new List<string>();
        foreach (string folder in topFolders)
        {
            List<string> children = SafeDirectories(folder);
            if (children.Any(IsPluginNamed))
            {
                good.Add(folder);
            }
            else if (children.Any(c => SafeDirectories(c).Any(IsPluginNamed)))
            {
                nested.Add(folder);
            }
            else
            {
                empty.Add(folder);
            }
        }

        if (nested.Count > 0)
        {
            findings.Add(SetupFinding.Warning(
                $"{nested.Count} folder(s) have an extra folder level: {string.Join(", ", nested.Select(Path.GetFileName))}. " +
                "Each mod's folder must directly contain the plugin-named folders (Mugshots\\ModName\\Plugin.esp\\...). " +
                "Move the inner folder up one level."));
        }
        if (empty.Count > 0)
        {
            findings.Add(SetupFinding.Info(
                $"{empty.Count} folder(s) contain no plugin-named subfolders and will be ignored (for example {Path.GetFileName(empty[0])})."));
        }

        string? vanilla = good.Concat(nested).Select(Path.GetFileName)
            .FirstOrDefault(n => n != null && n.StartsWith("Vanilla", StringComparison.OrdinalIgnoreCase));
        if (vanilla != null)
        {
            findings.Add(SetupFinding.Info(
                $"If '{vanilla}' holds base-game mugshots, rename it to 'Base Game' so it matches N.P.C.2's Base Game entry " +
                "(or link it later in the NPCs tab by dragging one of its mugshots onto a Base Game tile)."));
        }

        if (good.Count > 0 && !string.IsNullOrWhiteSpace(modsFolder) && UserRoots.DirectoryExists(modsFolder))
        {
            var modNames = new HashSet<string>(SafeDirectories(modsFolder).Select(Path.GetFileName).OfType<string>(),
                StringComparer.OrdinalIgnoreCase);
            var unmatched = good.Select(Path.GetFileName).OfType<string>()
                .Where(n => !modNames.Contains(n) && !string.Equals(n, "Base Game", StringComparison.OrdinalIgnoreCase))
                .ToList();
            findings.Add(SetupFinding.Info($"{good.Count - unmatched.Count} of {good.Count} mugshot folders match a mod folder by name."));
            if (unmatched.Count > 0)
            {
                findings.Add(SetupFinding.Info(
                    $"Not matched by name: {string.Join(", ", unmatched.Take(5))}{(unmatched.Count > 5 ? ", ..." : "")}. " +
                    "N.P.C.2 still lists these; link one to the right mod in the NPCs tab by dragging its mugshot onto " +
                    "that mod's tile."));
            }
        }
        else if (good.Count > 0)
        {
            findings.Add(SetupFinding.Info($"Found {good.Count} mod mugshot folders."));
        }
        else if (nested.Count == 0)
        {
            findings.Add(SetupFinding.Warning("No folders in the expected layout were found (Mugshots\\ModName\\Plugin.esp\\FormID.png)."));
        }
        return findings;
    }

    private static bool IsPluginNamed(string folder) =>
        PluginExtensions.Contains(Path.GetExtension(folder), StringComparer.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- generated-mugshot folders

    public static List<SetupFinding> WritableFolder(string? folder, string what)
    {
        var findings = new List<SetupFinding>();
        if (string.IsNullOrWhiteSpace(folder))
        {
            findings.Add(SetupFinding.Error($"Select a {what}."));
            return findings;
        }
        if (!CanWriteTo(NearestExistingAncestor(folder) ?? folder))
        {
            findings.Add(SetupFinding.Error($"N.P.C.2 cannot write to {folder}. Pick a folder you own."));
        }
        if (folder.Any(c => c > 127))
        {
            findings.Add(SetupFinding.Warning("This path contains non-English characters, which have broken mugshot rendering for some users."));
        }
        return findings;
    }

    // ---------------------------------------------------------------- output

    /// <summary>Same rule as the patcher: a bare name is created inside the mods folder.</summary>
    public static string? ResolveOutputDirectory(string? outputDirectory, string? modsFolder)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            return null;
        }

        if (Path.IsPathRooted(outputDirectory))
        {
            return outputDirectory;
        }

        return string.IsNullOrWhiteSpace(modsFolder) ? null : Path.Combine(modsFolder, outputDirectory);
    }

    public static List<SetupFinding> OutputDirectory(string? outputDirectory, string? modsFolder, string? dataFolder)
    {
        var findings = new List<SetupFinding>();
        if (string.IsNullOrWhiteSpace(outputDirectory))
        {
            findings.Add(SetupFinding.Error("Enter a folder name or a full path for the output."));
            return findings;
        }

        string withoutDrive = Path.IsPathRooted(outputDirectory)
            ? outputDirectory.Substring(Path.GetPathRoot(outputDirectory)?.Length ?? 0)
            : outputDirectory;
        var invalid = Path.GetInvalidFileNameChars().Where(c => c != '\\' && c != '/').ToHashSet();
        if (withoutDrive.Any(invalid.Contains))
        {
            findings.Add(SetupFinding.Error("The path contains characters not allowed in folder names."));
            return findings;
        }
        if (outputDirectory.Contains('{') || outputDirectory.Contains('}'))
        {
            findings.Add(SetupFinding.Error("Curly braces { } in the output path have stopped output from being written. Remove them."));
            return findings;
        }

        string? resolved = ResolveOutputDirectory(outputDirectory, modsFolder);
        if (resolved == null)
        {
            findings.Add(SetupFinding.Error("A bare folder name is created inside your mods folder, but no mods folder is set. Enter a full path instead."));
            return findings;
        }

        if (!string.IsNullOrWhiteSpace(dataFolder) &&
            InstallLocationCheck.IsInside(resolved, dataFolder))
        {
            findings.Add(SetupFinding.Error("Output must not go into the game's Data folder. Write it to a mod folder your Amethyst profile manages."));
            return findings;
        }
        if (!string.IsNullOrWhiteSpace(modsFolder) && PathsEqual(resolved, modsFolder))
        {
            findings.Add(SetupFinding.Error("This is the mods folder itself. Give the output its own folder inside it (e.g. 'NPC Output')."));
            return findings;
        }
        if (!string.IsNullOrWhiteSpace(modsFolder) && InstallLocationCheck.IsInside(resolved, modsFolder))
        {
            string relative = Path.GetRelativePath(modsFolder, resolved);
            if (relative.Contains(Path.DirectorySeparatorChar) || relative.Contains(Path.AltDirectorySeparatorChar))
            {
                findings.Add(SetupFinding.Warning("This folder is inside another mod's folder. The output is normally its own mod."));
            }
        }

        if (!CanWriteTo(NearestExistingAncestor(resolved) ?? resolved))
        {
            findings.Add(SetupFinding.Error($"N.P.C.2 cannot write to {resolved}."));
            return findings;
        }

        findings.Add(SetupFinding.Info($"Output will be written to: {resolved}"));
        return findings;
    }

    public static List<SetupFinding> OutputPluginName(string? pluginName, IReadOnlyCollection<string>? loadOrderFileNames)
    {
        var findings = new List<SetupFinding>();
        if (string.IsNullOrWhiteSpace(pluginName))
        {
            findings.Add(SetupFinding.Error("Enter a plugin name."));
            return findings;
        }
        if (pluginName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            findings.Add(SetupFinding.Error("The name contains characters not allowed in file names."));
            return findings;
        }

        string extension = Path.GetExtension(pluginName);
        string stem = PluginExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(pluginName)
            : pluginName;
        if (string.IsNullOrWhiteSpace(stem))
        {
            findings.Add(SetupFinding.Error("Enter a plugin name."));
            return findings;
        }

        string fileName = stem + ".esp";
        findings.Add(SetupFinding.Info($"The output plugin will be {fileName}."));
        if (loadOrderFileNames != null && loadOrderFileNames.Contains(fileName, StringComparer.OrdinalIgnoreCase))
        {
            findings.Add(SetupFinding.Warning(
                $"{fileName} is already in your load order. That's fine if it is an earlier N.P.C.2 output; " +
                "otherwise pick a different name so another mod's plugin isn't overwritten."));
        }
        return findings;
    }

    // ---------------------------------------------------------------- helpers

    internal static bool PathsEqual(string a, string b)
    {
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    internal static bool CanWriteTo(string directory)
    {
        try
        {
            if (!UserRoots.DirectoryExists(directory))
            {
                return false;
            }

            string probe = Path.Combine(directory, $".npc2-write-test-{Guid.NewGuid():N}.tmp");
            OutputFiles.WriteAllText(probe, string.Empty);
            OutputFiles.DeleteFile(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? NearestExistingAncestor(string path)
    {
        try
        {
            DirectoryInfo? dir = UserRoots.GetDirectoryInfo(path);
            while (dir != null && !dir.Exists)
            {
                dir = dir.Parent;
            }

            return dir?.FullName;
        }
        catch
        {
            return null;
        }
    }

    private static List<string> SafeDirectories(string folder)
    {
        try { return UserRoots.EnumerateDirectories(folder).ToList(); }
        catch { return new(); }
    }
}
