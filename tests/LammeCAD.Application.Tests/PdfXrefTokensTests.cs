using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain.CrossRef;
using Xunit;

namespace LammeCAD.Application.Tests;

public class PdfXrefTokensTests
{
    [Theory]
    [InlineData("/3.5", CrossRefFormat.SlashDot, 1)]
    [InlineData("/4.2 /5.1", CrossRefFormat.SlashDot, 2)]
    [InlineData("3-5", CrossRefFormat.Dash, 1)]
    [InlineData("3.5", CrossRefFormat.Dot, 1)]
    [InlineData("3.5", CrossRefFormat.SlashDot, 0)]
    [InlineData("13-14", CrossRefFormat.SlashDot, 0)]
    [InlineData("K1 /3.5x", CrossRefFormat.SlashDot, 0)]
    [InlineData("…", CrossRefFormat.Dash, 0)]
    public void Only_words_with_the_exact_location_shape_are_tokens(string text, CrossRefFormat format, int count) =>
        PdfXrefTokens.Find(text, format).Should().HaveCount(count);

    [Fact]
    public void Token_positions_and_numbers_are_returned()
    {
        var t = PdfXrefTokens.Find("/4.2 /15.11", CrossRefFormat.SlashDot);
        t.Should().Equal(new XrefToken(0, 4, 4, 2), new XrefToken(5, 6, 15, 11));
    }

    [Fact]
    public void Options_without_any_flag_are_plain() => new PdfExportOptions(false, false, false).IsPlain.Should().BeTrue();
}
