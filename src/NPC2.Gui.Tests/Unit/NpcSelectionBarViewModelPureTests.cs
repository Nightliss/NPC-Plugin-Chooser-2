using System.ComponentModel;
using System.Reflection;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Gui.ViewModels;
using SkyRender;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

/// <summary>
/// Pure, link-cache-free surface of <see cref="NpcSelectionBarViewModel"/>:
///   * the private static FaceGen-stat math helpers — <c>NormalizeMetric</c> (min-max scale
///     to [0,1] with the degenerate "all equal / single tile" → 0.5 rule),
///     <c>InterpolateSpectrumColor</c> (piecewise low→mid→high gradient with t-clamping),
///     and <c>FlagOutliers</c> (TopPercent vs StdDevAbove, both no-ops for n &lt; 2 and
///     for a zero-spread set);
///   * the private <c>GetPluginKeyForNpc</c> resolution order
///     (disambiguation → AvailablePlugins → CorrespondingModKeys → null);
///   * the enums declared in this file plus <c>NpcSearchType.cs</c> / <c>ModNpcSearchType.cs</c>
///     (membership, ordinals, [Description] labels, Enum.Parse round-trip).
///
/// All helpers under test are pure functions of their arguments (no field reads beyond the
/// passed-in <see cref="ModSettingViewModel"/> / <see cref="Settings"/> / tile list), so the VM and
/// the per-mod VM are allocated with <see cref="Reflect.Uninitialized{T}"/> — their heavy
/// ReactiveUI constructors never run. Static privates are reached via
/// <see cref="Reflect.InvokeStatic{TOwner,T}"/>; the instance private via
/// <see cref="Reflect.Invoke{T}"/> on an uninitialized receiver. No STA / scheduler /
/// game install required, so this lives in the pure-unit namespace.
/// </summary>
public class NpcSelectionBarViewModelPureTests
{
    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>Allocates a tile with only its [Reactive] FaceGenStats backing field set
    /// — enough for the static metric/outlier helpers, which read nothing else.</summary>
    private static NpcsMenuMugshotViewModel Tile(long fileSizeBytes, int triangles = 0, int vertices = 0)
    {
        NpcsMenuMugshotViewModel tile = Reflect.Uninitialized<NpcsMenuMugshotViewModel>();
        NifMeshBuilder.FaceGenStats? stats =
            new NifMeshBuilder.FaceGenStats(true, vertices, triangles, 0, fileSizeBytes);
        // Set the [Reactive] FaceGenStats backing field directly — bypassing RaiseAndSetIfChanged,
        // which the uninitialized object can't run. Reflect resolves Fody's "$FaceGenStats" field.
        Reflect.SetField(tile, "FaceGenStats", stats);
        return tile;
    }

    private static double[] NormalizeBySize(List<NpcsMenuMugshotViewModel> tiles) =>
        Reflect.InvokeStatic<NpcSelectionBarViewModel, double[]>(
            "NormalizeMetric",
            tiles,
            (Func<NpcsMenuMugshotViewModel, double>)(t => t.FaceGenStats!.Value.FileSizeBytes))!;

    private static SolidColorBrush Spectrum(double t, Color low, Color mid, Color high) =>
        Reflect.InvokeStatic<NpcSelectionBarViewModel, SolidColorBrush>(
            "InterpolateSpectrumColor", t, low, mid, high)!;

    private static bool[] FlagBySize(List<NpcsMenuMugshotViewModel> tiles, Settings s) =>
        Reflect.InvokeStatic<NpcSelectionBarViewModel, bool[]>(
            "FlagOutliers",
            tiles,
            (Func<NpcsMenuMugshotViewModel, double>)(t => t.FaceGenStats!.Value.FileSizeBytes),
            s)!;

    private static string? Description<T>(T value) where T : Enum =>
        typeof(T).GetField(value.ToString())!
            .GetCustomAttribute<DescriptionAttribute>()?.Description;

