using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Reports;
using Xunit;

namespace LammeCAD.Domain.Tests.Exchange;

/// <summary>Invariant 4 : <c>Restore(Neutralize(x)) = x</c> pour toute chaîne (amendement d'ADR-0007 § 13 h).</summary>
public class SpreadsheetTextRoundTripTests
{
    [Property(MaxTest = 2000)]
    public Property Restore_inverts_Neutralize_for_every_string(string? x) =>
        (SpreadsheetText.Restore(SpreadsheetText.Neutralize(x)) == (x ?? "")).ToProperty();

    [Property(MaxTest = 500)]
    public Property Restore_inverts_Neutralize_for_dangerous_prefixes(NonNull<string> tail, bool quote, bool space)
    {
        var x = (quote ? "'" : "") + (space ? " " : "") + "=" + tail.Get;
        return (SpreadsheetText.Restore(SpreadsheetText.Neutralize(x)) == x).ToProperty();
    }

    [Theory]
    [InlineData("'abc", "''abc")]
    [InlineData("=x", "'=x")]
    [InlineData(" =x", "' =x")]
    [InlineData("'=x", "''=x")]
    [InlineData("abc", "abc")]
    [InlineData("", "")]
    [InlineData("'", "''")]
    public void Neutralize_examples(string x, string expected)
    {
        SpreadsheetText.Neutralize(x).Should().Be(expected);
        SpreadsheetText.Restore(expected).Should().Be(x);
    }

    [Fact]
    public void Restore_leaves_an_unprefixed_apostrophe_text_that_cannot_come_from_neutralize()
    {
        SpreadsheetText.Restore("'").Should().Be("'");
        SpreadsheetText.Restore("'abc").Should().Be("'abc"); // fichier externe : apostrophe sans déclencheur derrière
        SpreadsheetText.Restore(null).Should().Be("");
    }

    [Fact]
    public void Unit_price_is_exact_to_six_decimals_and_never_rounded_to_the_cent()
    {
        ReportValue.Of(0.0345m, FieldKind.UnitPrice).Should().Be(new ReportValue("0.0345", 0.0345m));
        ReportValue.Of(5m, FieldKind.UnitPrice).Text.Should().Be("5.00");
        ReportValue.Of(1.2345678m, FieldKind.UnitPrice).Number.Should().Be(1.234568m);
        ReportValue.Of(0.0345m, FieldKind.Currency).Text.Should().Be("0.03");
    }
}
