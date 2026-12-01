using FluentAssertions;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Domain.Tests.Drawing;

public class FolioDrawingTests
{
    private static readonly SymbolDefinition Arcy = new()
    {
        Key = "t.arc", Role = SymbolRole.Generic,
        Primitives = ValueList.Of(
            new SymbolPrimitive { Kind = PrimitiveKind.Arc, Points = ValueList.Of(new Point2(0, 0)), Radius = 5, Start = 0, Sweep = 90 },
            new SymbolPrimitive { Kind = PrimitiveKind.Line, Points = ValueList.Of(new Point2(-5, 0), new Point2(5, 0)) },
            new SymbolPrimitive { Kind = PrimitiveKind.Text, Points = ValueList.Of(new Point2(1, 1)), Text = "T", TextHeight = 2.5 }),
        ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5), Label = "A1" }),
    };

    private static readonly InMemorySymbolCatalog Lib = new(new[] { Arcy });
    private static DrawingInputs Inputs(int n = 1, TitleBlockTemplate? t = null) => new(null, null, null, n, t ?? TitleBlocks.Standard);

    private static (Folio F, List<Entity> Es) Scene()
    {
        var f = new Folio { Id = EntityId.New(), Name = "Schéma", Number = 3, Title = "Puissance" };
        var es = new List<Entity>
        {
            new ProjectInfo { Id = EntityId.New(), Name = "Projet", Client = "Client" }, f,
            new SymbolInstance { Id = EntityId.New(), FolioId = f.Id, SymbolKey = "t.arc", Position = new Point2(100, 100), Tag = "K1", ZOrder = 1 },
            new SymbolInstance { Id = EntityId.New(), FolioId = f.Id, SymbolKey = "t.arc", Position = new Point2(150, 100), Rotation = Rotation90.R270, Mirror = true, ZOrder = 2 },
            new Wire { Id = EntityId.New(), FolioId = f.Id, Points = ValueList.Of(new Point2(10, 10), new Point2(10, 50), new Point2(60, 50)), Number = "101" },
            new TextItem { Id = EntityId.New(), FolioId = f.Id, Position = new Point2(40, 40), Text = "a\nb", Height = 3.5 },
            new GraphicShape { Id = EntityId.New(), FolioId = f.Id, Kind = ShapeKind.Rect, Points = ValueList.Of(new Point2(5, 5), new Point2(25, 15)), Filled = true, Stroke = new Stroke(0.5, 0xFFFF0000, DashStyle.Dash), Layer = "Câbles" },
        };
        return (f, es);
    }

    [Fact]
    public void Invariant7_build_is_identical_for_any_permutation_and_modifies_no_entity()
    {
        var (f, es) = Scene();
        var snapshot = es.ToList();
        var reference = FolioDrawingBuilder.Build(f, es, Lib, Inputs());
        var rnd = new Random(7);
        for (int i = 0; i < 10; i++)
            FolioDrawingBuilder.Build(f, es.OrderBy(_ => rnd.Next()).ToList(), Lib, Inputs()).Should().Be(reference);
        es.Should().Equal(snapshot);
    }

    [Fact]
    public void Content_has_frame_title_block_wire_number_tag_pin_label_and_split_text()
    {
        var (f, es) = Scene();
        var d = FolioDrawingBuilder.Build(f, es, Lib, Inputs());
        var texts = d.Items.OfType<DrawText>().ToList();
        texts.Select(t => t.Text).Should().Contain(new[] { "101", "K1", "A1", "a", "b", "Projet", "Puissance", "3", "-", "Client : Client" });
        texts.Single(t => t.Text == "a").Position.Y.Should().BeLessThan(texts.Single(t => t.Text == "b").Position.Y);
        texts.Where(t => t.Layer == DrawPlacement.LayerWireNumber).Should().ContainSingle();
        d.Items.Select(i => i.Layer).Distinct().Should().Contain(new[] { "VC_FRAME", "VC_TITLEBLOCK", "VC_WIRENUM", "0", "Câbles" });
        d.Items.Should().OnlyContain(i => double.IsFinite(i.Width));
        d.Width.Should().Be(420);
    }

    [Fact]
    public void Wire_number_sits_above_a_horizontal_longest_segment_and_right_of_a_vertical_one()
    {
        var (f, es) = Scene();
        var d = FolioDrawingBuilder.Build(f, es, Lib, Inputs());
        var n = d.Items.OfType<DrawText>().Single(t => t.Layer == "VC_WIRENUM");
        // plus long segment : (10,50)-(60,50), horizontal : centré au-dessus
        (n.Position.X, n.Position.Y, n.Anchor).Should().Be((35.0, 49.2, TextAnchor.BottomCenter));
    }

    [Fact]
    public void Arcs_under_mirror_and_rotation_get_transformed_center_reversed_sweep_and_rotated_start()
    {
        var (f, es) = Scene();
        var d = FolioDrawingBuilder.Build(f, es, Lib, Inputs());
        var arcs = d.Items.OfType<DrawArc>().OrderBy(a => a.Center.X).ToList();
        arcs[0].Should().Match<DrawArc>(a => a.StartDeg == 0 && a.SweepDeg == 90 && a.Center == new Point2(100, 100));
        arcs[1].Should().Match<DrawArc>(a => a.StartDeg == 180 + 270 && a.SweepDeg == -90 && a.Center == new Point2(150, 100));
    }

    [Fact]
    public void Filled_shape_gives_a_translucent_fill_then_a_dashed_outline_on_the_entity_layer()
    {
        var (f, es) = Scene();
        var d = FolioDrawingBuilder.Build(f, es, Lib, Inputs());
        var poly = d.Items.OfType<DrawPolyline>().Where(p => p.Layer == "Câbles").ToList();
        poly.Should().HaveCount(2);
        poly[0].Filled.Should().BeTrue();
        poly[0].Color.Should().Be(0x5AFF0000u);
        poly[1].Should().Match<DrawPolyline>(p => !p.Filled && p.Closed && p.Dash == DashStyle.Dash && p.Width == 0.5);
    }

    [Fact]
    public void Standard_title_block_matches_the_historic_geometry()
    {
        var (f, es) = Scene();
        var d = FolioDrawingBuilder.Build(f, es, Lib, Inputs());
        var tb = d.Items.Where(i => i.Layer == "VC_TITLEBLOCK").ToList();
        double x = 420 - 15 - 180, y = 297 - 15 - 28;
        tb.OfType<DrawPolyline>().Single().Points.Should().Equal(new Point2(x, y), new Point2(x + 180, y), new Point2(x + 180, y + 28), new Point2(x, y + 28));
        tb.OfType<DrawLine>().Select(l => (l.A, l.B)).Should().Equal(
            (new Point2(x, y + 9), new Point2(x + 180, y + 9)), (new Point2(x + 120, y), new Point2(x + 120, y + 28)), (new Point2(x + 150, y + 9), new Point2(x + 150, y + 28)));
        var t = tb.OfType<DrawText>().GroupBy(t => t.Text).ToDictionary(g => g.Key, g => g.First());
        t["Projet"].Position.Should().Be(new Point2(x + 1.5, y + 3));
        t["Projet"].Height.Should().Be(2.2);
        t["Puissance"].Should().Match<DrawText>(a => a.Bold && a.Height == 5 && a.Position == new Point2(x + 3, y + 22));
        t["3"].Anchor.Should().Be(TextAnchor.BottomCenter);
    }

    [Fact]
    public void Extended_title_block_adds_a_row_with_drawn_by_and_folio_n_of_N()
    {
        var (f, es) = Scene();
        var info = (ProjectInfo)es[0];
        es[0] = info with { Settings = ValueMap.Empty.With("titleblock.drawnBy", "Dupont").With("titleblock.template", "extended") };
        TitleBlocks.Resolve((ProjectInfo)es[0]).Id.Should().Be("extended");
        var d = FolioDrawingBuilder.Build(f, es, Lib, Inputs(12, TitleBlocks.Extended));
        var texts = d.Items.Where(i => i.Layer == "VC_TITLEBLOCK").OfType<DrawText>().ToList();
        double x = 420 - 15 - 180, y = 297 - 15 - 40;
        texts.Single(t => t.Text == "Dessiné").Position.Should().Be(new Point2(x + 1.5, y + 31));
        texts.Single(t => t.Text == "Dupont").Position.Should().Be(new Point2(x + 3, y + 37));
        texts.Single(t => t.Text == "Folio 3/12").Position.Should().Be(new Point2(x + 136.5, y + 37));
        TitleBlocks.Resolve(null).Id.Should().Be("standard");
        TitleBlocks.Resolve(info with { Settings = ValueMap.Empty.With("titleblock.template", "???") }).Id.Should().Be("standard");
    }

    [Fact]
    public void Long_title_is_truncated_to_max_chars_with_an_ellipsis()
    {
        var (f, es) = Scene();
        f = f with { Title = new string('x', 40) };
        es[1] = f;
        var d = FolioDrawingBuilder.Build(f, es, Lib, Inputs());
        d.Items.OfType<DrawText>().Should().Contain(t => t.Text == new string('x', 23) + "…");
        TitleBlocks.Fit("abc", 3).Should().Be("abc");
    }

    [Fact]
    public void Empty_folio_still_has_frame_and_title_block_and_no_junctions_without_potentials()
    {
        var f = new Folio { Id = EntityId.New() };
        var d = FolioDrawingBuilder.Build(f, new Entity[] { f }, Lib, Inputs());
        d.Items.Select(i => i.Layer).Distinct().Should().BeEquivalentTo("VC_FRAME", "VC_TITLEBLOCK");
        d.Items.Should().NotBeEmpty();
    }

    [Fact]
    public void Texts_never_contain_control_characters()
    {
        var (f, es) = Scene();
        es.Add(new TextItem { Id = EntityId.New(), FolioId = f.Id, Position = new Point2(1, 1), Text = "x\u0001y\r\n\u0085z\t", Height = 2 });
        var d = FolioDrawingBuilder.Build(f, es, Lib, Inputs());
        d.Items.OfType<DrawText>().Should().OnlyContain(t => !t.Text.Any(char.IsControl) && t.Text.Length > 0);
    }

    [Fact]
    public void Rotated_text_baseline_follows_the_angle()
    {
        var t = new TextItem { Id = EntityId.New(), FolioId = EntityId.New(), Position = new Point2(10, 10), Text = "ab", Height = 4, Angle = 90 };
        var p = DrawPlacement.TextLinePoint(t, 0);
        // dy = -0,2 h = -0,8 ; rotation 90° : (dx, dy) -> (-dy, dx)
        p.X.Should().BeApproximately(10.8, 1e-9);
    }
}