    // ------------------------------------------------------------------
    // NormalizeMetric
    // ------------------------------------------------------------------

    [AvaloniaFact]
    public void NormalizeMetricSpreadValuesScaledToZeroToOneByMinMax()
    {
        double[] t = NormalizeBySize(new List<NpcsMenuMugshotViewModel> { Tile(0), Tile(5), Tile(10) });
        t.Should().Equal(0.0, 0.5, 1.0);
    }

    [AvaloniaFact]
    public void NormalizeMetricUnsortedInputNormalizesAgainstGlobalMinMax()
    {
        // min=2, max=10, range=8: (6-2)/8 = 0.5, (10-2)/8 = 1, (2-2)/8 = 0.
        double[] t = NormalizeBySize(new List<NpcsMenuMugshotViewModel> { Tile(6), Tile(10), Tile(2) });
        t.Should().Equal(0.5, 1.0, 0.0);
    }

    [AvaloniaFact]
    public void NormalizeMetricAllEqualReturnsHalfForEveryZeroRangeGuard()
    {
        double[] t = NormalizeBySize(new List<NpcsMenuMugshotViewModel> { Tile(7), Tile(7), Tile(7) });
        t.Should().Equal(0.5, 0.5, 0.5);
    }

    [AvaloniaFact]
    public void NormalizeMetricSingleTileReturnsHalf()
    {
        double[] t = NormalizeBySize(new List<NpcsMenuMugshotViewModel> { Tile(123) });
        t.Should().Equal(0.5);
    }

    [AvaloniaFact]
    public void NormalizeMetricEmptyListReturnsEmptyArray()
    {
        double[] t = NormalizeBySize(new List<NpcsMenuMugshotViewModel>());
        t.Should().BeEmpty();
    }

    // ------------------------------------------------------------------
    // InterpolateSpectrumColor
    // ------------------------------------------------------------------

    [AvaloniaFact]
    public void InterpolateSpectrumColorTZeroReturnsLowColor()
    {
        var low = Color.FromRgb(10, 20, 30);
        SolidColorBrush brush = Spectrum(0.0, low, Color.FromRgb(100, 100, 100), Color.FromRgb(200, 210, 220));
        brush.Color.Should().Be(low);
    }

    [AvaloniaFact]
    public void InterpolateSpectrumColorTHalfReturnsMidColorExactly()
    {
        var mid = Color.FromRgb(40, 80, 120);
        SolidColorBrush brush = Spectrum(0.5, Color.FromRgb(0, 0, 0), mid, Color.FromRgb(255, 255, 255));
        brush.Color.Should().Be(mid);
    }

    [AvaloniaFact]
    public void InterpolateSpectrumColorTOneReturnsHighColor()
    {
        var high = Color.FromRgb(7, 8, 9);
        SolidColorBrush brush = Spectrum(1.0, Color.FromRgb(0, 0, 0), Color.FromRgb(50, 50, 50), high);
        brush.Color.Should().Be(high);
    }

    [AvaloniaFact]
    public void InterpolateSpectrumColorLowerQuarterBlendsLowTowardMid()
    {
        // t=0.25 -> localT = 0.5 on the low..mid leg -> exact midpoint of the two endpoints.
        SolidColorBrush brush = Spectrum(0.25, Color.FromRgb(0, 0, 0), Color.FromRgb(100, 200, 40),
            Color.FromRgb(255, 255, 255));
        brush.Color.Should().Be(Color.FromRgb(50, 100, 20));
    }

    [AvaloniaFact]
    public void InterpolateSpectrumColorUpperQuarterBlendsMidTowardHigh()
    {
        // t=0.75 -> localT = 0.5 on the mid..high leg -> midpoint of mid and high.
        SolidColorBrush brush = Spectrum(0.75, Color.FromRgb(0, 0, 0), Color.FromRgb(100, 100, 100),
            Color.FromRgb(200, 200, 200));
        brush.Color.Should().Be(Color.FromRgb(150, 150, 150));
    }

