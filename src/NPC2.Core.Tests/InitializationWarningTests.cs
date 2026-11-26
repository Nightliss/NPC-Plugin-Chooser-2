using FluentAssertions;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

/// <summary>
/// The four <see cref="InitializationWarning"/> records: GroupKey pooling and Render output.
/// Pure logic over string lists.
/// </summary>
public class InitializationWarningTests
{
    [Fact]
    public void MultiSourceMasterGroupKeyIsCaseInsensitiveOnMasterAndChosen()
    {
        var a = new MultiSourceMasterWarning("Skyrim.ESM", ["ModA"], "ModA", "Req1");
        var b = new MultiSourceMasterWarning("skyrim.esm", ["modb"], "moda", "Req2");
        a.GroupKey.Should().Be(b.GroupKey, "master + chosen source are lowercased into the pool key");
    }

    [Fact]
    public void MultiSourceMasterRenderSingleVsMulti()
    {
        var single = new MultiSourceMasterWarning("Dawnguard.esm", ["X", "Y"], "Y", "ModZ");
        single.Render(new InitializationWarning[] { single })
            .Should().Contain("Dawnguard.esm").And.Contain("ModZ").And.Contain("[X, Y]").And.Contain("'Y'");

        var w1 = new MultiSourceMasterWarning("Dawnguard.esm", ["X"], "Y", "Beta");
        var w2 = new MultiSourceMasterWarning("Dawnguard.esm", ["Y"], "Y", "Alpha");
        string rendered = w1.Render(new InitializationWarning[] { w1, w2 });
        rendered.IndexOf("Alpha", StringComparison.Ordinal).Should().BeLessThan(rendered.IndexOf("Beta", StringComparison.Ordinal));
        rendered.Should().Contain("(2 mods need it)");
    }

    [Fact]
    public void UnscannedInjectedGroupKeyIsOrderIndependent()
    {
        var a = new UnscannedInjectedRecordsWarning("P.esp", "ModA", ["B.esm", "A.esm"]);
        var b = new UnscannedInjectedRecordsWarning("Q.esp", "ModB", ["A.esm", "B.esm"]);
        a.GroupKey.Should().Be(b.GroupKey, "missing-master sets pool regardless of order");
    }

    [Fact]
    public void UnscannedInjectedRenderJoinsMastersWithAnd()
    {
        var only = new UnscannedInjectedRecordsWarning("P.esp", "ModA", ["A.esm", "B.esm"]);
        only.Render(new InitializationWarning[] { only }).Should().Contain("A.esm and B.esm");
    }

    [Fact]
    public void SkippedMissingMasterRenderListsUnresolved()
    {
        var only = new SkippedMissingMasterWarning("ModA", ["X.esm", "Y.esm"]);
        only.Render(new InitializationWarning[] { only })
            .Should().Contain("ModA").And.Contain("X.esm, Y.esm");
    }

    [Fact]
    public void GenericWarningGroupKeyIsUniquePerInstanceAndStable()
    {
        var a = new GenericWarning("hello");
        var b = new GenericWarning("hello");
        a.GroupKey.Should().NotBe(b.GroupKey, "each generic warning pools alone");
        a.GroupKey.Should().Be(a.GroupKey, "GroupKey is stable across reads");
        a.Render(new InitializationWarning[] { a }).Should().Be("hello");
    }
}
