using NPC2.Core.Services;

namespace NPC2.Cli;

/// <summary>Log sink and prompt answers for a headless run; also what the Patcher's modules log through.</summary>
public sealed class ConsolePatchHost : IPatchRunHost, IRunLog
{
    private readonly bool _verbose;
    private readonly bool _strict;
    private readonly object _lock = new();
    private int _lastPercent = -1;
    private string _lastProgressMessage = string.Empty;

    public int ErrorCount { get; private set; }
    public int WarningCount { get; private set; }

    public ConsolePatchHost(bool verbose, bool strict)
    {
        _verbose = verbose;
        _strict = strict;
    }

    public void AppendLog(string message, bool isError = false, bool forceLog = false) => Log(message, isError, forceLog);

    public void Log(string message, bool isError = false, bool forceLog = false)
    {
        if (!_verbose && !isError && !forceLog)
        {
            return;
        }

        lock (_lock)
        {
            foreach (string line in message.Split('\n'))
            {
                string text = line.TrimEnd('\r');
                if (text.Length == 0)
                {
                    continue;
                }

                if (text.StartsWith("ERROR:", StringComparison.Ordinal) || text.StartsWith("CRITICAL ERROR:", StringComparison.Ordinal))
                {
                    ErrorCount++;
                    Console.Error.WriteLine(text);
                }
                else if (text.StartsWith("WARNING:", StringComparison.Ordinal))
                {
                    WarningCount++;
                    Console.Error.WriteLine(text);
                }
                else
                {
                    Console.Out.WriteLine(text);
                }
            }
        }
    }

    public void UpdateProgress(int current, int total, string message)
    {
        lock (_lock)
        {
            int percent = total > 0 ? current * 100 / total : 0;
            if (percent == _lastPercent && message == _lastProgressMessage)
            {
                return;
            }

            if (total > 0 && percent == _lastPercent && current != total)
            {
                return;
            }

            _lastPercent = percent;
            _lastProgressMessage = message;
            Console.Out.WriteLine(total > 0 ? $"PROGRESS [{current}/{total}] {message}" : $"PROGRESS {message}");
        }
    }

    public void ResetProgress()
    {
        lock (_lock)
        {
            _lastPercent = -1;
            _lastProgressMessage = string.Empty;
        }
    }

    public void WaitingForUser() { }

    public Task<bool> ConfirmWigOutfitForwardingAsync(string message, string title)
    {
        Log($"WARNING: {title}: {message.Replace("\nContinue patching anyway?", string.Empty)}", true);
        return Task.FromResult(true);
    }

    public Task<RecastOnlyChoice> ChooseRecastOnlyAsync(string message)
    {
        Log($"WARNING: Recast-only output: {message}", true);
        return Task.FromResult(RecastOnlyChoice.ContinueRecastOnly);
    }

    public void SwitchRecastModeToHybrid() { }

    public Task<bool> ConfirmInvalidSelectionsAsync(IReadOnlyList<Validator.InvalidSelection> details)
    {
        Log($"WARNING: screening rejected {details.Count} selection(s); they are skipped.", true);
        foreach (Validator.InvalidSelection d in details)
        {
            Log($"WARNING:   {d.NpcDescription} [{d.ModName}]: {d.Reason}", true);
        }

        if (_strict)
        {
            Log("ERROR: --strict: aborting because screening rejected selections.", true);
            return Task.FromResult(false);
        }
        return Task.FromResult(true);
    }

    public void ValidationStarted() { }
    public void ValidationFinished(TimeSpan elapsed) { }
    public void PatchingStarted() { }
}
