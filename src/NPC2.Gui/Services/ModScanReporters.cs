using NPC2.Core.Services;
using NPC2.Gui.ViewModels;

namespace NPC2.Gui.Services;

public sealed class SplashModScanReporter : IModScanReporter
{
    private readonly SplashScreenViewModel _splash;

    public SplashModScanReporter(SplashScreenViewModel splash)
    {
        _splash = splash;
    }

    public void UpdateStep(string message, int totalItems = 1) => _splash.UpdateStep(message, totalItems);

    public void UpdateProgress(double percent, string message) => _splash.UpdateProgress(percent, message);

    public void IncrementProgress(string message) => _splash.IncrementProgress(message);

    public void ReportWarning(InitializationWarning warning) => _splash.ReportWarning(warning);
}

public sealed class CallbackModScanReporter : NullModScanReporter
{
    private readonly Action<InitializationWarning> _onWarning;

    public CallbackModScanReporter(Action<InitializationWarning> onWarning)
    {
        _onWarning = onWarning;
    }

    public override void ReportWarning(InitializationWarning warning) => _onWarning(warning);
}
