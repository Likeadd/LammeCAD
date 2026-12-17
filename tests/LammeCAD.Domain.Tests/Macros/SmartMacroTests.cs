using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using Xunit;

namespace LammeCAD.Domain.Tests.Macros;

/// <summary>Macros intelligentes V6 : famille, filtres et points d'option (enveloppe, empreinte, positions).</summary>
public class SmartMacroTests
{
    private static Macro Smart() => MacroCodecTests.Sample() with
    {
        Header = MacroCodecTests.Sample().Header with { Family = "départs", Filters = ValueList.Of("puissance", "moteur") },
        Options = ValueList.Of(new MacroOptionPoint("inverseur", new Point2(40, 10), "puissance")),
    };

    [Fact]
    public void Smart_fields_round_trip_and_a_plain_macro_keeps_its_bytes()
    {
        var plain = MacroCodecTests.Sample();
        Encoding.UTF8.GetString(MacroCodec.Encode(plain)).Should().NotContain("family").And.NotContain("\"options\"").And.NotContain("filters");
        var back = MacroCodec.TryDecode(MacroCodec.Encode(Smart())).Value!;
        (back.Header.Family, back.Options.Single()).Should().Be(("départs", new MacroOptionPoint("inverseur", new Point2(40, 10), "puissance")));
        back.Header.Filters.Should().Equal("puissance", "moteur");
    }

    [Fact]
    public void Family_filters_and_option_points_do_not_change_the_fingerprint()
    {
        var plain = MacroCodecTests.Sample();
        var tagged = plain with { Header = plain.Header with { Family = "x", Filters = ValueList.Of("f") } };
        MacroRules.Fingerprint(tagged).Should().Be(MacroRules.Fingerprint(plain));
        MacroRules.Fingerprint(tagged with { Options = Smart().Options }).Should().Be(MacroRules.Fingerprint(plain), "les points d'option ne changent pas le contenu posé");
    }

    [Theory]
    [InlineData("a@1,2; a@3,4", "double")]
    [InlineData("a@1", "position")]
    [InlineData("@1,2", "nom@x,y")]
    [InlineData("a@1,2:x;y", "nom@x,y")]
    [InlineData("a@1e300,2", "hors limites")]
    public void Option_text_is_validated(string text, string message) =>
        FluentActions.Invoking(() => MacroRules.ParseOptions(text)).Should().Throw<FormatException>().WithMessage($"*{message}*");

    [Fact]
    public void Option_text_round_trips_and_filters_are_checked()
    {
        var o = MacroRules.ParseOptions(" a@1.5,-2:puissance ; b@0,0 ");
        MacroRules.ParseOptions(MacroRules.FormatOptions(o)).Should().Equal(o);
        MacroRules.ValidateHeader(MacroCodecTests.Sample().Header with { Filters = ValueList.Of("a", "A") }).Should().Contain("double");
        MacroRules.ValidateHeader(MacroCodecTests.Sample().Header with { Filters = ValueList.Of("a,b") }).Should().Contain("filtre invalide");
        MacroRules.HasFilter(Smart().Header, "MOTEUR").Should().BeTrue();
        MacroRules.HasFilter(Smart().Header, "commande").Should().BeFalse();
        MacroRules.HasFilter(Smart().Header, "").Should().BeTrue();
    }

    [Fact]
    public void Option_position_follows_mirror_rotation_and_offset_like_the_content()
    {
        var m = Smart() with { Header = Smart().Header with { InsertionPoint = new Point2(10, 10) } };
        var p = m.Options[0];   // (40, 10) : 30 mm à droite du point d'insertion
        MacroRules.OptionPosition(m, p, new Vector2(5, 5), 0, false).Should().Be(new Point2(45, 15));
        MacroRules.OptionPosition(m, p, new Vector2(0, 0), 0, true).Should().Be(new Point2(-20, 10));
        MacroRules.OptionPosition(m, p, new Vector2(0, 0), 1, false).Should().Be(new Point2(10, 40));
    }

    [Fact]
    public void Hostile_option_lists_are_refused_on_decode()
    {
        var json = Encoding.UTF8.GetString(MacroCodec.Encode(Smart()));
        MacroCodec.TryDecode(Encoding.UTF8.GetBytes(json.Replace("\"inverseur\"", "\"\""))).IsOk.Should().BeFalse();
        MacroCodec.TryDecode(Encoding.UTF8.GetBytes(json.Replace("\"family\":\"départs\"", "\"family\":3").Replace("\"family\":\"d\\u00E9parts\"", "\"family\":3"))).IsOk.Should().BeFalse();
    }

    [Fact]
    public void V6_terminal_fields_at_their_defaults_do_not_change_the_fingerprint()
    {
        var plain = MacroCodecTests.Sample();
        var neutral = plain with { Header = plain.Header with { Name = "-", Description = "", Category = "", CreatedUtc = DateTimeOffset.UnixEpoch } };
        var json = Encoding.UTF8.GetString(MacroCodec.Encode(neutral));
        json.Should().Contain("\"BridgeRanksLeft\":1", "l'encodeur écrit bien les champs V6");
        // octets qu'écrivait la version antérieure : mêmes JSON sans les champs V6 ; empreinte = 16 premiers octets du SHA-256
        var old = System.Text.RegularExpressions.Regex.Replace(json,
            ",\"(FirstLevel\":\"\"|LevelOrder\":\"PerTerminal\"|BridgeRanksLeft\":1|BridgeRanksRight\":1|MaxWiresPerSide\":0|ExtraBridges\":\\{\\})", "");
        old.Should().NotContain("BridgeRanks").And.NotContain("FirstLevel");
        var expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(old)), 0, 16).ToLowerInvariant();
        MacroRules.Fingerprint(plain).Should().Be(expected);
        var t = plain.Logic.Terminals[0];
        var wider = plain with { Logic = plain.Logic with { Terminals = ValueList.Of(t with { BridgeRanksRight = 2 }) } };
        MacroRules.Fingerprint(wider).Should().NotBe(MacroRules.Fingerprint(plain));
    }
}
