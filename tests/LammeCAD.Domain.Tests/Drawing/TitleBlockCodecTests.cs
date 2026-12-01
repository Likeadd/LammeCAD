using System.Text;
using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

public class TitleBlockCodecTests
{
    private static TitleBlockTemplate Ok => TitleBlockResolveTests.Custom();

    [Fact]
    public void B8_export_then_import_is_equal()
    {
        var r = TitleBlocks.TryDecode(TitleBlocks.Encode(Ok));
        r.IsOk.Should().BeTrue(r.Error);
        r.Value.Should().Be(Ok);
    }

    [Fact]
    public void Built_in_templates_are_valid_and_roundtrip_but_their_ids_are_reserved()
    {
        TitleBlocks.Validate(TitleBlocks.Standard).Should().ContainSingle(m => m.Contains("réservé"));
        TitleBlocks.Validate(TitleBlocks.Extended).Should().ContainSingle(m => m.Contains("réservé"));
        TitleBlocks.TryDecode(TitleBlocks.Encode(TitleBlocks.Extended)).IsOk.Should().BeFalse();
        TitleBlocks.Validate(Ok).Should().BeEmpty();
    }

    [Fact]
    public void Built_in_geometry_passes_every_rule_but_id()
    {
        foreach (var t in new[] { TitleBlocks.Standard, TitleBlocks.Extended })
            TitleBlocks.Validate(t with { Id = "copie" }).Should().BeEmpty();
    }

