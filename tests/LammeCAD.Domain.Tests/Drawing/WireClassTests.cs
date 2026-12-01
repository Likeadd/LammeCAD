using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Wiring;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

/// <summary>Classes de conducteurs : aspect sur papier (couleur, épaisseur, trait), surcharges du projet, fils sans classe inchangés.</summary>
public class WireClassTests
{
    private static Wire W(Folio f, string cls) =>
        new() { Id = EntityId.New(), FolioId = f.Id, Points = ValueList.Of(new Point2(10, 10), new Point2(10, 50)), Class = cls };

    private static DrawPolyline WireLine(FolioDrawing d, Wire w) =>
        d.Items.OfType<DrawPolyline>().Single(p => p.Points.SequenceEqual(w.Points) && !p.Closed);

    [Fact]
    public void Paper_wires_take_the_class_style_and_unclassed_wires_keep_the_historic_style()
    {
        var f = new Folio { Id = EntityId.New(), Name = "1", Number = 1 };
        var info = new ProjectInfo { Id = EntityId.New(), Name = "p" };
        var none = W(f, "");
        var ac = W(f, "control-ac") with { Points = ValueList.Of(new Point2(20, 10), new Point2(20, 50)) };
        var pe = W(f, "pe") with { Points = ValueList.Of(new Point2(30, 10), new Point2(30, 50)) };
        var future = W(f, "plasma") with { Points = ValueList.Of(new Point2(40, 10), new Point2(40, 50)) };
        var d = FolioDrawingBuilder.Build(f, new List<Entity> { info, f, none, ac, pe, future }, new InMemorySymbolCatalog(), new DrawingInputs(null, null, null, 1, TitleBlocks.Standard));

        WireLine(d, none).Color.Should().Be(DrawPlacement.WireColor);
        var acClass = WireClasses.Defaults.Single(c => c.Id == "control-ac");
        WireLine(d, ac).Color.Should().Be(acClass.DisplayColor);
        WireLine(d, ac).Width.Should().Be(acClass.Width);
        WireLine(d, pe).Dash.Should().Be(DashStyle.Dash, "PE en tirets");
        WireLine(d, future).Color.Should().Be(DrawPlacement.WireColor, "classe inconnue (fichier plus récent) : aspect historique");
    }

    [Fact]
    public void Project_overrides_are_read_one_by_one_and_bad_values_are_ignored()
    {
        var info = new ProjectInfo
        {
            Id = EntityId.New(), Name = "p",
            Settings = ValueMap.Empty.With("wire.class.control-dc.color", "#00FF00").With("wire.class.control-dc.width", "0.6")
                .With("wire.class.power.color", "rouge").With("wire.class.power.width", "9").With("wire.class.pe.dash", "DashDot"),
        };
        var classes = WireClasses.Of(info);
        WireClasses.Find(classes, "control-dc")!.Should().Match<WireClass>(c => c.DisplayColor == 0xFF00FF00 && c.Width == 0.6);
        WireClasses.Find(classes, "power").Should().Be(WireClasses.Defaults[0], "valeurs illisibles ou hors bornes ignorées");
        WireClasses.Find(classes, "pe")!.Dash.Should().Be(DashStyle.DashDot);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("control-ac", true)]
    [InlineData("Control", false)]
    [InlineData("a b", false)]
    [InlineData("0123456789012345678901234567890123", false)]
    public void Class_ids_are_short_lowercase_slugs(string id, bool ok) => WireClasses.IsValidId(id).Should().Be(ok);
}
