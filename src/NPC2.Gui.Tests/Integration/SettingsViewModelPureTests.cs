using System.Collections.ObjectModel;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Integration;

/// <summary>
/// Deterministic, env-free helpers on <see cref="SettingsViewModel"/> (and its small companion
/// row VMs). The full VM constructor needs the whole DI graph + a resolved Skyrim
/// environment, so these tests never run it: a heavy-ctor instance is allocated via
/// <see cref="Reflect.Uninitialized{T}"/> and only the handful of private fields each
/// helper reads are populated before invoking it.
///
/// ReactiveUI 20.x keeps a <see cref="SettingsViewModel"/>'s change-notification state in a
/// static ConditionalWeakTable keyed off object identity (not in ctor-initialised
/// instance fields), so the <c>[Reactive]</c> property setters that helpers like
/// <c>UpdateHasMissingMasterMods</c> write are safe on an uninitialised instance. Tests
/// that touch that reactive path still run under a
/// <see cref="StaticStateGuard"/> (immediate schedulers + global-state restore), matching
/// the integration-collection contract. The pure static / model-only helpers are plain
/// facts — they touch no UI, reactive, or process-global state.
///
/// SKIPPED (require a live env / unreachable without the DI graph): every command body and
/// async flow (they dereference the lazy VMs, file dialogs, or the environment provider);
/// the model-mirroring constructor itself.
/// </summary>
[Collection(StaticStateGroup.Name)]
public class SettingsViewModelPureTests
{
    private static readonly string[] Strings1 = new[] { @"C:\Mods\One", @"C:\Mods\Two" };
    private static readonly string[] Strings2 = new[] { @"C:\Mods\KeepThis", @"C:\Mods\DropThat" };
    private static readonly string[] Strings3 = new[] { @"C:\Mods\One" };
    private static readonly string[] Strings4 = new[] { "Foo.esp" };
    private static readonly string[] Strings5 = new[] { "Foo.esp", "Bar.esp" };


    private static SettingsViewModel Bare() => Reflect.Uninitialized<SettingsViewModel>();

