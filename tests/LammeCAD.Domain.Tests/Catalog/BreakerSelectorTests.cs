using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using Xunit;

namespace LammeCAD.Domain.Tests.Articles;

public class BreakerSelectorTests
{
    private static Article A(string reference, string manufacturer, string family, string designation, params (string K, string V)[] ch) => new()
    {
        Reference = reference, Manufacturer = manufacturer, Family = family, Designation = designation,
        Characteristics = new ValueMap(ch.Select(c => new KeyValuePair<string, string>(c.K, c.V))),
    };

    private static readonly Article[] Base =
    {
        A("A9P22602", "SCHNEIDER ELECTRIC", "Disjoncteur modulaire", "Acti9 iDT40T - disjoncteur - 1P+N - 2A - courbe C - 4500A/6kA", ("Pôles", "1P+N"), ("Calibre", "2 A"), ("Courbe", "C")),
        A("A9F74102", "SCHNEIDER ELECTRIC", "Disjoncteur modulaire", "Acti9 iC60N - Disjoncteur - 1P - 2A - Courbe C", ("Pôles", "1P"), ("Calibre", "2 A"), ("Courbe", "C")),
        A("406876", "LEGRAND", "Disjoncteur modulaire", "Disjoncteur phase neutre DNX³ 2A courbe C", ("Pôles", "1P+N"), ("Calibre", "2 A"), ("Courbe", "C")),
        A("2CDS253001R0164", "ABB", "Disjoncteur modulaire", "S203-C16 — disjoncteur modulaire System pro M compact S200", ("Type", "S203-C16")),
        A("5SL6116-7", "SIEMENS", "Disjoncteur modulaire", "CIRCUIT BREAKER 6KA 1POL C16", ("Pôles", "1P"), ("Courbe", "C"), ("Calibre", "16 A")),
        A("GV2ME08", "SCHNEIDER ELECTRIC", "Disjoncteur moteur", "TeSys GV2ME - disj. moteur - 2,5..4A", ("Pôles", "3P")),
        A("X-SANS-COURBE", "DEMO", "Disjoncteurs", "Disjoncteur 1P 10 A"),
    };

    [Fact]
    public void Finds_the_schneider_1P_N_2A_curve_C_reference()
    {
        BreakerSelector.Find(Base, new BreakerSpec("1P+N", 2, "C"), "Schneider").Select(a => a.Reference).Should().Equal("A9P22602");
        BreakerSelector.Find(Base, new BreakerSpec("1P+N", 2, "C")).Select(a => a.Reference).Should().Equal("406876", "A9P22602");
    }

    [Fact]
    public void Reads_the_commercial_type_and_never_guesses_a_missing_value()
    {
        BreakerSelector.Read(Base[3]).Should().Be(new BreakerSpec("3P", 16, "C"));
        BreakerSelector.Read(Base[4]).Should().Be(new BreakerSpec("1P", 16, "C"));
        BreakerSelector.Read(Base[5]).Should().BeNull("disjoncteur moteur exclu");
        BreakerSelector.Read(Base[6]).Should().BeNull("courbe absente : jamais devinée");
        BreakerSelector.Manufacturers(Base).Should().Equal("ABB", "LEGRAND", "SCHNEIDER ELECTRIC", "SIEMENS");
    }

    [Theory]
    [InlineData("1P+N", "1P+N")]
    [InlineData("1 P + N", "1P+N")]
    [InlineData("1PN", "1P+N")]
    [InlineData("3 pôles", "3P")]
    [InlineData("4", "4P")]
    [InlineData("5P", null)]
    public void Normalizes_poles(string input, string? expected) => BreakerSelector.NormalizePoles(input).Should().Be(expected);

    [Theory]
    [InlineData("16 A", 16.0)]
    [InlineData("0,5A", 0.5)]
    [InlineData("abc", null)]
    public void Parses_amps(string input, double? expected) => BreakerSelector.ParseAmps(input).Should().Be(expected);
}
