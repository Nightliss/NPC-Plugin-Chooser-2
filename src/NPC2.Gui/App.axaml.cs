using Autofac;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.CharacterViewerHost;
using NPC2.Core.Services.CharacterViewerHost.Adapters;
using NPC2.Core.Services.ModIssues;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using NPC2.Gui.Services.CharacterViewerHost;
using NPC2.Gui.ViewModels;
using NPC2.Gui.Views;
using ReactiveUI;
using ReactiveUI.Avalonia;
using SkyRender;
using SkyRender.Offscreen;
using IContainer = Autofac.IContainer;

namespace NPC2.Gui;

public class App : Application
{
    private IContainer? _container;
    private bool _exitAfterStartup;
    private bool _startupCompleted;
    private IDialogService? _dialogs;
    private SplashScreenWindow? _splashWindow;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The splash is the only window until the main window opens; closing it must not end the app.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Exit += (_, _) => OnExit();
            _ = StartAsync(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        CrashLog.Install();
        try
        {
            using (ContextualPerformanceTracer.Trace("App.OnStartup"))
            {
                await RunStartupAsync(desktop);
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write("Startup", ex);
            StartupLogger.Log($"Fatal error during startup: {ex.Message}", "ERROR");
            await ReportFatalAsync(ex);
            desktop.Shutdown(1);
        }
    }

    private async Task RunStartupAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        StartupLogger.InitializeFromFileTrigger();
        StartupLogger.Log("Application starting");
        BsaContentsDiag.InitializeFromFileTrigger();
        AssetProvenanceDiag.InitializeFromFileTrigger();
        FaceGenLadderDiag.InitializeFromFileTrigger();
        RecordProvenanceDiag.InitializeFromFileTrigger();
        MemoryLogger.InitializeFromFileTrigger();
        ApplyDdsUploadPolicyFromFileTrigger();

        RxApp.MainThreadScheduler = AvaloniaScheduler.Instance;
        var uiThread = new AvaloniaUiThread();
        var windows = new WindowService(uiThread);
        IDialogService dialogs = _dialogs = new DialogService(windows);
        var queuedNotifier = new QueuedUserNotifier();
        UserNotification.Current = queuedNotifier;

        StartupLogger.Log("Showing splash screen");
        var splashVm = new SplashScreenViewModel(AppInfo.ProgramVersion, uiThread, dialogs);
        var splashWindow = new SplashScreenWindow { ViewModel = splashVm };
        _splashWindow = splashWindow;
        splashVm.RequestClose += splashWindow.Close;
        splashWindow.Show();
        splashVm.UpdateProgress(0, "Initializing application...");

        await InitializeCoreApplicationAsync(splashVm, uiThread, windows, dialogs, queuedNotifier);
        IContainer container = _container!;

        if (_exitAfterStartup)
        {
            await splashVm.CloseSplashScreenAsync();
            desktop.Shutdown();
            return;
        }

        splashVm.UpdateProgress(95, "Loading main window...");
        var mainWindow = (MainWindow)container.Resolve<IViewFor<MainWindowViewModel>>();
        mainWindow.ViewModel = container.Resolve<MainWindowViewModel>();
        Settings settings = container.Resolve<Settings>();
        MainWindowPlacement.Apply(mainWindow, settings);
        mainWindow.Closing += (_, _) => MainWindowPlacement.Save(mainWindow, settings);
        mainWindow.Show();
        desktop.MainWindow = mainWindow;
        desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;

        StartupLogger.Log("Initializing application state");
        using (ContextualPerformanceTracer.Trace("App.OnStartup.InitializeApplicationState"))
        {
            mainWindow.ViewModel!.InitializeApplicationState(isStartup: true);
        }

        _startupCompleted = true;

        splashVm.UpdateProgress(100, "Application loaded.");

        // With no mods folder yet, completion waits so the initialization after the user picks one is captured too.
        if (StartupLogger.IsEnabled && string.IsNullOrEmpty(settings.ModsFolder))
        {
            StartupLogger.DeferCompletion();
        }
        else
        {
            StartupLogger.Complete();
        }

        await Task.Delay(250);
        await splashVm.CloseSplashScreenAsync();

        await OfferSetupWizardIfFreshInstallAsync(container);
    }

