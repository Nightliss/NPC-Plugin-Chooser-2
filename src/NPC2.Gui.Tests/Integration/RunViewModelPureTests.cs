using System.Collections;
using System.Reactive.Subjects;
using FluentAssertions;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;
using NPC2.Core.Services;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Integration;

/// <summary>
/// Exercises the deterministic, in-memory helper surface of <see cref="RunViewModel"/> WITHOUT
/// running its heavy constructor or standing up a DI graph. A <see cref="Reflect.Uninitialized{T}"/>
/// VM is hydrated with only the private fields each method reads:
/// <c>_settings</c>, <c>_environmentStateProvider</c>, <c>_aux</c> and the private
/// <c>_logMessageSubject</c>.
///
/// Covered seams:
/// * <see cref="RunViewModel.AllNpcsGroup"/> constant value.
/// * private <c>CreatePatchingBatches</c> — empty input, no-split single batch, MaxNpcs
///   chunking with numeric suffixes, ByGender splitting using in-memory NPCs, and the
///   "group size == MaxNpcs" boundary (no suffix).
/// * private <c>BuildNpcLogTargets</c> — null/empty <see cref="Settings.NpcsToLog"/>,
///   <see cref="FormKey.Null"/> entries skipped, and the null-LinkCache ToString fallback.
/// * public <c>AppendLog</c> verbose-mode gating across the 4 isError/forceLog/verbose combos.
///
/// Runs in the static-state collection because the VM is a
/// <see cref="ReactiveUI.ReactiveObject"/> (setting the <c>IsVerboseModeEnabled</c>
/// [Reactive] property and the <c>_logMessageSubject</c> pipeline touch ReactiveUI
/// scheduling); an immediate-scheduler <see cref="StaticStateGuard"/> keeps it deterministic.
///
/// NOTE: The SplitOutputByRace branch of CreatePatchingBatches resolves
/// <c>npc.Race</c> against <c>_environmentStateProvider.LinkCache</c>; building a real
/// link cache requires a live load order, so that single case is skipped here (a separate
/// game-install wave covers race-split). Gender splitting needs no link cache and is covered.
/// </summary>
[Collection(StaticStateGroup.Name)]
public class RunViewModelPureTests
{
    private static readonly bool[] Flags1 = new[] { false, true, false, true };
    private static readonly bool[] Flags2 = new[] { false, false, false, false, false };
    private static readonly bool[] Flags3 = new[] { false, false };
    private static readonly bool[] Flags4 = new[] { false, true, false, true, false };
    private static readonly string[] Strings5 = new[] { "Male", "Female" };
    private static readonly bool[] Flags6 = new[] { false, false, false };
    private static readonly string[] Strings7 = new[] { "Male_1", "Male_2" };


    // ------------------------------------------------------------------
    // Construction helper: an uninitialized RunViewModel with just the fields a
    // given helper reads. The constructor is never run, so no DI graph,
    // no subscriptions, no Mutagen environment are needed.
    // ------------------------------------------------------------------

    /// <summary>An EnvironmentStateProvider whose private _environment is left null -> LinkCache == null.</summary>
    private static EnvironmentStateProvider NullEnvProvider() =>
        Reflect.Uninitialized<EnvironmentStateProvider>();

    private static RunViewModel MakeVm(
        Settings settings,
        EnvironmentStateProvider? env = null,
        Auxilliary? aux = null,
        Subject<RunLogEntry>? logSubject = null)
    {
        RunViewModel vm = Reflect.Uninitialized<RunViewModel>();
        Reflect.SetField(vm, "_settings", settings);
        Reflect.SetField(vm, "_environmentStateProvider", env ?? NullEnvProvider());
        Reflect.SetField(vm, "_aux", aux!); // many helpers never touch _aux; null is fine for those
        Reflect.SetField(vm, "_logMessageSubject", logSubject ?? new Subject<RunLogEntry>());
        return vm;
    }

    private static PatchRunService MakeService(Settings settings, EnvironmentStateProvider? env = null)
    {
        PatchRunService service = Reflect.Uninitialized<PatchRunService>();
        Reflect.SetField(service, "_settings", settings);
        Reflect.SetField(service, "_environmentStateProvider", env ?? NullEnvProvider());
        return service;
    }

