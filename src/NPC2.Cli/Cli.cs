namespace NPC2.Cli;

public static class Cli
{
    public const int ExitOk = 0;
    public const int ExitFailure = 1;
    public const int ExitUsage = 2;
    public const int ExitCancelled = 130;

    private const string Usage = """
        NPC Plugin Chooser 2, headless

        Usage: npc2-cli <command> [options]

        Commands:
          scan     Scan the Mods folder and save each mod's NPCs into Settings.json
          issues   Scan the installed mods for missing or broken assets and write a CSV
          render-mugshot  Render one NPC's mugshot to a PNG (needs OpenGL)
          patch    Generate the output plugin and assets from the saved selections
          settings Show a Settings.json summary, or import NPC appearance choices into it

        Without -s, Settings.json is ${XDG_DATA_HOME:-~/.local/share}/npc2/Settings.json. Logs, caches and
        the FormKey allocator are written next to the Settings.json in use.

        Run 'npc2-cli <command> --help' for a command's options.
        """;

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            Console.Out.WriteLine(Usage);
            return args.Length == 0 ? ExitUsage : ExitOk;
        }

        switch (args[0])
        {
            case "scan":
                return await ScanCommand.RunAsync(args[1..]);
            case "issues":
                return await IssuesCommand.RunAsync(args[1..]);
            case "render-mugshot":
                return await RenderMugshotCommand.RunAsync(args[1..]);
            case "patch":
                return await PatchCommand.RunAsync(args[1..]);
            case "settings":
                return SettingsCommand.Run(args[1..]);
            default:
                Console.Error.WriteLine($"ERROR: unknown command '{args[0]}'");
                Console.Error.WriteLine(Usage);
                return ExitUsage;
        }
    }
}
