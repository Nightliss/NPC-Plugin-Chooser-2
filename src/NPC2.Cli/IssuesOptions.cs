namespace NPC2.Cli;

public sealed class IssuesOptions : CommonOptions
{
    public const string Help = """
        Usage: npc2-cli issues -o <file.csv> [options]

        Scans every installed appearance mod in Settings.json for missing or broken assets, without
        rendering, and writes the same CSV the GUI's Mod Issues tab exports. Prints the issue count per
        kind and in total. Settings.json is not changed; scan results are not cached.

        Options:
          -s, --settings <file>     Settings.json to read (default: ${XDG_DATA_HOME:-~/.local/share}/npc2/Settings.json)
          -d, --data <dir>          Skyrim Data folder (overrides SkyrimGamePath for this run)
          -l, --load-order <file>   Plugins.txt-style load order file (default: Settings.json AmethystPluginsPath)
          -o, --output <file>       CSV file to write (required)
          -r, --release <release>   Game release, e.g. SkyrimSE (overrides SkyrimRelease for this run)
              --strict              Exit 1 when the run logs any warning
          -v, --verbose             Log routine narration (default: Settings.json LogVerbose)
          -h, --help                Show this help

        Exit code is 0 on success (issues found are reported, not failures), 1 on failure or any 'ERROR:'
        line, 2 on bad usage, 130 on Ctrl+C.
        """;

    public string? OutputFile { get; private set; }

    protected override string CommandName => "issues";

    protected override string HelpText => Help;

    protected override bool TryParseOther(string arg, Func<string?> value, out string? problem)
    {
        problem = null;
        if (arg is not ("-o" or "--output"))
        {
            return false;
        }

        OutputFile = value();
        if (OutputFile == null)
        {
            problem = $"{arg} needs a value";
        }

        return true;
    }

    protected override string? Validate() => OutputFile == null ? "-o <file.csv> is required" : null;
}
