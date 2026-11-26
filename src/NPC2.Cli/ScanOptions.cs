namespace NPC2.Cli;

public sealed class ScanOptions : CommonOptions
{
    public const string Help = """
        Usage: NPC2.Cli scan [options]

        Scans the Mods folder, analyses each mod for the NPCs it provides, and saves the result into Settings.json.
        Honours FilterByActiveModsMO2 and MO2ModlistPath (an Amethyst profile's modlist.txt).

        Options:
          -s, --settings <file>     Settings.json to read and update (default: Settings.json next to the executable)
          -d, --data <dir>          Skyrim Data folder (overrides SkyrimGamePath for this run, not saved)
          -l, --load-order <file>   Plugins.txt-style load order file (overrides Mutagen's lookup)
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
