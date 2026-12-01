using FluentAssertions;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Tagging;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

/// <summary>P19/a : placement des numéros de bornes et tableau des contacts sous les bobines (source unique écran / papier).</summary>
public class DrawPlacementSymbolTextTests
{
    private static readonly Rect2 Coil = new(-6, -10, 12, 20);
    private static GridLocation At(int folio, int column) => new(default, folio, column, 1);
    private static ContactEntry Contact(ContactKind k, GridLocation l, params string[] pins) => new(EntityId.New(), k, ValueList.Of(pins), l);
    private static CoilEntry Entry(params ContactEntry[] contacts) => new(EntityId.New(), "KM1", EntityId.New(), At(1, 2), ValueList.Of(contacts), null);

    [Fact]
    public void Text_sizes_are_those_of_a_readable_folio()
    {
        DrawPlacement.TagHeight.Should().Be(3.5);
        DrawPlacement.PinLabelHeight.Should().Be(2.5);
        DrawPlacement.SmallHeight.Should().Be(2.5);
    }

    [Fact]
    public void Pin_label_sits_beside_the_lead_never_on_it()
    {
        DrawPlacement.PinLabelAnchor(Coil, new Point2(0, -10), "A1", false).Should().Be(new Point2(0.7, -7.2), "borne haute : à droite du conducteur, sous l'extrémité");
        DrawPlacement.PinLabelAnchor(Coil, new Point2(0, 10), "A2", false).Should().Be(new Point2(0.7, 9.5), "borne basse : à droite, au-dessus de l'extrémité");
        var mirrored = DrawPlacement.PinLabelAnchor(Coil, new Point2(0, -10), "A1", true);
        mirrored.Should().Be(new Point2(-0.7, -7.2), "miroir : le point local est miroité pour rester à droite à l'écran");

        var box = new Rect2(-10, -5, 20, 10);
        var right = DrawPlacement.PinLabelAnchor(box, new Point2(10, 0), "L", false);
        right.X.Should().BeApproximately(10 - 0.7 - 1.5, 1e-9, "borne latérale droite : texte côté intérieur, fini avant le conducteur");
        right.Y.Should().Be(-0.5);
        DrawPlacement.PinLabelAnchor(box, new Point2(10, 0), "L", true).X.Should().BeApproximately(9.3, 1e-9, "miroitée, elle passe à gauche à l'écran");
    }

    [Fact]
    public void Coil_table_has_one_aligned_row_per_contact_and_one_row_per_power_pole()
    {
        var e = Entry(
            Contact(ContactKind.NormallyOpen, At(3, 5), "13", "14"),
            Contact(ContactKind.Power, At(2, 4), "1", "2", "3", "4", "5", "6"),
            Contact(ContactKind.NormallyClosed, At(3, 5), "21", "22"),
            Contact(ContactKind.Changeover, At(3, 7), "11", "12", "14"));
        var t = DrawPlacement.CoilXrefs(e, Coil);

        var left = t.Texts.Where(c => c.AlignRight).ToList();
        left.Select(c => c.Text).Should().Equal("13", "1", "3", "5", "21", "11");
        left.Select(c => c.Position.X).Distinct().Should().ContainSingle("colonne des premières bornes alignée à droite");
        var rest = t.Texts.Where(c => !c.AlignRight).ToList();
        rest.Where(c => c.Text.StartsWith('/')).Select(c => c.Text).Should().Equal("/3.5", "/2.4", "/2.4", "/2.4", "/3.5", "/3.7");
        rest.Where(c => c.Text.StartsWith('/')).Select(c => c.Position.X).Distinct().Should().ContainSingle("colonne des emplacements alignée");
        rest.Where(c => !c.Text.StartsWith('/')).Select(c => c.Text).Should().Equal("14", "2", "4", "6", "22", "12/14");
        rest.Where(c => !c.Text.StartsWith('/')).Select(c => c.Position.X).Distinct().Should().ContainSingle();

        var ys = left.Select(c => c.Position.Y).ToList();
        ys[0].Should().BeGreaterThan(Coil.Bottom);
        ys.Zip(ys.Skip(1), (a, b) => b - a).Should().AllSatisfy(d => d.Should().BeApproximately(DrawPlacement.XrefRowPitch, 1e-9));
        t.Texts.Should().AllSatisfy(c => c.Position.X.Should().BeGreaterThan(Coil.Center.X, "tableau à droite de l'axe : le fil issu de A2 n'est pas recouvert"));
        t.Lines.Should().HaveCount(3 + (3 * 3) + 4 + 5, "pictogrammes NO (3 traits), 3 pôles (3), NF (4), inverseur (5)");
    }

    [Fact]
    public void Coil_table_is_capped_with_an_ellipsis()
    {
        var contacts = Enumerable.Range(0, DrawPlacement.MaxXrefLines + 3).Select(_ => Contact(ContactKind.NormallyOpen, At(1, 1), "13", "14")).ToArray();
        var t = DrawPlacement.CoilXrefs(Entry(contacts), Coil);
        t.Texts.Count(c => c.Text.StartsWith('/')).Should().Be(DrawPlacement.MaxXrefLines);
        t.Texts.Last().Text.Should().Be("…");
    }

    [Fact]
    public void Contact_without_pins_shows_its_location_only()
    {
        var t = DrawPlacement.CoilXrefs(Entry(Contact(ContactKind.NormallyOpen, At(4, 9))), Coil);
        t.Texts.Select(c => c.Text).Should().Equal("/4.9");
        t.Lines.Should().BeEmpty();
    }

    [Fact]
    public void Tag_is_vertically_centred_left_of_the_symbol_and_the_contact_location_sits_under_it()
    {
        var tag = DrawPlacement.TagPosition(Coil);
        tag.X.Should().BeLessThan(Coil.X);
        tag.Y.Should().BeApproximately(Coil.Center.Y + (DrawPlacement.TagHeight * 0.35), 1e-9);
        var xref = DrawPlacement.ContactXrefPosition(Coil);
        xref.X.Should().Be(tag.X);
        xref.Y.Should().BeGreaterThan(tag.Y + DrawPlacement.SmallHeight);
    }
}
