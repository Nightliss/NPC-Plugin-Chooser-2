using Autofac;
using NPC2.Core.Models;
using NPC2.Core.Services.CharacterViewerHost;
using NPC2.Core.Services.CharacterViewerHost.Adapters;
using NPC2.Core.Services.ModIssues;
using NPC2.Core.Services.Mugshots;
using NPC2.Core.Services.OutfitDistribution;
using SkyRender;
using SkyRender.Character;
using SkyRender.Character.Offscreen;
using SkyRender.Offscreen;

namespace NPC2.Core.Services;

/// <summary>The backend half of the app's Autofac graph, shared by the CLI and the GUI.</summary>
public static class CoreComposition
{
    public static void AddCoreServices(this ContainerBuilder builder)
    {
        builder.RegisterType<Auxilliary>().AsSelf().SingleInstance();
        builder.RegisterType<Patcher>().AsSelf().SingleInstance();
        builder.RegisterType<PatchRunService>().AsSelf().SingleInstance();
        builder.RegisterType<Validator>().AsSelf().SingleInstance();
        builder.RegisterType<OutputValidator>().AsSelf().SingleInstance();
        builder.RegisterType<AssetHandler>().AsSelf().SingleInstance();
        builder.RegisterType<BsaHandler>().AsSelf().SingleInstance();
        builder.RegisterType<DataFolderAssetAttributor>().AsSelf().SingleInstance();
        builder.RegisterType<RecordHandler>().AsSelf().SingleInstance();
        builder.RegisterType<RecordDeltaPatcher>().AsSelf().SingleInstance();
        builder.RegisterType<WigForwarder>().AsSelf().SingleInstance();
        builder.RegisterType<HeadPartWigConverter>().AsSelf().SingleInstance();
        builder.RegisterType<NpcConsistencyProvider>().AsSelf().SingleInstance();
        builder.RegisterType<NpcDescriptionProvider>().AsSelf().SingleInstance();
        builder.RegisterType<PluginProvider>().AsSelf().SingleInstance();
        builder.RegisterType<GuestAppearanceReconciler>().AsSelf().SingleInstance();
        builder.RegisterType<ModScanService>().AsSelf().SingleInstance();
        builder.RegisterType<SurrogateNpcRegistry>().AsSelf().SingleInstance();
        builder.RegisterType<SkyPatcherInterface>().AsSelf().SingleInstance();
        builder.RegisterType<RecastInterface>().AsSelf().SingleInstance();
        builder.RegisterType<MasterAnalyzer>().AsSelf().SingleInstance();
        builder.RegisterType<FaceFinderClient>().AsSelf().SingleInstance();
        builder.RegisterType<ImagePacker>().AsSelf().SingleInstance();
        builder.RegisterType<EventLogger>().AsSelf().SingleInstance();
        builder.RegisterType<NpcMeshResolver>().AsSelf().SingleInstance();
        builder.RegisterType<OutfitDisplayResolver>().AsSelf().SingleInstance();
        builder.RegisterType<ForwardedOutfitDistributor>().AsSelf().SingleInstance();

        builder.RegisterType<NpcChooserDataFolderAdapter>().As<IDataFolderProvider>().SingleInstance();
        builder.RegisterType<NpcChooserBsaProviderAdapter>().AsSelf().As<IBsaArchiveProvider>().SingleInstance();
        builder.RegisterType<RenderLogGate>().AsSelf().SingleInstance();
        builder.Register(GameAssetResolverFactory.Create).AsSelf().SingleInstance();
    }

    /// <summary>The offscreen renderer and mugshot generator; resolving <see cref="IOffscreenRenderer"/> creates the OpenGL context.</summary>
    public static void AddMugshots(this ContainerBuilder builder)
    {
        builder.RegisterType<NpcChooserNpcMeshDataSourceAdapter>().As<INpcMeshDataSource>().SingleInstance();
        builder.RegisterType<NpcChooserReadOnlySettingsAdapter>().As<ICharacterViewerSettings>().SingleInstance();
        builder.RegisterType<CharacterPreviewCache>().AsSelf().SingleInstance();
        builder.RegisterType<MugshotGenerator>().AsSelf().SingleInstance();
        builder.Register<IOffscreenRenderer>(c =>
            {
                try
                {
                    return NpcOffscreenRendererFactory.Create(c.Resolve<CharacterPreviewCache>(), c.Resolve<GameAssetResolver>(),
                        c.Resolve<ICharacterViewerSettings>(), c.Resolve<RenderLogGate>(), c.Resolve<IRenderLogger>());
                }
                catch (InvalidOperationException ex)
                {
                    StartupLogger.Log("Offscreen renderer unavailable: " + ex.Message, "WARN");
                    return new UnavailableOffscreenRenderer(ex.Message);
                }
            })
            .SingleInstance();
    }
}

public static class GameAssetResolverFactory
{
    public static GameAssetResolver Create(IComponentContext c)
    {
        BsaAssetMode.Options mode = BsaAssetMode.Read(c.Resolve<Settings>().InternalMugshot);
        StartupLogger.Log($"BSA asset mode: {(mode.ExtractToDisk ? "extract" : "memory")} " +
                          $"budget={(mode.BudgetBytes is { } b ? $"{b / (1024 * 1024)}MB" : "default")} (from {mode.Source})");
        IDataFolderProvider dataFolder = c.Resolve<IDataFolderProvider>();
        IBsaArchiveProvider bsaProvider = c.Resolve<IBsaArchiveProvider>();
        RenderLogGate logGate = c.Resolve<RenderLogGate>();
        IRenderLogger logger = c.Resolve<IRenderLogger>();
        GameAssetResolver resolver = mode.BudgetBytes is { } budget
            ? new GameAssetResolver(dataFolder, bsaProvider, logGate, logger)
            { ExtractBsaAssetsToDisk = mode.ExtractToDisk, InMemoryAssetBudgetBytes = budget }
            : new GameAssetResolver(dataFolder, bsaProvider, logGate, logger)
            { ExtractBsaAssetsToDisk = mode.ExtractToDisk };
        resolver.LooseFileLocator = CaseInsensitivePath.ResolveFile;
        return resolver;
    }
}
