using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reactive;
using System.Reactive.Concurrency;
using System.Reactive.Disposables;
using System.Reactive.Disposables.Fluent;
using System.Reactive.Linq;
using Avalonia.Media.Imaging;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Services;
using NPC2.Gui.Services.CharacterViewerHost;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;
using SkiaSharp;

namespace NPC2.Gui.ViewModels;

[DebuggerDisplay("{NpcDisplayName} -> {ModDisplayName}")]
public class SummaryMugshotViewModel : ReactiveObject, IHasMugshotImage, IDisposable
{
    private readonly CompositeDisposable _disposables = new();
    private readonly Lazy<MainWindowViewModel> _lazyMainWindowVm;
    private readonly ModSettingViewModel? _associatedModSetting;
    private readonly Settings _settings;
    private readonly FaceFinderClient _faceFinderClient;
    private readonly IWindowService _windows;
    private SKBitmap? _memorySource;
    private readonly InternalMugshotGenerator _internalMugshotGenerator;
    private readonly MugshotStalenessChecker _stalenessChecker;

    // IHasMugshotImage Implementation
    public string ImagePath { get; set; }
    [Reactive] public double ImageWidth { get; set; }
    [Reactive] public double ImageHeight { get; set; }
    public int OriginalPixelWidth { get; set; }
    public int OriginalPixelHeight { get; set; }
    public double OriginalDipWidth { get; set; }
    public double OriginalDipHeight { get; set; }
    public double OriginalDipDiagonal { get; set; }
    public bool IsVisible { get; set; } = true;
    [Reactive] public Bitmap? MugshotSource { get; set; }
    [Reactive] public bool IsSelected { get; set; } // for use by Favorites menu

    // Display Properties
    public FormKey TargetNpcFormKey { get; }
    public string NpcDisplayName { get; }
    public string ModDisplayName { get; }
    public string SourceNpcDisplayName { get; }
    [Reactive] public bool IsLoading { get; private set; }
    public FormKey SourceNpcFormKey { get; }

    // Decorator Icon Properties
    public bool IsGuestAppearance { get; }
    public bool IsAmbiguousSource { get; }
    public bool HasIssueNotification { get; }
    public string IssueNotificationText { get; }
    public bool HasNoData { get; }
    public string NoDataNotificationText { get; }
    [Reactive] public bool HasMugshot { get; private set; }

    public record ModPageInfo(string DisplayName, string Url);
    public ObservableCollection<ModPageInfo> ModPageUrls { get; } = new();
    [ObservableAsProperty] public bool CanVisitModPage { get; }
    [ObservableAsProperty] public bool HasSingleModPage { get; }

    // Commands
    public ReactiveCommand<Unit, Unit> ToggleFullScreenCommand { get; }
    public ReactiveCommand<Unit, Unit> JumpToNpcCommand { get; }
    public ReactiveCommand<Unit, Unit> JumpToModCommand { get; }
    public ReactiveCommand<string, Unit> VisitModPageCommand { get; }

    private static readonly string FullPlaceholderPath = ResourcePaths.Of("No Mugshot.png");


