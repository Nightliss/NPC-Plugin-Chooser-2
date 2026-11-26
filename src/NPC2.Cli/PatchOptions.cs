using Mutagen.Bethesda.Skyrim;

namespace NPC2.Cli;

public sealed class PatchOptions
{
    public const string Help = """
        Usage: NPC2.Cli patch [options]

        Runs the same patch as the GUI's Run tab, using the selections saved in Settings.json.

        Options:
          -s, --settings <file>     Settings.json to read (default: Settings.json next to the executable)
          -d, --data <dir>          Skyrim Data folder (overrides SkyrimGamePath)
          -l, --load-order <file>   Plugins.txt-style load order file (overrides Mutagen's lookup)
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

    public string? SettingsPath { get; private set; }
    public string? DataFolder { get; private set; }
    public string? LoadOrderFile { get; private set; }
    public string? OutputDirectory { get; private set; }
    public SkyrimRelease? Release { get; private set; }
    public string? Group { get; private set; }
    public bool Strict { get; private set; }
    public bool Verbose { get; private set; }
    public bool ShowHelp { get; private set; }

    /// <summary>Returns an error message, or null when the arguments parse.</summary>
    public static string? TryParse(string[] args, out PatchOptions options)
    {
        options = new PatchOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string? Value()
            {
                if (i + 1 >= args.Length)
                {
                    return null;
                }

                return args[++i];
            }

            switch (arg)
            {
                case "-h" or "--help":
                    options.ShowHelp = true;
                    break;
                case "--strict":
                    options.Strict = true;
                    break;
                case "-v" or "--verbose":
                    options.Verbose = true;
                    break;
                case "-s" or "--settings":
                    if ((options.SettingsPath = Value()) == null)
                    {
                        return $"{arg} needs a value";
                    }

                    break;
                case "-d" or "--data":
                    if ((options.DataFolder = Value()) == null)
                    {
                        return $"{arg} needs a value";
                    }

                    break;
                case "-l" or "--load-order":
                    if ((options.LoadOrderFile = Value()) == null)
                    {
                        return $"{arg} needs a value";
                    }

                    break;
                case "-o" or "--output":
                    if ((options.OutputDirectory = Value()) == null)
                    {
                        return $"{arg} needs a value";
                    }

                    break;
                case "-g" or "--group":
                    if ((options.Group = Value()) == null)
                    {
                        return $"{arg} needs a value";
                    }

                    break;
                case "-r" or "--release":
                    string? text = Value();
                    if (text == null)
                    {
                        return $"{arg} needs a value";
                    }

                    if (!Enum.TryParse<SkyrimRelease>(text, ignoreCase: true, out SkyrimRelease release))
                    {
                        return $"unknown release '{text}'; one of {string.Join(", ", Enum.GetNames<SkyrimRelease>())}";
                    }

                    options.Release = release;
                    break;
                default:
                    return $"unknown option '{arg}'";
            }
        }

        return null;
    }
}
