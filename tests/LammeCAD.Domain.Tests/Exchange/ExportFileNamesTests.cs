using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using Xunit;

namespace LammeCAD.Domain.Tests.Exchange;

public class ExportFileNamesTests
{
    private static Folio F(int n, string name, string title = "") => new() { Id = EntityId.New(), Number = n, Name = name, Title = title };
    private static string Name(Folio f, ISet<string>? taken = null) => ExportFileNames.ForFolio(f, ".dxf", taken ?? new HashSet<string>());

    [Fact]
    public void Name_is_number_padded_then_sanitized_name() => Name(F(3, "Schéma")).Should().Be("003-Schéma.dxf");

    [Fact]
    public void Title_replaces_an_empty_name() => Name(F(12, " ", "Puissance")).Should().Be("012-Puissance.dxf");

    [Theory]
    [InlineData("CON", "001-_CON.dxf")]
    [InlineData("a/b", "001-a_b.dxf")]
    [InlineData("..\\x", "001-.._x.dxf")]
    [InlineData("", "001-folio.dxf")]
    [InlineData("nul.txt", "001-_nul.txt.dxf")]
    [InlineData("a<b>c:d\"e|f?g*h", "001-a_b_c_d_e_f_g_h.dxf")]
    [InlineData("fin. . ", "001-fin.dxf")]
    [InlineData("tab\tctl", "001-tab_ctl.dxf")]
    public void Dangerous_names_are_made_safe(string name, string expected) => Name(F(1, name)).Should().Be(expected);

    [Fact]
    public void Long_names_are_cut_to_80_characters_without_extension()
    {
        var n = Name(F(1, new string('x', 200)));
        (n.Length - ".dxf".Length).Should().BeLessThanOrEqualTo(80);
    }

    [Fact]
    public void Collisions_ignoring_case_get_a_numeric_suffix()
    {
        var taken = new HashSet<string>();
        Name(F(3, "Schéma"), taken).Should().Be("003-Schéma.dxf");
        Name(F(3, "SCHÉMA"), taken).Should().Be("003-SCHÉMA-2.dxf");
        Name(F(3, "schéma"), taken).Should().Be("003-schéma-3.dxf");
    }

    [Fact]
    public void Two_folios_named_Schema_number_3_do_not_collide()
    {
        var taken = new HashSet<string>();
        Name(F(3, "Schema"), taken).Should().Be("003-Schema.dxf");
        Name(F(3, "Schema"), taken).Should().Be("003-Schema-2.dxf");
    }

    [Fact]
    public void A_suffixed_long_name_still_fits()
    {
        var taken = new HashSet<string>();
        var a = Name(F(1, new string('y', 200)), taken);
        var b = Name(F(1, new string('y', 200)), taken);
        a.Should().NotBe(b);
        (b.Length - 4).Should().BeLessThanOrEqualTo(80);
    }
}
