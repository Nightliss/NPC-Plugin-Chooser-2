using FluentAssertions;
using NPC2.Core.Services;
using NPC2.Gui.ViewModels;
using Xunit;

namespace NPC2.Gui.Tests.Unit;

public class NpcWarningHeaderClassificationTests
{
    [Theory]
    [InlineData(NpcWarningKind.OriginMeshCompatibility)]
    [InlineData(NpcWarningKind.ModMeshCompatibility)]
    [InlineData(NpcWarningKind.RaceDefaultsDrift)]
    [InlineData(NpcWarningKind.MissingFaceTint)]
    [InlineData(NpcWarningKind.TexturelessShapes)]
    public void RunLogClassifiesEveryHeaderAsAWarning(NpcWarningKind kind)
    {
        RunLogClassifier.Classify("WARNING: " + NpcWarningReporter.Header(kind), RunLogSeverity.Info)
            .Should().Be(RunLogSeverity.Warning);
    }
}