    [AvaloniaFact]
    public void InterpolateSpectrumColorTBelowZeroClampsToLow()
    {
        var low = Color.FromRgb(11, 22, 33);
        SolidColorBrush brush = Spectrum(-5.0, low, Color.FromRgb(100, 100, 100), Color.FromRgb(200, 200, 200));
        brush.Color.Should().Be(low);
    }

    [AvaloniaFact]
    public void InterpolateSpectrumColorTAboveOneClampsToHigh()
    {
        var high = Color.FromRgb(44, 55, 66);
        SolidColorBrush brush = Spectrum(42.0, Color.FromRgb(0, 0, 0), Color.FromRgb(100, 100, 100), high);
        brush.Color.Should().Be(high);
    }

    // ------------------------------------------------------------------
    // FlagOutliers — TopPercent
    // ------------------------------------------------------------------

    private static Settings TopPercent(double thresholdPercent) => new()
    {
        FaceGenHighlightCriterion = FaceGenHighlightCriterion.TopPercent,
        FaceGenHighlightThreshold = thresholdPercent
    };

    private static Settings StdDev(double sigmas) => new()
    {
        FaceGenHighlightCriterion = FaceGenHighlightCriterion.StdDevAbove,
        FaceGenHighlightThreshold = sigmas
    };

    [AvaloniaFact]
    public void FlagOutliersEmptyListReturnsEmptyArray()
    {
        FlagBySize(new List<NpcsMenuMugshotViewModel>(), TopPercent(50)).Should().BeEmpty();
    }

    [AvaloniaFact]
    public void FlagOutliersSingleTileNeverSelfHighlightsTopPercent()
    {
        // n < 2 short-circuits: a lone tile is never flagged regardless of threshold.
        FlagBySize(new List<NpcsMenuMugshotViewModel> { Tile(1000) }, TopPercent(100))
            .Should().Equal(false);
    }

    [AvaloniaFact]
    public void FlagOutliersTopPercentFlagsCeilOfPercentTimesNHeaviestTiles()
    {
        // 4 tiles, 50% -> ceil(2) = 2 heaviest flagged: sizes 40 and 30 (indices 3 and 2).
        var tiles = new List<NpcsMenuMugshotViewModel> { Tile(10), Tile(20), Tile(30), Tile(40) };
        FlagBySize(tiles, TopPercent(50)).Should().Equal(false, false, true, true);
    }

    [AvaloniaFact]
    public void FlagOutliersTopPercentRoundsUpFractionalCount()
    {
        // 3 tiles, 25% -> ceil(0.75) = 1 heaviest flagged (size 30 at index 2).
        var tiles = new List<NpcsMenuMugshotViewModel> { Tile(10), Tile(20), Tile(30) };
        FlagBySize(tiles, TopPercent(25)).Should().Equal(false, false, true);
    }

    [AvaloniaFact]
    public void FlagOutliersTopPercentZeroThresholdFlagsNone()
    {
        var tiles = new List<NpcsMenuMugshotViewModel> { Tile(10), Tile(20), Tile(30) };
        FlagBySize(tiles, TopPercent(0)).Should().AllBeEquivalentTo(false);
    }

    [AvaloniaFact]
    public void FlagOutliersTopPercentFullThresholdFlagsAll()
    {
        var tiles = new List<NpcsMenuMugshotViewModel> { Tile(10), Tile(20), Tile(30) };
        FlagBySize(tiles, TopPercent(100)).Should().AllBeEquivalentTo(true);
    }

    // ------------------------------------------------------------------
    // FlagOutliers — StdDevAbove
    // ------------------------------------------------------------------

