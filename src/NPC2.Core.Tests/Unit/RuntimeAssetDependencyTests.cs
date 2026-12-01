using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Order;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// The runtime-asset-dependency feature's pure seams, no game install needed:
///
/// <list type="bullet">
/// <item><see cref="BsaHandler.LocateWinningEnabledArchive"/> — which archive the GAME would
/// take a referenced-but-not-copied asset from (enabled plugins only, latest-loading wins);
/// the winner's plugin is what the output gets mastered to.</item>
/// <item><see cref="OutputValidator.ValidateAssetDependencies"/> — the post-run mirror: the
/// token's recorded dependencies re-verified against the current load order + data folder
/// (missing/disabled master = Error, vanished loose file = grouped Warning).</item>
/// <item>The <see cref="NpcToken.AssetDependencies"/> ledger's JSON round-trip — the contract
/// between the patcher that writes it and the validator that reads it back.</item>
/// </list>
/// </summary>
public class RuntimeAssetDependencyTests
{
    private static readonly ModKey Skyrim = ModKey.FromNameAndExtension("Skyrim.esm");
    private static readonly ModKey EarlyMod = ModKey.FromNameAndExtension("EarlyMod.esp");
    private static readonly ModKey LateMod = ModKey.FromNameAndExtension("LateMod.esp");
    private static readonly ModKey DisabledMod = ModKey.FromNameAndExtension("Disabled.esp");

    private static readonly IReadOnlyList<ModKey> EnabledAscending =
        new List<ModKey> { Skyrim, EarlyMod, LateMod };
    private static readonly string[] StringArray = new[] { @"textures\hair\ks.dds" };

    /// <summary>Mirrors BsaLoadOrderPrecedenceTests.HandlerWith: a BsaHandler whose index is
    /// injected directly, since only _bsaContents backs the lookups under test.</summary>
    private static BsaHandler HandlerWith(
        params (ModKey Key, string BsaPath, string[] Files)[] archives)
    {
        var contents = new Dictionary<ModKey, Dictionary<string, HashSet<string>>>();
        foreach ((ModKey key, string? bsaPath, string[]? files) in archives)
        {
            if (!contents.TryGetValue(key, out Dictionary<string, HashSet<string>>? byArchive))
            {
                byArchive = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                contents[key] = byArchive;
            }
            byArchive[bsaPath] = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        }

        BsaHandler handler = Reflect.Uninitialized<BsaHandler>();
        Reflect.SetField(handler, "_bsaContents", contents);
        Reflect.SetField(handler, "_bsaContentsLock", new object());
        return handler;
    }

    // ─── LocateWinningEnabledArchive ─────────────────────────────────────

    private static readonly string[] Arr66 = { @"textures\hair\ks.dds" };
    [Fact]
    public void WinningArchiveLatestEnabledPluginWins()
    {
        BsaHandler handler = HandlerWith(
            (Skyrim, @"C:\Game\Data\Skyrim - Textures0.bsa", StringArray),
            (LateMod, @"C:\Game\Data\LateMod.bsa", StringArray),
            (EarlyMod, @"C:\Game\Data\EarlyMod.bsa", Arr66));

        (ModKey ModKey, string BsaPath)? winner = handler.LocateWinningEnabledArchive(@"textures\hair\ks.dds", EnabledAscending);

        winner.Should().NotBeNull();
        winner!.Value.ModKey.Should().Be(LateMod,
            "the engine loads archives in plugin order, later winning — mastering must pin the plugin the game actually reads from");
    }

    private static readonly string[] Arr79 = { @"textures\hair\ks.dds" };
    [Fact]
    public void WinningArchiveDisabledOwnerIsInvisible()
    {
        BsaHandler handler = HandlerWith(
            (DisabledMod, @"S:\mods\Disabled\Disabled.bsa", Arr79));

        handler.LocateWinningEnabledArchive(@"textures\hair\ks.dds", EnabledAscending)
            .Should().BeNull("an archive no enabled plugin loads cannot satisfy a runtime dependency, " +
                             "however thoroughly it is indexed");
    }

