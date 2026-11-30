using System.Reactive.Linq;
using FluentAssertions;
using NPC2.Core.Services.Ui;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels.SetupWizard;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class SetupWizardViewModelTests
{
    private static SetupWizardViewModel Make(StubFilePicker picker, SetupWizardDraft? draft = null) =>
        new(draft ?? new SetupWizardDraft(), null, 0, () => Task.FromResult(0), picker);

    [Fact]
    public async Task BrowseFolderPickedSetsNamedProperty()
    {
        var picker = new StubFilePicker { Result = "/mods" };
        using SetupWizardViewModel vm = Make(picker);

        await vm.BrowseFolderCommand.Execute(nameof(SetupWizardViewModel.ModsFolder));

        vm.ModsFolder.Should().Be("/mods");
        picker.LastTitle.Should().Be("Select Folder");
    }

    [Fact]
    public async Task BrowseFolderCancelledKeepsValue()
    {
        using SetupWizardViewModel vm = Make(new StubFilePicker(), new SetupWizardDraft { ModsFolder = "/keep" });

        await vm.BrowseFolderCommand.Execute(nameof(SetupWizardViewModel.ModsFolder));

        vm.ModsFolder.Should().Be("/keep");
    }

    [Fact]
    public async Task BrowseFolderMissingDirectoryPassesNoInitialDirectory()
    {
        var picker = new StubFilePicker();
        using var dir = new TempDir();
        using SetupWizardViewModel vm = Make(picker, new SetupWizardDraft { ModsFolder = dir.Combine("missing") });

        await vm.BrowseFolderCommand.Execute(nameof(SetupWizardViewModel.ModsFolder));

        picker.LastInitialDirectory.Should().BeNull();
    }

    [Fact]
    public async Task BrowseFolderExistingDirectoryIsInitialDirectory()
    {
        var picker = new StubFilePicker();
        using var dir = new TempDir();
        using SetupWizardViewModel vm = Make(picker, new SetupWizardDraft { ModsFolder = dir.Path });

        await vm.BrowseFolderCommand.Execute(nameof(SetupWizardViewModel.ModsFolder));

        picker.LastInitialDirectory.Should().Be(dir.Path);
    }

    [Fact]
    public async Task BrowseFolderUnknownPropertyIsNoOp()
    {
        var picker = new StubFilePicker { Result = "/x" };
        using SetupWizardViewModel vm = Make(picker);

        await vm.BrowseFolderCommand.Execute("NoSuchProperty");

        picker.LastTitle.Should().BeNull();
    }

    [Fact]
    public async Task BrowseModlistCancelledKeepsValue()
    {
        using SetupWizardViewModel vm = Make(new StubFilePicker(), new SetupWizardDraft { MO2ModlistPath = "/old/modlist.txt" });

        await vm.BrowseModlistCommand.Execute();

        vm.MO2ModlistPath.Should().Be("/old/modlist.txt");
    }

    [Fact]
    public async Task BrowseModlistPickedSetsPathWithModlistFilter()
    {
        var picker = new StubFilePicker { Result = "/p/modlist.txt" };
        using SetupWizardViewModel vm = Make(picker);

        await vm.BrowseModlistCommand.Execute();

        vm.MO2ModlistPath.Should().Be("/p/modlist.txt");
        picker.LastTitle.Should().Be("Select MO2 modlist.txt");
        picker.LastFilters.Should().HaveCount(2);
        picker.LastFilters![0].Patterns.Should().Equal("modlist.txt");
        picker.LastFilters[1].Should().Be(FileTypeFilter.AllFiles);
        picker.LastInitialDirectory.Should().BeNull();
    }

    [Fact]
    public async Task BrowseModlistExistingFileStartsInItsParent()
    {
        var picker = new StubFilePicker();
        using var dir = new TempDir();
        string file = dir.Combine("modlist.txt");
        await File.WriteAllTextAsync(file, string.Empty);
        using SetupWizardViewModel vm = Make(picker, new SetupWizardDraft { MO2ModlistPath = file });

        await vm.BrowseModlistCommand.Execute();

        picker.LastInitialDirectory.Should().Be(dir.Path);
    }

    [Fact]
    public async Task CancelCommandRequestsCloseUnconfirmed()
    {
        using SetupWizardViewModel vm = Make(new StubFilePicker());
        int closes = 0;
        vm.RequestClose += () => closes++;

        await vm.CancelCommand.Execute();

        vm.Confirmed.Should().BeFalse();
        closes.Should().Be(1);
    }
}
