using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Services.SetupValidation;

namespace NPC2.Cli;

public abstract class CommonOptions
{
    protected const string LoadOrderAndIniUsage =
        "-l, --load-order <file>   Plugins.txt-style load order file (default: Settings.json AmethystPluginsPath)\n" +
        "              --ini <file>          Skyrim.ini whose archive list is used (default: Settings.json SkyrimIniPath; unset uses " + SetupHelp.VanillaArchiveList + ")";

    private static readonly HashSet<string> AllCommon = new()
    {
        "-h", "--help", "--strict", "-v", "--verbose", "-s", "--settings", "-d", "--data", "-l", "--load-order", "--ini", "-r", "--release",
    };

    public string? SettingsPath { get; private set; }
    public string? DataFolder { get; private set; }
    public string? LoadOrderFile { get; private set; }
    public string? SkyrimIniFile { get; private set; }
    public SkyrimRelease? Release { get; private set; }
    public bool Strict { get; private set; }
    public bool Verbose { get; private set; }
    public bool ShowHelp { get; private set; }

    protected abstract string CommandName { get; }

    protected abstract string HelpText { get; }

    protected virtual IReadOnlySet<string> AcceptedCommon => AllCommon;

    protected virtual bool TryParseOther(string arg, Func<string?> value, out string? problem)
    {
        problem = null;
        return false;
    }

    protected virtual string? Validate() => null;

    /// <summary>True when the command should run; otherwise <paramref name="exitCode"/> holds the exit code after help or a usage error was printed.</summary>
    public static bool TryParse<T>(string[] args, out T options, out int exitCode) where T : CommonOptions, new()
    {
        options = new T();
        string? error = options.Parse(args);
        if (options.ShowHelp)
        {
            Console.Out.WriteLine(options.HelpText);
            exitCode = Cli.ExitOk;
            return false;
        }

        if (error != null)
        {
            Console.Error.WriteLine($"ERROR: {error}");
            Console.Error.WriteLine($"Run 'npc2-cli {options.CommandName} --help' for the options.");
            exitCode = Cli.ExitUsage;
            return false;
        }

        exitCode = Cli.ExitOk;
        return true;
    }

    private string? Parse(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string? Value() => i + 1 < args.Length ? args[++i] : null;

            string? error;
            if (AcceptedCommon.Contains(arg))
            {
                error = ParseCommon(arg, Value);
            }
            else if (!TryParseOther(arg, Value, out error))
            {
                error = $"unknown option '{arg}'";
            }

            if (error != null)
            {
                return error;
            }

            if (ShowHelp)
            {
                return null;
            }
        }

        return Validate();
    }

    private string? ParseCommon(string arg, Func<string?> next)
    {
        switch (arg)
        {
            case "-h" or "--help":
                ShowHelp = true;
                return null;
            case "--strict":
                Strict = true;
                return null;
            case "-v" or "--verbose":
                Verbose = true;
                return null;
        }

        string? value = next();
        if (value == null)
        {
            return $"{arg} needs a value";
        }

        switch (arg)
        {
            case "-s" or "--settings":
                SettingsPath = value;
                break;
            case "-d" or "--data":
                DataFolder = value;
                break;
            case "-l" or "--load-order":
                LoadOrderFile = value;
                break;
            case "--ini":
                SkyrimIniFile = value;
                break;
            default:
                if (!Enum.TryParse(value, ignoreCase: true, out SkyrimRelease release))
                {
                    return $"unknown release '{value}'; one of {string.Join(", ", Enum.GetNames<SkyrimRelease>())}";
                }

                Release = release;
                break;
        }

        return null;
    }
}