    private static readonly string[] Arr90 = { @"textures\hair\ks.dds" };
    private static readonly string[] Arr91 = { @"textures\hair\ks.dds" };
    [Fact]
    public void WinningArchiveSamePluginTwoArchivesIsStable()
    {
        BsaHandler handler = HandlerWith(
            (LateMod, @"C:\Game\Data\LateMod - Textures.bsa", Arr90),
            (LateMod, @"C:\Game\Data\LateMod.bsa", Arr91));

        (ModKey ModKey, string BsaPath)? winner = handler.LocateWinningEnabledArchive(@"textures\hair\ks.dds", EnabledAscending);

        // Load order cannot separate one plugin's own archives; first-enumerated stays.
        winner!.Value.BsaPath.Should().Be(@"C:\Game\Data\LateMod - Textures.bsa");
    }

    private static readonly string[] Arr103 = { @"textures\a.dds" };
    [Fact]
    public void WinningArchiveEmptyInputsAreNull()
    {
        BsaHandler handler = HandlerWith(
            (EarlyMod, @"C:\Game\Data\EarlyMod.bsa", Arr103));

        handler.LocateWinningEnabledArchive(@"textures\missing.dds", EnabledAscending).Should().BeNull();
        handler.LocateWinningEnabledArchive(@"textures\a.dds", Array.Empty<ModKey>()).Should().BeNull();
        handler.LocateWinningEnabledArchive("", EnabledAscending).Should().BeNull();
    }

    // ─── OutputValidator.ValidateAssetDependencies ───────────────────────

    private static List<ModListing<ISkyrimModGetter>> Listings(
        params (ModKey Key, bool Enabled)[] entries)
        => entries
            .Select(e => new ModListing<ISkyrimModGetter>(
                e.Key, new SkyrimMod(e.Key, SkyrimRelease.SkyrimSE), enabled: e.Enabled))
            .ToList();

    private static AssetDependencyLedger LedgerWithMaster(ModKey plugin, params string[] assets)
        => new()
        {
            ArchiveMasters =
            {
                new ArchiveDependency
                {
                    Plugin = plugin,
                    Archives = { plugin.Name + ".bsa" },
                    Assets = assets.ToList()
                }
            }
        };

    [Fact]
    public void ValidateNullOrEmptyLedgerReportsNothing()
    {
        var result = new ValidationRunResult();
        var log = new System.Text.StringBuilder();
        List<ModListing<ISkyrimModGetter>> listings = Listings((Skyrim, true));

        OutputValidator.ValidateAssetDependencies(null, listings, @"C:\nowhere", result, log);
        OutputValidator.ValidateAssetDependencies(new AssetDependencyLedger(), listings, @"C:\nowhere", result, log);

        // Null = old-version token ("unknown"); empty = "no dependencies". Neither is a finding.
        result.Issues.Should().BeEmpty();
    }

    [Fact]
    public void ValidateMasterPresentAndEnabledIsTransparencyInfoRow()
    {
        var result = new ValidationRunResult();
        List<ModListing<ISkyrimModGetter>> listings = Listings((Skyrim, true), (LateMod, true));

        OutputValidator.ValidateAssetDependencies(
            LedgerWithMaster(LateMod, @"textures\hair\ks.dds"),
            listings, @"C:\nowhere", result, new System.Text.StringBuilder());

        // The contract holds, but the report still names the out-of-scope dependency:
        // the user asked "which mods must stay activated", and a healthy dependency is
        // exactly that answer — Info severity, never a Warning/Error.
        ValidationIssue issue = result.Issues.Should().ContainSingle().Subject;
        issue.Severity.Should().Be(ValidationSeverity.Info);
        issue.Check.Should().Be(ValidationCheckKind.Asset);
        issue.Issue.Should().Contain("Out-of-scope assets").And.Contain(LateMod.FileName);
        issue.NpcFormKey.Should().BeEmpty("run-level row");
    }

    [Fact]
    public void ValidateMasterMissingFromLoadOrderIsError()
    {
        var result = new ValidationRunResult();
        List<ModListing<ISkyrimModGetter>> listings = Listings((Skyrim, true));

        OutputValidator.ValidateAssetDependencies(
            LedgerWithMaster(LateMod, @"textures\hair\ks.dds"),
            listings, @"C:\nowhere", result, new System.Text.StringBuilder());

        ValidationIssue issue = result.Issues.Should().ContainSingle().Subject;
        issue.Severity.Should().Be(ValidationSeverity.Error,
            "a missing master keeps the whole output plugin from loading at all");
        issue.Check.Should().Be(ValidationCheckKind.Asset);
        issue.Issue.Should().Contain(LateMod.FileName);
        issue.NpcFormKey.Should().BeEmpty("this is a run-level row, not tied to one NPC");
    }

