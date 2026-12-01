using Autofac;
using Microsoft.Extensions.DependencyInjection;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.CharacterViewerHost.Adapters;
using NPC2.Core.Services.ModIssues;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services.CharacterViewerHost;
using NPC2.Gui.Services.CharacterViewerHost.Adapters;
using NPC2.Gui.ViewModels;
using NPC2.Gui.ViewModels.SetupWizard;
using NPC2.Gui.Views;
using ReactiveUI;
using ReactiveUI.Avalonia;
using ReactiveUI.Builder;
using SkyRender;
using SkyRender.Character;
using Splat;
using Splat.Autofac;
using IContainer = Autofac.IContainer;

namespace NPC2.Gui.Services;

public static class GuiComposition
{
    public static IContainer Build(Settings settings, IUiThread uiThread, IWindowService windows, IDialogService dialogs,
        Action<ContainerBuilder>? overrides = null)
    {
        var services = new ServiceCollection();
        services.AddHttpClient();
        ServiceProvider httpServices = services.BuildServiceProvider();
        var builder = new ContainerBuilder();
        builder.RegisterInstance(httpServices).AsSelf();
        builder.Register(_ => httpServices.GetRequiredService<IHttpClientFactory>()).SingleInstance();

        builder.RegisterInstance(settings).AsSelf().ExternallyOwned();
        builder.RegisterInstance(uiThread).As<IUiThread>().ExternallyOwned();
        builder.RegisterInstance(windows).As<IWindowService>().ExternallyOwned();
        builder.RegisterInstance(dialogs).As<IDialogService>().ExternallyOwned();
        RegisterGuiServices(builder);
        builder.AddCoreServices();
        builder.AddMugshots();
        RegisterRenderServices(builder);
        RegisterViewModels(builder);
        RegisterViews(builder);
        overrides?.Invoke(builder);

        AutofacDependencyResolver resolver = builder.UseAutofacDependencyResolver();
        builder.RegisterInstance(resolver);
        Locator.SetLocator(resolver);
        Locator.CurrentMutable.InitializeSplat();
        IReactiveUIBuilder reactiveUi = resolver.CreateReactiveUIBuilder();
        ((ReactiveUIBuilder)reactiveUi).WithCoreServices();
        reactiveUi.WithAvalonia().BuildApp();

        IContainer container = builder.Build();
        resolver.SetLifetimeScope(container);

        // ReactiveCommand captures the main-thread scheduler when it is created, so this must precede every view-model resolve.
        RxApp.MainThreadScheduler = AvaloniaScheduler.Instance;
        return container;
    }

    private static void RegisterGuiServices(ContainerBuilder builder)
    {
        builder.RegisterType<FilePickerService>().As<IFilePickerService>().SingleInstance();
        builder.RegisterType<ClipboardService>().As<IClipboardService>().SingleInstance();
        builder.RegisterType<ColorPickerService>().As<IColorPickerService>().SingleInstance();
        builder.RegisterType<ThemeService>().As<IThemeService>().SingleInstance();
        builder.RegisterType<AppLifetime>().As<IAppLifetime>().SingleInstance();
        builder.RegisterType<GuiUserNotifier>().As<IUserNotifier>().SingleInstance();
        builder.RegisterType<AvaloniaRenderThreadMarshaller>().As<IRenderThreadMarshaller>().SingleInstance();
        builder.RegisterType<EnvironmentStateProvider>().AsSelf().SingleInstance();
        builder.RegisterType<EasyNpcTranslator>().AsSelf().SingleInstance();
    }

    private static void RegisterRenderServices(ContainerBuilder builder)
    {
        builder.RegisterType<NpcChooserViewerLoggerAdapter>().As<IRenderLogger>().SingleInstance();
        builder.RegisterType<NpcChooserSettingsAdapter>().As<ICharacterViewerSettings>().SingleInstance();
        builder.RegisterType<AvaloniaCharacterViewerDialogs>().As<ICharacterViewerDialogs>().SingleInstance();
        builder.RegisterType<VM_CharacterViewer>().AsSelf();
        builder.RegisterType<GlViewportFailsafe>().AsSelf().SingleInstance();
        builder.RegisterType<InternalMugshotGenerator>().AsSelf().SingleInstance();
        builder.RegisterType<BatchMugshotGenerator>().AsSelf().SingleInstance();
        builder.RegisterType<NpcMugshotPrewarmer>().AsSelf().SingleInstance();
        builder.RegisterType<MugshotStalenessChecker>().AsSelf().SingleInstance();
        builder.RegisterType<GeneratedMugshotTracker>().AsSelf().SingleInstance();
        builder.RegisterType<FaceFinderCacheTracker>().AsSelf().SingleInstance();
        builder.RegisterType<MeshSurveyRunner>().AsSelf().SingleInstance();
        builder.RegisterType<FaceGenAnalysisCache>().AsSelf().SingleInstance();
        builder.Register(c =>
            {
                CharacterPreviewCache cache = c.Resolve<CharacterPreviewCache>();
                return new FaceGenConsistencyAnalyzer(cache.MeshBuilder, cache.Assets.Resolver);
            })
            .AsSelf().SingleInstance();
        builder.RegisterType<ModIssuesCache>().AsSelf().SingleInstance();
        builder.RegisterType<ModIssueScanner>().AsSelf().SingleInstance();
    }