    public SummaryMugshotViewModel(
        string imagePath,
        FormKey targetNpcFormKey,
        FormKey sourceNpcFormKey,
        string npcDisplayName,
        string modDisplayName,
        string sourceNpcDisplayName,
        bool isGuest, bool isAmbiguous, bool hasIssue, string issueText, bool hasNoData, string noDataText, bool hasMugshot,
        Lazy<MainWindowViewModel> lazyMainWindowVm,
        ModsViewModel modsViewModel,
        ModSettingViewModel? associatedModSetting,
        Settings settings,
        FaceFinderClient faceFinderClient,
        InternalMugshotGenerator internalMugshotGenerator,
        MugshotStalenessChecker stalenessChecker,
        IWindowService windows)
    {
        _lazyMainWindowVm = lazyMainWindowVm;
        _associatedModSetting = associatedModSetting;
        _settings = settings;
        _faceFinderClient = faceFinderClient;
        _windows = windows;
        _internalMugshotGenerator = internalMugshotGenerator;
        _stalenessChecker = stalenessChecker;

        ImagePath = imagePath;
        TargetNpcFormKey = targetNpcFormKey;
        NpcDisplayName = npcDisplayName;
        ModDisplayName = modDisplayName;
        SourceNpcDisplayName = sourceNpcDisplayName;
        SourceNpcFormKey = sourceNpcFormKey;

        IsGuestAppearance = isGuest;
        IsAmbiguousSource = isAmbiguous;
        HasIssueNotification = hasIssue;
        IssueNotificationText = issueText;
        HasNoData = hasNoData;
        NoDataNotificationText = noDataText;
        HasMugshot = hasMugshot;

        _ = LoadInitialImageAsync();

        this.WhenAnyValue(x => x.ModPageUrls.Count).Select(count => count > 0).ToPropertyEx(this, x => x.CanVisitModPage).DisposeWith(_disposables);
        this.WhenAnyValue(x => x.ModPageUrls.Count).Select(count => count == 1).ToPropertyEx(this, x => x.HasSingleModPage).DisposeWith(_disposables);
        VisitModPageCommand = ReactiveCommand.Create<string>(Auxilliary.OpenUrl).DisposeWith(_disposables); ;

        if (_associatedModSetting != null)
        {
            foreach (string modPath in _associatedModSetting.CorrespondingFolderPaths)
            {
                string metaPath = Path.Combine(modPath, "meta.ini");
                if (AppFiles.FileExists(metaPath))
                {
                    (string? gameName, string? modId) = Auxilliary.ParseMetaIni(metaPath);
                    if (!string.IsNullOrWhiteSpace(gameName) && !string.IsNullOrWhiteSpace(modId))
                    {
                        string url = $"https://www.nexusmods.com/{gameName}/mods/{modId}";
                        string folderName = Path.GetFileName(modPath.TrimEnd(Path.DirectorySeparatorChar));
                        ModPageUrls.Add(new ModPageInfo(folderName, url));
                    }
                }
            }
        }

        ToggleFullScreenCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            using var fullScreen = new FullScreenImageViewModel(ImagePath);
            await _windows.ShowDialogAsync(fullScreen);
        }, this.WhenAnyValue(x => x.HasMugshot)).DisposeWith(_disposables);

        JumpToNpcCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            await modsViewModel.NavigateToNpc(TargetNpcFormKey);
        }).DisposeWith(_disposables);

        JumpToModCommand = ReactiveCommand.Create(() =>
        {
            ModSettingViewModel? targetMod = modsViewModel.AllModSettings.FirstOrDefault(m => m.DisplayName.Equals(ModDisplayName, StringComparison.OrdinalIgnoreCase));
            if (targetMod != null)
            {
                _lazyMainWindowVm.Value.IsModsTabSelected = true;
                // Give the UI time to switch tabs before signaling the scroll
                RxApp.MainThreadScheduler.Schedule(TimeSpan.FromMilliseconds(100), () =>
                {
                    modsViewModel.ShowMugshotsCommand.Execute(targetMod).Subscribe();
                });
            }
        }).DisposeWith(_disposables);
    }

    public async Task LoadInitialImageAsync()
    {
        if (MugshotSource != null)
        {
            return;
        }

        string pathToLoad = (!string.IsNullOrWhiteSpace(ImagePath) && AppFiles.FileExists(ImagePath))
            ? ImagePath
            : FullPlaceholderPath;

        if (!AppFiles.FileExists(pathToLoad))
        {
            HasMugshot = false; // Cannot display anything
            return;
        }

        try
        {
            (Bitmap? bitmap, (int PixelWidth, int PixelHeight, double DipWidth, double DipHeight) dims) = await Task.Run(() =>
            {
                var bmp = new Bitmap(pathToLoad);
                (int PixelWidth, int PixelHeight, double DipWidth, double DipHeight) dimensions = ImagePacker.GetImageDimensions(pathToLoad);
                return (bmp, dimensions);
            });

            ReplaceMugshotSource(bitmap);
            OriginalPixelWidth = dims.PixelWidth;
            OriginalPixelHeight = dims.PixelHeight;
            OriginalDipWidth = dims.DipWidth;
            OriginalDipHeight = dims.DipHeight;
            OriginalDipDiagonal = Math.Sqrt(dims.DipWidth * dims.DipWidth + dims.DipHeight * dims.DipHeight);
            ImageWidth = OriginalDipWidth;
            ImageHeight = OriginalDipHeight;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error in LoadInitialImageAsync for '{ImagePath}': {ExceptionLogger.GetExceptionStack(ex)}");
            HasMugshot = false;
        }
    }

    public async Task LoadRealImageAsync(CancellationToken token)
    {
        if (HasMugshot)
        {
            return;
        }

        IsLoading = true;

        try
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            if (_settings.UseFaceFinderFallback)
            {
                FaceFinderResult? faceData = await _faceFinderClient.GetFaceDataAsync(SourceNpcFormKey, ModDisplayName);
                if (faceData != null && !string.IsNullOrWhiteSpace(faceData.ImageUrl))
                {
                    using var client = new HttpClient();
                    byte[] imageData = await client.GetByteArrayAsync(faceData.ImageUrl, token);
                    SetImageSourceFromMemory(imageData);
                    if (!string.IsNullOrWhiteSpace(faceData.ExternalUrl) && ModPageUrls.All(p => p.Url != faceData.ExternalUrl))
                    {
                        ModPageUrls.Add(new ModPageInfo("FaceFinder", faceData.ExternalUrl));
                    }
                    return;
                }
            }

            if (token.IsCancellationRequested)
            {
                return;
            }

            // --- Internal renderer ---
            if (_settings.UseAutoGeneration)
            {
                string baseAutoGenFolder = Settings.GetEffectiveAutogenMugshotsFolder(_settings);
                string saveFolder = Path.Combine(baseAutoGenFolder, ModDisplayName);
                string savePath = Path.Combine(saveFolder, SourceNpcFormKey.ModKey.ToString(), $"{SourceNpcFormKey.ID:X8}.png");

                if (_stalenessChecker.NeedsRegeneration(savePath, SourceNpcFormKey))
                {
                    ModSetting? sourceMod = _settings.ModSettings.FirstOrDefault(m => m.DisplayName == ModDisplayName);
                    if (await _internalMugshotGenerator.GenerateAsync(SourceNpcFormKey, sourceMod, savePath, token: token))
                    {
                        SetImageSource(savePath);
                    }
                }
                else if (AppFiles.FileExists(savePath))
                {
                    SetImageSource(savePath);
                }
            }
        }
        catch (TaskCanceledException)
        {
            /* Swallow cancellation */
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error generating summary image for {SourceNpcFormKey}: {ExceptionLogger.GetExceptionStack(ex)}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void SetImageSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !AppFiles.FileExists(path))
        {
            return;
        }

        ReplaceMugshotSource(new Bitmap(path));
        ImagePath = path;
        HasMugshot = true;
    }

    private void SetImageSourceFromMemory(byte[] imageData)
    {
        if (imageData == null || imageData.Length == 0)
        {
            return;
        }

        using var stream = new MemoryStream(imageData);
        var bitmap = new Bitmap(stream);
        ReplaceMugshotSource(bitmap);
        _memorySource?.Dispose();
        _memorySource = SKBitmap.Decode(imageData);
        ImagePath = "in-memory"; // A non-file path to indicate it's not saved
        HasMugshot = true;

        // Header dimensions; the bitmap decoded above from the same bytes is the fallback.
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
    }

    public SKBitmap? GetSourceBitmap() => _memorySource;

    public void ApplyNormalizedMugshot(SKBitmap bitmap)
    {
        using (bitmap)
        {
            using SKData encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using Stream stream = encoded.AsStream();
            ReplaceMugshotSource(new Bitmap(stream));
        }
    }

    private void ReplaceMugshotSource(Bitmap? bitmap)
    {
        Bitmap? old = MugshotSource;
        MugshotSource = bitmap;
        old?.Dispose();
    }

    public void Dispose()
    {
        _disposables.Dispose();
        MugshotSource?.Dispose();
        _memorySource?.Dispose();
        GC.SuppressFinalize(this);
    }
}


public class SummaryListItemViewModel : ReactiveObject
{
    public FormKey TargetNpcFormKey { get; } // <-- ADD THIS
    public string NpcDisplayName { get; }
    public string SelectedModName { get; }
    public string SourceNpcDisplayName { get; }
    public bool IsGuestAppearance { get; }
    public string SourceNpcForDisplay => IsGuestAppearance ? SourceNpcDisplayName : string.Empty;

    public SummaryListItemViewModel(FormKey targetNpcKey, string npcName, string modName, string sourceNpcName, bool isGuest) // <-- MODIFY SIGNATURE
    {
        TargetNpcFormKey = targetNpcKey; // <-- ADD THIS
        NpcDisplayName = npcName;
        SelectedModName = modName;
        SourceNpcDisplayName = sourceNpcName;
        IsGuestAppearance = isGuest;
    }
}
