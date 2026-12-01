namespace NPC2.Cli;

public sealed class PatchOptions : CommonOptions
{
    public const string Help = """
        Usage: npc2-cli patch [options]

        Runs the same patch as the GUI's Run tab, using the selections saved in Settings.json.

        Options:
          -s, --settings <file>     Settings.json to read (default: ${XDG_DATA_HOME:-~/.local/share}/npc2/Settings.json)
          -d, --data <dir>          Skyrim Data folder (overrides SkyrimGamePath)
          -l, --load-order <file>   Plugins.txt-style load order file (default: Settings.json AmethystPluginsPath)
          -o, --output <dir>        Output mod folder, absolute (overrides OutputDirectory). Its contents
                                    are cleared at the start of the run.
          -r, --release <release>   Game release, e.g. SkyrimSE (overrides SkyrimRelease)
          -g, --group <name>        NPC group to patch (default: all NPCs)
              --strict              Abort when screening rejects any selection (default: skip them, warn)
          -v, --verbose             Log routine narration (default: Settings.json LogVerbose)
          -h, --help                Show this help

        Prompts the GUI would show are answered without asking: wig and Recast-only warnings are logged
        and the run continues. Progress is printed as 'PROGRESS [n/total] text' lines. Exit code is 0 on
        success, 1 on failure or any 'ERROR:' line, 2 on bad usage, 130 on Ctrl+C.
        Diagnostic files (PatchWarnings.html, per-NPC logs) are written next to the executable.
        """;

    public string? OutputDirectory { get; private set; }
    public string? Group { get; private set; }

    protected override string CommandName => "patch";

    protected override string HelpText => Help;

    protected override bool TryParseOther(string arg, Func<string?> value, out string? problem)
    {
        problem = null;
        if (arg is not ("-o" or "--output" or "-g" or "--group"))
        {
            return false;
        }

        string? text = value();
        if (text == null)
        {
            problem = $"{arg} needs a value";
        }
        else if (arg is "-o" or "--output")
        {
            OutputDirectory = text;
        }
        else
        {
            Group = text;
        }

        return true;
    }
}
