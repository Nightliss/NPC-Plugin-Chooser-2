namespace NPC2.Core.Services;

public interface IModScanReporter
{
    void UpdateStep(string message, int totalItems = 1);
    void UpdateProgress(double percent, string message);
    void IncrementProgress(string message);
    void ReportWarning(InitializationWarning warning);
}