    [AvaloniaFact]
    public void FlagOutliersStdDevZeroSpreadFlagsNone()
    {
        // Identical values -> std == 0 -> early return, nothing flagged.
        var tiles = new List<NpcsMenuMugshotViewModel> { Tile(50), Tile(50), Tile(50) };
        FlagBySize(tiles, StdDev(1.0)).Should().AllBeEquivalentTo(false);
    }

    [AvaloniaFact]
    public void FlagOutliersStdDevSingleTileFlagsNone()
    {
        FlagBySize(new List<NpcsMenuMugshotViewModel> { Tile(999) }, StdDev(1.0))
            .Should().Equal(false);
    }

    [AvaloniaFact]
    public void FlagOutliersStdDevFlagsValuesAboveMeanPlusNSigma()
    {
        // values 0,0,0,0,100 -> mean 20, population std = sqrt(8000/5) = 40.
        // cutoff = 20 + 1*40 = 60; only the 100 tile (index 4) exceeds it.
        var tiles = new List<NpcsMenuMugshotViewModel>
        {
            Tile(0), Tile(0), Tile(0), Tile(0), Tile(100)
        };
        FlagBySize(tiles, StdDev(1.0)).Should().Equal(false, false, false, false, true);
    }

    [AvaloniaFact]
    public void FlagOutliersStdDevHighSigmaRaisesCutoffAboveEveryValue()
    {
        // Same data, 5 sigma -> cutoff = 20 + 5*40 = 220 > max(100): nothing flagged.
        var tiles = new List<NpcsMenuMugshotViewModel>
        {
            Tile(0), Tile(0), Tile(0), Tile(0), Tile(100)
        };
        FlagBySize(tiles, StdDev(5.0)).Should().AllBeEquivalentTo(false);
    }

    // ------------------------------------------------------------------
    // GetPluginKeyForNpc — private instance method, pure over its argument
    // ------------------------------------------------------------------

    private static ModKey? GetPluginKey(ModSettingViewModel? ms, FormKey npc)
    {
        NpcSelectionBarViewModel bar = Reflect.Uninitialized<NpcSelectionBarViewModel>();
        return Reflect.Invoke<ModKey?>(bar, "GetPluginKeyForNpc", ms, npc);
    }

    /// <summary>Builds a ModSettingViewModel without its heavy ctor, seeding only the three lookup
    /// members that GetPluginKeyForNpc consults.</summary>
    private static ModSettingViewModel ModSettingWith(
        Dictionary<FormKey, ModKey>? disambig = null,
        Dictionary<FormKey, List<ModKey>>? available = null,
        IEnumerable<ModKey>? corresponding = null)
    {
        ModSettingViewModel ms = Reflect.Uninitialized<ModSettingViewModel>();
        Reflect.SetField(ms, "<NpcPluginDisambiguation>k__BackingField",
            disambig ?? new Dictionary<FormKey, ModKey>());
        Reflect.SetField(ms, "<AvailablePluginsForNpcs>k__BackingField",
            available ?? new Dictionary<FormKey, List<ModKey>>());
        Reflect.SetField(ms, "<CorrespondingModKeys>k__BackingField",
            new System.Collections.ObjectModel.ObservableCollection<ModKey>(
                corresponding ?? Enumerable.Empty<ModKey>()));
        return ms;
    }

    private static readonly FormKey Npc = MutagenFixtures.Fk("000800:Source.esp");
    private static readonly ModKey Disambig = MutagenFixtures.Mk("Disambig.esp");
    private static readonly ModKey AvailA = MutagenFixtures.Mk("AvailA.esp");
    private static readonly ModKey AvailB = MutagenFixtures.Mk("AvailB.esp");
    private static readonly ModKey Corr = MutagenFixtures.Mk("Corr.esp");

    [AvaloniaFact]
    public void GetPluginKeyForNpcNullModSettingReturnsNull()
    {
        GetPluginKey(null, Npc).Should().BeNull();
    }

