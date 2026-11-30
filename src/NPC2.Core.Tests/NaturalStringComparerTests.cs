using FluentAssertions;
using NPC2.Core.Services;
using Xunit;

namespace NPC2.Core.Tests;

public class NaturalStringComparerTests
{
    private static readonly string[] Unsorted = { "a10b2", "a2b10", "a2b2", "a10b10", "a2" };

    private static readonly string[] PunctuationFirst = { "zeta", "1foo", "[Mod]", "Alpha", "_foo" };

    private static readonly string[] Accented = { "p", "\u00d6", "f", "\u00e9", "e", "d", "o" };

    private static int Sign(string? x, string? y) => Math.Sign(NaturalStringComparer.Instance.Compare(x, y));

    [Fact]
    public void DigitRunsCompareAsNumbers()
    {
        Sign("Bandit 2", "Bandit 10").Should().Be(-1);
        Sign("Bandit 10", "Bandit 2").Should().Be(1);
    }

    [Fact]
    public void ComparisonIgnoresCase()
    {
        Sign("bandit 3", "BANDIT 3").Should().Be(0);
        Sign("apple", "Banana").Should().Be(-1);
    }

    [Fact]
    public void MixedDigitsAndLettersSortSegmentBySegment()
    {
        string[] sorted = Unsorted.OrderBy(s => s, NaturalStringComparer.Instance).ToArray();

        sorted.Should().Equal("a2", "a2b2", "a2b10", "a10b2", "a10b10");
    }

    [Fact]
    public void LeadingZerosDoNotChangeNumericOrder()
    {
        Sign("file007", "file8").Should().Be(-1);
        Sign("file010", "file9").Should().Be(1);
    }

    [Fact]
    public void EqualNumbersWithDifferentZeroPaddingSortFewerZerosFirst()
    {
        Sign("a1", "a01").Should().Be(-1);
        Sign("a001", "a01").Should().Be(1);
    }

    [Fact]
    public void ZeroPaddingTieBreakLosesToLaterDifferences()
    {
        Sign("a01b", "a1c").Should().Be(-1);
        Sign("a1c", "a01b").Should().Be(1);
    }

    [Fact]
    public void EqualStringsCompareEqual()
    {
        Sign("Nazeem", "Nazeem").Should().Be(0);
        Sign("", "").Should().Be(0);
    }

    [Fact]
    public void PrefixSortsBeforeLongerString()
    {
        Sign("Guard", "Guard 1").Should().Be(-1);
        Sign("Guard 1", "Guard").Should().Be(1);
    }

    [Fact]
    public void NullSortsBeforeEverythingAndEqualsNull()
    {
        Sign(null, null).Should().Be(0);
        Sign(null, "").Should().Be(-1);
        Sign("", null).Should().Be(1);
    }

    [Fact]
    public void DigitRunsLongerThanInt64AreComparedWithoutOverflow()
    {
        Sign("x99999999999999999999999", "x100000000000000000000000").Should().Be(-1);
    }

    [Fact]
    public void PunctuationSortsBeforeDigitsAndLetters()
    {
        string[] sorted = PunctuationFirst.OrderBy(s => s, NaturalStringComparer.Instance).ToArray();

        sorted.Should().Equal("_foo", "[Mod]", "1foo", "Alpha", "zeta");
    }

    [Fact]
    public void AccentedLettersSortWithTheirBaseLetters()
    {
        string[] sorted = Accented.OrderBy(s => s, NaturalStringComparer.Instance).ToArray();

        sorted.Should().Equal("d", "e", "\u00e9", "f", "o", "\u00d6", "p");
    }

    [Fact]
    public void DigitsStayNumericNextToAccentedLetters()
    {
        Sign("\u00e9 2", "\u00e9 10").Should().Be(-1);
    }
}