    // =====================================================================
    // IsValidJson (private instance; reads no fields)
    // =====================================================================

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void IsValidJsonNullOrWhitespaceIsFalse(string? input)
    {
        SettingsViewModel vm = Bare();
        Reflect.Invoke<bool>(vm, "IsValidJson", input).Should().BeFalse();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"a\":1,\"b\":[1,2,3],\"c\":{\"d\":null}}")]
    [InlineData("{ \"name\": \"hero\" }")]
    public void IsValidJsonValidObjectIsTrue(string input)
    {
        SettingsViewModel vm = Bare();
        Reflect.Invoke<bool>(vm, "IsValidJson", input).Should().BeTrue();
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[1,2,3]")]
    [InlineData("[{\"x\":1},{\"x\":2}]")]
    public void IsValidJsonValidArrayIsTrue(string input)
    {
        SettingsViewModel vm = Bare();
        Reflect.Invoke<bool>(vm, "IsValidJson", input).Should().BeTrue();
    }

    [Theory]
    [InlineData("{ not json")]          // unterminated object
    [InlineData("{\"a\":}")]            // missing value
    [InlineData("just some words")]     // garbage / bareword
    public void IsValidJsonMalformedOrGarbageIsFalse(string input)
    {
        SettingsViewModel vm = Bare();
        // The production catch swallows JsonReaderException; these inputs surface as
        // reader errors, so a clean false (not a thrown exception) is the contract.
        Reflect.Invoke<bool>(vm, "IsValidJson", input).Should().BeFalse();
    }

    [Fact]
    public void IsValidJsonUnterminatedArrayCurrentlyThrowsKnownRobustnessGap()
    {
        // KNOWN GAP found by this suite: SettingsViewModel.IsValidJson only catches
        // JsonReaderException, but an untyped JsonConvert.DeserializeObject("[1,2,")
        // surfaces a JsonWriterException, which escapes the guard. A validation helper
        // arguably should return false for ALL malformed JSON (catch JsonException).
        // Documented here rather than hidden; flip to .Should().BeFalse() if the catch is widened.
        SettingsViewModel vm = Bare();
        Func<bool> act = () => Reflect.Invoke<bool>(vm, "IsValidJson", "[1,2,");
        act.Should().Throw<Exception>("only JsonReaderException is currently guarded");
    }

    // =====================================================================
    // FormatElapsed (private static)
    // =====================================================================

    private static string FormatElapsed(TimeSpan ts) =>
        Reflect.InvokeStatic<SettingsViewModel, string>("FormatElapsed", ts)!;

    [Fact]
    public void FormatElapsedZeroIsBareSeconds()
    {
        FormatElapsed(TimeSpan.Zero).Should().Be("0s");
    }

    [Fact]
    public void FormatElapsedUnderOneMinuteIsBareSeconds()
    {
        FormatElapsed(TimeSpan.FromSeconds(5)).Should().Be("5s");
        FormatElapsed(TimeSpan.FromSeconds(59)).Should().Be("59s");
    }

    [Fact]
    public void FormatElapsedOneMinuteAndFiveSecondsPadsSeconds()
    {
        FormatElapsed(TimeSpan.FromSeconds(65)).Should().Be("1m 05s");
    }

    [Fact]
    public void FormatElapsedAtOneMinuteBoundarySwitchesToMinutesForm()
    {
        FormatElapsed(TimeSpan.FromSeconds(60)).Should().Be("1m 00s");
    }

    [Fact]
    public void FormatElapsedOneHourOneMinuteOneSecondPadsBoth()
    {
        FormatElapsed(TimeSpan.FromSeconds(3661)).Should().Be("1h 01m 01s");
    }

    [Fact]
    public void FormatElapsedAtOneHourBoundarySwitchesToHoursForm()
    {
        FormatElapsed(TimeSpan.FromHours(1)).Should().Be("1h 00m 00s");
    }

    [Fact]
    public void FormatElapsedLargeHourCountDoesNotPadHours()
    {
        // 25h 02m 03s — hour component uses (int)TotalHours, no D2 padding.
        FormatElapsed(new TimeSpan(25, 2, 3)).Should().Be("25h 02m 03s");
    }

    // =====================================================================
    // ResolveOutputModFolderForEnv (private instance; reads _model)
    // =====================================================================

    private static SettingsViewModel WithModel(Settings model)
    {
        SettingsViewModel vm = Bare();
        Reflect.SetField(vm, "_model", model);
        return vm;
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveOutputModFolderForEnvBlankOutputDirReturnsNull(string outDir)
    {
        SettingsViewModel vm = WithModel(new Settings { OutputDirectory = outDir, ModsFolder = "/mods" });
        Reflect.Invoke<string>(vm, "ResolveOutputModFolderForEnv").Should().BeNull();
    }

    [Fact]
    public void ResolveOutputModFolderForEnvRootedPathReturnedVerbatim()
    {
        string rooted = "/skyrim/output";
        SettingsViewModel vm = WithModel(new Settings { OutputDirectory = rooted, ModsFolder = "/mods" });
        Reflect.Invoke<string>(vm, "ResolveOutputModFolderForEnv").Should().Be(rooted);
    }

    [Fact]
    public void ResolveOutputModFolderForEnvRelativePathCombinedWithModsFolder()
    {
        SettingsViewModel vm = WithModel(new Settings { OutputDirectory = "NPC Output", ModsFolder = "/mods" });
        string expected = System.IO.Path.Combine("/mods", "NPC Output");
        Reflect.Invoke<string>(vm, "ResolveOutputModFolderForEnv").Should().Be(expected);
    }

    [Fact]
    public void ResolveOutputModFolderForEnvRelativePathEmptyModsFolderCombinesWithEmpty()
    {
        SettingsViewModel vm = WithModel(new Settings { OutputDirectory = "Out", ModsFolder = string.Empty });
        string expected = System.IO.Path.Combine(string.Empty, "Out");
        Reflect.Invoke<string>(vm, "ResolveOutputModFolderForEnv").Should().Be(expected);
    }

    // =====================================================================
    // ApplyNonAppearanceFilter (private instance)
    //   reads: CachedNonAppearanceMods (collection), NonAppearanceModFilterText (reactive)
    //   writes: FilteredNonAppearanceMods (collection)
    // Runs under StaticStateGuard because reading/writing the reactive filter-text
    // property exercises the ReactiveUI change machinery.
    // =====================================================================

    private static CachedNonAppearanceModEntry Entry(string path) =>
        new(path, "no FaceGen found", null);

    private static void SeedNonAppearance(SettingsViewModel vm, IEnumerable<CachedNonAppearanceModEntry> source, string filter)
    {
        // Read-only auto-property collections: plain compiler backing fields (not Fody-woven).
        Reflect.SetField(vm, "<CachedNonAppearanceMods>k__BackingField",
            new ObservableCollection<CachedNonAppearanceModEntry>(source));
        Reflect.SetField(vm, "<FilteredNonAppearanceMods>k__BackingField",
            new ObservableCollection<CachedNonAppearanceModEntry>());
        // [Reactive] property: set via its setter so the getter the helper reads stays
        // consistent regardless of how Fody named the backing field.
        vm.NonAppearanceModFilterText = filter;
    }

    [Fact]
    public async Task ApplyNonAppearanceFilterNullCacheEarlyReturnsWithoutThrowing()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            // CachedNonAppearanceMods backing field left null -> guarded early return.
            // FilteredNonAppearanceMods must therefore not even be touched.
            Action act = () => Reflect.InvokeVoid(vm, "ApplyNonAppearanceFilter");
            act.Should().NotThrow();
        });
    }

    [Fact]
    public async Task ApplyNonAppearanceFilterBlankFilterShowsEveryEntry()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            CachedNonAppearanceModEntry a = Entry(@"C:\Mods\Alpha");
            CachedNonAppearanceModEntry b = Entry(@"C:\Mods\Beta");
            SeedNonAppearance(vm, new[] { a, b }, "   ");

            Reflect.InvokeVoid(vm, "ApplyNonAppearanceFilter");

            vm.FilteredNonAppearanceMods.Should().Equal(a, b);
        });
    }

    [Fact]
    public async Task ApplyNonAppearanceFilterFilenameSubstringMatchIsCaseInsensitive()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            CachedNonAppearanceModEntry apachii = Entry(@"C:\Mods\Apachii Hair");
            CachedNonAppearanceModEntry ks = Entry(@"C:\Mods\KS Hairdos");
            SeedNonAppearance(vm, new[] { apachii, ks }, "apachii");

            Reflect.InvokeVoid(vm, "ApplyNonAppearanceFilter");

            // Filter matches the file-name component only, case-insensitively.
            vm.FilteredNonAppearanceMods.Should().ContainSingle().Which.Should().BeSameAs(apachii);
        });
    }

    [Fact]
    public async Task ApplyNonAppearanceFilterNoMatchLeavesFilteredEmptyAndClearsStale()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            SeedNonAppearance(vm, new[] { Entry(@"C:\Mods\Alpha") }, "zzz-no-such-mod");
            // Pre-stuff a stale row to prove the helper clears before re-filtering.
            vm.FilteredNonAppearanceMods.Add(Entry(@"C:\Mods\Stale"));

            Reflect.InvokeVoid(vm, "ApplyNonAppearanceFilter");

            vm.FilteredNonAppearanceMods.Should().BeEmpty();
        });
    }

    // =====================================================================
    // ApplyIgnoredModFilter (private instance)
    //   reads: IgnoredModFilterText (reactive), IgnoredMods (collection)
    //   writes: FilteredIgnoredMods (collection)
    // =====================================================================

    private static void SeedIgnored(SettingsViewModel vm, IEnumerable<string> ignored, string filter)
    {
        Reflect.SetField(vm, "<IgnoredMods>k__BackingField", new ObservableCollection<string>(ignored));
        Reflect.SetField(vm, "<FilteredIgnoredMods>k__BackingField", new ObservableCollection<string>());
        vm.IgnoredModFilterText = filter;
    }

    [Fact]
    public async Task ApplyIgnoredModFilterBlankFilterShowsEveryPath()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            SeedIgnored(vm, Strings1, string.Empty);

            Reflect.InvokeVoid(vm, "ApplyIgnoredModFilter");

            vm.FilteredIgnoredMods.Should().Equal(@"C:\Mods\One", @"C:\Mods\Two");
        });
    }

    [Fact]
    public async Task ApplyIgnoredModFilterFilenameMatchIsCaseInsensitive()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            SeedIgnored(vm, Strings2, "keep");

            Reflect.InvokeVoid(vm, "ApplyIgnoredModFilter");

            vm.FilteredIgnoredMods.Should().ContainSingle().Which.Should().Be(@"C:\Mods\KeepThis");
        });
    }

    [Fact]
    public async Task ApplyIgnoredModFilterNoMatchEmptiesFiltered()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            SeedIgnored(vm, Strings3, "nomatch");
            vm.FilteredIgnoredMods.Add("stale");

            Reflect.InvokeVoid(vm, "ApplyIgnoredModFilter");

            vm.FilteredIgnoredMods.Should().BeEmpty();
        });
    }

    // =====================================================================
    // UpdateHasMissingMasterMods (private instance)
    //   reads: CachedNonAppearanceMods (collection)
    //   writes: HasMissingMasterMods (reactive private set)
    // =====================================================================

    private static CachedNonAppearanceModEntry MissingMasterEntry(string path) =>
        new(path, "missing masters", Strings4);

    [Fact]
    public async Task UpdateHasMissingMasterModsNullCacheIsFalse()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            // CachedNonAppearanceMods left null -> "?? false" path.
            Reflect.InvokeVoid(vm, "UpdateHasMissingMasterMods");
            vm.HasMissingMasterMods.Should().BeFalse();
        });
    }

    [Fact]
    public async Task UpdateHasMissingMasterModsNoneMissingIsFalse()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            Reflect.SetField(vm, "<CachedNonAppearanceMods>k__BackingField",
                new ObservableCollection<CachedNonAppearanceModEntry>
                {
                    Entry(@"C:\Mods\A"),
                    Entry(@"C:\Mods\B"),
                });

            Reflect.InvokeVoid(vm, "UpdateHasMissingMasterMods");

            vm.HasMissingMasterMods.Should().BeFalse();
        });
    }

    [Fact]
    public async Task UpdateHasMissingMasterModsSomeMissingIsTrue()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            Reflect.SetField(vm, "<CachedNonAppearanceMods>k__BackingField",
                new ObservableCollection<CachedNonAppearanceModEntry>
                {
                    Entry(@"C:\Mods\A"),
                    MissingMasterEntry(@"C:\Mods\Broken"),
                });

            Reflect.InvokeVoid(vm, "UpdateHasMissingMasterMods");

            vm.HasMissingMasterMods.Should().BeTrue();
        });
    }

    // =====================================================================
    // GetStatusReport (public instance; reads only [Reactive] auto-props)
    // =====================================================================

    [Fact]
    public async Task GetStatusReportDefaultUninitialisedRendersEveryLabelledLine()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();

            // All reactive backing fields default (null strings / default enums / false bools);
            // the report must still emit one labelled line per setting without throwing.
            string report = vm.GetStatusReport();

            report.Should().Contain("Mods Folder:");
            report.Should().Contain("Mugshots Folder:");
            report.Should().Contain("Patching Mode:");
            report.Should().Contain("Output Directory:");
            report.Should().Contain("Output Name:");
            report.Should().Contain("Default Override Handling:");
            report.Should().Contain("Output Backend:");
            report.Should().Contain("AutoEslIfy:");
        });
    }

    [Fact]
    public async Task GetStatusReportReflectsSetReactiveValues()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SettingsViewModel vm = Bare();
            // Set through the [Reactive] setters (ReactiveUI's static-table change machinery
            // makes this safe on an uninitialised instance).
            vm.ModsFolder = "/mods";
            vm.MugshotsFolder = @"C:\Mugshots";
            vm.OutputDirectory = @"C:\Out";
            vm.TargetPluginName = "MyOutput.esp";
            vm.SelectedOutputBackend = OutputBackend.SkyPatcher;
            vm.AutoEslIfy = false;

            string report = vm.GetStatusReport();

            report.Should().Contain("Mods Folder: /mods");
            report.Should().Contain(@"Mugshots Folder: C:\Mugshots");
            report.Should().Contain(@"Output Directory: C:\Out");
            report.Should().Contain("Output Name: MyOutput.esp");
            report.Should().Contain("Output Backend: SkyPatcher");
            report.Should().Contain("AutoEslIfy: False");
        });
    }

    // =====================================================================
    // Companion row VMs (pure ctors / static display mapping)
    // =====================================================================

    [Fact]
    public void CachedNonAppearanceModEntryNoMissingMastersTooltipIsReason()
    {
        var e = new CachedNonAppearanceModEntry(@"C:\Mods\X", "no FaceGen", null);
        e.Path.Should().Be(@"C:\Mods\X");
        e.Reason.Should().Be("no FaceGen");
        e.IsMissingMasters.Should().BeFalse();
        e.MissingMasterNames.Should().BeEmpty();
        e.TooltipText.Should().Be("no FaceGen");
    }

    [Fact]
    public void CachedNonAppearanceModEntryEmptyMissingListTreatedAsNotMissing()
    {
        var e = new CachedNonAppearanceModEntry(@"C:\Mods\X", "reason", Array.Empty<string>());
        e.IsMissingMasters.Should().BeFalse();
        e.TooltipText.Should().Be("reason");
    }

    [Fact]
    public void CachedNonAppearanceModEntryWithMissingMastersBuildsBulletedTooltip()
    {
        var e = new CachedNonAppearanceModEntry(@"C:\Mods\X", "reason", Strings5);
        e.IsMissingMasters.Should().BeTrue();
        e.MissingMasterNames.Should().Equal("Foo.esp", "Bar.esp");
        // Missing-master tooltip ignores the plain reason and lists each master.
        e.TooltipText.Should().NotBe("reason");
        e.TooltipText.Should().Contain("Missing masters at scan time:");
        e.TooltipText.Should().Contain("Foo.esp");
        e.TooltipText.Should().Contain("Bar.esp");
    }

    [Theory]
    [InlineData(MugshotSourceType.DownloadedMugshots, "Downloaded Mugshots")]
    [InlineData(MugshotSourceType.FaceFinder, "FaceFinder")]
    [InlineData(MugshotSourceType.AutoGeneration, "Auto-Generation")]
    [InlineData(MugshotSourceType.LiveTile, "Live Tile")]
    [InlineData(MugshotSourceType.None, "None")]
    public void MugshotSourcePriorityItemViewModelDisplayNameMapping(MugshotSourceType source, string expected)
    {
        MugshotSourcePriorityItemViewModel.GetDisplayName(source).Should().Be(expected);
    }

    [Fact]
    public void MugshotSourcePriorityItemViewModelCtorSeedsSourceDisplayAndDefaults()
    {
        var item = new MugshotSourcePriorityItemViewModel(MugshotSourceType.FaceFinder);
        item.Source.Should().Be(MugshotSourceType.FaceFinder);
        item.DisplayName.Should().Be("FaceFinder");
        item.IsEnabled.Should().BeTrue("the default-enabled flag is set in the field initializer");
        item.DisabledReason.Should().BeEmpty();
    }

    [Fact]
    public void LoggedNpcViewModelCtorPopulatesFieldsAndStringifiesFormKey()
    {
        var fk = FormKey.Factory("001234:Skyrim.esm");
        var npc = new LoggedNpcViewModel(fk, "Hero (Skyrim.esm)", "Hero", "HeroEdid");

        npc.NpcFormKey.Should().Be(fk);
        npc.NpcFormKeyString.Should().Be(fk.ToString());
        npc.DisplayName.Should().Be("Hero (Skyrim.esm)");
        npc.NpcName.Should().Be("Hero");
        npc.NpcEditorId.Should().Be("HeroEdid");
    }

    [Fact]
    public void LoggedNpcViewModelBlankDisplayNameFallsBackToFormKeyString()
    {
        var fk = FormKey.Factory("0ABCDE:Test.esp");
        var npc = new LoggedNpcViewModel(fk, "   ", null!, null!);

        // Blank display name -> FormKey string; null name/editorId -> empty (never null).
        npc.DisplayName.Should().Be(fk.ToString());
        npc.NpcName.Should().BeEmpty();
        npc.NpcEditorId.Should().BeEmpty();
    }
}
