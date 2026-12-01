using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using Xunit;

namespace LammeCAD.Domain.Tests.Exchange;

public class ExchangeValueTests
{
    private static ExchangeColumn Col(ExchangeValueKind k, int max = 100, double? min = null, double? maxV = null, string header = "H") =>
        new("f", header, ValueList<string>.Empty, k, false, true, true, max, min, maxV, null);

    private static string Code(ParseResult<string> r) => r.Messages.Single().Code;

    [Fact]
    public void Blank_cell_is_blank_for_every_kind_and_never_an_error()
    {
        ExchangeValue.Text("  ", Col(ExchangeValueKind.Text)).Blank.Should().BeTrue();
        ExchangeValue.Number("", Col(ExchangeValueKind.Integer)).Blank.Should().BeTrue();
        ExchangeValue.Bool(" ").Blank.Should().BeTrue();
        ExchangeValue.Enum<TerminalKind>("").Blank.Should().BeTrue();
    }

    [Theory]
    [InlineData("a\tb")]
    [InlineData("a\nb")]
    [InlineData("a\u0085b")]
    [InlineData("a‮b")]
    [InlineData("a⁦b")]
    [InlineData("a​b")]
    [InlineData("a﻿b")]
    public void Text_refuses_control_bidi_and_zero_width_characters(string s) =>
        Code(ExchangeValue.Text(s, Col(ExchangeValueKind.Text))).Should().Be("value.control-char");

    [Fact]
    public void Text_is_trimmed_normalized_to_nfc_and_flagged()
    {
        var r = ExchangeValue.Text("  Café ", Col(ExchangeValueKind.Text));
        r.Value.Should().Be("Café");
        r.Messages.Single().Should().Match<ImportMessage>(m => m.Code == "value.normalized" && m.Severity == ImportSeverity.Info);
    }

    [Fact]
    public void Text_too_long_is_refused()
    {
        ExchangeValue.Text(new string('a', 101), Col(ExchangeValueKind.Text)).Messages.Single().Code.Should().Be("value.too-long");
        ExchangeValue.Text(new string('a', 100), Col(ExchangeValueKind.Text)).Ok.Should().BeTrue();
    }

    [Theory]
    [InlineData("=HYPERLINK(\"x\")")]
    [InlineData("+1")]
    [InlineData("-X1")]
    [InlineData("@SUM(A1)")]
    [InlineData("＝x")]
    public void Formula_like_text_is_stored_as_is_with_a_warning(string s)
    {
        var r = ExchangeValue.Text(s, Col(ExchangeValueKind.Text, 200));
        r.Ok.Should().BeTrue();
        r.Value.Should().Be(s);
        r.Messages.Single().Should().Match<ImportMessage>(m => m.Code == "value.formula-like" && m.Severity == ImportSeverity.Warning);
    }

    [Theory]
    [InlineData("12", "12")]
    [InlineData("12,5", "12.5")]
    [InlineData("-3.25", "-3.25")]
    [InlineData("0", "0")]
    public void Number_accepts_the_strict_grammar_with_either_separator(string cell, string expected) =>
        ExchangeValue.Number(cell, Col(ExchangeValueKind.Meters3)).Value.ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be(expected);

    [Theory]
    [InlineData("1 200")]
    [InlineData("1 200")]
    [InlineData("1'200")]
    [InlineData("1,200.5")]
    [InlineData("1.200,5")]
    [InlineData("1e3")]
    [InlineData("+5")]
    [InlineData("NaN")]
    [InlineData("∞")]
    [InlineData("-")]
    [InlineData(".5")]
    [InlineData("5.")]
    [InlineData("1,5,5")]
    public void Number_refuses_thousands_exponent_plus_nan_and_malformed(string cell) =>
        ExchangeValue.Number(cell, Col(ExchangeValueKind.Meters3)).Messages.Single().Code.Should().Be("value.number");

