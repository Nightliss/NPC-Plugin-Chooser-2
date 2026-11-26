using NPC2.Core.Services;

namespace NPC2.Cli;

public sealed class ConsoleModScanReporter : NullModScanReporter
{
    private readonly ConsolePatchHost _host;
    private readonly List<InitializationWarning> _warnings = new();
    private readonly object _lock = new();

    public ConsoleModScanReporter(ConsolePatchHost host)
    {
        _host = host;
    }

    public override void UpdateStep(string message, int totalItems = 1) => _host.UpdateProgress(0, 0, message);

    public override void UpdateProgress(double percent, string message) => _host.UpdateProgress(Math.Clamp((int)percent, 0, 100), 100, message);

    public override void ReportWarning(InitializationWarning warning)
    {
        lock (_lock)
        {
            _warnings.Add(warning);
        }
    }

    public void FlushWarnings()
    {
        List<InitializationWarning> pending;
        lock (_lock)
        {
            pending = _warnings.ToList();
            _warnings.Clear();
        }

        foreach (List<InitializationWarning> items in pending.GroupBy(w => (w.GetType(), w.GroupKey)).Select(g => g.ToList()))
        {
            _host.Log($"WARNING: {items[0].Render(items)}", forceLog: true);
        }
    }
}
