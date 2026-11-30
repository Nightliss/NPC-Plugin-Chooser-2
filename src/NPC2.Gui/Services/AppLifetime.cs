using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace NPC2.Gui.Services;

public sealed class AppLifetime : IAppLifetime
{
    public void Shutdown() =>
        (Application.Current?.ApplicationLifetime as IControlledApplicationLifetime)?.Shutdown();
}
