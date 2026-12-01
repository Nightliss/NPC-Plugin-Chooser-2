using Mutagen.Bethesda;
using Mutagen.Bethesda.Archives;
using Noggog;

namespace NPC2.Core.Services;

public static class ArchiveIniListings
{
    public const string NoIniWarning =
        "No Skyrim.ini set; using the vanilla archive list — archives that mods add to sResourceArchiveList are not loaded.";

    public const string NoDocumentsMessage =
        "Mutagen cannot locate a Documents folder (create ~/Documents or set XDG_DOCUMENTS_DIR), so no archive list can be applied.";

    private static readonly string[] SkyrimSe =
    {
        "Skyrim - Misc.bsa", "Skyrim - Shaders.bsa", "Skyrim - Interface.bsa", "Skyrim - Animations.bsa", "Skyrim - Meshes0.bsa",
        "Skyrim - Meshes1.bsa", "Skyrim - Sounds.bsa", "Skyrim - Voices_en0.bsa", "Skyrim - Textures0.bsa", "Skyrim - Textures1.bsa",
        "Skyrim - Textures2.bsa", "Skyrim - Textures3.bsa", "Skyrim - Textures4.bsa", "Skyrim - Textures5.bsa", "Skyrim - Textures6.bsa",
        "Skyrim - Textures7.bsa", "Skyrim - Textures8.bsa", "Skyrim - Patch.bsa",
    };

    public static IReadOnlyList<string>? Vanilla(GameRelease release) =>
        release is GameRelease.SkyrimSE or GameRelease.SkyrimSEGog ? SkyrimSe : null;

    public static string NoBuiltInListMessage(GameRelease release) =>
        $"There is no built-in archive list for {release}; set Skyrim.ini.";

    public static string NoArchiveKeysWarning(string iniPath) =>
        $"{iniPath} has no sResourceArchiveList or sResourceArchiveList2 entries; no archive list is loaded from it.";

    public static bool HasArchiveList(GameRelease release, string iniPath) =>
        Archive.GetIniListings(release, new FilePath(iniPath)).Any();
}
