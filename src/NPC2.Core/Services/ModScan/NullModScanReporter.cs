namespace NPC2.Core.Services;

public class NullModScanReporter : IModScanReporter
{
    public virtual void UpdateStep(string message, int totalItems = 1) { }

    public virtual void UpdateProgress(double percent, string message) { }

    public virtual void IncrementProgress(string message) { }

    public virtual void ReportWarning(InitializationWarning warning) { }
}
