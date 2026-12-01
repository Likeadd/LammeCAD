using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>Lot G armoire : position d'une porte dans l'armoire (« door.pos.N ») et décalage du centre de découpe (caractéristique d'article).</summary>
public class ArmoireLotGTests
{
    private static EntityId I(int n) => LayoutKit.Id(n);

    private static LayoutContext Ctx(IEnumerable<Entity> es, IArticleCatalog? articles = null) => LayoutContext.Create(es, LayoutKit.SymbolCatalog(), articles ?? new InMemoryArticleCatalog());

    private static LayoutView SpecialView(Enclosure enc, LayoutProjection p, int sheet = 1) =>
        new() { Id = I(500), FolioId = I(900), EnclosureId = enc.Id, Face = LayoutFace.Front, Sheet = sheet, Projection = p, ScaleDenominator = 1, Origin = new Point2(0, 0) };

    private static List<string> Texts(LayoutScene s) => s.Primitives.OfType<TextItem>().Select(t => t.Text).ToList();

    /// <summary>Armoire 600 × 800 à deux portes de 300 × 800 côte à côte (porte 2 en (300 ; 0)).</summary>
    private static Enclosure TwoDoors(bool positioned = true)
    {
        var enc = LayoutKit.Cabinet() with { Doors = 2 };
        enc = enc with { Attributes = enc.WithDoorSize(1, 300, 800) };
        enc = enc with { Attributes = enc.WithDoorSize(2, 300, 800) };
        return positioned ? enc with { Attributes = enc.WithDoorPosition(2, 300, 0) } : enc;
    }

    // ---------- attribut « door.pos.N » ----------

    [Fact]
    public void A_door_is_at_the_top_left_corner_by_default_and_at_its_own_position_from_an_attribute()
    {
        var enc = TwoDoors(positioned: false);
        enc.DoorPosition(2).Should().Be(new Point2(0, 0), "sans attribut : comportement antérieur");
        enc.HasOwnDoorPosition(2).Should().BeFalse();
        enc = enc with { Attributes = enc.WithDoorPosition(2, 300, 0) };
        enc.Error().Should().BeNull();
        enc.DoorPosition(2).Should().Be(new Point2(300, 0));
        enc.HasOwnDoorPosition(2).Should().BeTrue();
        enc.Attributes["door.pos.2"].Should().Be("300;0");
        enc.DoorPosition(1).Should().Be(new Point2(0, 0));
        enc.WithDoorPosition(2, 0, 0).ContainsKey("door.pos.2").Should().BeFalse("(0 ; 0) : attribut retiré");
        FluentActions.Invoking(() => enc.WithDoorPosition(0, 1, 1)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData("door.pos.1", "abc")]
    [InlineData("door.pos.1", "-1;0")]
    [InlineData("door.pos.1", "NaN;0")]
    [InlineData("door.pos.1", "1;2;3")]
    [InlineData("door.pos.1", "301;0")]       // 301 + 300 > 600
    [InlineData("door.pos.1", "0;1")]         // 1 + 800 > 800
    [InlineData("door.pos.3", "0;0")]         // porte inexistante
    [InlineData("door.pos.0", "0;0")]
    [InlineData("door.pos.x", "0;0")]
    public void A_hostile_or_overflowing_door_position_makes_the_enclosure_invalid(string key, string value)
    {
        var enc = TwoDoors(positioned: false);
        (enc with { Attributes = enc.Attributes.With(key, value) }).Error().Should().NotBeNull();
    }

    [Fact]
    public void A_door_with_the_enclosure_size_can_only_stay_at_the_origin()
    {
        var enc = LayoutKit.Cabinet();
        (enc with { Attributes = enc.WithDoorPosition(1, 1, 0) }).Error().Should().Contain("sort de l'armoire");
    }

    [Fact]
    public void Removing_doors_prunes_their_positions()
    {
        var enc = TwoDoors();
        var fewer = enc with { Doors = 1 };
        fewer.Error().Should().NotBeNull();
        var pruned = fewer with { Attributes = SheetLinks.Prune(fewer) };
        pruned.Error().Should().BeNull();
        pruned.Attributes.ContainsKey("door.pos.2").Should().BeFalse();
    }

    // ---------- vues ----------

    private static List<Entity> DoorScene(Enclosure enc)
    {
        var es = new List<Entity> { new ProjectInfo { Id = I(901) }, new Folio { Id = I(900), Number = 1, Kind = FolioKind.Layout }, enc,
            LayoutKit.Comp(1, "S1", LayoutKit.Contactor), LayoutKit.Comp(2, "S2", LayoutKit.Contactor) };
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 10, 20, new Dimensions(40, 40, 30), face: LayoutFace.Front));
        es.Add(LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 10, 20, new Dimensions(40, 40, 30), face: LayoutFace.Front) with { Sheet = 2 });
        return es;
    }

    /// <summary>Emprises des appareils de porte (40 × 40, profondeur 30) dessinées dans la vue, triées.</summary>
    private static List<Rect2> Boxes(LayoutScene s, double w, double h) =>
        s.Primitives.OfType<GraphicShape>().Where(g => g.Kind == ShapeKind.Rect).Select(g => Rect2.FromPoints(g.Points[0], g.Points[1]))
            .Where(r => Math.Abs(r.Width - w) < 1e-9 && Math.Abs(r.Height - h) < 1e-9).OrderBy(r => r.X).ThenBy(r => r.Y).ToList();

    [Fact]
    public void The_top_view_places_the_items_of_each_door_at_the_door_position()
    {
        var enc = TwoDoors();
        var scene = LayoutProjector.Project(SpecialView(enc, LayoutProjection.Top), Ctx(DoorScene(enc), LayoutKit.ArticleCatalog()));
        Boxes(scene, 40, 30).Select(r => r.X).Should().Equal(new[] { 10.0, 310.0 }, "porte 2 en (300 ; 0) : plus de superposition");
        Texts(scene).Should().Contain(new[] { "10", "310" }, "cotes de position depuis le bord gauche de l'armoire");

        var legacy = LayoutProjector.Project(SpecialView(TwoDoors(false), LayoutProjection.Top), Ctx(DoorScene(TwoDoors(false)), LayoutKit.ArticleCatalog()));
        Boxes(legacy, 40, 30).Select(r => r.X).Should().Equal(new[] { 10.0, 10.0 }, "sans attribut : dessin antérieur (portes superposées)");
    }

    [Fact]
    public void The_side_view_places_the_items_of_a_lower_door_at_its_height()
    {
        var enc = LayoutKit.Cabinet() with { Doors = 2 };
        enc = enc with { Attributes = enc.WithDoorSize(2, 600, 400) };
        enc = enc with { Attributes = enc.WithDoorPosition(2, 0, 400) };
        var boxes = Boxes(LayoutProjector.Project(SpecialView(enc, LayoutProjection.Left), Ctx(DoorScene(enc), LayoutKit.ArticleCatalog())), 30, 40);
        boxes.Select(r => r.Y).Should().Equal(new[] { 20.0, 420.0 });
        boxes.Should().OnlyContain(r => r.X == 220, "porte à l'avant : z de 220 à 250");
    }

    [Fact]
    public void The_face_view_and_the_drilling_plan_state_the_door_position_only_when_it_is_set()
    {
        var enc = TwoDoors();
        var ctx = Ctx(DoorScene(enc), LayoutKit.ArticleCatalog());
        var face = LayoutKit.View(500, enc, I(900), LayoutFace.Front, scale: 1, ox: 0, oy: 0) with { Sheet = 2 };
        var texts = LayoutProjector.Project(face, ctx).Primitives.OfType<TextItem>().ToList();
        var legend = texts.Single(t => t.Text.StartsWith("Porte 2 en (300 ; 0)", StringComparison.Ordinal));
        legend.Position.Y.Should().BeGreaterThan(800, "sous la vue");
        Texts(LayoutProjector.Project(face with { Sheet = 1 }, ctx)).Should().NotContain(t => t.StartsWith("Porte 1 en", StringComparison.Ordinal), "porte 1 sans attribut : dessin inchangé");
        Texts(LayoutProjector.Project(SpecialView(enc, LayoutProjection.Drilling, 2), ctx)).Should().Contain(t => t.StartsWith("Porte 2 en (300 ; 0)", StringComparison.Ordinal));
        Texts(LayoutProjector.Project(SpecialView(enc, LayoutProjection.Drilling, 1), ctx)).Should().NotContain(t => t.StartsWith("Porte 1 en", StringComparison.Ordinal));
    }

    [Fact]
    public void The_printed_and_dxf_drawing_carries_the_shifted_side_view()
    {
        var enc = TwoDoors();
        var es = DoorScene(enc);
        var top = SpecialView(enc, LayoutProjection.Top);
        es.Add(top);
        var ctx = Ctx(es, LayoutKit.ArticleCatalog());
        var folio = es.OfType<Folio>().Single();
        var drawing = FolioDrawingBuilder.Build(folio, es, LayoutKit.SymbolCatalog(), new DrawingInputs(null, null, ctx, 1, TitleBlocks.Standard, null));
        var screen = LayoutProjector.Project(top, ctx).Primitives.OfType<TextItem>().Select(t => t.Text).ToList();
        drawing.Items.OfType<DrawText>().Select(t => t.Text).Should().Contain(screen.Where(t => t == "310"), "PDF, DXF et impression partagent la projection de l'écran");
    }

    // ---------- plan de perçage : position de porte et décalage de découpe ----------

    private static InMemoryArticleCatalog DrillCatalog(string? offset) => new(new[]
    {
        new Article
        {
            Reference = "DEMO-HMI", Designation = "IHM fictive", Size = new Dimensions(100, 150, 40),
            Characteristics = offset == null ? ValueMap.Empty.With("Découpe", "92 x 138") : ValueMap.Empty.With("Découpe", "92 x 138").With("Décalage découpe", offset),
        },
    });

    private static List<Entity> DrillScene(Enclosure enc, Rotation90 rotation = Rotation90.R0, int sheet = 1) =>
        new() { new ProjectInfo { Id = I(900) }, enc, LayoutKit.Comp(1, "H1", "DEMO-HMI"),
            LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 50, 100, new Dimensions(100, 150, 40), face: LayoutFace.Front, rotation: rotation) with { Sheet = sheet } };

    [Fact]
    public void A_drilling_row_carries_the_door_position_and_the_centre_in_the_enclosure()
    {
        var enc = TwoDoors();
        var row = DoorDrilling.Compute(Ctx(DrillScene(enc, sheet: 2), DrillCatalog(null))).Rows.Single();
        row.Center.Should().Be(new Point2(100, 175), "centre sur la porte : inchangé");
        row.DoorPosition.Should().Be(new Point2(300, 0));
        row.EnclosureCenter.Should().Be(new Point2(400, 175));
        row.OutsideDoor.Should().BeFalse();
    }

    [Theory]
    [InlineData(Rotation90.R0, 110, 180)]       // (10 ; 5)
    [InlineData(Rotation90.R90, 120, 160)]      // (-5 ; 10) autour du centre (125 ; 150)
    [InlineData(Rotation90.R180, 90, 170)]      // (-10 ; -5)
    [InlineData(Rotation90.R270, 130, 140)]     // (5 ; -10) autour du centre (125 ; 150)
    public void A_cutout_offset_from_the_article_shifts_the_centre_and_turns_with_the_device(Rotation90 rotation, double cx, double cy)
    {
        var row = DoorDrilling.Compute(Ctx(DrillScene(LayoutKit.Cabinet(), rotation), DrillCatalog("10;5"))).Rows.Single();
        row.Status.Should().Be(DrillingStatus.Known);
        row.Center.Should().Be(new Point2(cx, cy));
        row.Detail.Should().Contain("Décalage découpe = 10;5");
    }

    [Fact]
    public void Without_offset_the_centre_stays_the_footprint_centre_and_an_unreadable_offset_is_reported()
    {
        DoorDrilling.Compute(Ctx(DrillScene(LayoutKit.Cabinet()), DrillCatalog(null))).Rows.Single().Center.Should().Be(new Point2(100, 175));
        var bad = DoorDrilling.Compute(Ctx(DrillScene(LayoutKit.Cabinet()), DrillCatalog("dix"))).Rows.Single();
        bad.Status.Should().Be(DrillingStatus.Unreadable, "un décalage illisible n'est jamais ignoré en silence");
        bad.Detail.Should().Contain("Décalage découpe illisible");
        bad.Shape.Should().BeNull();
    }

    [Theory]
    [InlineData("10;5", true)]
    [InlineData(" -2,5 ; 4 ", true)]
    [InlineData("10", false)]
    [InlineData("a;b", false)]
    [InlineData("1e9;0", false)]
    [InlineData("Infinity;0", false)]
    public void Cutout_offsets_are_parsed_strictly(string raw, bool ok)
    {
        DoorDrilling.TryParseOffset(raw, out _, out _).Should().Be(ok);
    }

    [Fact]
    public void An_offset_pushing_the_cutout_off_the_door_is_flagged()
    {
        var enc = LayoutKit.Cabinet();
        enc = enc with { Attributes = enc.WithDoorSize(1, 200, 800) };
        DoorDrilling.Compute(Ctx(DrillScene(enc), DrillCatalog(null))).Rows.Single().OutsideDoor.Should().BeFalse("100 + 46 ≤ 200");
        DoorDrilling.Compute(Ctx(DrillScene(enc), DrillCatalog("60;0"))).Rows.Single().OutsideDoor.Should().BeTrue("160 + 46 > 200");
    }
}
