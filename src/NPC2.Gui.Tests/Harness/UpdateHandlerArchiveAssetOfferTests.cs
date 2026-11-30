using FluentAssertions;
using NPC2.Core.Models;
using NPC2.Gui.Services;
using NPC2.Gui.Tests.TestSupport;
using Xunit;
using Outcome = NPC2.Gui.Services.UpdateHandler.ArchiveAssetOfferOutcome;

namespace NPC2.Gui.Tests.Harness;

/// <summary>
/// The 2.2.6 prompt that moves internal-renderer users off BSA extraction
/// (<see cref="UpdateHandler.OfferInMemoryArchiveAssets"/>), run against temp cache folders with
/// a scripted answer instead of the dialog.
/// </summary>
public class UpdateHandlerArchiveAssetOfferTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "npc2-archive-offer-" + Guid.NewGuid().ToString("N"));
    private readonly string _cache;
    private readonly string _legacyCache;

    public UpdateHandlerArchiveAssetOfferTests()
    {
        _cache = Path.Combine(_root, "SkyRenderCache");
        _legacyCache = Path.Combine(_root, "CharacterViewerCache");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best-effort */ }
        GC.SuppressFinalize(this);
    }

    private static Settings InternalRendererUser() => new()
    {
        UseAutoGeneration = true,
    };

    private static void AddFile(string folder, string relative, int length)
    {
        string path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[length]);
    }

    private Task<Outcome> Offer(Settings settings, RecordingDialogService dialogs) =>
        UpdateHandler.OfferInMemoryArchiveAssets(settings, new[] { _cache, _legacyCache }, dialogs);

    [Fact]
    public async Task AcceptingDeletesBothCachesAndKeepsMemoryMode()
    {
        AddFile(_cache, @"1a2b3c4d\meshes\head.nif", 3 * 1024 * 1024);
        AddFile(_cache, @"1a2b3c4d\textures\skin.dds", 1024 * 1024);
        AddFile(_legacyCache, @"old\textures\eye.dds", 512);
        Settings settings = InternalRendererUser();
        var dialogs = new RecordingDialogService();

        Outcome outcome = await Offer(settings, dialogs);

        outcome.Should().Be(Outcome.Accepted);
        Directory.Exists(_cache).Should().BeFalse();
        Directory.Exists(_legacyCache).Should().BeFalse();
        settings.InternalMugshot.ServeArchiveAssetsFromMemory.Should().BeTrue();
        dialogs.Confirmations.Should().ContainSingle().Which.Should().Contain("3 extracted files using 4 MB").And.Contain(_cache).And.Contain(_legacyCache);
    }

    [Fact]
    public async Task DecliningKeepsFilesAndSwitchesBackToExtraction()
    {
        AddFile(_cache, @"1a2b3c4d\meshes\head.nif", 100);
        Settings settings = InternalRendererUser();

        var dialogs = new RecordingDialogService { ConfirmResult = false };

        Outcome outcome = await Offer(settings, dialogs);

        outcome.Should().Be(Outcome.Declined);
        File.Exists(Path.Combine(_cache, @"1a2b3c4d\meshes\head.nif")).Should().BeTrue();
        settings.InternalMugshot.ServeArchiveAssetsFromMemory.Should().BeFalse();

        // Answered: a later launch on the same version doesn't ask again.
        (await Offer(settings, dialogs)).Should().Be(Outcome.NotApplicable);
        dialogs.Confirmations.Should().HaveCount(1);
    }

    [Fact]
    public async Task EmptyOrMissingCachesSwitchSilently()
    {
        Directory.CreateDirectory(Path.Combine(_cache, "1a2b3c4d", "meshes")); // folders, no files
        Settings settings = InternalRendererUser();

        var dialogs = new RecordingDialogService();

        Outcome outcome = await Offer(settings, dialogs);

        outcome.Should().Be(Outcome.NothingToDelete);
        dialogs.Confirmations.Should().BeEmpty();
        settings.InternalMugshot.ServeArchiveAssetsFromMemory.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UsersWithACacheAreAskedWhetherOrNotTheyGenerateMugshots(bool generateMugshots)
    {
        // The 3D preview fills the same cache, so a user who doesn't generate internal-renderer
        // mugshots can still have one; 2.2.5 users have only the old CharacterViewerCache.
        AddFile(_legacyCache, @"1a2b3c4d\meshes\head.nif", 100);
        var settings = new Settings { UseAutoGeneration = generateMugshots };
        var dialogs = new RecordingDialogService();

        Outcome outcome = await Offer(settings, dialogs);

        dialogs.Confirmations.Should().HaveCount(1);
        outcome.Should().Be(Outcome.Accepted);
        Directory.Exists(_legacyCache).Should().BeFalse();
    }
}