    [AvaloniaFact]
    public void GetPluginKeyForNpcDisambiguationEntryWinsOverEverything()
    {
        ModSettingViewModel ms = ModSettingWith(
            disambig: new Dictionary<FormKey, ModKey> { [Npc] = Disambig },
            available: new Dictionary<FormKey, List<ModKey>> { [Npc] = new() { AvailA } },
            corresponding: new[] { Corr });

        GetPluginKey(ms, Npc).Should().Be(Disambig);
    }

    [AvaloniaFact]
    public void GetPluginKeyForNpcNoDisambiguationUsesFirstAvailablePlugin()
    {
        ModSettingViewModel ms = ModSettingWith(
            available: new Dictionary<FormKey, List<ModKey>> { [Npc] = new() { AvailA, AvailB } },
            corresponding: new[] { Corr });

        GetPluginKey(ms, Npc).Should().Be(AvailA, "the first AvailablePlugins entry is taken before CorrespondingModKeys");
    }

    [AvaloniaFact]
    public void GetPluginKeyForNpcEmptyAvailableListFallsThroughToCorrespondingModKeys()
    {
        // AvailablePluginsForNpcs has the key but an EMPTY list -> .Any() is false -> fall through.
        ModSettingViewModel ms = ModSettingWith(
            available: new Dictionary<FormKey, List<ModKey>> { [Npc] = new() },
            corresponding: new[] { Corr });

        GetPluginKey(ms, Npc).Should().Be(Corr);
    }

    [AvaloniaFact]
    public void GetPluginKeyForNpcNoDisambigNoAvailableUsesFirstCorrespondingModKey()
    {
        ModSettingViewModel ms = ModSettingWith(corresponding: new[] { Corr, AvailB });
        GetPluginKey(ms, Npc).Should().Be(Corr);
    }

    [AvaloniaFact]
    public void GetPluginKeyForNpcNothingMatchesReturnsNullKeyFromEmptyCorresponding()
    {
        // No disambiguation, no available entry, empty CorrespondingModKeys ->
        // FirstOrDefault() yields default(ModKey) (the null key), boxed as a non-null ModKey?.
        ModSettingViewModel ms = ModSettingWith();
        GetPluginKey(ms, Npc).Should().Be(default(ModKey));
    }

    // ------------------------------------------------------------------
    // NpcSearchType (NpcSearchType.cs)
    // ------------------------------------------------------------------

    [AvaloniaFact]
    public void NpcSearchTypeHasExpectedMembersAndOrdinals()
    {
        Enum.GetValues<NpcSearchType>().Should().HaveCount(13);
        ((int)NpcSearchType.Name).Should().Be(0);
        ((int)NpcSearchType.EditorID).Should().Be(1);
        ((int)NpcSearchType.InAppearanceMod).Should().Be(2);
        ((int)NpcSearchType.ChosenInMod).Should().Be(3);
        ((int)NpcSearchType.FromPlugin).Should().Be(4);
        ((int)NpcSearchType.FormKey).Should().Be(5);
        ((int)NpcSearchType.SelectionState).Should().Be(6);
        ((int)NpcSearchType.ShareStatus).Should().Be(7);
        ((int)NpcSearchType.Uniqueness).Should().Be(8);
        ((int)NpcSearchType.Race).Should().Be(9);
        ((int)NpcSearchType.Gender).Should().Be(10);
        ((int)NpcSearchType.Group).Should().Be(11);
        ((int)NpcSearchType.Template).Should().Be(12);
    }