    [Fact]
    public void ValidateMasterListedButDisabledIsError()
    {
        var result = new ValidationRunResult();
        List<ModListing<ISkyrimModGetter>> listings = Listings((Skyrim, true), (LateMod, false));

        OutputValidator.ValidateAssetDependencies(
            LedgerWithMaster(LateMod, @"textures\hair\ks.dds"),
            listings, @"C:\nowhere", result, new System.Text.StringBuilder());

        ValidationIssue issue = result.Issues.Should().ContainSingle().Subject;
        issue.Severity.Should().Be(ValidationSeverity.Error);
        issue.Issue.Should().Contain("DISABLED");
    }

    [Fact]
    public void ValidateLooseFilesPresentIsInfoMissingIsOneGroupedWarning()
    {
        using var tmp = new TempDir();
        string presentRel = @"textures\hair\present.dds";
        Directory.CreateDirectory(Path.Combine(tmp.Path, "textures", "hair"));
        File.WriteAllText(GamePath.Combine(tmp.Path, presentRel)!, "x");

        var ledger = new AssetDependencyLedger
        {
            LooseFiles = { presentRel, @"textures\hair\gone1.dds", @"textures\hair\gone2.dds" }
        };

        var result = new ValidationRunResult();
        OutputValidator.ValidateAssetDependencies(
            ledger, Listings((Skyrim, true)), tmp.Path, result, new System.Text.StringBuilder());

        // One grouped Warning for the two missing files — never a row per file.
        ValidationIssue warning = result.Issues.Should().ContainSingle(i => i.Severity == ValidationSeverity.Warning).Subject;
        warning.Check.Should().Be(ValidationCheckKind.Asset);
        warning.Issue.Should().Contain("2 of 3");

        // The still-present dependency surfaces as one grouped transparency row.
        ValidationIssue info = result.Issues.Should().ContainSingle(i => i.Severity == ValidationSeverity.Info).Subject;
        info.Issue.Should().Contain("Out-of-scope assets").And.Contain("1 loose file");
        result.Issues.Should().HaveCount(2);
    }

    // ─── Mods-folder supplier attribution ────────────────────────────────

    [Fact]
    public void ValidateArchiveMasterNamesShippingModFolderOkAndBroken()
    {
        using var mods = new TempDir();
        // LedgerWithMaster records the archive as "<plugin name>.bsa".
        File.WriteAllText(mods.Combine("KS Hairdos SSE", "LateMod.bsa"), "x");
        var locator = new ModsFolderAssetLocator(mods.Path);

        var okResult = new ValidationRunResult();
        OutputValidator.ValidateAssetDependencies(
            LedgerWithMaster(LateMod, @"textures\hair\ks.dds"),
            Listings((Skyrim, true), (LateMod, true)), @"C:\nowhere", okResult,
            new System.Text.StringBuilder(), locator);
        okResult.Issues.Should().ContainSingle().Which.Issue.Should().Contain("KS Hairdos SSE",
            "the healthy Info row is where the user learns which mod must stay activated");

        var brokenResult = new ValidationRunResult();
        OutputValidator.ValidateAssetDependencies(
            LedgerWithMaster(LateMod, @"textures\hair\ks.dds"),
            Listings((Skyrim, true)), @"C:\nowhere", brokenResult,
            new System.Text.StringBuilder(), locator);
        ValidationIssue error = brokenResult.Issues.Should().ContainSingle().Subject;
        error.Severity.Should().Be(ValidationSeverity.Error);
        error.Issue.Should().Contain("KS Hairdos SSE",
            "the plugin filename rarely matches the mod's name in the manager — the row must name the folder to re-enable");
    }

    [Fact]
    public void ValidateLooseFilesAttributionNamesSupplyingAndInactiveMods()
    {
        using var data = new TempDir();
        using var mods = new TempDir();
        string presentRel = @"textures\hair\present.dds";
        string goneRel = @"textures\hair\gone.dds";
        File.WriteAllText(data.Combine("textures", "hair", "present.dds"), "x");
        File.WriteAllText(mods.Combine("Hair Mod A", "textures", "hair", "present.dds"), "x");
        // The vanished file still exists in a mod folder: installed but not active.
        File.WriteAllText(mods.Combine("Hair Mod B", "textures", "hair", "gone.dds"), "x");
        var locator = new ModsFolderAssetLocator(mods.Path);

        var ledger = new AssetDependencyLedger { LooseFiles = { presentRel, goneRel } };
        var result = new ValidationRunResult();
        OutputValidator.ValidateAssetDependencies(
            ledger, Listings((Skyrim, true)), data.Path, result,
            new System.Text.StringBuilder(), locator);

        ValidationIssue info = result.Issues.Should().ContainSingle(i => i.Severity == ValidationSeverity.Info).Subject;
        info.Issue.Should().Contain("Hair Mod A").And.Contain("must stay activated");

        ValidationIssue warning = result.Issues.Should().ContainSingle(i => i.Severity == ValidationSeverity.Warning).Subject;
        warning.Issue.Should().Contain("Hair Mod B",
            "a missing dependency found in a mod folder is the actionable case: that exact mod needs re-enabling");
        warning.Issue.Should().Contain("installed but not active");
    }

