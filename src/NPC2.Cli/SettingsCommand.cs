using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;

namespace NPC2.Cli;

public static class SettingsCommand
{
    public const string Help = """
        Usage: npc2-cli settings <show|import> [options]

          show   [-s <file>]                   Print a summary of Settings.json and every load warning
          import [-s <file>] <choices.json>    Add NPC appearance choices from an N.P.C.2 choices export
                                               or an NPC_Token.json

        Options:
          -s, --settings <file>   Settings.json (default: ${XDG_DATA_HOME:-~/.local/share}/npc2/Settings.json)
          -h, --help              Show this help

        import adds or replaces the listed NPCs and keeps every other choice. A choice naming a mod that is
        not in ModSettings is an error: nothing is written. The file is saved atomically, the previous
        version kept as Settings.json.<yyyyMMdd-HHmmss>.bak (newest 5 kept). Exit code is 0 on success,
        1 on failure, 2 on bad usage.
        """;

    public static int Run(string[] args)
    {
        if (!CommonOptions.TryParse(args, out SettingsOptions options, out int exitCode))
        {
            return exitCode;
        }

        Settings? settings = CliSettings.TryLoad(options.SettingsPath, options.Verb!, out string settingsPath);
        if (settings == null)
        {
            return Cli.ExitFailure;
        }

        return options.Verb == "show" ? Show(settingsPath, settings) : Import(settingsPath, settings, options.ChoicesPath!);
    }

    internal sealed class SettingsOptions : CommonOptions
    {
        private static readonly HashSet<string> Accepted = new() { "-h", "--help", "-s", "--settings" };

        public string? Verb { get; private set; }
        public string? ChoicesPath { get; private set; }

        protected override string CommandName => "settings";

        protected override string HelpText => Help;

        protected override IReadOnlySet<string> AcceptedCommon => Accepted;

        protected override bool TryParseOther(string arg, Func<string?> value, out string? problem)
        {
            problem = null;
            if (arg.StartsWith('-'))
            {
                return false;
            }

            if (Verb == null)
            {
                Verb = arg;
            }
            else if (ChoicesPath == null)
            {
                ChoicesPath = arg;
            }
            else
            {
                problem = $"unexpected argument '{arg}'";
            }

            return true;
        }

        protected override string? Validate()
        {
            if (Verb is not ("show" or "import"))
            {
                return Verb == null ? "a verb is required: show or import" : $"unknown verb '{Verb}'";
            }

            if (Verb == "show" && ChoicesPath != null)
            {
                return $"unexpected argument '{ChoicesPath}'";
            }

            return Verb == "import" && ChoicesPath == null ? "import needs a choices file" : null;
        }
    }

    private static int Show(string settingsPath, Settings settings)
    {
        Console.Out.WriteLine($"Settings:        {settingsPath}");
        Console.Out.WriteLine($"Game path:       {settings.SkyrimGamePath}");
        Console.Out.WriteLine($"Mods folder:     {settings.ModsFolder}");
        Console.Out.WriteLine($"Output:          {settings.OutputDirectory}");
        Console.Out.WriteLine($"Patching mode:   {settings.PatchingMode}");
        Console.Out.WriteLine($"Mods:            {settings.ModSettings.Count}");
        Console.Out.WriteLine($"Selections:      {settings.SelectedAppearanceMods.Count}");
        return Cli.ExitOk;
    }

    private static int Import(string settingsPath, Settings settings, string choicesPath)
    {
        if (!UserRoots.FileExists(choicesPath))
        {
            Console.Error.WriteLine($"ERROR: choices file not found: {choicesPath}");
            return Cli.ExitFailure;
        }

        if (!NpcChoiceImport.TryParse(UserRoots.ReadAllText(choicesPath), out Dictionary<string, NpcChoiceDto?> choices, out string error))
        {
            Console.Error.WriteLine($"ERROR: {error}");
            return Cli.ExitFailure;
        }

        var mods = new Dictionary<string, ModSetting>(StringComparer.OrdinalIgnoreCase);
        foreach (ModSetting mod in settings.ModSettings)
        {
            mods.TryAdd(mod.DisplayName, mod);
        }

        var valid = new Dictionary<FormKey, (string ModName, FormKey NpcFormKey)>();
        var firstSpelling = new Dictionary<FormKey, string>();
        int refused = 0;
        foreach ((string key, NpcChoiceDto? choice) in choices)
        {
            string? problem = null;
            if (!FormKey.TryFactory(key, out FormKey target))
            {
                problem = "the NPC is not a valid FormKey";
            }
            else if (choice == null || string.IsNullOrWhiteSpace(choice.ModName) || string.IsNullOrWhiteSpace(choice.SourceNpcFormKey))
            {
                problem = "ModName and SourceNpcFormKey are required";
            }
            else if (!FormKey.TryFactory(choice.SourceNpcFormKey, out FormKey source))
            {
                problem = $"SourceNpcFormKey '{choice.SourceNpcFormKey}' is not a valid FormKey";
            }
            else if (!mods.TryGetValue(choice.ModName, out ModSetting? mod))
            {
                problem = $"mod '{choice.ModName}' is not in ModSettings";
            }
            else
            {
                if (firstSpelling.TryGetValue(target, out string? earlier))
                {
                    Console.Error.WriteLine($"WARNING: {key} and {earlier} are the same NPC ({target}); the later entry wins.");
                }
                else
                {
                    firstSpelling[target] = key;
                }

                valid[target] = (mod.DisplayName, source);
                continue;
            }

            refused++;
            Console.Error.WriteLine($"ERROR: {key}: {problem}");
        }

        if (refused > 0)
        {
            Console.Error.WriteLine($"ERROR: {refused} choice(s) refused; nothing written.");
            return Cli.ExitFailure;
        }

        NpcChoiceImportPlan plan = NpcChoiceImport.CreatePlan(choices, valid, settings.SelectedAppearanceMods);
        foreach ((FormKey target, (string ModName, FormKey NpcFormKey) choice) in plan.Selections)
        {
            settings.SelectedAppearanceMods[target] = choice;
            GuestAppearanceReconciler.AddGuestAppearance(settings, target, choice.ModName, choice.NpcFormKey,
                SourceNpcDisplayName(settings, choice.NpcFormKey));
        }

        if (!CliSettings.Save(settings, settingsPath))
        {
            return Cli.ExitFailure;
        }

        Console.Out.WriteLine($"Imported {plan.Selections.Count} choice(s); {settings.SelectedAppearanceMods.Count} selection(s) in total.");
        if (plan.ProtectedSharedNpcs.Count > 0)
        {
            Console.Out.WriteLine($"Kept {plan.ProtectedSharedNpcs.Count} existing shared-face choice(s) the token could not restate.");
        }

        return Cli.ExitOk;
    }

    private static string SourceNpcDisplayName(Settings settings, FormKey source) =>
        settings.ModSettings.Select(m => m.NpcFormKeysToDisplayName.GetValueOrDefault(source)).FirstOrDefault(n => n != null)
        ?? source.ToString();
}
