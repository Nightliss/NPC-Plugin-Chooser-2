using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reactive;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.OutfitDistribution;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using NPC2.Gui.Services.CharacterViewerHost;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SkiaSharp;

namespace NPC2.Gui.ViewModels;

[DebuggerDisplay("{NpcDisplayName}")]
public class ModsMenuMugshotViewModel : ReactiveObject, IHasMugshotImage, IDisposable
{
    public delegate ModsMenuMugshotViewModel Factory(
        string imagePath,
        FormKey npcFormKey,
        string npcDisplayName,
        ModsViewModel parentVMMaster,
        bool isAmbiguousSource,
        List<ModKey> availableSourcePlugins,
        ModKey? currentSourcePlugin,
        ModSettingViewModel parentVMModSetting,
        CancellationToken cancellationToken
    );

    private readonly ModsViewModel _parentVMMaster;
    private readonly ModSettingViewModel _parentVMModSetting;
    private readonly NpcConsistencyProvider _consistencyProvider;
    private readonly Settings _settings;
    private readonly NpcSelectionBarViewModel _npcSelectionBar;
    private readonly FaceFinderClient _faceFinderClient;
    private readonly IDialogService _dialogs;
    private readonly IWindowService _windows;
    private readonly IUiThread _uiThread;
    private readonly InternalMugshotGenerator _internalMugshotGenerator;
    private readonly GeneratedMugshotTracker _tracker;
    private readonly FaceFinderCacheTracker _faceFinderTracker;
    private readonly MugshotStalenessChecker _stalenessChecker;
    private readonly ImagePacker _imagePacker;
    private readonly Func<InternalMugshotPreviewViewModel> _internalPreviewFactory;
    private readonly OutfitDisplayResolver _outfitDisplayResolver;
    private readonly DataFolderAssetAttributor _dataFolderAttributor;
    private readonly CancellationToken _cancellationToken;
    private readonly CompositeDisposable _disposables = new();

    public string ImagePath { get; set; }
    public FormKey NpcFormKey { get; }
    public string NpcDisplayName { get; }

    // For a real mugshot this is just the NPC name + FormKey. For a placeholder
    // (HasMugshot == false) it additionally lists the on-disk locations NPC2
    // checks for each mugshot source, so the user knows where to drop a curated
    // image or look for a cached / auto-generated one.
    [ObservableAsProperty] public string? ToolTipText { get; }

    [Reactive] public double ImageWidth { get; set; }
    [Reactive] public double ImageHeight { get; set; }

    // HasMugshot is true if ImagePath points to a REAL mugshot, false if it's a placeholder or invalid.
    [Reactive] public bool HasMugshot { get; private set; }
    public bool IsVisible { get; set; }

    [Reactive] public bool IsSelected { get; set; }
    [Reactive] public SolidColorBrush BorderColor { get; set; }
    private readonly SolidColorBrush _selectedBrush = new(Colors.LimeGreen);
    private readonly SolidColorBrush _deselectedBrush = new(Colors.Gray);

    // Backed rather than auto so a LIVE tile reports the mugshot OUTPUT
    // dimensions to the packer regardless of what any bitmap load stored —
    // mirrors NpcsMenuMugshotViewModel; see the comment there.
    private int _originalPixelWidth;
    private int _originalPixelHeight;
    private double _originalDipWidth;
    private double _originalDipHeight;
    private double _originalDipDiagonal;
    private int LiveTileOutputWidth => Math.Max(1, _settings.InternalMugshot.OutputWidth);
    private int LiveTileOutputHeight => Math.Max(1, _settings.InternalMugshot.OutputHeight);
    public int OriginalPixelWidth
    {
        get => IsLiveTile ? LiveTileOutputWidth : _originalPixelWidth;
        set => _originalPixelWidth = value;
    }
    public int OriginalPixelHeight
    {
        get => IsLiveTile ? LiveTileOutputHeight : _originalPixelHeight;
        set => _originalPixelHeight = value;
    }
    public double OriginalDipWidth
    {
        get => IsLiveTile ? LiveTileOutputWidth : _originalDipWidth;
        set => _originalDipWidth = value;
    }
    public double OriginalDipHeight
    {
        get => IsLiveTile ? LiveTileOutputHeight : _originalDipHeight;
        set => _originalDipHeight = value;
    }
    public double OriginalDipDiagonal
    {
        get => IsLiveTile
            ? Math.Sqrt((double)LiveTileOutputWidth * LiveTileOutputWidth
                        + (double)LiveTileOutputHeight * LiveTileOutputHeight)
            : _originalDipDiagonal;
        set => _originalDipDiagonal = value;
    }
    [Reactive] public IImage? MugshotSource { get; set; }
    private Bitmap? _ownedBitmap;
    private SKBitmap? _inMemoryPixels;

    // --- Live Tile state (mirrors NpcsMenuMugshotViewModel; in the Mods menu the
    // NPC is its own appearance target, so the persisted key's source NPC
    // equals NpcFormKey — which makes a tile made live here also live on the
    // same NPC/mod pair in the NPCs menu, and vice versa). ---
    [Reactive] public bool IsLiveTile { get; private set; }
    [Reactive] public InternalMugshotPreviewViewModel? LiveTilePreview { get; private set; }
    public bool CanBeLiveTile => !_parentVMModSetting.IsMugshotOnlyEntry && !NpcFormKey.IsNull;

    public bool IsAmbiguousSource { get; }
    public ObservableCollection<ModKey> AvailableSourcePlugins { get; } = new();
    [Reactive] public ModKey? CurrentSourcePlugin { get; set; }

    [Reactive] public bool IsFavorite { get; set; }

    [Reactive] public bool IsLoading { get; private set; }
    [Reactive] public double LoadingIconRadiusModifier { get; set; } = 0.2;

    [Reactive] public bool HasMissingAssets { get; set; } = false;
    [Reactive] public string MissingAssetNotificationText { get; set; } = string.Empty;
    /// <summary>Outfit-asset badge: the outfit/headgear is missing meshes/textures
    /// (re-render-eligible) and/or has a stale-physics-config link (informational —
    /// render correct, never re-stales). Kept separate from the base NPC's
    /// <see cref="HasMissingAssets"/>; see NpcsMenuMugshotViewModel.</summary>
    [Reactive] public bool HasMissingOutfitAssets { get; set; } = false;
    [Reactive] public string MissingOutfitAssetsText { get; set; } = string.Empty;
    /// <summary>Data-folder-asset badge: the render pulled non-vanilla assets
    /// from the data folder because they weren't in this mod's Corresponding
    /// Mod Folders (runtime dependencies). Informational only; see
    /// NpcsMenuMugshotViewModel.</summary>
    [Reactive] public bool HasDataFolderAssets { get; set; } = false;
    [Reactive] public string DataFolderAssetsText { get; set; } = string.Empty;
    /// <summary>Outfit-conflict badge (Include Outfit overridden at runtime by
    /// SkyPatcher/SPID, or NPC2's SkyPatcher ini not conflict-winning) —
    /// computed live from current configs; see NpcsMenuMugshotViewModel.</summary>
    [Reactive] public bool HasOutfitNotice { get; set; } = false;
    [Reactive] public string OutfitNoticeText { get; set; } = string.Empty;

    public ModSettingViewModel ParentVMModSetting => _parentVMModSetting;
    public bool CanOpenModFolder => _parentVMModSetting.CorrespondingFolderPaths.Any();
    public bool CanOpenMugshotFolder => HasMugshot;

    public string MugshotFolderPath => HasMugshot && !string.IsNullOrEmpty(ImagePath)
        ? Path.GetDirectoryName(ImagePath) ?? string.Empty
        : string.Empty;

    public ObservableCollection<ModPageInfo> ModPageUrls { get; } = new();
    [ObservableAsProperty] public bool CanVisitModPage { get; }
    [ObservableAsProperty] public bool HasSingleModPage { get; }

    public ReactiveCommand<Unit, Unit> ToggleFullScreenCommand { get; }
    public ReactiveCommand<Unit, Unit> Show3DPreviewCommand { get; }
    public ReactiveCommand<Unit, Unit> ToggleLiveTileCommand { get; }
    public ReactiveCommand<Unit, Unit> JumpToNpcCommand { get; }
    public ReactiveCommand<ModKey, Unit> SetNpcSourcePluginCommand { get; }
    public ReactiveCommand<Unit, Unit> SelectSameSourcePluginWherePossibleCommand { get; }
    public ReactiveCommand<Unit, Unit> AddToFavoritesCommand { get; }
    public ReactiveCommand<string, Unit> OpenFolderCommand { get; }
    public ReactiveCommand<string, Unit> VisitModPageCommand { get; }

