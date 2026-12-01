using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using FluentAssertions;
using NPC2.Gui.Tests.TestSupport;
using NPC2.Gui.ViewModels.SetupWizard;
using NPC2.Gui.Views;
using Xunit;
using static NPC2.Gui.Tests.TestSupport.ViewHelpers;

namespace NPC2.Gui.Tests.Views;

[Collection(StaticStateGroup.Name)]
public sealed class SetupWizardWindowTests : IDisposable
{
    private readonly StaticStateGuard _guard = new();

    public void Dispose() => _guard.Dispose();

    private static SetupWizardViewModel Make(StubFilePicker picker) =>
        new(new SetupWizardDraft(), null, 0, () => Task.FromResult(0), picker);

    [AvaloniaFact]
    public void ShowsFirstStep()
    {
        using SetupWizardViewModel vm = Make(new StubFilePicker());
        SetupWizardWindow window = Show(new SetupWizardWindow { ViewModel = vm });

        vm.CurrentStep.Should().BeOfType<InstallLocationStep>();
        Find<TextBlock>(window).Should().Contain(t => t.Text == "Install Location");

        ButtonNamed(window, "Next >").Should().NotBeNull();
        Find<TextBlock>(window).Should().Contain(t => t.Text == vm.StepCounterText && t.Text!.StartsWith("Step 1 of"));
        window.Close();
    }

    [AvaloniaFact]
    public void PluginsStepBrowseFillsPathAndMissingFileBlocksNext()
    {
        using var dir = new TempDir();
        string missing = dir.Combine("plugins.txt");
        using SetupWizardViewModel vm = Make(new StubFilePicker { Result = missing });
        SetupWizardWindow window = null!;
        BindingAssert.AssertNoBindingErrors(() => window = Show(new SetupWizardWindow { ViewModel = vm }));
        vm.GoTo(vm.Steps.OfType<AmethystPluginsStep>().Single());
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        Find<Button>(window).Single(b => b.Name == "BrowseButton").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        vm.AmethystPluginsPath.Should().Be(missing);
        Find<TextBox>(window).Should().Contain(t => t.Text == missing);
        vm.CurrentStep.RevalidateAsync().GetAwaiter().GetResult();
        vm.CurrentStep.HasErrors.Should().BeTrue();
        vm.CurrentStep.CanProceed.Should().BeFalse();

        File.WriteAllText(missing, string.Empty);
        vm.CurrentStep.RevalidateAsync().GetAwaiter().GetResult();
        vm.CurrentStep.HasErrors.Should().BeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public void PluginsStepAcceptsPathWithTrailingSpace()
    {
        using var dir = new TempDir();
        string file = dir.Combine("plugins.txt");
        File.WriteAllText(file, string.Empty);
        using SetupWizardViewModel vm = Make(new StubFilePicker());
        vm.AmethystPluginsPath = file + " ";
        vm.GoTo(vm.Steps.OfType<AmethystPluginsStep>().Single());

        vm.CurrentStep.RevalidateAsync().GetAwaiter().GetResult();

        vm.CurrentStep.HasErrors.Should().BeFalse();
    }

    [AvaloniaFact]
    public void GameDataStepExplainsAmethystVfsDataFolder()
    {
        using SetupWizardViewModel vm = Make(new StubFilePicker());
        vm.Steps.OfType<GameDataStep>().Single().Explanation.Should().Contain(".amethyst-vfs/view/Data");
    }

    [AvaloniaFact]
    public void CancelRequestsCloseUnconfirmed()
    {
        using SetupWizardViewModel vm = Make(new StubFilePicker());
        int closes = 0;
        vm.RequestClose += () => closes++;
        SetupWizardWindow window = Show(new SetupWizardWindow { ViewModel = vm });

        Press(window, "Cancel");

        vm.Confirmed.Should().BeFalse();
        closes.Should().Be(1);
        window.Close();
    }
}