    private async Task InitializeCoreApplicationAsync(SplashScreenViewModel splashVm, IUiThread uiThread, IWindowService windows,
        IDialogService dialogs, QueuedUserNotifier queuedNotifier)
    {
        splashVm.UpdateProgress(5, "Configuring type descriptors...");
        FormKeyTypeConverter.Register();

        StartupLogger.LogPhase("Loading Settings");
        splashVm.UpdateProgress(15, "Loading settings model...");
        Settings settings = SettingsViewModel.LoadSettings();
        if (RenderHarnessRunner.ConfigExists)
        {
            RenderHarnessRunner.SuppressedUseAutoGeneration = settings.UseAutoGeneration;
            settings.UseAutoGeneration = false;
            StartupLogger.Log("RenderHarness.json detected — startup mugshot auto-generation suppressed for the harness run");
        }

        StartupLogger.InitializeFromSettings(settings.LogStartup);
        AssetProvenanceDiag.SetEnabled(settings.LogAssetProvenance);
        RecordProvenanceDiag.SetEnabled(settings.LogRecordProvenance);
        StartupLogger.Log("Settings loaded successfully");

        StartupLogger.LogPhase("Dependency Injection Setup");
        splashVm.UpdateProgress(30, "Building DI container...");
        _container = GuiComposition.Build(settings, uiThread, windows, dialogs);
        IContainer container = _container;
        container.Resolve<IThemeService>().ApplyTheme(!string.IsNullOrEmpty(settings.ThemeName) ? settings.ThemeName : settings.IsDarkMode ? "Dark" : "Light");
        IUserNotifier notifier = container.Resolve<IUserNotifier>();
        UserNotification.Current = notifier;
        queuedNotifier.Replay(notifier);

        splashVm.UpdateProgress(40, "Checking for setting updates...");
        StartupLogger.Log("Running update handler");
        var updateHandler = new UpdateHandler(settings, dialogs, uiThread);
        await updateHandler.InitialCheckForUpdatesAndPatch(splashVm);
        // The preview cache reads the DDS policy once, when it is first resolved.
        TextureUploadPolicy.Apply(settings.InternalMugshot.UseCompressedTextures);
        StartupLogger.Log($"DDS upload policy: {TextureUploadPolicy.StampValue}");

        StartupLogger.LogPhase("Application Initialization");
        splashVm.UpdateProgress(65, "Initializing main application services...");
        SettingsViewModel settingsViewModel;
        using (ContextualPerformanceTracer.Trace("InitializeCoreApplicationAsync.ResolveSettingsVM"))
        {
            settingsViewModel = container.Resolve<SettingsViewModel>();
        }

        StartupLogger.Log("Starting SettingsViewModel.InitializeAsync");
        await settingsViewModel.InitializeAsync(splashVm);
        StartupLogger.Log("SettingsViewModel.InitializeAsync complete");

        // Services that iterate Settings.ModSettings (the BSA pre-warm, the patcher) need the mods population just discovered.
        try
        {
            container.Resolve<ModsViewModel>().SaveModSettingsToModel();
            StartupLogger.Log("ModsViewModel → Settings.ModSettings sync complete");
        }
        catch (Exception ex)
        {
            StartupLogger.Log("ModsViewModel → Settings.ModSettings sync failed: " + ex.Message, "WARN");
        }

        // GLFW wants the offscreen renderer constructed on the UI thread, which this is.
        try
        {
            StartupLogger.Log("Initializing CharacterViewer offscreen renderer");
            container.Resolve<IOffscreenRenderer>();
            StartupLogger.Log("CharacterViewer offscreen renderer initialized");
        }
        catch (Exception ex)
        {
            StartupLogger.Log("OffscreenRenderer initialization failed: " + ex.Message, "WARN");
        }

        IBsaArchiveProvider bsaProvider = container.Resolve<IBsaArchiveProvider>();
        _ = Task.Run(() =>
        {
            try
            {
                bsaProvider.EnsureAllArchivesOpened();
                (bsaProvider as NpcChooserBsaProviderAdapter)?.PrewarmEnabledLoadOrderArchives();
            }
            catch (Exception ex)
            {
                StartupLogger.Log("Background BSA pre-warm failed: " + ex.Message, "WARN");
            }
        });

        StartupLogger.Log("Running final update checks");
        await updateHandler.FinalCheckForUpdatesAndPatch(
            container.Resolve<NpcSelectionBarViewModel>(),
            container.Resolve<ModsViewModel>(),
            container.Resolve<PluginProvider>(),
            container.Resolve<Auxilliary>(),
            container.Resolve<EnvironmentStateProvider>(),
            splashVm);

        if (RenderHarnessRunner.ConfigExists)
        {
            StartupLogger.Log("RenderHarness.json detected — running render harness");
            splashVm.UpdateProgress(90, "Running render harness...");
            _exitAfterStartup = await RenderHarnessRunner.RunAsync(
                container.Resolve<Settings>(),
                container.Resolve<InternalMugshotGenerator>(),
                container.Resolve<GameAssetResolver>(),
                container.Resolve<ModIssueScanner>());
        }

        if (AuditScanRunner.ConfigExists)
        {
            StartupLogger.Log("AuditScan.json detected — running outfit-rendering audit scan");
            splashVm.UpdateProgress(90, "Running audit scan...");
            _exitAfterStartup |= await AuditScanRunner.RunAsync(container);
        }

        if (PatchVerifyRunner.ConfigExists)
        {
            StartupLogger.Log("PatchVerify.json detected — running patch verification harness");
            splashVm.UpdateProgress(90, "Running patch verification...");
            _exitAfterStartup |= await PatchVerifyRunner.RunAsync(container);
        }

        splashVm.UpdateProgress(90, "Core initialization complete.");
    }