    private static void RegisterViewModels(ContainerBuilder builder)
    {
        builder.RegisterType<MainWindowViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<NpcSelectionBarViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<SettingsViewModel>().AsSelf().As<ISettingsSaveRequester>().SingleInstance();
        builder.RegisterType<RunViewModel>().AsSelf().As<IRunLog>().SingleInstance();
        builder.RegisterType<ValidateViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<ModsViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<ModIssuesViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<SummaryViewModel>().AsSelf().SingleInstance();
        builder.RegisterType<FavoriteFacesViewModel>().AsSelf();
        builder.RegisterType<FullScreenImageViewModel>().AsSelf();
        builder.RegisterType<ModsMenuMugshotViewModel>().AsSelf();
        builder.RegisterType<NpcsMenuMugshotViewModel>().AsSelf();
        builder.RegisterType<SummaryMugshotViewModel>().AsSelf();
        builder.RegisterType<MultiImageDisplayViewModel>().AsSelf();
        builder.RegisterType<ModSettingViewModel>().AsSelf();
        builder.RegisterType<ModFaceFinderLinkerViewModel>().AsSelf();
        builder.RegisterType<InternalMugshotPreviewViewModel>().AsSelf();
        builder.RegisterType<FullScreen3DPreviewViewModel>().AsSelf();
        builder.RegisterType<MeshSurveyViewModel>().AsSelf().ExternallyOwned();
    }

    private static void RegisterViews(ContainerBuilder builder)
    {
        builder.RegisterType<MainWindow>().As<IViewFor<MainWindowViewModel>>();
        builder.RegisterType<SplashScreenWindow>().As<IViewFor<SplashScreenViewModel>>();
        builder.RegisterType<ScrollableMessageBox>().As<IViewFor<ScrollableMessageBoxViewModel>>();
        builder.RegisterType<ProgressWindow>().As<IViewFor<ProgressWindowViewModel>>();
        builder.RegisterType<WelcomeWindow>().As<IViewFor<WelcomeViewModel>>();
        builder.RegisterType<FavoriteBatchModSelectorWindow>().As<IViewFor<FavoriteBatchModSelectorViewModel>>();
        builder.RegisterType<NpcShareTargetSelectorView>().As<IViewFor<NpcShareTargetSelectorViewModel>>();
        builder.RegisterType<ModSelectorView>().As<IViewFor<ModSelectorViewModel>>();
        builder.RegisterType<MeshSurveyDialog>().As<IViewFor<MeshSurveyViewModel>>();
        builder.RegisterType<PluginSwitchSuggestionWindow>().As<IViewFor<PluginSwitchSuggestionsViewModel>>();
        builder.RegisterType<OverrideRootSelectorWindow>().As<IViewFor<OverrideRootSelectorViewModel>>();
        builder.RegisterType<ValidationScopeWindow>().As<IViewFor<ValidationScopeWindowViewModel>>();
        builder.RegisterType<SetupWizardWindow>().As<IViewFor<SetupWizardViewModel>>();
        builder.RegisterType<ResourcePluginSelectorWindow>().As<IViewFor<ResourcePluginSelectorViewModel>>();
        builder.RegisterType<MasterSelectionWindow>().As<IViewFor<MasterSelectionWindowViewModel>>();
        builder.RegisterType<ModFaceFinderLinkerWindow>().As<IViewFor<ModFaceFinderLinkerViewModel>>();
        builder.RegisterType<KeywordSelectionWindow>().As<IViewFor<KeywordSelectionViewModel>>();
        builder.RegisterType<NamePromptWindow>().As<IViewFor<NamePromptViewModel>>();
        builder.RegisterType<MasterAnalysisResultsWindow>().As<IViewFor<MasterAnalysisResultsWindowViewModel>>();
        builder.RegisterType<InvalidSelectionsWindow>().As<IViewFor<InvalidSelectionsWindowViewModel>>();
        builder.RegisterType<EasyNpcTransferWindow>().As<IViewFor<EasyNpcTransferWindowViewModel>>();
        builder.RegisterType<RandomizeOptionsView>().As<IViewFor<RandomizeOptionsViewModel>>();
        builder.RegisterType<RandomizeResultsWindow>().As<IViewFor<RandomizeResultsWindowViewModel>>();
        builder.RegisterType<ValidationResultsWindow>().As<IViewFor<ValidationResultsWindowViewModel>>();
        builder.RegisterType<FavoriteFacesWindow>().As<IViewFor<FavoriteFacesViewModel>>();
        builder.RegisterType<MultiImageDisplayView>().As<IViewFor<MultiImageDisplayViewModel>>();
        builder.RegisterType<FullScreenImageView>().As<IViewFor<FullScreenImageViewModel>>();
        builder.RegisterType<FullScreen3DPreviewView>().As<IViewFor<FullScreen3DPreviewViewModel>>();
        builder.RegisterType<NpcsView>().As<IViewFor<NpcSelectionBarViewModel>>();
        builder.RegisterType<ModsView>().As<IViewFor<ModsViewModel>>();
        builder.RegisterType<ModIssuesView>().As<IViewFor<ModIssuesViewModel>>();
        builder.RegisterType<SummaryView>().As<IViewFor<SummaryViewModel>>();
        builder.RegisterType<SettingsView>().As<IViewFor<SettingsViewModel>>();
        builder.RegisterType<RunView>().As<IViewFor<RunViewModel>>();
        builder.RegisterType<ValidateView>().As<IViewFor<ValidateViewModel>>();
    }
}
