using FluentAssertions;
using NPC2.Core.Services.Mugshots;
using Xunit;

namespace NPC2.Core.Tests;

public class MugshotResultPolicyTests
{
    private static readonly byte[] Png = [1, 2, 3];

    [Fact]
    public void MissingMeshDiscardsThePng()
    {
        var result = MugshotResult.FromRender(Png, [], ["meshes\\a.nif"], ["textures\\a.dds"]);

        result.Outcome.Should().Be(MugshotOutcome.MissingMeshes);
        result.Png.Should().BeNull();
    }

    [Fact]
    public void MissingTexturesKeepThePngAndAreReported()
    {
        var result = MugshotResult.FromRender(Png, ["warn"], [], ["textures\\a.dds"]);

        result.Outcome.Should().Be(MugshotOutcome.Rendered);
        result.Png.Should().BeSameAs(Png);
        result.MissingTextures.Should().ContainSingle();
        result.Warnings.Should().ContainSingle();
    }
}