    private static async Task OfferSetupWizardIfFreshInstallAsync(IContainer container)
    {
        if (!SettingsViewModel.IsFreshInstall)
        {
            return;
        }

        IWindowService windows = container.Resolve<IWindowService>();
        try
        {
            var welcome = new WelcomeViewModel();
            await windows.ShowDialogAsync(welcome);
            StartupLogger.Log($"Welcome dialog choice: {welcome.Choice}");

            SettingsViewModel settingsViewModel = container.Resolve<SettingsViewModel>();
            switch (welcome.Choice)
            {
                case WelcomeChoice.Wizard:
                    await settingsViewModel.ShowSetupWizardAsync();
                    break;
                case WelcomeChoice.ImportSettings:
                    settingsViewModel.RestoreSettingsCommand.Execute().Subscribe();
                    break;
            }
        }
        catch (Exception ex)
        {
            StartupLogger.Log("Setup wizard offer failed: " + ex.Message, "WARN");
            await container.Resolve<IDialogService>().ShowErrorAsync(
                "The setup wizard could not be opened:\n" + ExceptionLogger.GetExceptionStack(ex), "Setup Wizard");
        }
    }

    // CVR_DDS_MAX_FINAL_MIP_DIMENSION is read by the renderer library; an already-set variable wins over the file.
    private static void ApplyDdsUploadPolicyFromFileTrigger()
    {
        const string VariableName = "CVR_DDS_MAX_FINAL_MIP_DIMENSION";
        string triggerPath = AppData.Combine("DdsMaxFinalMip.txt");
        if (!File.Exists(triggerPath))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(VariableName)))
        {
            StartupLogger.Log($"DdsMaxFinalMip.txt ignored: {VariableName} already set to '{Environment.GetEnvironmentVariable(VariableName)}'");
            return;
        }

        string value = File.ReadAllText(triggerPath).Trim();
        Environment.SetEnvironmentVariable(VariableName, value);
        StartupLogger.Log($"DdsMaxFinalMip.txt: {VariableName}='{value}'");
    }

    private async Task ReportFatalAsync(Exception ex)
    {
        try
        {
            _splashWindow?.Close();
            if (_dialogs != null)
            {
                await _dialogs.ShowErrorAsync("An error occurred during startup:\n\n" + ExceptionLogger.GetExceptionStack(ex), "Startup Failed");
            }
        }
        catch (Exception dialogEx)
        {
            CrashLog.Write("Startup error dialog", dialogEx);
        }
    }

    private void OnExit()
    {
        if (_container == null)
        {
            return;
        }

        try
        {
            if (_startupCompleted)
            {
                _container.Resolve<SettingsViewModel>().SaveSettings();
            }

            if (_container.TryResolve(out IOffscreenRenderer? renderer))
            {
                renderer.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5));
            }

            _container.Resolve<PluginProvider>().Dispose();
        }
        catch (Exception ex)
        {
            CrashLog.Write("OnExit", ex);
        }
        finally
        {
            _container.Dispose();
        }
    }
}
