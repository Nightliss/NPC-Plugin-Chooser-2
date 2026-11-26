using Autofac;
using NPC2.Cli;
using NPC2.Core.Models;
using NPC2.Core.Services;

namespace NPC2.Core.Tests;

internal sealed class ScanHarness : IDisposable
{
    private readonly EnvironmentStateProvider _environment = new();
    private readonly IContainer _container;

    public ScanHarness(Settings settings)
    {
        Settings = settings;
        _container = CliComposition.Build(settings, _environment, new ConsolePatchHost(verbose: false, strict: false));
        Service = _container.Resolve<ModScanService>();
    }

    public Settings Settings { get; }

    public EnvironmentStateProvider Environment => _environment;

    public ModScanService Service { get; }

    public void Dispose()
    {
        _container.Dispose();
        _environment.Dispose();
    }
}