    private static readonly string FullPlaceholderPath = ResourcePaths.Of("No Mugshot.png");

    public record ModPageInfo(string DisplayName, string Url);

    public ModsMenuMugshotViewModel(
        string imagePath,
        FormKey npcFormKey,
        string npcDisplayName,
        ModsViewModel parentVMMaster,
        bool isAmbiguousSource,
        List<ModKey> availableSourcePlugins,
        ModKey? currentSourcePlugin,
        ModSettingViewModel parentVMModSetting,
        // --- Auto-resolved by Autofac ---
        NpcConsistencyProvider consistencyProvider,
        Settings settings,
        NpcSelectionBarViewModel npcSelectionBar,
        FaceFinderClient faceFinderClient,
        IDialogService dialogs,
        IWindowService windows,
        IUiThread uiThread,
        InternalMugshotGenerator internalMugshotGenerator,
        MugshotStalenessChecker stalenessChecker,
        ImagePacker imagePacker,
        Func<InternalMugshotPreviewViewModel> internalPreviewFactory,
        GeneratedMugshotTracker tracker,
        FaceFinderCacheTracker faceFinderTracker,
        OutfitDisplayResolver outfitDisplayResolver,
        DataFolderAssetAttributor dataFolderAttributor,
        CancellationToken cancellationToken
    )
    {
        _parentVMMaster = parentVMMaster;
        _parentVMModSetting = parentVMModSetting;
        _consistencyProvider = consistencyProvider;
        _settings = settings;
        _npcSelectionBar = npcSelectionBar;
        _faceFinderClient = faceFinderClient;
        _dialogs = dialogs;
        _windows = windows;
        _uiThread = uiThread;
        _internalMugshotGenerator = internalMugshotGenerator;
        _stalenessChecker = stalenessChecker;
        _imagePacker = imagePacker;
        _internalPreviewFactory = internalPreviewFactory;
        _tracker = tracker;
        _faceFinderTracker = faceFinderTracker;
        _outfitDisplayResolver = outfitDisplayResolver;
        _dataFolderAttributor = dataFolderAttributor;
        _cancellationToken = cancellationToken;

        ImagePath = imagePath; // Store the given path (could be real or placeholder)

        NpcFormKey = npcFormKey;
        NpcDisplayName = npcDisplayName;
        IsVisible = true;

        IsFavorite = _settings.FavoriteFaces.Contains((NpcFormKey, _parentVMModSetting.DisplayName));

        // START MODIFIED SECTION
        // Set initial selection state based on the consistency provider
        IsSelected = _consistencyProvider.IsModSelected(NpcFormKey, _parentVMModSetting.DisplayName, NpcFormKey);

        // Set initial border color and subscribe to future changes in selection
        BorderColor = IsSelected ? _selectedBrush : _deselectedBrush;
        this.WhenAnyValue(x => x.IsSelected)
            .Skip(1) // Skip the initial value
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(selected => BorderColor = selected ? _selectedBrush : _deselectedBrush)
            .DisposeWith(_disposables);

        // Subscribe to global selection changes to keep this mugshot's border up to date
        _consistencyProvider.NpcSelectionChanged
            .Where(args => args.NpcFormKey == NpcFormKey)
            .ObserveOn(RxApp.MainThreadScheduler)
            .Subscribe(args => IsSelected = (args.SelectedModName == _parentVMModSetting.DisplayName &&
                                             args.SourceNpcFormKey.Equals(NpcFormKey)))
            .DisposeWith(_disposables);
        // END MODIFIED SECTION

        IsAmbiguousSource = isAmbiguousSource;
        CurrentSourcePlugin = currentSourcePlugin;

        if (IsAmbiguousSource && availableSourcePlugins != null)
        {
            AvailableSourcePlugins =
                new ObservableCollection<ModKey>(availableSourcePlugins.OrderBy(k => k.FileName.String));
        }

        // Determine if the provided imagePath is a real mugshot or the placeholder
        // Compare against the static FullPlaceholderPath
        bool isActualMugshotFile = !string.IsNullOrWhiteSpace(imagePath) &&
                                   AppFiles.FileExists(imagePath) &&
                                   !imagePath.Equals(FullPlaceholderPath, StringComparison.OrdinalIgnoreCase);
        HasMugshot = isActualMugshotFile; // Set HasMugshot based on this check

        // Skip the curated pre-load when AutoGen outranks Downloaded in the
        // user's priority order — the priority loop in LoadRealImageAsync
        // should drive AutoGen first, with Downloaded actively loaded on
        // its turn as a fallback if AutoGen produces nothing.
        _ = LoadInitialImageAsync(placeholderOnly: ShouldDeferCuratedLoad());

        // Placeholder tiles get an expanded tooltip listing the expected image
        // paths for each source; real mugshots keep the plain name + FormKey.
        string baseToolTip = $"{NpcDisplayName} ({NpcFormKey})";
        this.WhenAnyValue(x => x.HasMugshot)
            .Select(hasMugshot => hasMugshot
                ? baseToolTip
                : $"{baseToolTip}\n\n{BuildExpectedPathsTooltip()}")
            .ToPropertyEx(this, x => x.ToolTipText)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.ModPageUrls.Count)
            .Select(count => count > 0)
            .ToPropertyEx(this, x => x.CanVisitModPage)
            .DisposeWith(_disposables);

        this.WhenAnyValue(x => x.ModPageUrls.Count)
            .Select(count => count == 1)
            .ToPropertyEx(this, x => x.HasSingleModPage)
            .DisposeWith(_disposables);

        foreach (string modPath in _parentVMModSetting.CorrespondingFolderPaths)
        {
            string metaPath = Path.Combine(modPath, "meta.ini");
            if (AppFiles.FileExists(metaPath))
            {
                (string? gameName, string? modId) = ParseMetaIni(metaPath);
                if (!string.IsNullOrWhiteSpace(gameName) && !string.IsNullOrWhiteSpace(modId))
                {
                    string url = $"https://www.nexusmods.com/{gameName}/mods/{modId}";
                    string folderName = Path.GetFileName(modPath.TrimEnd(Path.DirectorySeparatorChar));
                    ModPageUrls.Add(new ModPageInfo(folderName, url));
                }
            }
        }


        // ToggleFullScreenCommand can now operate on the placeholder too. Also
        // accept an in-memory MugshotSource (auto-generated tiles populate it
        // without going through ImagePath/File.Exists).
        IObservable<bool> canToggleFullScreen =
            this.WhenAnyValue(x => x.ImagePath, x => x.MugshotSource,
                (path, src) => src != null
                    || (!string.IsNullOrWhiteSpace(path) && AppFiles.FileExists(path)));
        ToggleFullScreenCommand =
            ReactiveCommand.CreateFromTask(ToggleFullScreenAsync, canToggleFullScreen).DisposeWith(_disposables);

        // 3D preview: any non-mugshot-only entry. Base Game ships with empty
        // CorrespondingFolderPaths (records + assets come from the vanilla
        // data folder and BSAs, which the renderer's vanilla scope already
        // covers), so we don't gate on folder count here.
        IObservable<bool> canShow3DPreview = Observable.Return(
            !_parentVMModSetting.IsMugshotOnlyEntry
            && !npcFormKey.IsNull);
        Show3DPreviewCommand =
            ReactiveCommand.CreateFromTask(Show3DPreviewAsync, canShow3DPreview).DisposeWith(_disposables);

        // Live tile: same eligibility as the 3D preview.
        ToggleLiveTileCommand = ReactiveCommand.Create(() =>
        {
            if (IsLiveTile)
            {
                DeactivateLiveTile();
            }
            else
            {
                ActivateLiveTile();
            }
        }, canShow3DPreview).DisposeWith(_disposables);

        JumpToNpcCommand = ReactiveCommand.CreateFromTask(JumpToNpc).DisposeWith(_disposables);

        IObservable<bool> canSetNpcSource = this.WhenAnyValue(x => x.IsAmbiguousSource).Select(isAmbiguous => isAmbiguous);
        SetNpcSourcePluginCommand = ReactiveCommand.CreateFromTask<ModKey>(SetNpcSourcePluginInternalAsync, canSetNpcSource)
            .DisposeWith(_disposables);

