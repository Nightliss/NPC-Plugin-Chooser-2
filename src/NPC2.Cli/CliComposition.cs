using Autofac;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.CharacterViewerHost;
using NPC2.Core.Services.ModIssues;
using SkyRender;

namespace NPC2.Cli;

/// <summary>The backend half of the app's Autofac graph, without view models, views or the 3D renderer.</summary>
public static class CliComposition
{
    public static IContainer Build(Settings settings, EnvironmentStateProvider environment, ConsolePatchHost host, ModIssuesCache? issuesCache = null)
        => CreateBuilder(settings, environment, host, issuesCache).Build();

    public static ContainerBuilder CreateBuilder(Settings settings, EnvironmentStateProvider environment, ConsolePatchHost host, ModIssuesCache? issuesCache = null)
    {
        var builder = new ContainerBuilder();
        builder.RegisterInstance(settings).AsSelf().ExternallyOwned().SingleInstance();
        builder.RegisterInstance(environment).AsSelf().ExternallyOwned().SingleInstance();
        builder.RegisterInstance(host).AsSelf().As<IRunLog>().As<IPatchRunHost>().ExternallyOwned();
        builder.RegisterType<NoOpSettingsSaveRequester>().As<ISettingsSaveRequester>().SingleInstance();

        builder.AddCoreServices();
        builder.RegisterType<ConsoleRenderLogger>().As<IRenderLogger>().SingleInstance();
        builder.RegisterType<ModelRenderSettings>().As<IRenderSettings>().SingleInstance();
        builder.RegisterType<NifMeshBuilder>().AsSelf().SingleInstance();
        builder.RegisterType<FaceGenConsistencyAnalyzer>().AsSelf().SingleInstance();

        if (issuesCache != null)
        {
            builder.RegisterInstance(issuesCache).AsSelf().ExternallyOwned();
            builder.RegisterType<ModIssueScanner>().AsSelf().SingleInstance();
        }

        return builder;
    }
}
