using FluentAssertions;
using Mutagen.Bethesda;
using Mutagen.Bethesda.Archives;
using Mutagen.Bethesda.Inis;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using Noggog;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Core.Services.SetupValidation;
using NPC2.Core.Tests.GoldenOutput;
using Xunit;
using Xunit.Abstractions;

namespace NPC2.Core.Tests;

[Collection(StaticStateGroup.Name)]
public sealed class SkyrimIniTests : IDisposable
{
    private static readonly string VanillaFirstEntry = "Skyrim - Interface.bsa";

    private readonly ITestOutputHelper _output;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Npc2IniTest_" + Guid.NewGuid().ToString("N"));

    public SkyrimIniTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private string WriteIni(string body) => SkyrimIniTestSupport.WriteIni(_root, body);

    private static string? HearthFiresClothesName(EnvironmentStateProvider provider) =>
        provider.LoadOrder.ListedOrder.Single(l => l.ModKey == ModKey.FromFileName("HearthFires.esm")).Mod!.Armors
            .Single(a => a.EditorID == "ClothesChild01").Name?.String;

    private static string Read(Stream stream)
    {
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string Read(StreamReader reader)
    {
        using (reader)
        {
            return reader.ReadToEnd();
        }
    }

    [Fact]
    public void DlcNamesFollowTheArchiveListNotTheDocumentsFolder()
    {
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments).Should().NotBeNullOrEmpty();
        if (!GoldenOutputConfig.TryLoad(out GoldenOutputConfig? config, out string skip))
        {
            _output.WriteLine("SKIPPED: " + skip);
            return;
        }

        using EnvironmentStateProvider vanilla = GoldenEnvironmentBuilder.BaseProvider(config, null, _root);
        vanilla.UpdateEnvironment();
        vanilla.Status.Should().Be(EnvironmentStateProvider.EnvironmentStatus.Valid, vanilla.EnvironmentBuilderError);
        HearthFiresClothesName(vanilla).Should().Be("Child's Clothes");
        vanilla.ArchiveListWarning.Should().Be(ArchiveIniListings.NoIniWarning);
        vanilla.ArchiveListBlocker.Should().BeNull();

        string keyless = WriteIni("[Archive]\nbLoadArchiveInMemory=1\n");
        using EnvironmentStateProvider noKeys = GoldenEnvironmentBuilder.BaseProvider(config, keyless, _root);
        noKeys.UpdateEnvironment();
        HearthFiresClothesName(noKeys).Should().NotBe("Child's Clothes");
        noKeys.ArchiveListWarning.Should().Be(ArchiveIniListings.NoArchiveKeysWarning(keyless));
        noKeys.ArchiveListBlocker.Should().NotBeNull();
    }

