using FluentAssertions;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class PatcherEnumsAndConstantsTests
{
    [Fact]
    public void AllNpcsGroupPatcherAndVmRunAgree() => Patcher.AllNpcsGroup.Should().Be(RunViewModel.AllNpcsGroup);
}
