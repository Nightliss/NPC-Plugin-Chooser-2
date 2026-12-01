using FluentAssertions;
using NPC2.Core.Services.Logging;
using Xunit;

namespace NPC2.Core.Tests.Unit;

public class CsvFieldTests
{
    [Theory]
    [InlineData("plain", "plain")]
    [InlineData(null, "")]
    [InlineData("Cool, Awesome NPCs", "\"Cool, Awesome NPCs\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    public void EscapeQuotesFieldsPerRfc4180(string? field, string expected) => CsvField.Escape(field).Should().Be(expected);
}
