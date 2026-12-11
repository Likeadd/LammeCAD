using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Terminals;
using Xunit;

namespace LammeCAD.Domain.Tests;

/// <summary>Désignation « bornier:numéro[.niveau] » saisie sur une borne du schéma : lecture, rang d'une nouvelle borne, plage de bornes.</summary>
public class TerminalDesignationTests
{
    [Theory]
    [InlineData("XALIM:1", "XALIM", "1", null)]
    [InlineData(" -X1:PE ", "-X1", "PE", null)]
    [InlineData("X2:4.2", "X2", "4", "2")]
    [InlineData("X3:A", "X3", "A", null)]
    public void Reads_strip_number_and_level(string text, string strip, string number, string? level)
    {
        TerminalDesignation.TryParse(text, out var a).Should().BeTrue();
        a.Should().Be(new TerminalAddress(strip, number, level));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XALIM")]
    [InlineData(":1")]
    [InlineData("X1:")]
    [InlineData("X1:1:2")]
    [InlineData("X 1:1")]
    [InlineData("-:1")]
    [InlineData("X1:4.")]
    public void Rejects_anything_else(string? text) => TerminalDesignation.TryParse(text, out _).Should().BeFalse();

    [Fact]
    public void Strip_and_number_comparisons_ignore_case_and_leading_dash()
    {
        TerminalDesignation.SameStrip("-XALIM", "xalim").Should().BeTrue();
        TerminalDesignation.SameStrip("X1", "X10").Should().BeFalse();
        TerminalDesignation.SameNumber("pe", "PE").Should().BeTrue();
    }

    private static List<Terminal> Strip(params string[] numbers) =>
        numbers.Select((n, i) => new Terminal { Id = EntityId.New(), StripId = default, Number = n, Order = (i + 1) * 10 }).ToList();

    [Fact]
    public void A_new_terminal_goes_before_the_first_greater_number_and_shifts_the_rest()
    {
        var strip = Strip("1", "2", "5", "6");
        var (order, shifted) = TerminalDesignation.PlaceNew(strip, "3");
        order.Should().Be(30, "à la place de la borne 5");
        shifted.Select(t => (t.Number, t.Order)).Should().Equal(("5", 31), ("6", 41));
    }

    [Fact]
    public void A_new_terminal_goes_last_when_no_greater_number_or_not_numeric()
    {
        var strip = Strip("1", "2");
        TerminalDesignation.PlaceNew(strip, "9").Should().Be((21, (IReadOnlyList<Terminal>)Array.Empty<Terminal>()));
        TerminalDesignation.PlaceNew(strip, "PE").Order.Should().Be(21);
        TerminalDesignation.PlaceNew(new List<Terminal>(), "1").Order.Should().Be(1);
    }

    [Fact]
    public void Range_is_inclusive_in_strip_order_either_way_and_null_when_a_bound_is_missing()
    {
        var strip = Strip("11", "12", "13", "14", "15", "16", "17");
        TerminalDesignation.Range(strip, "13", "16")!.Select(t => t.Number).Should().Equal("13", "14", "15", "16");
        TerminalDesignation.Range(strip, "16", "13")!.Select(t => t.Number).Should().Equal("13", "14", "15", "16");
        TerminalDesignation.Range(strip, "13", "99").Should().BeNull();
    }
}