    private static readonly string[] Arr295 = { @"textures\one.dds", @"textures\three.dds", @"textures\two.dds", @"textures\nowhere.dds" };
    [Fact]
    public void GroupLooseFilesBucketsByProviderSetUnattributedLast()
    {
        using var mods = new TempDir();
        File.WriteAllText(mods.Combine("Mod A", "textures", "one.dds"), "x");
        File.WriteAllText(mods.Combine("Mod A", "textures", "two.dds"), "x");
        File.WriteAllText(mods.Combine("Mod B", "textures", "three.dds"), "x");
        var locator = new ModsFolderAssetLocator(mods.Path);

        List<(IReadOnlyList<string> Providers, List<string> Files)> groups = OutputValidator.GroupLooseFilesByProviders(
            Arr295,
            locator);

        groups.Should().HaveCount(3, "one row per supplier, one for the unattributed remainder");
        groups[0].Providers.Should().Equal("Mod A");
        groups[0].Files.Should().BeEquivalentTo(@"textures\one.dds", @"textures\two.dds");
        groups[1].Providers.Should().Equal("Mod B");
        groups[2].Providers.Should().BeEmpty("files nothing ships sort last");
        groups[2].Files.Should().Equal(@"textures\nowhere.dds");
    }

    // ─── Token ledger round-trip ─────────────────────────────────────────

    [Fact]
    public void TokenLedgerRoundTripsThroughJson()
    {
        using var tmp = new TempDir();
        string path = Path.Combine(tmp.Path, "NPC_Token.json");

        var token = new NpcToken
        {
            CreationDate = "2026-08-21T00:00:00",
            AssetDependencies = new AssetDependencyLedger
            {
                ArchiveMasters =
                {
                    new ArchiveDependency
                    {
                        Plugin = LateMod,
                        Archives = { "LateMod.bsa", "LateMod - Textures.bsa" },
                        Assets = { @"textures\hair\ks.dds", @"meshes\hair\ks.nif" }
                    }
                },
                LooseFiles = { @"textures\hair\loose.dds" }
            }
        };

        JSONhandler.SaveJSONFile<NpcToken>(token, path, out bool saved, out string saveError);
        saved.Should().BeTrue(saveError);

        NpcToken? loaded = JSONhandler.LoadJSONFile<NpcToken>(path, out bool ok, out string loadError);
        ok.Should().BeTrue(loadError);

        loaded!.AssetDependencies.Should().NotBeNull(
            "the ledger is the patcher→validator contract; losing it in serialization would silently disable the checks");
        ArchiveDependency dep = loaded.AssetDependencies!.ArchiveMasters.Should().ContainSingle().Subject;
        dep.Plugin.Should().Be(LateMod);
        dep.Archives.Should().BeEquivalentTo("LateMod.bsa", "LateMod - Textures.bsa");
        dep.Assets.Should().BeEquivalentTo(@"textures\hair\ks.dds", @"meshes\hair\ks.nif");
        loaded.AssetDependencies.LooseFiles.Should().ContainSingle().Which.Should().Be(@"textures\hair\loose.dds");
    }

    [Fact]
    public void TokenLedgerAbsentInOldTokensReadsAsNull()
    {
        using var tmp = new TempDir();
        string path = Path.Combine(tmp.Path, "NPC_Token.json");
        // A token written by an app version that predates the ledger field.
        File.WriteAllText(path, "{\"CreationDate\":\"2025-01-01\",\"CreatedPlugins\":[]}");

        NpcToken? loaded = JSONhandler.LoadJSONFile<NpcToken>(path, out bool ok, out string error);

        ok.Should().BeTrue(error);
        loaded!.AssetDependencies.Should().BeNull("readers must treat old tokens as 'unknown', never as 'no dependencies'");
    }
}