    [Fact]
    public void ConfiguredIniArchiveListIsUsedInsteadOfTheVanillaList()
    {
        string data = Path.Combine(_root, "Data");
        Directory.CreateDirectory(data);
        foreach (string name in new[] { VanillaFirstEntry, "Custom Mod Textures.bsa" })
        {
            File.WriteAllBytes(Path.Combine(data, name), Array.Empty<byte>());
        }

        var key = ModKey.FromFileName("Custom Mod.esp");
        string ini = WriteIni($"[Archive]\nsResourceArchiveList={VanillaFirstEntry}, Custom Mod Textures.bsa\n");
        DirectoryPath dir = new(data);

        string[] custom = Archive.GetApplicableArchivePaths(GameRelease.SkyrimSE, dir, key, ArchiveIniFileSystem.Create(GameRelease.SkyrimSE, ini))
            .Select(x => x.Name.String).ToArray();
        string[] vanilla = Archive.GetApplicableArchivePaths(GameRelease.SkyrimSE, dir, key, ArchiveIniFileSystem.Create(GameRelease.SkyrimSE, null))
            .Select(x => x.Name.String).ToArray();

        custom.Should().BeEquivalentTo(VanillaFirstEntry, "Custom Mod Textures.bsa");
        vanilla.Should().BeEquivalentTo(VanillaFirstEntry);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryReadMemberOnTheGamesIniReturnsTheServedContent(bool configured)
    {
        string? ini = configured ? WriteIni("[Archive]\nsResourceArchiveList=Served Only.bsa\n") : null;
        string expected = configured ? "Served Only.bsa" : VanillaFirstEntry;
        var constants = Mutagen.Bethesda.Plugins.Meta.GameConstants.Get(GameRelease.SkyrimSE);
        string gameFolder = Path.Combine(_root, "docs", "My Games", constants.MyDocumentsString!);
        string path = Path.Combine(gameFolder, constants.IniName + ".ini");
        System.IO.Abstractions.IFileSystem fs = ArchiveIniFileSystem.Create(GameRelease.SkyrimSE, ini);

        fs.File.Exists(path).Should().BeTrue();
        fs.FileInfo.New(path).Exists.Should().BeTrue();
        var reads = new Dictionary<string, string>
        {
            ["OpenRead"] = Read(fs.File.OpenRead(path)),
            ["Open"] = Read(fs.File.Open(path, FileMode.Open)),
            ["OpenText"] = Read(fs.File.OpenText(path)),
            ["ReadAllText"] = fs.File.ReadAllText(path),
            ["ReadAllLines"] = string.Join("\n", fs.File.ReadAllLines(path)),
            ["ReadLines"] = string.Join("\n", fs.File.ReadLines(path)),
            ["FileInfo.OpenRead"] = Read(fs.FileInfo.New(path).OpenRead()),
            ["FileInfo.OpenText"] = Read(fs.FileInfo.New(path).OpenText()),
        };
        foreach ((string member, string content) in reads)
        {
            content.Should().Contain(expected, member);
        }

        fs.File.Exists(Path.Combine(gameFolder, "SkyrimPrefs.ini")).Should().BeFalse();
        fs.File.Exists(Path.Combine(_root, "elsewhere", constants.IniName + ".ini")).Should().BeFalse();
    }

    [Fact]
    public void UnlocatableDocumentsIsAnErrorBecauseMutagenYieldsNoArchiveList()
    {
        string home = Path.Combine(_root, "home");
        Directory.CreateDirectory(home);
        using (SkyrimIniTestSupport.WithEnvironment(Path.Combine(_root, "config"), home, null))
        {
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments).Should().BeEmpty();
            Ini.TryGetTypicalPath(GameRelease.SkyrimSE).Should().BeNull();
            SetupValidators.SkyrimIni(null, SkyrimRelease.SkyrimSE).Should().ContainSingle()
                .Which.Should().Be(SetupFinding.Error(ArchiveIniListings.NoDocumentsMessage));
            SetupValidators.SkyrimIni(WriteIni("[Archive]\nsResourceArchiveList=A.bsa\n"), SkyrimRelease.SkyrimSE).Should().ContainSingle()
                .Which.Severity.Should().Be(SetupSeverity.Error);
        }
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void ValidatorReportsEachArchiveListState()
    {
        SetupValidators.SkyrimIni("  ", SkyrimRelease.SkyrimSE).Should().ContainSingle()
            .Which.Should().Be(SetupFinding.Warning(ArchiveIniListings.NoIniWarning));

        string missing = Path.Combine(_root, "missing.ini");
        SetupValidators.SkyrimIni(missing, SkyrimRelease.SkyrimSE).Should().ContainSingle()
            .Which.Should().Be(SetupFinding.Error($"The file {missing} does not exist."));

        string noKeys = WriteIni("[General]\nsLanguage=ENGLISH\n");
        SetupValidators.SkyrimIni(noKeys, SkyrimRelease.SkyrimSE).Should().ContainSingle()
            .Which.Should().Be(SetupFinding.Warning(ArchiveIniListings.NoArchiveKeysWarning(noKeys)));

        string garbage = WriteIni("\0\u0001[Archive\n===\n");
        SetupValidators.SkyrimIni(garbage, SkyrimRelease.SkyrimSE).Should().ContainSingle().Which.Severity.Should().Be(SetupSeverity.Warning);

        string good = WriteIni("[Archive]\nsResourceArchiveList2=Skyrim - Patch.bsa\n");
        SetupValidators.SkyrimIni(good, SkyrimRelease.SkyrimSE).Should().ContainSingle().Which.Severity.Should().Be(SetupSeverity.Info);

        File.SetUnixFileMode(good, UnixFileMode.None);
        try
        {
            SetupValidators.SkyrimIni(good, SkyrimRelease.SkyrimSE).Should().ContainSingle().Which.Message.Should().Contain("could not be read");
        }
        finally
        {
            File.SetUnixFileMode(good, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [Theory]
    [InlineData(SkyrimRelease.SkyrimLE)]
    [InlineData(SkyrimRelease.SkyrimVR)]
    [InlineData(SkyrimRelease.EnderalLE)]
    [InlineData(SkyrimRelease.EnderalSE)]
    public void ReleasesWithoutAVanillaListNeedAnIniAndTheEnvironmentIsInvalid(SkyrimRelease release)
    {
        var gameRelease = release.ToGameRelease();
        string message = ArchiveIniListings.NoBuiltInListMessage(gameRelease);
        message.Should().Contain(gameRelease.ToString()).And.Contain("set Skyrim.ini");
        SetupValidators.SkyrimIni(null, release).Should().ContainSingle().Which.Should().Be(SetupFinding.Error(message));

        var provider = new EnvironmentStateProvider();
        provider.SetEnvironmentTarget(release, string.Empty, "NPC", _root);
        provider.UpdateEnvironment();
        provider.Status.Should().Be(EnvironmentStateProvider.EnvironmentStatus.Invalid);
        provider.EnvironmentBuilderError.Should().Be(message);
        provider.ArchiveListBlocker.Should().Be(message);
    }

    [Fact]
    public void ExplicitPathWinsOverTheSettingAndBlankIsUnset()
    {
        Settings settings = SkyrimIniTestSupport.WithIni(new Settings(), " /from/settings/skyrim.ini ");

        EnvironmentStateProvider.ResolveSkyrimIni(null, settings).Should().Be("/from/settings/skyrim.ini");
        EnvironmentStateProvider.ResolveSkyrimIni("/explicit/skyrim.ini", settings).Should().Be("/explicit/skyrim.ini");
        EnvironmentStateProvider.ResolveSkyrimIni(null, new Settings()).Should().BeNull();
    }
}