    [Fact]
    public void Three_decimal_kinds_round_away_from_zero_and_warn_when_the_value_changes()
    {
        var r = ExchangeValue.Number("1,23456", Col(ExchangeValueKind.Section3, 0, 0.001, 1000));
        r.Value.Should().Be(1.235m);
        r.Messages.Single().Should().Be(new ImportMessage(0, "H", ImportSeverity.Warning, "value.rounded", "1,23456 → 1,235"));
        ExchangeValue.Number("0.0005", Col(ExchangeValueKind.Meters3)).Value.Should().Be(0.001m);
        ExchangeValue.Number("-0.0005", Col(ExchangeValueKind.Meters3)).Value.Should().Be(-0.001m);
        ExchangeValue.Number("1.235", Col(ExchangeValueKind.Meters3)).Messages.Should().BeEmpty();
    }

    [Fact]
    public void Integer_accepts_a_zero_fraction_but_never_truncates()
    {
        ExchangeValue.Number("1.0", Col(ExchangeValueKind.Integer, 0, -10, 10)).Value.Should().Be(1m);
        ExchangeValue.Number("1,5", Col(ExchangeValueKind.Integer, 0, -10, 10)).Messages.Single().Code.Should().Be("value.number");
    }

    [Fact]
    public void Money_is_never_rounded_up_to_six_decimals_then_refused()
    {
        var c = Col(ExchangeValueKind.Money6, 0, 0, 1_000_000_000);
        ExchangeValue.Number("0,0345", c).Value.Should().Be(0.0345m);
        ExchangeValue.Number("0.123456", c).Value.Should().Be(0.123456m);
        ExchangeValue.Number("0.1234567", c).Messages.Single().Code.Should().Be("value.number");
        ExchangeValue.Number("0.1234560", c).Value.Should().Be(0.123456m);
    }

    [Fact]
    public void Range_is_checked_after_rounding()
    {
        var c = Col(ExchangeValueKind.Integer, 0, 1, 200);
        ExchangeValue.Number("0", c).Messages.Single().Code.Should().Be("value.range");
        ExchangeValue.Number("201", c).Messages.Single().Code.Should().Be("value.range");
        ExchangeValue.Number("200", c).Ok.Should().BeTrue();
        ExchangeValue.Number("0.0004", Col(ExchangeValueKind.Section3, 0, 0.001, 1000)).Messages.Select(m => m.Code).Should().Contain("value.range");
        ExchangeValue.Number("99999999999999999999999999999999", c).Messages.Single().Code.Should().Be("value.number");
    }

    [Theory]
    [InlineData("oui", true)] [InlineData("Non", false)] [InlineData("VRAI", true)] [InlineData("faux", false)] [InlineData("yes", true)]
    [InlineData("no", false)] [InlineData("TRUE", true)] [InlineData("false", false)] [InlineData("1", true)] [InlineData("0", false)] [InlineData("x", true)]
    public void Bool_forms(string cell, bool expected) => ExchangeValue.Bool(cell).Value.Should().Be(expected);

    [Fact]
    public void Bool_refuses_anything_else() => ExchangeValue.Bool("peut-être").Messages.Single().Code.Should().Be("value.bool");

    [Fact]
    public void Enum_accepts_french_label_or_name_ignoring_case_and_accents_but_never_an_integer()
    {
        ExchangeValue.Enum<TerminalKind>("Traversante").Value.Should().Be(TerminalKind.Feedthrough);
        ExchangeValue.Enum<TerminalKind>("FUSE").Value.Should().Be(TerminalKind.Fuse);
        ExchangeValue.Enum<TerminalKind>("sectionnable").Value.Should().Be(TerminalKind.Disconnect);
        ExchangeValue.Enum<LammeCAD.Domain.Articles.ArticleUnit>("pièce").Value.Should().Be(LammeCAD.Domain.Articles.ArticleUnit.Piece);
        ExchangeValue.Enum<LammeCAD.Domain.Articles.ArticleUnit>("Mètre").Value.Should().Be(LammeCAD.Domain.Articles.ArticleUnit.Meter);
        ExchangeValue.Enum<TerminalKind>("1").Messages.Single().Code.Should().Be("value.enum");
        ExchangeValue.Enum<TerminalKind>("inconnu").Messages.Single().Code.Should().Be("value.enum");
    }
}
