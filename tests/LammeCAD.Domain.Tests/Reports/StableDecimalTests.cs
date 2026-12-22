using System.Globalization;
using FluentAssertions;
using LammeCAD.Domain.Reports;
using Xunit;

namespace LammeCAD.Domain.Tests.Reports;

/// <summary>La conversion double → decimal ne dépend pas du runtime (.NET 11 a changé la conversion explicite).</summary>
public class StableDecimalTests
{
    [Theory]
    [InlineData(2.468, "2.468")]
    [InlineData(0.0025, "0.0025")]
    [InlineData(-1.2345, "-1.2345")]
    [InlineData(0.1 + 0.2, "0.3")]
    [InlineData(123456789012345678, "123456789012346000")]
    [InlineData(0, "0")]
    [InlineData(1e-40, "0")]
    public void Keeps_fifteen_significant_digits(double value, string expected) =>
        StableDecimal.From(value).Should().Be(decimal.Parse(expected, CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(1e30)]
    public void Refuses_what_a_decimal_cannot_hold(double value) =>
        FluentActions.Invoking(() => StableDecimal.From(value)).Should().Throw<OverflowException>();
}
