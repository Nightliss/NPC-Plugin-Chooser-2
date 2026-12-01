namespace NPC2.Core.Services.SetupValidation;

public static class SetupHelp
{
    public const string VfsDataFolder = "<profile>/.amethyst-vfs/view/Data";

    public const string GameData =
        "Which Data folder to pick: the game's own Data folder for a physical deploy, or " + VfsDataFolder +
        " for an Amethyst profile with its VFS enabled (the game's Data stays vanilla then).";

    public const string PluginsFile =
        "Your Amethyst profile's plugins.txt (<instance>/profiles/<profile>/plugins.txt; the CLI's -l option). A native " +
        "process does not see the load order Amethyst exposes only to the processes it launches, so N.P.C.2 reads this " +
        "file instead. Leave blank to use the plugins.txt Mutagen finds.";

    public const string SkyrimIni =
        "Your Amethyst profile's Skyrim.ini (<instance>/profiles/<profile>/ini files/skyrim.ini; the CLI's --ini option). Its " +
        "sResourceArchiveList decides which archives are loaded, including the ones mods add. Leave blank to use " + VanillaArchiveList + ".";

    public const string VanillaArchiveList = "the vanilla archive list";

    public const string ModsFolder =
        "The 'mods' folder of your Amethyst profile (<instance>/profiles/<profile>/mods), where your appearance mods are installed.";

    public const string Modlist =
        "Your Amethyst profile's modlist.txt: only the mods enabled in it are listed. Hidden mods keep their per-mod settings.";
}
