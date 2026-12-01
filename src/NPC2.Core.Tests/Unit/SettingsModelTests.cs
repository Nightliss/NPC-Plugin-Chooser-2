using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using Xunit;

namespace NPC2.Core.Tests.Unit;

/// <summary>
/// <see cref="Settings"/> model: attire-flag resolution, the mugshot-folder default/effective
/// helpers, schema constant, and the defaults that downstream code relies on. Pure logic.
/// </summary>
public class SettingsModelTests
{
    private static readonly FormKey Npc = FormKey.Factory("000801:Skyrim.esm");

    // ── GetEffectiveAttireFlags ────────────────────────────────────────────────
    [Fact]
    public void AttireFlagsNoOverrideUsesGlobalInternalMugshot()
    {
        var s = new Settings();
        s.InternalMugshot.IncludeDefaultOutfit = true;
        s.InternalMugshot.IncludeHeadgear = true;
        s.GetEffectiveAttireFlags(Npc).Should().Be((true, true));
    }

    [Fact]
    public void AttireFlagsHeadgearSuppressedWhenOutfitOff()
    {
        var s = new Settings();
        s.InternalMugshot.IncludeDefaultOutfit = false;
        s.InternalMugshot.IncludeHeadgear = true;
        // Outfit is dominant: headgear can't render alone.
        s.GetEffectiveAttireFlags(Npc).Should().Be((false, false));
    }

    [Fact]
    public void AttireFlagsOverrideIgnoredWhenOverrideGlobalAttireFalse()
    {
        var s = new Settings();
        s.InternalMugshot.IncludeDefaultOutfit = true;
        s.NpcRenderOverrides[Npc] = new NpcRenderOverride
        {
            OverrideGlobalAttire = false,
            IncludeDefaultOutfit = false,
            IncludeHeadgear = false,
        };
        s.GetEffectiveAttireFlags(Npc).Should().Be((true, false), "override is inert until enabled");
    }

    [Fact]
    public void AttireFlagsPerNpcOverrideWinsWhenEnabled()
    {
        var s = new Settings();
        s.InternalMugshot.IncludeDefaultOutfit = false;
        s.NpcRenderOverrides[Npc] = new NpcRenderOverride
        {
            OverrideGlobalAttire = true,
            IncludeDefaultOutfit = true,
            IncludeHeadgear = true,
        };
        s.GetEffectiveAttireFlags(Npc).Should().Be((true, true));
    }

    [Fact]
    public void AttireFlagsNullFormKeyFallsThroughToGlobal()
    {
        var s = new Settings();
        s.InternalMugshot.IncludeDefaultOutfit = true;
        s.InternalMugshot.IncludeHeadgear = false;
        s.GetEffectiveAttireFlags(FormKey.Null).Should().Be((true, false));
    }

    // ── Mugshot folder helpers ─────────────────────────────────────────────────
    [Fact]
    public void DefaultFaceFinderFolderIsUnderBaseDir()
    {
        Settings.GetDefaultFaceFinderMugshotsFolder()
            .Should().Be(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FaceFinder Cache"));
    }

    [Fact]
    public void DefaultAutogenFolderIsUnderBaseDir()
    {
        Settings.GetDefaultAutogenMugshotsFolder()
            .Should().Be(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AutoGen Mugshots"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void EffectiveFaceFinderFolderBlankFallsBackToDefault(string? configured)
    {
        var s = new Settings { FaceFinderMugshotsFolder = configured! };
        Settings.GetEffectiveFaceFinderMugshotsFolder(s)
            .Should().Be(Settings.GetDefaultFaceFinderMugshotsFolder());
    }

    [Fact]
    public void EffectiveFaceFinderFolderCustomIsReturned()
    {
        var s = new Settings { FaceFinderMugshotsFolder = @"C:\Custom\FF" };
        Settings.GetEffectiveFaceFinderMugshotsFolder(s).Should().Be(@"C:\Custom\FF");
    }

    [Fact]
    public void EffectiveAutogenFolderCustomElseDefault()
    {
        Settings.GetEffectiveAutogenMugshotsFolder(new Settings { AutogenMugshotsFolder = @"C:\A" })
            .Should().Be(@"C:\A");
        Settings.GetEffectiveAutogenMugshotsFolder(new Settings { AutogenMugshotsFolder = "  " })
            .Should().Be(Settings.GetDefaultAutogenMugshotsFolder());
    }


    [Fact]
    public void NewSettingsHasExpectedDefaults()
    {
        var s = new Settings();
        s.SchemaVersion.Should().Be(-1, "sentinel for pre-upgrade migration");
        s.PatchingMode.Should().Be(PatchingMode.CreateAndPatch);
        s.OutputDirectory.Should().Be("NPC Output");
        s.SkyrimRelease.Should().Be(SkyrimRelease.SkyrimSE);
        s.DefaultRecordOverrideHandlingMode.Should().Be(RecordOverrideHandlingMode.Ignore);
        s.DefaultMaxNestedIntervalDepth.Should().Be(2);
        s.MaxMugshotsToFit.Should().Be(50);
        s.AutoEslIfy.Should().BeTrue();
        s.AutoSplitOutput.Should().BeTrue();
        s.EasyNpcDefaultPluginExclusions.Should().Contain(ModKey.FromFileName("Synthesis.esp"));
        s.InternalMugshot.Should().NotBeNull();
        s.ModSettings.Should().NotBeNull().And.BeEmpty();
        s.SelectedAppearanceMods.Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public void MugshotSourcePriorityDefaultOrder()
    {
        new Settings().MugshotSourcePriority.Should().Equal(
            MugshotSourceType.DownloadedMugshots,
            MugshotSourceType.FaceFinder,
            MugshotSourceType.AutoGeneration);
    }

    [Fact]
    public void InternalMugshotSettingsPortraitTogglesDefaultOn()
    {
        var m = new InternalMugshotSettings();
        m.EnableToneMapping.Should().BeTrue();
        m.EnableShadows.Should().BeTrue();
        m.EnableAmbientOcclusion.Should().BeTrue();
        m.EnableEyeCatchlight.Should().BeTrue();
        m.SubsurfaceStrength.Should().Be(1.0f);
        m.VignetteRadius.Should().Be(0.7f);
        m.VignetteIntensity.Should().Be(0.3f);
        m.IncludeDefaultOutfit.Should().BeTrue();
        m.IncludeHeadgear.Should().BeFalse();
    }

    [Fact]
    public void NpcRenderOverrideDefaultsAllFalse()
    {
        var o = new NpcRenderOverride();
        o.OverrideGlobalAttire.Should().BeFalse();
        o.IncludeDefaultOutfit.Should().BeFalse();
        o.IncludeHeadgear.Should().BeFalse();
    }
}