    /// <summary>
    /// Builds a list of (FormKey -> ScreeningResult) selections from freshly-created in-memory NPCs.
    /// Each NPC is its own WinningNpcOverride; gender is driven by the <paramref name="female"/> flags.
    /// </summary>
    private static List<KeyValuePair<FormKey, ScreeningResult>> Selections(SkyrimMod mod, params bool[] female)
    {
        var modSetting = new ModSetting { DisplayName = "AppMod" };
        var list = new List<KeyValuePair<FormKey, ScreeningResult>>();
        for (int i = 0; i < female.Length; i++)
        {
            Npc npc = MutagenFixtures.NewNpc(mod, editorId: $"Npc{i}", female: female[i]);
            var result = new ScreeningResult(true, npc, modSetting, npc.FormKey);
            list.Add(new KeyValuePair<FormKey, ScreeningResult>(npc.FormKey, result));
        }

        return list;
    }

    // --- reflection accessors for the private nested PatchingBatch record ---

    private static string BatchSuffix(object batch) => Reflect.GetField<string>(batch, "<Suffix>k__BackingField");

    private static IList BatchSelections(object batch) =>
        Reflect.GetField<IList>(batch, "<Selections>k__BackingField");

    private static List<object> InvokeCreateBatches(
        PatchRunService vm, List<KeyValuePair<FormKey, ScreeningResult>> selections)
    {
        IEnumerable result = Reflect.Invoke<IEnumerable>(vm, "CreatePatchingBatches", selections)!;
        return result.Cast<object>().ToList();
    }

    // ==================================================================
    // AllNpcsGroup constant
    // ==================================================================

    [Fact]
    public async Task AllNpcsGroupConstantHasExpectedLiteral()
    {
        await Task.Run(() =>
        {
            RunViewModel.AllNpcsGroup.Should().Be("<All NPCs>");
        });
    }

    // ==================================================================
    // CreatePatchingBatches
    // ==================================================================

    [Fact]
    public async Task CreatePatchingBatchesEmptyInputReturnsEmpty()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            PatchRunService vm = MakeService(new Settings { SplitOutputByGender = false, SplitOutputByRace = false });

            List<object> batches = InvokeCreateBatches(vm, new List<KeyValuePair<FormKey, ScreeningResult>>());

