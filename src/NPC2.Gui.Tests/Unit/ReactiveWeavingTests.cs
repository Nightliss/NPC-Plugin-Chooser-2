using FluentAssertions;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class ReactiveWeavingTests
{
    [Fact]
    public void ReactivePropertyRaisesPropertyChanged()
    {
        using var dir = new TempDir();
        var vm = new RejectedNpcsViewModel(dir.Path);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.FilterText = "x";

        raised.Should().Contain(nameof(RejectedNpcsViewModel.FilterText));
    }
}