        SelectSameSourcePluginWherePossibleCommand = ReactiveCommand.CreateFromTask(async () =>
            {
                if (CurrentSourcePlugin.HasValue)
                {
                    await _parentVMModSetting.SetAndNotifySourcePluginForAll(CurrentSourcePlugin.Value);
                }
            },
            this.WhenAnyValue(x => x.IsAmbiguousSource, x => x.CurrentSourcePlugin,
                (ambiguous, source) => ambiguous && source.HasValue)).DisposeWith(_disposables);

        AddToFavoritesCommand = ReactiveCommand.Create(ToggleFavorite).DisposeWith(_disposables);

        OpenFolderCommand = ReactiveCommand.Create<string>(Auxilliary.OpenFolder).DisposeWith(_disposables);
        VisitModPageCommand = ReactiveCommand.Create<string>(Auxilliary.OpenUrl).DisposeWith(_disposables);

        ToggleFullScreenCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Error showing image: ", ex))
            .DisposeWith(_disposables);
        JumpToNpcCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Error jumping to NPC: ", ex))
            .DisposeWith(_disposables);
        SetNpcSourcePluginCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Error setting NPC source plugin: ", ex))
            .DisposeWith(_disposables);

        AddToFavoritesCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Error updating favorites: ", ex))
            .DisposeWith(_disposables);
        OpenFolderCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Error opening folder: ", ex))
            .DisposeWith(_disposables);
        VisitModPageCommand.ThrownExceptions
            .SubscribeSerialAsync(async ex => await _dialogs.ShowExceptionAsync("Could not open URL: ", ex))
            .DisposeWith(_disposables);
    }

    /// <summary>Loads the tile's initial image. Default behavior: load the
    /// curated file at <see cref="ImagePath"/> if present, otherwise the
    /// placeholder. When <paramref name="placeholderOnly"/> is true, skips
    /// the curated load and shows only the placeholder — used when
    /// AutoGeneration outranks DownloadedMugshots in
    /// <see cref="Settings.MugshotSourcePriority"/>, so the curated doesn't
    /// flicker into view before <see cref="LoadRealImageAsync"/>'s priority
    /// loop decides which source wins.</summary>
    public async Task LoadInitialImageAsync(bool placeholderOnly = false)
    {
        if (MugshotSource != null)
        {
            return; // Already loaded
        }

        string pathToLoad =
            (!placeholderOnly && !string.IsNullOrWhiteSpace(ImagePath) && AppFiles.FileExists(ImagePath))
                ? ImagePath
                : FullPlaceholderPath;

        if (!AppFiles.FileExists(pathToLoad))
        {
            HasMugshot = false;
            return;
        }

        try
        {
            // A curated (non-auto-generated) real file is a real mugshot outright.
            // An auto-generated PNG was historically treated as a placeholder that
            // needs a staleness check, so it loaded dimmed (HasMugshot=false) and
            // only flipped to full opacity after the bounded LoadRealImageAsync
            // re-validation pass — which left fresh, already-correct tiles greyed
            // for seconds while they waited in the render queue behind brand-new
            // NPCs. Do that staleness check up front instead: a fresh auto-gen PNG
            // that no higher-priority source would override is a real mugshot now,
            // so it shows at full opacity immediately and TriggerAsyncMugshotGeneration
            // never queues it. Stale / overridable auto-gen still loads dimmed and
            // goes through the priority loop.
            bool isRealFile = !pathToLoad.Equals(FullPlaceholderPath, StringComparison.OrdinalIgnoreCase);
            bool isAutoGen = isRealFile && MugshotPngMetadata.TryRead(pathToLoad) != null;
            HasMugshot = isRealFile && (!isAutoGen || IsFreshAuthoritativeAutoGen(pathToLoad));
            if (HasMugshot && isAutoGen)
            {
                // Mirror the second pass's UpdateUIAfterSuccess so an autogen-only
                // mod still reports valid mugshots when we skip that pass.
                _parentVMModSetting.HasValidMugshots = true;
            }

            // Read PNG metadata too if this is an Internal-renderer auto-generated PNG, so the
            // missing-asset overlay survives across app restarts. Decoupled from
            // the bitmap result so a malformed JSON doesn't prevent the image
            // from showing.
            bool tryReadAssetMeta = isAutoGen;

            // Load bitmap and dimensions on a background thread
            (Bitmap bmp, (int PixelWidth, int PixelHeight, double DipWidth, double DipHeight) dimensions, List<string> meshes, List<string> textures, List<string> physicsNotices, List<string> missingOutfitAssets, List<string> dataFolderAssets, string? faceGenMismatch, string outfitNotice) loadResult = await Task.Run(() =>
            {
                var bmp = new Bitmap(pathToLoad);

                (int PixelWidth, int PixelHeight, double DipWidth, double DipHeight) dimensions = ImagePacker.GetImageDimensions(pathToLoad);

                List<string> meshes = new();
                List<string> textures = new();
                List<string> physicsNotices = new();
                List<string> missingOutfitAssets = new();
                List<string> dataFolderAssets = new();
                string? faceGenMismatch = null;
                if (tryReadAssetMeta)
                {
                    string? json = MugshotPngMetadata.TryRead(pathToLoad);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        InternalMugshotMetadata.TryReadMissingAssets(json, out meshes, out textures);
                        faceGenMismatch = InternalMugshotMetadata.TryReadFaceGenMismatch(json);
                        physicsNotices = InternalMugshotMetadata.TryReadPhysicsConfigNotices(json);
                        missingOutfitAssets = InternalMugshotMetadata.TryReadMissingOutfitAssets(json);
                        dataFolderAssets = InternalMugshotMetadata.TryReadDataFolderAssets(json);
                    }
                }

                // Outfit-conflict notice — live simulation of Include Outfit
                // vs SkyPatcher/SPID for this tile's NPC (its own target in
                // the Mods menu).
                string outfitNotice = ComputeOutfitNoticeSafe();

                return (bmp, dimensions, meshes, textures, physicsNotices, missingOutfitAssets, dataFolderAssets, faceGenMismatch, outfitNotice);
            });

            // Always apply (even with empty lists) so a re-load of a tile whose
            // PNG was regenerated without missing assets clears any stale
            // overlay state from the in-memory VM.
            if (tryReadAssetMeta)
            {
                ApplyMissingAssetNotifications(loadResult.meshes, loadResult.textures, loadResult.faceGenMismatch);
                ApplyOutfitAssetNotices(loadResult.missingOutfitAssets, loadResult.physicsNotices);
                ApplyDataFolderAssetNotices(loadResult.dataFolderAssets);
            }

            OutfitNoticeText = loadResult.outfitNotice;
            HasOutfitNotice = loadResult.outfitNotice.Length > 0;

            // Assign results back on the UI thread
            (int PixelWidth, int PixelHeight, double DipWidth, double DipHeight) dims = loadResult.dimensions;
            SetBitmap(loadResult.bmp);
            OriginalPixelWidth = dims.PixelWidth;
            OriginalPixelHeight = dims.PixelHeight;
            OriginalDipWidth = dims.DipWidth;
            OriginalDipHeight = dims.DipHeight;
            OriginalDipDiagonal = Math.Sqrt(dims.DipWidth * dims.DipWidth + dims.DipHeight * dims.DipHeight);
            // MODIFICATION: Only set display dimensions if they haven't been set externally (e.g., by the packer)
            if (ImageWidth == 0 && ImageHeight == 0)
            {
                ImageWidth = OriginalDipWidth;
                ImageHeight = OriginalDipHeight;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error in LoadInitialImageAsync for '{ImagePath}': {ExceptionLogger.GetExceptionStack(ex)}");
            HasMugshot = false;
        }
    }

    /// <summary>True when <paramref name="autoGenPath"/> is a fresh auto-generated
    /// mugshot that no higher-priority enabled source would override — i.e. the
    /// priority loop in <see cref="LoadRealImageAsync"/> would just re-display it.
    /// Lets <see cref="LoadInitialImageAsync"/> treat it as a real mugshot up
    /// front (full opacity, skip the bounded re-validation pass) instead of
    /// loading it dimmed and waiting for a slot behind genuine renders.</summary>
    private bool IsFreshAuthoritativeAutoGen(string autoGenPath)
    {
        if (!IsAutoGenTopSource())
        {
            return false;
        }
        return !_stalenessChecker.NeedsRegeneration(autoGenPath, NpcFormKey);
    }

    /// <summary>True when AutoGeneration is the source the priority loop would
    /// settle on for a tile whose only on-disk image is auto-generated. Downloaded
    /// can't override here (an auto-gen ImagePath means the pre-scan found no
    /// curated mugshot), but FaceFinder can fetch a brand-new image even on a
    /// cache miss, so don't short-circuit when it's enabled and ranked above
    /// AutoGen — let the priority loop give it its turn.</summary>
    private bool IsAutoGenTopSource()
    {
        if (!_settings.UseAutoGeneration)
        {
            return false;
        }

        List<MugshotSourceType> priority = _settings.MugshotSourcePriority;
        if (priority == null)
        {
            return true;
        }

        int autoGenIdx = priority.IndexOf(MugshotSourceType.AutoGeneration);
        if (autoGenIdx < 0)
        {
            return false;
        }

        if (_settings.UseFaceFinderFallback)
        {
            int faceFinderIdx = priority.IndexOf(MugshotSourceType.FaceFinder);
            if (faceFinderIdx >= 0 && faceFinderIdx < autoGenIdx)
            {
                return false;
            }
        }
        return true;
    }

    private async Task ToggleFullScreenAsync()
    {
        FullScreenImageViewModel? fullScreenVM = null;
        if (AppFiles.FileExists(ImagePath))
        {
            fullScreenVM = new FullScreenImageViewModel(ImagePath);
        }
        else if (_inMemoryPixels != null)
        {
            using SKData data = _inMemoryPixels.Encode(SKEncodedImageFormat.Png, 100);
            using Stream stream = data.AsStream();
            fullScreenVM = FullScreenImageViewModel.FromOwnedBitmap(new Bitmap(stream));
        }

        if (fullScreenVM == null)
        {
            await _dialogs.ShowWarningAsync("Mugshot image (or placeholder) not found or path is invalid.");
            return;
        }

        using (fullScreenVM)
        {
            await _windows.ShowDialogAsync(fullScreenVM);
        }
    }

    /// <summary>
    /// Launches the per-tile 3D preview popup scoped to this tile's source
    /// mod (records + assets resolved against
    /// <see cref="_parentVMModSetting"/>'s plugins / folders rather than
    /// the user's currently-selected appearance mod). The popup hosts
    /// the preview view in a fresh
    /// <see cref="InternalMugshotPreviewViewModel"/> instance — its own GL
    /// context, independent of the Settings-panel preview, so the two can
    /// coexist without trampling each other's scene state.
    /// </summary>
    private async Task Show3DPreviewAsync()
    {
        try
        {
            InternalMugshotPreviewViewModel inner = _internalPreviewFactory();
            inner.PersistAttireToggles = false;
            ModSetting modSetting = _parentVMModSetting.SaveToModel();
            string title = $"3D Preview — {NpcDisplayName} ({_parentVMModSetting.DisplayName})";
            var fsVm = new FullScreen3DPreviewViewModel(inner, _settings, title);

            // Dispose is idempotent; the preview view normally disposes first with its own GL context current.
            _windows.Show(fsVm, inner.Dispose);

            try { await inner.LoadAsync(NpcFormKey, modSetting); }
            catch (Exception ex)
            {
                Debug.WriteLine($"Show3DPreview: LoadAsync failed: {ExceptionLogger.GetExceptionStack(ex)}");
            }
        }
        catch (Exception ex)
        {
            await _dialogs.ShowExceptionAsync("Failed to open 3D preview:\n", ex);
        }
    }

    // -------- Live Tile activation / deactivation (mirrors NpcsMenuMugshotViewModel;
    // see the comments there for the GL-teardown ordering rationale and for why
    // live-tile state is deliberately transient — no persistence, forgotten on
    // mod switch and app restart) --------

    public void ActivateLiveTile()
    {
        if (LiveTilePreview != null)
        {
            return;
        }

        if (!CanBeLiveTile)
        {
            return;
        }

        try
        {
            InternalMugshotPreviewViewModel inner = _internalPreviewFactory();
            inner.PersistAttireToggles = false;
            ModSetting modSetting = _parentVMModSetting.SaveToModel();

            LiveTilePreview = inner;
            IsLiveTile = true;
            _parentVMMaster.RequestMugshotResize();

            _ = LoadLiveTileAsync(inner, modSetting);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(
                $"ActivateLiveTile failed for {NpcDisplayName}: {ExceptionLogger.GetExceptionStack(ex)}");
            DeactivateLiveTile();
        }
    }

    private async Task LoadLiveTileAsync(InternalMugshotPreviewViewModel inner, ModSetting modSetting)
    {
        try
        {
            await inner.LoadAsync(NpcFormKey, modSetting);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(
                $"Live tile LoadAsync failed for {NpcDisplayName}: {ExceptionLogger.GetExceptionStack(ex)}");
        }
    }

    public void DeactivateLiveTile()
    {
        InternalMugshotPreviewViewModel? preview = LiveTilePreview;
        if (preview == null && !IsLiveTile)
        {
            return;
        }

        IsLiveTile = false;
        if (preview != null && !preview.RequestViewShutdown())
        {
            preview.Dispose();
        }
        LiveTilePreview = null;
        _parentVMMaster.RequestMugshotResize();
    }

    private void ToggleFavorite()
    {
        (FormKey NpcFormKey, string DisplayName) favoriteTuple = (NpcFormKey, _parentVMModSetting.DisplayName);
        if (IsFavorite)
        {
            _settings.FavoriteFaces.Remove(favoriteTuple);
            IsFavorite = false;
            Debug.WriteLine($"Removed {favoriteTuple} from favorites.");
        }
        else
        {
            _settings.FavoriteFaces.Add(favoriteTuple);
            IsFavorite = true;
            Debug.WriteLine($"Added {favoriteTuple} to favorites.");
        }
    }

    private Task JumpToNpc() => _parentVMMaster.NavigateToNpc(NpcFormKey);

    private async Task SetNpcSourcePluginInternalAsync(ModKey selectedPluginKey)
    {
        if (!IsAmbiguousSource)
        {
            Debug.WriteLine(
                $"SetNpcSourcePluginInternalAsync called for non-ambiguous NPC {NpcFormKey}. This should not happen.");
            return;
        }

        if (selectedPluginKey.IsNull)
        {
            Debug.WriteLine($"SetNpcSourcePluginInternalAsync called with a null/invalid ModKey for NPC {NpcFormKey}.");
            return;
        }

        // Call back to the parent ModSettingViewModel to handle the logic
        // It returns true if the underlying data was actually changed and RefreshNpcLists was called.
        bool successfullyUpdated = await _parentVMModSetting.SetSingleNpcSourcePlugin(NpcFormKey, selectedPluginKey);

        if (successfullyUpdated)
        {
            // The parent ModSettingViewModel has updated its NpcSourcePluginMap.
            // Now, this specific ModsMenuMugshotViewModel instance should update its own CurrentSourcePlugin
            // to reflect the new choice for the context menu checkmark.
            // We can re-fetch it from the parent's map.
            if (_parentVMModSetting.NpcPluginDisambiguation.TryGetValue(NpcFormKey, out ModKey newResolvedSource))
            {
                CurrentSourcePlugin = newResolvedSource;
            }
            else
            {
                // This case should be rare if SetSingleNpcSourcePlugin succeeded and RefreshNpcLists ran.
                // It implies the NPC might have been removed or is no longer ambiguous after the refresh.
                // For safety, set to null or the passed key.
                CurrentSourcePlugin = selectedPluginKey;
                Debug.WriteLine(
                    $"Warning: Could not re-resolve source for NPC {NpcFormKey} from NpcSourcePluginMap after setting. Displayed checkmark might be based on direct selection.");
            }
        }
        // No need to call anything on _parentVMMaster (ModsViewModel) to refresh the whole panel.
    }

    private async Task HandleSuccessfulDownload(byte[] imageData, FaceFinderResult faceData, string baseSavePath,
        CancellationToken token)
    {
        string finalImagePath;
        if (_settings.CacheFaceFinderImages)
        {
            // Unrecognized bytes (e.g. an HTML error page) throw, as ImageSharp's DetectFormat did,
            // rather than being cached under an image extension.
            string extension = ImageHeaderReader.DetectExtension(imageData)
                            ?? throw new NotSupportedException("Downloaded FaceFinder data is not a recognized image format.");
            finalImagePath = $"{baseSavePath}.{extension}";

            AppFiles.CreateDirectory(Path.GetDirectoryName(finalImagePath)!);
            try
            {
                await AppFiles.WriteAllBytesAsync(finalImagePath, imageData, token);
                // WriteMetadataAsync also adds the path to CachedFaceFinderPaths
                // on its own, but goes via a bare HashSet.Add — wrap with the
                // FaceFinder tracker afterwards so the addition fires
                // RequestThrottledSave for crash-safe persistence.
                await _faceFinderClient.WriteMetadataAsync(finalImagePath, faceData);
                _faceFinderTracker.Track(finalImagePath);
            }
            catch
            {
                // Partial-write defense scoped to the FaceFinder cache (NOT
                // GeneratedMugshotPaths — these two cache buckets are
                // deliberately disjoint so "Delete All Auto-Generated" and
                // "Delete Cached FaceFinder Images" don't cross-delete).
                _faceFinderTracker.TrackIfFileExists(finalImagePath);
                throw;
            }

            await SetImageSourceAsync(finalImagePath, isPlaceholder: false);
            Debug.WriteLine($"Downloaded and cached mugshot for {NpcFormKey} as .{extension}");
        }
        else
        {
            finalImagePath = "in-memory";
            await SetImageSourceFromMemoryAsync(imageData);
            Debug.WriteLine($"Downloaded mugshot for {NpcFormKey} into memory (no cache).");
        }

        await UpdateUIAfterSuccess();
    }

    private async Task UpdateUIAfterSuccess()
    {
        await _uiThread.InvokeAsync(() =>
        {
            _parentVMModSetting.HasValidMugshots = true;
        });
    }

    public async Task LoadRealImageAsync()
    {
        try
        {
            IsLoading = true;
            if (_cancellationToken.IsCancellationRequested)
            {
                return;
            }

            bool deferCurated = ShouldDeferCuratedLoad();

            // Walk the user's mugshot-source priority order. Each branch owns
            // its own cache-lookup / freshness / fetch logic and returns true
            // when it produced a result. The Downloaded branch either:
            //  - reports the curated mugshot the constructor wired into
            //    ImagePath (already loaded by LoadInitialImageAsync), or
            //  - actively loads it when curated was deferred (AutoGen outranks
            //    Downloaded), so curated still appears as a fallback if higher-
            //    priority sources produced nothing.
            foreach (MugshotSourceType source in _settings.MugshotSourcePriority)
            {
                if (_cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                bool handled = source switch
                {
                    MugshotSourceType.DownloadedMugshots => deferCurated
                                                            ? await TryLoadCuratedMugshotAsync()
                                                            : IsDownloadedMugshotAvailable(),
                    MugshotSourceType.FaceFinder => _settings.UseFaceFinderFallback
                                                            && await TryFaceFinderSourceAsync(),
                    MugshotSourceType.AutoGeneration => _settings.UseAutoGeneration
                                                            && await TryAutoGenerationSourceAsync(),
                    _ => false,
                };

                if (handled)
                {
                    return;
                }
            }
        }
        catch (TaskCanceledException)
        {
            /* Swallow cancellation */
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error loading real image for {NpcFormKey}: {ExceptionLogger.GetExceptionStack(ex)}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Downloaded-Mugshots branch of the priority loop in
    /// non-deferred mode. Returns true when ImagePath points to a real,
    /// non-placeholder, non-auto-generated file — i.e. a user-curated mugshot
    /// the constructor + LoadInitialImageAsync already wired up. Bypasses
    /// the (possibly not-yet-validated) HasMugshot field by re-checking the
    /// predicate directly.</summary>
    private bool IsDownloadedMugshotAvailable()
    {
        return !string.IsNullOrWhiteSpace(ImagePath)
               && AppFiles.FileExists(ImagePath)
               && !ImagePath.Equals(FullPlaceholderPath, StringComparison.OrdinalIgnoreCase)
               && MugshotPngMetadata.TryRead(ImagePath) == null;
    }

    /// <summary>True when AutoGeneration appears before DownloadedMugshots in
    /// <see cref="Settings.MugshotSourcePriority"/>. Drives the deferral of
    /// the curated-image load in <see cref="LoadInitialImageAsync"/> so the
    /// priority loop renders AutoGen first; the Downloaded branch then
    /// actively loads curated only if AutoGen (and FaceFinder, if also ahead)
    /// produce nothing.</summary>
    private bool ShouldDeferCuratedLoad()
    {
        List<MugshotSourceType> priority = _settings.MugshotSourcePriority;
        if (priority == null)
        {
            return false;
        }

        int autoGenIdx = priority.IndexOf(MugshotSourceType.AutoGeneration);
        int downloadedIdx = priority.IndexOf(MugshotSourceType.DownloadedMugshots);
        return autoGenIdx >= 0 && downloadedIdx >= 0 && autoGenIdx < downloadedIdx;
    }

    /// <summary>Deferred-mode entry into the Downloaded source. Actively
    /// loads the curated mugshot from <see cref="ImagePath"/> if it's a
    /// real, non-placeholder, non-auto-generated file. Returns true on
    /// successful load. Bypasses LoadInitialImageAsync's "already loaded"
    /// gate since that already fired in placeholder-only mode and won't re-run.</summary>
    private async Task<bool> TryLoadCuratedMugshotAsync()
    {
        if (!IsDownloadedMugshotAvailable())
        {
            return false;
        }

        await SetImageSourceAsync(ImagePath, isPlaceholder: false);
        return true;
    }

    /// <summary>FaceFinder branch of the priority loop. Looks for a fresh
    /// cached image in the FaceFinder cache folder; on miss / staleness,
    /// queries the FaceFinder API and downloads. Returns true on cache hit
    /// or successful download.</summary>
    private async Task<bool> TryFaceFinderSourceAsync()
    {
        string baseCacheFolder = Settings.GetEffectiveFaceFinderMugshotsFolder(_settings);
        string saveFolder = Path.Combine(baseCacheFolder, _parentVMModSetting.DisplayName);
        string baseSavePath = Path.Combine(saveFolder, NpcFormKey.ModKey.ToString(), $"{NpcFormKey.ID:X8}");

        string? existingCachedFile = Auxilliary.FindExistingCachedImage(baseSavePath);

        if (existingCachedFile != null)
        {
            FaceFinderClient.FaceFinderMetadata? metadata = await FaceFinderClient.ReadMetadataAsync(existingCachedFile);
            if (metadata?.ExternalUrl != null && ModPageUrls.All(p => p.Url != metadata.ExternalUrl))
            {
                ModPageUrls.Add(new ModPageInfo("FaceFinder", metadata.ExternalUrl));
            }

            bool isStale = await _faceFinderClient.IsCacheStaleAsync(existingCachedFile, NpcFormKey,
                _parentVMModSetting.DisplayName);

            if (!isStale)
            {
                Debug.WriteLine($"Using valid cached mugshot: {Path.GetFileName(existingCachedFile)}");
                if (ImagePath != existingCachedFile)
                {
                    await SetImageSourceAsync(existingCachedFile, isPlaceholder: false);
                }
                return true;
            }
        }

        // Cache empty or stale — try the FaceFinder API.
        FaceFinderResult? faceData = await _faceFinderClient.GetFaceDataAsync(NpcFormKey, _parentVMModSetting.DisplayName);
        if (faceData != null && !string.IsNullOrWhiteSpace(faceData.ImageUrl))
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(faceData.ExternalUrl) &&
                    ModPageUrls.All(p => p.Url != faceData.ExternalUrl))
                {
                    ModPageUrls.Add(new ModPageInfo("FaceFinder", faceData.ExternalUrl));
                }

                using var client = new HttpClient();
                byte[] imageData = await client.GetByteArrayAsync(faceData.ImageUrl, _cancellationToken);
                await HandleSuccessfulDownload(imageData, faceData, baseSavePath, _cancellationToken);
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to download from FaceFinder for {NpcFormKey}: {ExceptionLogger.GetExceptionStack(ex)}");
            }
        }

        return false;
    }

    /// <summary>Auto-generation branch of the priority loop. Reuses an existing
    /// fresh PNG at the AutoGen path; otherwise renders via the selected
    /// internal renderer. Returns true on reuse or successful render.</summary>
    private async Task<bool> TryAutoGenerationSourceAsync()
    {
        // Mugshot-only / phantom mod entries (e.g. an entry NPC2 synthesized
        // from a leftover empty subfolder under MugshotsFolder, or a
        // FaceFinder-discovery entry whose Nexus mod isn't installed locally)
        // have no CorrespondingFolderPaths. The renderer would still produce
        // a render against the vanilla scope alone, attributing a generic
        // base-game face to this mod's name — visually misleading, and the
        // resulting PNG would be self-registered into the entry's
        // MugShotFolderPaths, perpetuating the phantom every session.
        // BaseGame / CC synthesized entries (IsAutoGenerated=true) intentionally
        // have empty CorrespondingFolderPaths and DO want the vanilla-scoped
        // render, so allow those through.
        if (!ParentVMModSetting.CorrespondingFolderPaths.Any()
            && !ParentVMModSetting.IsAutoGenerated)
        {
            Debug.WriteLine($"Skipping autogen for {ParentVMModSetting.DisplayName}; mod has no installable data (no CorrespondingFolderPaths).");
            return false;
        }

        string baseAutoGenFolder = Settings.GetEffectiveAutogenMugshotsFolder(_settings);
        string saveFolder = Path.Combine(baseAutoGenFolder, ParentVMModSetting.DisplayName);
        string pngSavePath = Path.Combine(saveFolder, NpcFormKey.ModKey.ToString(), $"{NpcFormKey.ID:X8}.png");

        if (AppFiles.FileExists(pngSavePath) &&
            !_stalenessChecker.NeedsRegeneration(pngSavePath, NpcFormKey,
                effectiveOutfitIdentityProvider: ComputeOutfitIdentityStamp))
        {
            await SetImageSourceAsync(pngSavePath, isPlaceholder: false);
            await UpdateUIAfterSuccess();
            return true;
        }

        ModSetting? sourceMod = _settings.ModSettings.FirstOrDefault(m => m.DisplayName == _parentVMModSetting.DisplayName);
        var missingMeshes = new List<string>();
        var missingTextures = new List<string>();
        var faceGenMismatch = new List<string>();
        var physicsNotices = new List<string>();
        var missingOutfitAssets = new List<string>();
        var dataFolderAssets = new List<string>();
        bool generated = await _internalMugshotGenerator.GenerateAsync(
            NpcFormKey, sourceMod, pngSavePath,
            missingMeshes, missingTextures, faceGenMismatchOut: faceGenMismatch,
            physicsConfigNoticesOut: physicsNotices,
            missingOutfitAssetsOut: missingOutfitAssets,
            dataFolderFallbackAssetsOut: dataFolderAssets,
            token: _cancellationToken);
        ApplyMissingAssetNotifications(missingMeshes, missingTextures,
            faceGenMismatch.Count > 0 ? faceGenMismatch[0] : null);
        ApplyOutfitAssetNotices(missingOutfitAssets, physicsNotices);
        ApplyDataFolderAssetNotices(dataFolderAssets);
        _ = RefreshOutfitNoticeAsync();

        if (generated)
        {
            Debug.WriteLine($"Generated mugshot for {NpcFormKey}.");
            await SetImageSourceAsync(pngSavePath, isPlaceholder: false);
            await UpdateUIAfterSuccess();
            return true;
        }

        return false;
    }

    /// <summary>Current depicted-outfit identity stamp for this tile (the NPC
    /// is its own patch target in the Mods menu) — the staleness checker's
    /// v12 comparison input.</summary>
    private string ComputeOutfitIdentityStamp()
    {
        ModSetting? sourceMod = _settings.ModSettings.FirstOrDefault(m => m.DisplayName == _parentVMModSetting.DisplayName);
        (bool includeOutfit, bool _) = _settings.GetEffectiveAttireFlags(NpcFormKey);
        return _outfitDisplayResolver.ResolveForDisplay(NpcFormKey, NpcFormKey, sourceMod, includeOutfit).IdentityStamp
               + _outfitDisplayResolver.ComputeWigIdentitySuffix(NpcFormKey, sourceMod, includeOutfit);
    }

    /// <summary>Computes the outfit-conflict notice for this tile. Empty =
    /// no conflict. Safe on background threads.</summary>
    private string ComputeOutfitNoticeSafe()
    {
        try
        {
            ModSetting? sourceMod = _settings.ModSettings.FirstOrDefault(m => m.DisplayName == _parentVMModSetting.DisplayName);
            if (sourceMod == null)
            {
                return string.Empty;
            }

            (bool includeOutfit, bool _) = _settings.GetEffectiveAttireFlags(NpcFormKey);
            OutfitDisplayResult result = _outfitDisplayResolver.ResolveForDisplay(NpcFormKey, NpcFormKey, sourceMod, includeOutfit);
            if (string.IsNullOrEmpty(result.WarningText))
            {
                return string.Empty;
            }

            var sbNotice = new System.Text.StringBuilder(result.WarningText);
            if (!string.IsNullOrEmpty(result.SourceDetail))
            {
                sbNotice.Append("\n\nDisplayed outfit: ").Append(result.SourceDetail);
            }
            foreach (string approx in result.Approximations)
            {
                sbNotice.Append("\nNote: approximated — ").Append(approx);
            }
            return sbNotice.ToString();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"ComputeOutfitNoticeSafe failed for {NpcFormKey}: {ex.Message}");
            return string.Empty;
        }
    }

    /// <summary>Recomputes <see cref="OutfitNoticeText"/> off the UI thread
    /// and applies it. Fire-and-forget from load/generation paths.</summary>
    private async Task RefreshOutfitNoticeAsync()
    {
        string notice = await Task.Run(ComputeOutfitNoticeSafe);
        OutfitNoticeText = notice;
        HasOutfitNotice = notice.Length > 0;
    }

    /// <summary>Sets the unified missing-asset overlay state from the two
    /// lists the internal mugshot generator populated. Both empty clears
    /// the overlay; otherwise the overlay shows and the tooltip lists
    /// each kind under its own heading, omitting any section with no
    /// entries so the tooltip stays compact.</summary>
    private void ApplyMissingAssetNotifications(
        IReadOnlyList<string> missingMeshes,
        IReadOnlyList<string> missingTextures,
        string? faceGenMismatch = null)
    {
        _metaMissingMeshes = missingMeshes ?? Array.Empty<string>();
        _metaMissingTextures = missingTextures ?? Array.Empty<string>();
        _metaFaceGenMismatch = string.IsNullOrWhiteSpace(faceGenMismatch) ? null : faceGenMismatch;
        RebuildMissingAssetBadge();
    }

    // --- Mod Issues scan overlay -------------------------------------------
    // The Mod Issues tab annotates tiles with scan-detected problems. The
    // tile's own async image load re-applies metadata-derived notifications
    // (deliberately, even with empty lists, to clear stale state), which would
    // silently wipe a value set from outside — so both sources are STORED and
    // the badge text is recomposed from them after either changes. The
    // recomposition also deduplicates: a path the scan text already lists is
    // dropped from the metadata section (both detectors find the same missing
    // files, and pre-dedupe every such file appeared twice in one tooltip —
    // user-reported 2026-08-21), and the metadata's FaceGen-mismatch paragraph
    // yields to the scan's richer dark-face rows. Metadata-only signals (decode
    // failures, stale render state) keep their lines.
    private IReadOnlyList<string> _metaMissingMeshes = Array.Empty<string>();
    private IReadOnlyList<string> _metaMissingTextures = Array.Empty<string>();
    private string? _metaFaceGenMismatch;
    private string? _scanIssueOverlayText;
    private HashSet<string>? _scanCoveredPaths;
    private bool _scanCoversDarkFace;

    /// <summary>Mod Issues tab only: the scanned mod's plugin(s) whose record
    /// verdicts hit this NPC, shown as the caption's top line (multi-plugin mods;
    /// empty hides the line). Set once at tile creation, before display.</summary>
    [Reactive] public string ScanRecordPluginText { get; set; } = string.Empty;

    /// <summary>Overlays scan-detected issue text onto the missing-asset badge.
    /// Persists across the tile's own metadata refreshes and deliberately
    /// ignores the ShowMissingNpcAssetsIcon display gate — on the Mod Issues
    /// tab the badge IS the content.
    /// <para><paramref name="coveredPaths"/>: the asset paths the scan text
    /// lists; matching entries drop out of the metadata-derived sections so one
    /// file is never reported twice in the same tooltip.
    /// <paramref name="coversDarkFace"/> does the same for the metadata's
    /// FaceGen-mismatch paragraph when the scan carries dark-face /
    /// missing-head-part-plugin rows for this NPC.</para></summary>
    public void ApplyScanIssueOverlay(string text,
        IEnumerable<string>? coveredPaths = null, bool coversDarkFace = false)
    {
        _scanIssueOverlayText = string.IsNullOrWhiteSpace(text) ? null : text;
        _scanCoveredPaths = _scanIssueOverlayText == null
            ? null
            : coveredPaths?.Select(NormalizeForCoverMatch).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _scanCoversDarkFace = _scanIssueOverlayText != null && coversDarkFace;
        RebuildMissingAssetBadge();
    }

    private void RebuildMissingAssetBadge()
    {
        MissingAssetNotificationText = ComposeMissingAssetBadgeText(
            _metaMissingMeshes, _metaMissingTextures, _metaFaceGenMismatch,
            _settings.InternalMugshot.ShowMissingNpcAssetsIcon,
            _scanIssueOverlayText, _scanCoveredPaths, _scanCoversDarkFace);
        HasMissingAssets = MissingAssetNotificationText.Length > 0;
    }

    /// <summary>Pure composition of the missing-asset badge tooltip from its two
    /// sources: render/PNG metadata (gated by the display toggle) and the Mod
    /// Issues scan overlay (never gated — on that tab the badge IS the content).
    /// Metadata mesh/texture lines whose path the scan already lists are dropped,
    /// and the metadata FaceGen-mismatch paragraph is dropped when the scan's
    /// dark-face rows cover it. Internal for tests.</summary>
    internal static string ComposeMissingAssetBadgeText(
        IReadOnlyList<string> metaMissingMeshes,
        IReadOnlyList<string> metaMissingTextures,
        string? metaFaceGenMismatch,
        bool showMetadataSections,
        string? scanText,
        IReadOnlySet<string>? scanCoveredPaths,
        bool scanCoversDarkFace)
    {
        var sb = new System.Text.StringBuilder();
        if (showMetadataSections)
        {
            bool Covered(string p) =>
                scanCoveredPaths is { Count: > 0 } &&
                scanCoveredPaths.Contains(NormalizeForCoverMatch(p));

            var meshes = metaMissingMeshes.Where(p => !Covered(p)).ToList();
            var textures = metaMissingTextures.Where(p => !Covered(p)).ToList();
            bool hasFaceGen = !string.IsNullOrWhiteSpace(metaFaceGenMismatch) && !scanCoversDarkFace;

            if (meshes.Count > 0)
            {
                sb.Append("The following expected mesh paths could not be found:");
                foreach (string? p in meshes)
                {
                    sb.Append('\n').Append(p);
                }
            }
            if (textures.Count > 0)
            {
                if (sb.Length > 0)
                {
                    sb.Append("\n\n");
                }

                sb.Append("The following expected texture paths could not be found:");
                foreach (string? p in textures)
                {
                    sb.Append('\n').Append(p);
                }
            }
            if (hasFaceGen)
            {
                if (sb.Length > 0)
                {
                    sb.Append("\n\n");
                }

                sb.Append(metaFaceGenMismatch);
            }
        }
        if (scanText != null)
        {
            if (sb.Length > 0)
            {
                sb.Append("\n\n");
            }

            sb.Append(scanText);
        }
        return sb.ToString();
    }

    /// <summary>Comparison form for scan-vs-metadata path matching: both sides
    /// are data-relative game paths, but separators/leading slashes can differ
    /// between the renderer's stamps and the scanner's regularized rows.</summary>
    private static string NormalizeForCoverMatch(string path)
        => path.Replace('/', '\\').TrimStart('\\').Trim();

    // Outfit twin of the pair above: scan-detected outfit/headgear issues route
    // to the Missing Outfit Assets badge, survive ApplyOutfitAssetNotices'
    // deliberate rebuild-from-metadata the same way, and dedupe the same way —
    // except outfit metadata entries are prose lines rather than bare paths, so
    // a line is dropped when it CONTAINS a scan-listed path. Physics-config
    // notices are never dropped (the scan has no physics coverage).
    private IReadOnlyList<string> _metaMissingOutfitAssets = Array.Empty<string>();
    private IReadOnlyList<string> _metaPhysicsNotices = Array.Empty<string>();
    private string? _scanOutfitOverlayText;
    private HashSet<string>? _scanOutfitCoveredPaths;

    /// <summary>Overlays scan-detected OUTFIT issue text onto the missing-outfit-assets
    /// badge. See <see cref="ApplyScanIssueOverlay"/> for the semantics.</summary>
    public void ApplyScanOutfitIssueOverlay(string text, IEnumerable<string>? coveredPaths = null)
    {
        _scanOutfitOverlayText = string.IsNullOrWhiteSpace(text) ? null : text;
        _scanOutfitCoveredPaths = _scanOutfitOverlayText == null
            ? null
            : coveredPaths?.Select(NormalizeForCoverMatch).ToHashSet(StringComparer.OrdinalIgnoreCase);
        RebuildOutfitAssetBadge();
    }

    private void RebuildOutfitAssetBadge()
    {
        MissingOutfitAssetsText = ComposeOutfitAssetBadgeText(
            _metaMissingOutfitAssets, _metaPhysicsNotices,
            _settings.InternalMugshot.ShowMissingOutfitAssetsIcon,
            _scanOutfitOverlayText, _scanOutfitCoveredPaths);
        HasMissingOutfitAssets = MissingOutfitAssetsText.Length > 0;
    }

    /// <summary>Outfit twin of <see cref="ComposeMissingAssetBadgeText"/>.
    /// Internal for tests.</summary>
    internal static string ComposeOutfitAssetBadgeText(
        IReadOnlyList<string> metaMissingOutfitAssets,
        IReadOnlyList<string> metaPhysicsNotices,
        bool showMetadataSections,
        string? scanText,
        IReadOnlySet<string>? scanCoveredPaths)
    {
        var sb = new System.Text.StringBuilder();
        if (showMetadataSections)
        {
            bool LineCovered(string line)
            {
                if (scanCoveredPaths is not { Count: > 0 })
                {
                    return false;
                }

                string normalized = line.Replace('/', '\\');
                foreach (string covered in scanCoveredPaths)
                {
                    if (normalized.Contains(covered, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                return false;
            }

            var assets = metaMissingOutfitAssets.Where(l => !LineCovered(l)).ToList();
            if (assets.Count > 0)
            {
                sb.Append("The following outfit assets could not be found:");
                foreach (string? p in assets)
                {
                    sb.Append('\n').Append(p);
                }
            }
            if (metaPhysicsNotices.Count > 0)
            {
                if (sb.Length > 0)
                {
                    sb.Append("\n\n");
                }

                sb.Append("An outfit mesh references a physics config that doesn't exist ")
                  .Append("(a broken link inside the mod). The mugshot is rendered correctly; ")
                  .Append("in game the piece's physics likely won't load:\n - ")
                  .Append(string.Join("\n - ", metaPhysicsNotices));
            }
        }
        if (scanText != null)
        {
            if (sb.Length > 0)
            {
                sb.Append("\n\n");
            }

            sb.Append(scanText);
        }
        return sb.ToString();
    }

    /// <summary>Sets the outfit-asset badge from render output or stamped
    /// metadata: missing outfit/headgear meshes+textures (re-render-eligible) and/or
    /// stale-physics-config links (informational). Always applied (even with both
    /// empty) so regenerating a fixed mod clears a previous notice.</summary>
    private void ApplyOutfitAssetNotices(
        IReadOnlyList<string>? missingOutfitAssets,
        IReadOnlyList<string>? physicsNotices)
    {
        _metaMissingOutfitAssets = missingOutfitAssets ?? Array.Empty<string>();
        _metaPhysicsNotices = physicsNotices ?? Array.Empty<string>();
        RebuildOutfitAssetBadge();
    }

    /// <summary>Sets the data-folder-asset badge from render output or stamped
    /// metadata; see NpcsMenuMugshotViewModel's twin for semantics. No scan-overlay
    /// merge — the Mod Issues scan doesn't feed this badge. The immediate text
    /// lists paths only; a background pass then re-composes it with each asset's
    /// supplying mod folder(s) cross-referenced from the parent Mods folder
    /// (the stamp itself stays paths-only — provider names would go stale
    /// inside PNGs, and the tooltip is only read on hover, long after the
    /// enrichment lands).</summary>
    private void ApplyDataFolderAssetNotices(IReadOnlyList<string>? dataFolderAssets)
    {
        int version = System.Threading.Interlocked.Increment(ref _dataFolderNoticeVersion);
        if (dataFolderAssets is not { Count: > 0 }
            || !_settings.InternalMugshot.ShowDataFolderAssetsIcon)
        {
            HasDataFolderAssets = false;
            DataFolderAssetsText = string.Empty;
            return;
        }

        DataFolderAssetsText = DataFolderAssetAttributor.ComposeNoticeText(
            _parentVMModSetting.DisplayName, dataFolderAssets, providersByPath: null);
        HasDataFolderAssets = true;
        _ = EnrichDataFolderAssetNoticesAsync(dataFolderAssets, version);
    }

    /// <summary>Guards a stale enrichment from overwriting a newer notice set
    /// (tiles re-apply notices on regeneration while a lookup may be in flight).</summary>
    private int _dataFolderNoticeVersion;

    private async Task EnrichDataFolderAssetNoticesAsync(IReadOnlyList<string> paths, int version)
    {
        try
        {
            Dictionary<string, IReadOnlyList<string>> providers = await Task.Run(() =>
            {
                var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (string p in paths)
                {
                    if (!map.ContainsKey(p))
                    {
                        map[p] = _dataFolderAttributor.GetProviders(p);
                    }
                }
                return map;
            }).ConfigureAwait(false);

            if (providers.Values.All(v => v.Count == 0))
            {
                return; // nothing attributable — keep the paths-only text
            }

            if (System.Threading.Volatile.Read(ref _dataFolderNoticeVersion) != version)
            {
                return;
            }

            DataFolderAssetsText = DataFolderAssetAttributor.ComposeNoticeText(
                _parentVMModSetting.DisplayName, paths, providers);
        }
        catch (Exception ex)
        {
            // Attribution is a nicety; the paths-only tooltip stands.
            Debug.WriteLine($"EnrichDataFolderAssetNotices failed for {NpcFormKey}: {ex.Message}");
        }
    }

    /// <summary>Builds the placeholder tooltip body listing where NPC2 looks
    /// for (and writes) this NPC's mugshot under each source. Mirrors the path
    /// conventions used by the priority loop in <see cref="LoadRealImageAsync"/>
    /// and <see cref="BatchMugshotGenerator"/>: curated images live under the
    /// mod's MugShotFolderPaths, FaceFinder images in the FaceFinder cache, and
    /// auto-generated images in the AutoGen folder — all keyed by
    /// <c>&lt;Plugin&gt;\{FormID:X8}</c>.</summary>
    private string BuildExpectedPathsTooltip()
    {
        string modKey = NpcFormKey.ModKey.ToString();
        string fileStem = $"{NpcFormKey.ID:X8}";
        var sb = new System.Text.StringBuilder();

        sb.Append("Expected image locations:");

        // Curated (user-supplied) mugshots: <MugshotFolder>\<Plugin>\<FormID>.png
        sb.Append("\n\nCurated:");
        ObservableCollection<string> mugFolders = _parentVMModSetting.MugShotFolderPaths;
        if (mugFolders != null && mugFolders.Count > 0)
        {
            foreach (string folder in mugFolders)
            {
                sb.Append('\n').Append(Path.Combine(folder, modKey, $"{fileStem}.png"));
            }
        }
        else if (!string.IsNullOrWhiteSpace(_settings.MugshotsFolder))
        {
            // No curated folder is linked yet (none exists on disk at
            // <MugshotsFolder>\<ModName>), so show the conventional location NPC2
            // would discover a curated image at if one were dropped there.
            sb.Append('\n').Append(Path.Combine(
                _settings.MugshotsFolder, _parentVMModSetting.DisplayName, modKey, $"{fileStem}.png"));
        }
        else
        {
            sb.Append("\n(no Mugshots folder configured in Settings)");
        }

        // FaceFinder cache: <FaceFinderCache>\<ModName>\<Plugin>\<FormID>.<ext>
        string faceFinderPath = Path.Combine(
            BatchMugshotGenerator.GetFaceFinderModFolder(_settings, _parentVMModSetting.DisplayName),
            modKey, $"{fileStem}.png");
        sb.Append("\n\nFaceFinder Cache:\n").Append(faceFinderPath);

        // Auto-generated: <AutoGenMugshots>\<ModName>\<Plugin>\<FormID>.png
        string autoGenPath = BatchMugshotGenerator.GetAutoGenSavePath(
            _settings, _parentVMModSetting.DisplayName, NpcFormKey);
        sb.Append("\n\nAuto-Generated:\n").Append(autoGenPath);

        return sb.ToString();
    }

    private async Task SetImageSourceAsync(string path, bool isPlaceholder)
    {
        if (string.IsNullOrWhiteSpace(path) || !AppFiles.FileExists(path))
        {
            return;
        }

        Bitmap bitmap = await Task.Run(() => new Bitmap(path));
        (int pixelWidth, int pixelHeight, double dipWidth, double dipHeight) = ImagePacker.GetImageDimensions(path);

        await _uiThread.InvokeAsync(() =>
        {
            SetBitmap(bitmap);
            ImagePath = path;
            HasMugshot = !isPlaceholder;

            OriginalPixelWidth = pixelWidth;
            OriginalPixelHeight = pixelHeight;
            OriginalDipWidth = dipWidth;
            OriginalDipHeight = dipHeight;
            OriginalDipDiagonal = Math.Sqrt(dipWidth * dipWidth + dipHeight * dipHeight);
            // A new image keeps the packer-assigned display size of the placeholder it replaces, else the tile balloons to native size.
            if (ImageWidth == 0 && ImageHeight == 0)
            {
                ImageWidth = OriginalDipWidth;
                ImageHeight = OriginalDipHeight;
            }
        });
    }

    private async Task SetImageSourceFromMemoryAsync(byte[] imageData)
    {
        if (imageData == null || imageData.Length == 0)
        {
            return;
        }

        (Bitmap bitmap, SKBitmap? pixels) = await Task.Run(() =>
        {
            using var stream = new MemoryStream(imageData);
            return (new Bitmap(stream), SKBitmap.Decode(imageData));
        });

        await _uiThread.InvokeAsync(() =>
        {
            SetBitmap(bitmap);
            _inMemoryPixels?.Dispose();
            _inMemoryPixels = pixels;
            ImagePath = "in-memory";
            HasMugshot = true;

            if (!ImageHeaderReader.TryGetDimensions(imageData, out int width, out int height))
            {
                width = bitmap.PixelSize.Width;
                height = bitmap.PixelSize.Height;
            }
            OriginalPixelWidth = width;
            OriginalPixelHeight = height;
            OriginalDipWidth = width;
            OriginalDipHeight = height;
            OriginalDipDiagonal = Math.Sqrt(OriginalDipWidth * OriginalDipWidth + OriginalDipHeight * OriginalDipHeight);
        });
    }

    private void SetBitmap(Bitmap bitmap)
    {
        Bitmap? old = _ownedBitmap;
        _ownedBitmap = bitmap;
        MugshotSource = bitmap;
        old?.Dispose();
    }

    public SKBitmap? GetSourceBitmap() => _inMemoryPixels;

    public void ApplyNormalizedMugshot(SKBitmap bitmap)
    {
        using (bitmap)
        {
            using SKData data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using Stream stream = data.AsStream();
            var normalized = new Bitmap(stream);
            _uiThread.Post(() => SetBitmap(normalized));
        }
    }

    private static (string? gameName, string? modId) ParseMetaIni(string filePath)
    {
        string? gameName = null;
        string? modId = null;
        try
        {
            string[] lines = AppFiles.ReadAllLines(filePath);
            foreach (string line in lines)
            {
                if (line.StartsWith("gameName=", StringComparison.OrdinalIgnoreCase))
                {
                    gameName = line.Split('=').Last().Trim();
                    // Add special case for SkyrimSE
                    if (gameName.Equals("SkyrimSE", StringComparison.OrdinalIgnoreCase))
                    {
                        gameName = "skyrimspecialedition";
                    }
                }
                else if (line.StartsWith("modid=", StringComparison.OrdinalIgnoreCase))
                {
                    modId = line.Split('=').Last().Trim();
                }

                if (gameName != null && modId != null)
                {
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error parsing {filePath}: {ExceptionLogger.GetExceptionStack(ex)}");
        }

        return (gameName, modId);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        // Live viewport must shut down with its own GL context current, via the view's ViewShutdownRequested handler.
        DeactivateLiveTile();
        _disposables.Dispose();
        _ownedBitmap?.Dispose();
        _inMemoryPixels?.Dispose();
    }
}