    [AvaloniaTheory]
    [InlineData(NpcSearchType.Name, "Name")]
    [InlineData(NpcSearchType.EditorID, "EditorID")]
    [InlineData(NpcSearchType.InAppearanceMod, "In Appearance Mod")]
    [InlineData(NpcSearchType.ChosenInMod, "Chosen In Mod")]
    [InlineData(NpcSearchType.FromPlugin, "From Plugin")]
    [InlineData(NpcSearchType.FormKey, "FormKey")]
    [InlineData(NpcSearchType.SelectionState, "Selection State")]
    [InlineData(NpcSearchType.ShareStatus, "Shared/Guest Appearance")]
    [InlineData(NpcSearchType.Uniqueness, "Uniqueness")]
    [InlineData(NpcSearchType.Race, "Race")]
    [InlineData(NpcSearchType.Gender, "Gender")]
    [InlineData(NpcSearchType.Group, "Group")]
    [InlineData(NpcSearchType.Template, "Template")]
    public void NpcSearchTypeDescriptionLabels(NpcSearchType value, string label)
    {
        Description(value).Should().Be(label);
    }

    [AvaloniaFact]
    public void NpcSearchTypeRoundTripsThroughEnumParse()
    {
        foreach (NpcSearchType v in Enum.GetValues<NpcSearchType>())
        {
            Enum.Parse<NpcSearchType>(v.ToString()).Should().Be(v);
        }
    }

    [AvaloniaFact]
    public void UniquenessFilterTypeMembers()
    {
        Enum.GetValues<UniquenessFilterType>().Should().HaveCount(3);
        ((int)UniquenessFilterType.Any).Should().Be(0);
        ((int)UniquenessFilterType.Unique).Should().Be(1);
        ((int)UniquenessFilterType.Generic).Should().Be(2);
    }

    [AvaloniaFact]
    public void GenderFilterTypeMembers()
    {
        Enum.GetValues<GenderFilterType>().Should().HaveCount(3);
        ((int)GenderFilterType.Any).Should().Be(0);
        ((int)GenderFilterType.Male).Should().Be(1);
        ((int)GenderFilterType.Female).Should().Be(2);
    }

    [AvaloniaFact]
    public void FilterInversionTypeMembers()
    {
        Enum.GetValues<FilterInversionType>().Should().HaveCount(2);
        // Default(FilterInversionType) must be Is: an unset/new filter row must not
        // silently invert.
        ((int)FilterInversionType.Is).Should().Be(0);
        ((int)FilterInversionType.IsNot).Should().Be(1);
        default(FilterInversionType).Should().Be(FilterInversionType.Is);
    }

    [AvaloniaTheory]
    [InlineData(FilterInversionType.Is, "Is")]
    [InlineData(FilterInversionType.IsNot, "Is Not")]
    public void FilterInversionTypeDescriptionLabels(FilterInversionType value, string label)
    {
        Description(value).Should().Be(label);
    }

    // ------------------------------------------------------------------
    // ModNpcSearchType (ModNpcSearchType.cs)
    // ------------------------------------------------------------------

    [AvaloniaFact]
    public void ModNpcSearchTypeMembers()
    {
        Enum.GetValues<ModNpcSearchType>().Should().HaveCount(3);
        ((int)ModNpcSearchType.Name).Should().Be(0);
        ((int)ModNpcSearchType.EditorID).Should().Be(1);
        ((int)ModNpcSearchType.FormKey).Should().Be(2);
        // No [Description] attributes on this enum.
        Description(ModNpcSearchType.Name).Should().BeNull();
    }

    [AvaloniaFact]
    public void ModNpcSearchTypeRoundTripsThroughEnumParse()
    {
        foreach (ModNpcSearchType v in Enum.GetValues<ModNpcSearchType>())
        {
            Enum.Parse<ModNpcSearchType>(v.ToString()).Should().Be(v);
        }
    }

    // ------------------------------------------------------------------
    // Enums declared in NpcSelectionBarViewModel.cs
    // ------------------------------------------------------------------

    [AvaloniaFact]
    public void SearchLogicMembers()
    {
        Enum.GetValues<SearchLogic>().Should().HaveCount(2);
        ((int)SearchLogic.AND).Should().Be(0);
        ((int)SearchLogic.OR).Should().Be(1);
    }