    public static IEnumerable<object[]> Invalid() => new[]
    {
        new object[] { "id vide", Ok with { Id = "" } },
        new object[] { "id majuscule", Ok with { Id = "Perso" } },
        new object[] { "id long", Ok with { Id = new string('a', 33) } },
        new object[] { "NaN largeur", Ok with { Width = double.NaN } },
        new object[] { "infini hauteur", Ok with { Height = double.PositiveInfinity } },
        new object[] { "largeur nulle", Ok with { Width = 0 } },
        new object[] { "largeur trop grande", Ok with { Width = 1001 } },
        new object[] { "décalage négatif", Ok with { RightOffset = -1 } },
        new object[] { "décalage trop grand", Ok with { BottomOffset = 1001 } },
        new object[] { "cellule hors enveloppe", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { Box = new Rect2(500, 5, 0, 0) }) } },
        new object[] { "cellule NaN", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { Box = new Rect2(double.NaN, 5, 0, 0) }) } },
        new object[] { "segment hors enveloppe", Ok with { Lines = ValueList.Of(new Rect2(0, 0, 101, 0)) } },
        new object[] { "201 cellules", Ok with { Cells = Enumerable.Repeat(Ok.Cells[0], 201).ToValueList() } },
        new object[] { "201 lignes", Ok with { Lines = Enumerable.Repeat(new Rect2(0, 0, 1, 0), 201).ToValueList() } },
        new object[] { "hauteur de texte nulle", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { TextHeight = 0 }) } },
        new object[] { "hauteur de texte 51", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { TextHeight = 51 }) } },
        new object[] { "MaxChars 257", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { MaxChars = 257 }) } },
        new object[] { "MaxChars négatif", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { MaxChars = -1 }) } },
        new object[] { "libellé 129", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { Label = new string('x', 129) }) } },
        new object[] { "libellé contrôle", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { Label = "a\nb" }) } },
        new object[] { "champ inconnu", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { Field = "project.secret" }) } },
        new object[] { "variable invalide", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { Field = "var.a b" }) } },
        new object[] { "ancre invalide", Ok with { Cells = ValueList.Of(Ok.Cells[0] with { Anchor = (TextAnchor)99 }) } },
    };

    [Theory, MemberData(nameof(Invalid))]
    public void B3_invalid_template_is_refused(string _, TitleBlockTemplate t) => TitleBlocks.Validate(t).Should().NotBeEmpty();

    [Fact]
    public void Known_fields_and_variables_are_accepted_and_boundaries_are_inclusive()
    {
        var c = Ok.Cells[0];
        var t = Ok with
        {
            Width = 1000, Height = 1000, RightOffset = 0, BottomOffset = 1000, Lines = ValueList.Of(new Rect2(0, 0, 1000.005, 1000)),
            Cells = ValueList.Of(c with { Field = "" }, c with { Field = "project.name", MaxChars = 256, TextHeight = 50 }, c with { Field = "titleblock.date" }, c with { Field = "var.A_1" }),
        };
        TitleBlocks.Validate(t).Should().BeEmpty();
    }

    private static byte[] Env(int version, string body) => Encoding.UTF8.GetBytes($"{{\"format\":\"lammecad.titleblock\",\"version\":{version},\"template\":{body}}}");

    [Fact]
    public void B3_envelope_refusals()
    {
        TitleBlocks.TryDecode(Env(3, "{}")).Error.Should().Contain("plus récente");
        TitleBlocks.TryDecode(Env(0, "{}")).IsOk.Should().BeFalse();
        TitleBlocks.TryDecode(new byte[300 * 1024]).Error.Should().Contain("volumineux");
        TitleBlocks.TryDecode(Array.Empty<byte>()).IsOk.Should().BeFalse();
        TitleBlocks.TryDecode(Encoding.UTF8.GetBytes("{\"format\":\"autre\",\"version\":1}")).IsOk.Should().BeFalse();
        TitleBlocks.TryDecode(Encoding.UTF8.GetBytes("[1,2]")).IsOk.Should().BeFalse();
        TitleBlocks.TryDecode(Encoding.UTF8.GetBytes("{\"format\":\"lammecad.titleblock\",\"version\":1}")).IsOk.Should().BeFalse();
        TitleBlocks.TryDecode(new byte[] { 0xFF, 0xFE, 0x00 }).IsOk.Should().BeFalse();
        TitleBlocks.TryDecode(Env(1, "{\"Id\":\"x\",\"Width\":1e999}")).IsOk.Should().BeFalse();
        TitleBlocks.TryDecode(Env(1, "null")).IsOk.Should().BeFalse();
    }

    [Fact]
    public void B3_deep_json_is_refused()
    {
        string deep = new string('[', 40) + new string(']', 40);
        TitleBlocks.TryDecode(Env(1, deep)).IsOk.Should().BeFalse();
    }

    [Fact]
    public void B3_more_than_256_KiB_is_refused()
    {
        TitleBlocks.TryDecode(new byte[TitleBlocks.MaxBytes + 1]).Error.Should().Contain("volumineux");
    }

    [Fact]
    public void B4_ten_thousand_mutations_never_throw()
    {
        var good = TitleBlocks.Encode(Ok);
        var rng = new Random(12345);
        int accepted = 0, refused = 0;
        for (int i = 0; i < 10_000; i++)
        {
            var m = (byte[])good.Clone();
            int n = 1 + rng.Next(3);
            for (int k = 0; k < n; k++) m[rng.Next(m.Length)] = (byte)rng.Next(256);
            var r = TitleBlocks.TryDecode(m);
            if (r.IsOk) { accepted++; TitleBlocks.Validate(r.Value!).Should().BeEmpty(); }
            else { refused++; r.Error.Should().NotBeNullOrEmpty(); }
        }
        (accepted + refused).Should().Be(10_000);
        refused.Should().BeGreaterThan(0);
        TitleBlocks.TryDecode(good).IsOk.Should().BeTrue();
    }

    [Fact]
    public void Entity_roundtrips_through_json_with_folio_properties()
    {
        var d = new TitleBlockDefinition { Id = EntityId.New(), Name = "Perso", Template = Ok };
        DomainJson.Deserialize(DomainJson.Serialize(d)).Should().Be(d);
        var f = new Folio { Id = EntityId.New(), Properties = ValueMap.Empty.With("var.X", "1") };
        DomainJson.Deserialize(DomainJson.Serialize(f)).Should().Be(f);
        DomainJson.Serialize(new Folio { Id = EntityId.New() }).Should().NotContain("Properties", "octets des projets existants inchangés");
        // fichier P13 : pas de champ Properties
        var old = DomainJson.Deserialize("{\"$kind\":\"folio\",\"Id\":\"" + EntityId.New() + "\",\"Name\":\"A\",\"Number\":1,\"Title\":\"\",\"Kind\":\"Multiwire\",\"Width\":420,\"Height\":297,\"Revision\":\"\",\"GridSpacing\":5,\"Columns\":20,\"Rows\":8}");
        ((Folio)old).Properties.Count.Should().Be(0);
    }
}
