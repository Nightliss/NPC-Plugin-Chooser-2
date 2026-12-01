using Mutagen.Bethesda.Plugins;

namespace NPC2.Cli;

public sealed class RenderMugshotOptions : CommonOptions
{
    public const string Help = """
        Usage: npc2-cli render-mugshot --npc <FormKey> --mod <name> -o <file.png> [options]

        Renders one NPC's mugshot, as the named mod gives it, through the offscreen OpenGL renderer.
        Needs an OpenGL 3.3 context (a display or xvfb) and GLFW on the library path. Settings.json is not changed.

        Options:
          -s, --settings <file>     Settings.json to read (default: ${XDG_DATA_HOME:-~/.local/share}/npc2/Settings.json)
          -d, --data <dir>          Skyrim Data folder (overrides SkyrimGamePath for this run)
          -l, --load-order <file>   Plugins.txt-style load order file (default: Settings.json AmethystPluginsPath)
          -r, --release <release>   Game release, e.g. SkyrimSE (overrides SkyrimRelease for this run)
              --npc <FormKey>       The NPC record, as 01347A:Skyrim.esm (required)
              --mod <name>          Display name of the mod in Settings.json, e.g. "Base Game" (required)
          -o, --output <file>       PNG to write (required)
              --strict              Exit 1 when the render logs any warning, or assets are missing
          -v, --verbose             Log routine narration (default: Settings.json LogVerbose)
          -h, --help                Show this help

        A render missing any mesh writes no PNG and exits 1; missing textures render as wireframe and warn.
        Exit code is 0 on success, 1 on failure, 2 on bad usage, 130 on Ctrl+C.
        """;

    public FormKey Npc { get; private set; }
    public string? ModName { get; private set; }
    public string OutputFile { get; private set; } = "";

    protected override string CommandName => "render-mugshot";

    protected override string HelpText => Help;

    protected override bool TryParseOther(string arg, Func<string?> value, out string? problem)
    {
        problem = null;
        if (arg is not ("--npc" or "--mod" or "-o" or "--output"))
        {
            return false;
        }

        string? v = value();
        if (v == null)
        {
            problem = $"{arg} needs a value";
            return true;
        }

        switch (arg)
        {
            case "--npc":
                if (!FormKey.TryFactory(v, out FormKey key))
                {
                    problem = $"'{v}' is not a FormKey; use the form 01347A:Skyrim.esm";
                    break;
                }

                Npc = key;
                break;
            case "--mod":
                ModName = v;
                break;
            default:
                OutputFile = v;
                break;
        }

        return true;
    }

    protected override string? Validate() =>
        Npc.IsNull ? "--npc <FormKey> is required"
        : ModName == null ? "--mod <name> is required"
        : OutputFile.Length == 0 ? "-o <file.png> is required"
        : null;
}
