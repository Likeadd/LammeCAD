using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>Lot H armoire : chevauchement de portes (anomalie, jamais un refus de chargement) et contour des portes dans les vues de côté et de dessus.</summary>
public class ArmoireLotHTests
{
    private static EntityId I(int n) => LayoutKit.Id(n);

    private static LayoutContext Ctx(IEnumerable<Entity> es) => LayoutContext.Create(es, LayoutKit.SymbolCatalog(), new InMemoryArticleCatalog());

    private static Enclosure Doors(params (int N, double W, double H, double X, double Y)[] doors)
    {
        var enc = LayoutKit.Cabinet() with { Doors = doors.Length };
        foreach (var d in doors)
        {
            enc = enc with { Attributes = enc.WithDoorSize(d.N, d.W, d.H) };
            enc = enc with { Attributes = enc.WithDoorPosition(d.N, d.X, d.Y) };
        }
        return enc;
    }

    [Fact]
    public void Overlapping_placed_doors_are_listed_and_touching_or_unplaced_ones_are_not()
    {
        var touching = Doors((1, 300, 800, 0, 0), (2, 300, 800, 300, 0));
        touching.Error().Should().BeNull();
        touching.DoorOverlaps().Should().BeEmpty("bords qui se touchent");

        var overlap = Doors((1, 400, 800, 0, 0), (2, 300, 800, 300, 0));
        overlap.Error().Should().BeNull("un recouvrement ne rend jamais l'armoire illisible");
        var o = overlap.DoorOverlaps().Should().ContainSingle().Which;
        (o.A, o.B, o.Width, o.Height).Should().Be((1, 2, 100.0, 800.0));

        var legacy = LayoutKit.Cabinet() with { Doors = 3 };
        legacy.DoorOverlaps().Should().BeEmpty("portes sans attribut : comportement antérieur, non contrôlées");
        var oneSized = legacy with { Attributes = legacy.WithDoorSize(2, 300, 300) };
        oneSized.DoorOverlaps().Should().BeEmpty("une seule porte placée : rien à recouvrir");
    }

    [Fact]
    public void The_layout_check_reports_door_overlap_per_enclosure_without_other_issue()
    {
        var enc = Doors((1, 400, 800, 0, 0), (2, 300, 800, 300, 0));
        var es = new List<Entity> { new ProjectInfo { Id = I(901) }, new Folio { Id = I(900), Number = 1, Kind = FolioKind.Layout }, enc };
        var issue = LayoutChecker.Check(Ctx(es)).Issues.Should().ContainSingle().Which;
        issue.Kind.Should().Be(LayoutIssueKind.DoorOverlap);
        issue.Subject.Should().Be(enc.Id);
        issue.Detail.Should().Contain("porte 1").And.Contain("porte 2");
        LayoutTable.LabelOf(LayoutIssueKind.DoorOverlap).Should().NotBe(nameof(LayoutIssueKind.DoorOverlap));
        LayoutChecker.Check(Ctx(es), enc.Id).Issues.Should().HaveCount(1);
        LayoutChecker.Check(Ctx(es), I(12345)).Issues.Should().BeEmpty();

        var apart = Doors((1, 300, 800, 0, 0), (2, 300, 800, 300, 0));
        LayoutChecker.Check(Ctx(new List<Entity> { new ProjectInfo { Id = I(901) }, new Folio { Id = I(900), Number = 1, Kind = FolioKind.Layout }, apart })).Issues.Should().BeEmpty();
    }

    private static LayoutView Special(Enclosure enc, LayoutProjection p) =>
        new() { Id = I(500), FolioId = I(900), EnclosureId = enc.Id, Face = LayoutFace.Front, Sheet = 1, Projection = p, ScaleDenominator = 1, Origin = new Point2(0, 0) };

    private static List<GraphicShape> DoorLines(LayoutScene s) =>
        s.Primitives.OfType<GraphicShape>().Where(g => g.Kind == ShapeKind.Line && g.Stroke.Width == 0.5).ToList();

    [Fact]
    public void Side_and_top_views_outline_each_placed_door_and_nothing_else_for_a_full_size_door()
    {
        var none = LayoutKit.Cabinet();
        var emptyCtx = Ctx(new List<Entity> { new ProjectInfo { Id = I(901) }, new Folio { Id = I(900), Number = 1, Kind = FolioKind.Layout }, none });
        foreach (var p in new[] { LayoutProjection.Left, LayoutProjection.Right, LayoutProjection.Top })
            DoorLines(LayoutProjector.Project(Special(none, p), emptyCtx)).Should().BeEmpty("une porte à la taille de l'armoire : rendu inchangé");

        var enc = Doors((1, 600, 400, 0, 0), (2, 600, 400, 0, 400));
        var ctx = Ctx(new List<Entity> { new ProjectInfo { Id = I(901) }, new Folio { Id = I(900), Number = 1, Kind = FolioKind.Layout }, enc });
        var left = LayoutProjector.Project(Special(enc, LayoutProjection.Left), ctx);
        var main = DoorLines(left).OrderBy(g => g.Points[0].Y).ToList();
        main.Should().HaveCount(2);
        main.Select(g => (g.Points[0].X, g.Points[0].Y, g.Points[1].X, g.Points[1].Y)).Should().Equal(
            (enc.Depth, 0.0, enc.Depth, 400.0), (enc.Depth, 400.0, enc.Depth, 800.0));
        left.Primitives.OfType<TextItem>().Select(t => t.Text).Should().Contain(new[] { "P1", "P2" });

        var wide = Doors((1, 300, 800, 0, 0), (2, 300, 800, 300, 0));
        var top = LayoutProjector.Project(Special(wide, LayoutProjection.Top), Ctx(new List<Entity> { new ProjectInfo { Id = I(901) }, new Folio { Id = I(900), Number = 1, Kind = FolioKind.Layout }, wide }));
        var topMain = DoorLines(top).OrderBy(g => g.Points[0].X).ToList();
        topMain.Select(g => (g.Points[0].X, g.Points[1].X)).Should().Equal((0.0, 300.0), (300.0, 600.0));
        topMain.Should().OnlyContain(g => g.Points[0].Y == g.Points[1].Y);
    }
}