            batches.Should().BeEmpty();
        });
    }

    [Fact]
    public async Task CreatePatchingBatchesNoSplitCriteriaReturnsSingleUnsuffixedBatchWithAllNpcs()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SkyrimMod mod = MutagenFixtures.NewMod("App.esp");
            // No gender/race split, no max -> everything lands in one batch with an empty suffix.
            PatchRunService vm = MakeService(new Settings
            {
                SplitOutputByGender = false,
                SplitOutputByRace = false,
                SplitOutputMaxNpcs = null
            });

            List<KeyValuePair<FormKey, ScreeningResult>> selections = Selections(mod, female: Flags1);
            List<object> batches = InvokeCreateBatches(vm, selections);

            batches.Should().HaveCount(1);
            BatchSuffix(batches[0]).Should().BeEmpty();
            BatchSelections(batches[0]).Count.Should().Be(4);
        });
    }

    [Fact]
    public async Task CreatePatchingBatchesMaxNpcsChunkingAddsNumericSuffixWhenSplit()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SkyrimMod mod = MutagenFixtures.NewMod("App.esp");
            // 5 NPCs, max 2 per plugin, no gender/race -> chunks of [2,2,1] each suffixed 1/2/3.
            PatchRunService vm = MakeService(new Settings
            {
                SplitOutputByGender = false,
                SplitOutputByRace = false,
                SplitOutputMaxNpcs = 2
            });

            List<KeyValuePair<FormKey, ScreeningResult>> selections = Selections(mod, female: Flags2);
            List<object> batches = InvokeCreateBatches(vm, selections);

            batches.Should().HaveCount(3);
            BatchSuffix(batches[0]).Should().Be("1");
            BatchSuffix(batches[1]).Should().Be("2");
            BatchSuffix(batches[2]).Should().Be("3");
            BatchSelections(batches[0]).Count.Should().Be(2);
            BatchSelections(batches[1]).Count.Should().Be(2);
            BatchSelections(batches[2]).Count.Should().Be(1);
            // No NPC is dropped or duplicated across the chunks.
            batches.Sum(b => BatchSelections(b).Count).Should().Be(5);
        });
    }

    [Fact]
    public async Task CreatePatchingBatchesGroupSizeEqualsMaxNpcsNoNumericSuffix()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SkyrimMod mod = MutagenFixtures.NewMod("App.esp");
            // Exactly 2 NPCs with max 2: totalInGroup (2) is NOT > max (2) -> single batch, no suffix.
            PatchRunService vm = MakeService(new Settings
            {
                SplitOutputByGender = false,
                SplitOutputByRace = false,
                SplitOutputMaxNpcs = 2
            });

            List<KeyValuePair<FormKey, ScreeningResult>> selections = Selections(mod, female: Flags3);
            List<object> batches = InvokeCreateBatches(vm, selections);

            batches.Should().HaveCount(1);
            BatchSuffix(batches[0]).Should().BeEmpty("group size == max means the group was not split");
            BatchSelections(batches[0]).Count.Should().Be(2);
        });
    }

    [Fact]
    public async Task CreatePatchingBatchesByGenderProducesTwoBatchesSuffixedByGender()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SkyrimMod mod = MutagenFixtures.NewMod("App.esp");
            // 3 male + 2 female, gender split only -> two batches keyed "Male" / "Female".
            PatchRunService vm = MakeService(new Settings
            {
                SplitOutputByGender = true,
                SplitOutputByRace = false,
                SplitOutputMaxNpcs = null
            });

            List<KeyValuePair<FormKey, ScreeningResult>> selections = Selections(mod, female: Flags4);
            List<object> batches = InvokeCreateBatches(vm, selections);

            batches.Should().HaveCount(2);
            var suffixes = batches.Select(BatchSuffix).ToList();
            suffixes.Should().BeEquivalentTo(Strings5);

            object male = batches.Single(b => BatchSuffix(b) == "Male");
            object femaleBatch = batches.Single(b => BatchSuffix(b) == "Female");
            BatchSelections(male).Count.Should().Be(3);
            BatchSelections(femaleBatch).Count.Should().Be(2);
        });
    }

    [Fact]
    public async Task CreatePatchingBatchesByGenderWithMaxNpcsAppendsGenderThenNumericSuffix()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            SkyrimMod mod = MutagenFixtures.NewMod("App.esp");
            // 3 males, max 2 -> the male group splits into Male_1 (2 NPCs) and Male_2 (1 NPC).
            PatchRunService vm = MakeService(new Settings
            {
                SplitOutputByGender = true,
                SplitOutputByRace = false,
                SplitOutputMaxNpcs = 2
            });

            List<KeyValuePair<FormKey, ScreeningResult>> selections = Selections(mod, female: Flags6);
            List<object> batches = InvokeCreateBatches(vm, selections);

            batches.Should().HaveCount(2);
            batches.Select(BatchSuffix).Should().BeEquivalentTo(Strings7);
            BatchSelections(batches.Single(b => BatchSuffix(b) == "Male_1")).Count.Should().Be(2);
            BatchSelections(batches.Single(b => BatchSuffix(b) == "Male_2")).Count.Should().Be(1);
        });
    }

    // NOTE: SplitOutputByRace requires resolving npc.Race against a real link cache
    // (_environmentStateProvider.LinkCache); that needs a live load order, so the
    // race-split case is intentionally not covered here.

    // ==================================================================
    // BuildNpcLogTargets
    // ==================================================================

    [Fact]
    public async Task BuildNpcLogTargetsNullNpcsToLogReturnsEmpty()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            PatchRunService vm = MakeService(new Settings { NpcsToLog = null! });

            IList targets = Reflect.Invoke<IList>(vm, "BuildNpcLogTargets")!;
            targets.Count.Should().Be(0);
        });
    }

    [Fact]
    public async Task BuildNpcLogTargetsEmptyNpcsToLogReturnsEmpty()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            PatchRunService vm = MakeService(new Settings { NpcsToLog = new List<FormKey>() });

            IList targets = Reflect.Invoke<IList>(vm, "BuildNpcLogTargets")!;
            targets.Count.Should().Be(0);
        });
    }

    [Fact]
    public async Task BuildNpcLogTargetsNullFormKeysAreSkipped()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            FormKey fk = MutagenFixtures.Fk("000800:Real.esp");
            var settings = new Settings
            {
                NpcsToLog = new List<FormKey> { FormKey.Null, fk, FormKey.Null }
            };
            // Null LinkCache -> display falls back to FormKey.ToString().
            PatchRunService vm = MakeService(settings, env: NullEnvProvider());

            IList targets = Reflect.Invoke<IList>(vm, "BuildNpcLogTargets")!;

            // Only the single non-null FormKey survives.
            targets.Count.Should().Be(1);
            var tuple = ((FormKey FormKey, string DisplayString))targets[0]!;
            tuple.FormKey.Should().Be(fk);
            tuple.DisplayString.Should().Be(fk.ToString());
        });
    }

    [Fact]
    public async Task BuildNpcLogTargetsNullLinkCacheUsesFormKeyToStringForDisplay()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            FormKey fk1 = MutagenFixtures.Fk("000ABC:A.esp");
            FormKey fk2 = MutagenFixtures.Fk("000DEF:B.esp");
            PatchRunService vm = MakeService(
                new Settings { NpcsToLog = new List<FormKey> { fk1, fk2 } },
                env: NullEnvProvider());

            IList targets = Reflect.Invoke<IList>(vm, "BuildNpcLogTargets")!;

            targets.Count.Should().Be(2);
            var t0 = ((FormKey FormKey, string DisplayString))targets[0]!;
            var t1 = ((FormKey FormKey, string DisplayString))targets[1]!;
            t0.FormKey.Should().Be(fk1);
            t0.DisplayString.Should().Be(fk1.ToString());
            t1.FormKey.Should().Be(fk2);
            t1.DisplayString.Should().Be(fk2.ToString());
        });
    }

    // ==================================================================
    // AppendLog verbose gating
    // ==================================================================

    private static List<RunLogEntry> CaptureAppendLog(RunViewModel vm, Subject<RunLogEntry> subject, Action emit)
    {
        var captured = new List<RunLogEntry>();
        using IDisposable sub = subject.Subscribe(captured.Add);
        emit();
        return captured;
    }

    [Fact]
    public async Task AppendLogVerboseOffPlainMessageSuppressed()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            var subject = new Subject<RunLogEntry>();
            RunViewModel vm = MakeVm(new Settings(), logSubject: subject);
            vm.IsVerboseModeEnabled = false;

            List<RunLogEntry> captured = CaptureAppendLog(vm, subject, () => vm.AppendLog("routine"));

            captured.Should().BeEmpty("plain messages are gated out when verbose mode is off");
        });
    }

    [Fact]
    public async Task AppendLogVerboseOffErrorMessageEmitted()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            var subject = new Subject<RunLogEntry>();
            RunViewModel vm = MakeVm(new Settings(), logSubject: subject);
            vm.IsVerboseModeEnabled = false;

            List<RunLogEntry> captured = CaptureAppendLog(vm, subject, () => vm.AppendLog("boom", isError: true));

            RunLogEntry entry = captured.Should().ContainSingle().Subject;
            entry.Text.Should().Be("boom");
            entry.Severity.Should().Be(RunLogSeverity.Error, "isError seeds the entry's severity");
        });
    }

    [Fact]
    public async Task AppendLogVerboseOffForceLogMessageEmitted()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            var subject = new Subject<RunLogEntry>();
            RunViewModel vm = MakeVm(new Settings(), logSubject: subject);
            vm.IsVerboseModeEnabled = false;

            List<RunLogEntry> captured = CaptureAppendLog(vm, subject, () => vm.AppendLog("important", forceLog: true));

            RunLogEntry entry = captured.Should().ContainSingle().Subject;
            entry.Text.Should().Be("important");
            entry.Severity.Should().Be(RunLogSeverity.Info, "forceLog is not a severity");
        });
    }

    [Fact]
    public async Task AppendLogVerboseOnPlainMessageEmitted()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            var subject = new Subject<RunLogEntry>();
            RunViewModel vm = MakeVm(new Settings(), logSubject: subject);
            vm.IsVerboseModeEnabled = true;

            List<RunLogEntry> captured = CaptureAppendLog(vm, subject, () => vm.AppendLog("verbose routine"));

            captured.Should().ContainSingle().Which.Text.Should().Be("verbose routine");
        });
    }

    [Fact]
    public async Task AppendLogVerboseOnAllFlagCombinationsEmit()
    {
        await Task.Run(() =>
        {
            using var _ = new StaticStateGuard();
            var subject = new Subject<RunLogEntry>();
            RunViewModel vm = MakeVm(new Settings(), logSubject: subject);
            vm.IsVerboseModeEnabled = true;

            List<RunLogEntry> captured = CaptureAppendLog(vm, subject, () =>
            {
                vm.AppendLog("plain");
                vm.AppendLog("err", isError: true);
                vm.AppendLog("forced", forceLog: true);
                vm.AppendLog("both", isError: true, forceLog: true);
            });

            captured.Select(e => e.Text).Should().Equal("plain", "err", "forced", "both");
        });
    }
}
