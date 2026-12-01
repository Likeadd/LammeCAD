using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>Revue P26 : m3 (ordre des caractéristiques), m4 (milliers), m7 (version .vtb), m8 (clés de goulotte longues).</summary>
public class ReviewP26FixTests
{
    private static Article With(params (string Key, string Value)[] ch) =>
        new() { Reference = "TEST-A", Characteristics = new ValueMap(ch.Select(c => new KeyValuePair<string, string>(c.Key, c.Value))) };

    [Fact]
    public void The_first_readable_value_wins_in_key_order_not_dictionary_order()
    {
        var a = With(("Pertes", "0,5 W/pôle"), ("Puissance dissipée", "1,5"));
        DoorDrilling.Characteristic(a, ThermalEstimate.Keys, out var key, s => ThermalEstimate.TryParsePower(s, out _)).Should().Be("1,5");
        key.Should().Be("Puissance dissipée");
    }

    [Fact]
    public void Without_any_readable_value_the_first_non_empty_one_is_returned_for_the_message()
    {
        var a = With(("Pertes", "beaucoup"));
        DoorDrilling.Characteristic(a, ThermalEstimate.Keys, out _, s => ThermalEstimate.TryParsePower(s, out _)).Should().Be("beaucoup");
    }

    [Theory]
    [InlineData("1,234")]
    [InlineData("12,345 W")]
    public void An_ambiguous_thousands_separator_is_unreadable(string raw) => ThermalEstimate.TryParsePower(raw, out _).Should().BeFalse();

    [Theory]
    [InlineData("0,500", 0.5)]
    [InlineData("1,23", 1.23)]
    [InlineData("1.234", 1.234)]
    public void Unambiguous_decimals_stay_readable(string raw, double expected)
    {
        ThermalEstimate.TryParsePower(raw, out var w).Should().BeTrue();
        w.Should().Be(expected);
    }

    [Fact]
    public void A_very_long_pin_still_gives_a_key_that_can_be_attached()
    {
        var a = new NodeRef(LayoutKit.Id(11), new string('p', 90));
        var b = new NodeRef(LayoutKit.Id(12), "2");
        var key = DuctWires.KeyOf("", a, b);
        key.Length.Should().BeLessThanOrEqualTo(DuctWires.MaxIdLength);
        DuctWires.NumberError(key).Should().BeNull();
        DuctWires.KeyOf(null, b, a).Should().Be(key, "stable quel que soit l'ordre des extrémités");
        DuctWires.KeyOf("", new NodeRef(LayoutKit.Id(11), new string('p', 89) + "q"), b).Should().NotBe(key);
    }

    [Fact]
    public void Titleblock_format_version_is_2_and_version_1_is_still_read()
    {
        TitleBlocks.CodecVersion.Should().Be(2);
        var bytes = TitleBlocks.Encode(LammeCAD.Domain.Tests.Drawing.TitleBlockResolveTests.Custom());
        System.Text.Encoding.UTF8.GetString(bytes).Should().Contain("\"version\":2");
        TitleBlocks.TryDecode(bytes).IsOk.Should().BeTrue();
        var v1 = System.Text.Encoding.UTF8.GetString(bytes).Replace("\"version\":2", "\"version\":1");
        TitleBlocks.TryDecode(System.Text.Encoding.UTF8.GetBytes(v1)).IsOk.Should().BeTrue();
        TitleBlocks.TryDecode(System.Text.Encoding.UTF8.GetBytes(v1.Replace("\"version\":1", "\"version\":3"))).Error.Should().Contain("plus récente");
    }
}
