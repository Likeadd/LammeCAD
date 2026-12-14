using FluentAssertions;
using LammeCAD.Infrastructure.Import;
using Xunit;

namespace LammeCAD.Infrastructure.Tests.Import;

public class PlcProgramLinkTests
{
    [Theory]
    [InlineData("%IX0.0", "I0.0")]
    [InlineData("%I0.0", "I0.0")]
    [InlineData("I 0.0", "I0.0")]
    [InlineData("E1.7", "I1.7")]
    [InlineData("A0.3", "Q0.3")]
    [InlineData("%QX2.1", "Q2.1")]
    [InlineData("%IW64", "IW64")]
    [InlineData("%QD8", "QD8")]
    [InlineData("%M10.0", null)]
    [InlineData("%I0.8", null)]
    [InlineData("%IW64.1", null)]
    [InlineData("DB1.DBX0.0", null)]
    [InlineData("", null)]
    public void Io_addresses_are_normalized_and_other_operands_are_ignored(string text, string? expected) =>
        PlcProgramLink.Normalize(text).Should().Be(expected);
}
