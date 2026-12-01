namespace NPC2.Cli;

public sealed class ScanOptions : CommonOptions
{
    public const string Help = """
        Usage: npc2-cli scan [options]

        Scans the Mods folder, analyses each mod for the NPCs it provides, and saves the result into Settings.json.
        Honours the Settings.json modlist filter (FilterByActiveModsMO2, MO2ModlistPath: an Amethyst profile's modlist.txt).

        Options:
          -s, --settings <file>     Settings.json to read and update (default: ${XDG_DATA_HOME:-~/.local/share}/npc2/Settings.json)
          -d, --data <dir>          Skyrim Data folder (overrides SkyrimGamePath for this run, not saved)
          -l, --load-order <file>   Plugins.txt-style load order file (default: Settings.json AmethystPluginsPath)
          -r, --release <release>   Game release, e.g. SkyrimSE (overrides SkyrimRelease for this run, not saved)
              --strict              Exit 1 without saving when the scan reports any warning
          -v, --verbose             Log routine narration and one line per mod (default: Settings.json LogVerbose)
          -h, --help                Show this help

        Settings.json is replaced atomically; the previous file is kept as Settings.json.<yyyyMMdd-HHmmss>.bak
        (newest 5 kept). Exit code is 0 on success, 1 on failure, any 'ERROR:' line or a mod that failed
        analysis, 2 on bad usage, 130 on Ctrl+C.
        """;

    protected override string CommandName => "scan";

    protected override string HelpText => Help;
}
