using FluentAssertions;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.Application.Tests.Appearance;

public class RgbColorTests
{
    [Fact]
    public void Parse_and_ToString_roundtrip_uppercase()
    {
        RgbColor.TryParse("#0a1B2c", out var c).Should().BeTrue();
        c.Should().Be(new RgbColor(0x0A, 0x1B, 0x2C));
        c.ToString().Should().Be("#0A1B2C");
        RgbColor.Parse("#FFFFFF").Should().Be(new RgbColor(255, 255, 255));
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("000000")] [InlineData("#00000")] [InlineData("#0000000")] [InlineData("#GG0000")]
    [InlineData("#00000080")] [InlineData(" #000000")] [InlineData("url(x)")] [InlineData("#00000\n")]
    public void TryParse_refuses_anything_but_hash_and_six_hex_digits(string? s)
    {
        RgbColor.TryParse(s, out _).Should().BeFalse();
    }

    [Fact]
    public void Luminance_of_black_and_white()
    {
        new RgbColor(0, 0, 0).RelativeLuminance().Should().Be(0);
        new RgbColor(255, 255, 255).RelativeLuminance().Should().BeApproximately(1.0, 1e-9);
    }
}
