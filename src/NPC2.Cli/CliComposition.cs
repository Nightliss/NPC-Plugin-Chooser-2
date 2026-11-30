using Autofac;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.CharacterViewerHost;
using NPC2.Core.Services.CharacterViewerHost.Adapters;
using NPC2.Core.Services.ModIssues;
using NPC2.Core.Services.Mugshots;
using NPC2.Core.Services.OutfitDistribution;
using SkyRender;
using SkyRender.Character;
using SkyRender.Character.Offscreen;
using SkyRender.Offscreen;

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

        builder.RegisterType<Auxilliary>().AsSelf().SingleInstance();
        builder.RegisterType<Patcher>().AsSelf().SingleInstance();
        builder.RegisterType<PatchRunService>().AsSelf().SingleInstance();
        builder.RegisterType<Validator>().AsSelf().SingleInstance();
        builder.RegisterType<AssetHandler>().AsSelf().SingleInstance();
        builder.RegisterType<BsaHandler>().AsSelf().SingleInstance();
        builder.RegisterType<DataFolderAssetAttributor>().AsSelf().SingleInstance();
        builder.RegisterType<RecordHandler>().AsSelf().SingleInstance();
        builder.RegisterType<RecordDeltaPatcher>().AsSelf().SingleInstance();
        builder.RegisterType<WigForwarder>().AsSelf().SingleInstance();
        builder.RegisterType<HeadPartWigConverter>().AsSelf().SingleInstance();
        builder.RegisterType<NpcConsistencyProvider>().AsSelf().SingleInstance();
        builder.RegisterType<PluginProvider>().AsSelf().SingleInstance();
        builder.RegisterType<GuestAppearanceReconciler>().AsSelf().SingleInstance();
        builder.RegisterType<ModScanService>().AsSelf().SingleInstance();
        builder.RegisterType<SurrogateNpcRegistry>().AsSelf().SingleInstance();
        builder.RegisterType<SkyPatcherInterface>().AsSelf().SingleInstance();
        builder.RegisterType<RecastInterface>().AsSelf().SingleInstance();
        builder.RegisterType<MasterAnalyzer>().AsSelf().SingleInstance();
        builder.RegisterType<NpcMeshResolver>().AsSelf().SingleInstance();
        builder.RegisterType<OutfitDisplayResolver>().AsSelf().SingleInstance();
        builder.RegisterType<ForwardedOutfitDistributor>().AsSelf().SingleInstance();

        // Same chain the GUI hands CharacterPreviewCache, so FaceGen consistency checks see archive and loose assets alike.
        builder.RegisterType<ConsoleRenderLogger>().As<IRenderLogger>().SingleInstance();
        builder.RegisterType<NpcChooserDataFolderAdapter>().As<IDataFolderProvider>().SingleInstance();
        builder.RegisterType<NpcChooserBsaProviderAdapter>().AsSelf().As<IBsaArchiveProvider>().SingleInstance();
        builder.RegisterType<ModelRenderSettings>().As<IRenderSettings>().SingleInstance();
        builder.RegisterType<RenderLogGate>().AsSelf().SingleInstance();
        builder.Register(c =>
            {
                BsaAssetMode.Options mode = BsaAssetMode.Read(c.Resolve<Settings>().InternalMugshot);
                IDataFolderProvider dataFolder = c.Resolve<IDataFolderProvider>();
                IBsaArchiveProvider bsaProvider = c.Resolve<IBsaArchiveProvider>();
                RenderLogGate logGate = c.Resolve<RenderLogGate>();
                IRenderLogger logger = c.Resolve<IRenderLogger>();
                return mode.BudgetBytes is { } budget
                    ? new GameAssetResolver(dataFolder, bsaProvider, logGate, logger)
                    { ExtractBsaAssetsToDisk = mode.ExtractToDisk, InMemoryAssetBudgetBytes = budget }
                    : new GameAssetResolver(dataFolder, bsaProvider, logGate, logger)
                    { ExtractBsaAssetsToDisk = mode.ExtractToDisk };
            })
            .AsSelf().SingleInstance();
        builder.RegisterType<NifMeshBuilder>().AsSelf().SingleInstance();
        builder.RegisterType<FaceGenConsistencyAnalyzer>().AsSelf().SingleInstance();

        if (issuesCache != null)
        {
            builder.RegisterInstance(issuesCache).AsSelf().ExternallyOwned();
            builder.RegisterType<ModIssueScanner>().AsSelf().SingleInstance();
        }

        return builder;
    }

    /// <summary>The offscreen renderer and mugshot generator; resolving <see cref="IOffscreenRenderer"/> creates the OpenGL context.</summary>
    public static void AddMugshots(this ContainerBuilder builder)
    {
        builder.RegisterType<NpcChooserNpcMeshDataSourceAdapter>().As<INpcMeshDataSource>().SingleInstance();
        builder.RegisterType<NpcChooserReadOnlySettingsAdapter>().As<ICharacterViewerSettings>().SingleInstance();
        builder.RegisterType<CharacterPreviewCache>().AsSelf().SingleInstance();
        builder.RegisterType<MugshotGenerator>().AsSelf().SingleInstance();
        builder.Register(c => NpcOffscreenRendererFactory.Create(c.Resolve<CharacterPreviewCache>(), c.Resolve<GameAssetResolver>(),
                c.Resolve<ICharacterViewerSettings>(), c.Resolve<RenderLogGate>(), c.Resolve<IRenderLogger>()))
            .As<IOffscreenRenderer>().SingleInstance();
    }
}