    [AvaloniaFact]
    public void SelectionStateFilterTypeMembersAndDescriptions()
    {
        Enum.GetValues<SelectionStateFilterType>().Should().HaveCount(2);
        ((int)SelectionStateFilterType.NotMade).Should().Be(0);
        ((int)SelectionStateFilterType.Made).Should().Be(1);
        Description(SelectionStateFilterType.NotMade).Should().Be("Selection Not Made");
        Description(SelectionStateFilterType.Made).Should().Be("Selection Made");
    }

    [AvaloniaFact]
    public void ShareStatusFilterTypeMembersAndDescriptions()
    {
        Enum.GetValues<ShareStatusFilterType>().Should().HaveCount(5);
        ((int)ShareStatusFilterType.Any).Should().Be(0);
        ((int)ShareStatusFilterType.GuestAvailable).Should().Be(1);
        ((int)ShareStatusFilterType.GuestSelected).Should().Be(2);
        ((int)ShareStatusFilterType.Shared).Should().Be(3);
        ((int)ShareStatusFilterType.SharedAndSelected).Should().Be(4);
        Description(ShareStatusFilterType.Any).Should().Be("Any");
        Description(ShareStatusFilterType.GuestAvailable).Should().Be("Guest Available");
        Description(ShareStatusFilterType.GuestSelected).Should().Be("Guest Selected");
        Description(ShareStatusFilterType.Shared).Should().Be("Shared");
        Description(ShareStatusFilterType.SharedAndSelected).Should().Be("Shared & Selected");
    }

    [AvaloniaFact]
    public void NpcSortPropertyMembers()
    {
        Enum.GetValues<NpcSortProperty>().Should().HaveCount(4);
        ((int)NpcSortProperty.FormID).Should().Be(0);
        ((int)NpcSortProperty.Name).Should().Be(1);
        ((int)NpcSortProperty.EditorID).Should().Be(2);
        ((int)NpcSortProperty.FormKey).Should().Be(3);
    }

    [AvaloniaFact]
    public void TemplateFilterTypeMembersAndDescriptions()
    {
        Enum.GetValues<TemplateFilterType>().Should().HaveCount(6);
        ((int)TemplateFilterType.BaseHasTemplate).Should().Be(0);
        ((int)TemplateFilterType.BaseIsTemplate).Should().Be(1);
        ((int)TemplateFilterType.WinnerHasTemplate).Should().Be(2);
        ((int)TemplateFilterType.WinnerIsTemplate).Should().Be(3);
        ((int)TemplateFilterType.AppModsHaveTemplate).Should().Be(4);
        ((int)TemplateFilterType.AppModsUseAsTemplate).Should().Be(5);
        Description(TemplateFilterType.BaseHasTemplate).Should().Be("Base Record Has Template");
        Description(TemplateFilterType.BaseIsTemplate).Should().Be("Base Record Is Template");
        Description(TemplateFilterType.WinnerHasTemplate).Should().Be("Winning Override Has Template");
        Description(TemplateFilterType.WinnerIsTemplate).Should().Be("Winning Override Is Template");
        Description(TemplateFilterType.AppModsHaveTemplate).Should().Be("Appearance Mod(s) Have Template");
        Description(TemplateFilterType.AppModsUseAsTemplate).Should().Be("Appearance Mod(s) Use as Template");
    }

    [AvaloniaFact]
    public void TemplateFilterTypeRoundTripsThroughEnumParse()
    {
        foreach (TemplateFilterType v in Enum.GetValues<TemplateFilterType>())
        {
            Enum.Parse<TemplateFilterType>(v.ToString()).Should().Be(v);
        }
    }

    // NOTE: SKIPPED — CheckSelectionState / CheckShareStatus / CheckTemplate / the FromPlugin
    // & InAppearanceMod predicates and the sort comparator all read instance state populated
    // from a live LinkCache / NpcConsistencyProvider / NpcsMenuSelectionViewModel graph, so they
    // are out of scope for this pure-unit file (covered by a separate integration wave).
}
