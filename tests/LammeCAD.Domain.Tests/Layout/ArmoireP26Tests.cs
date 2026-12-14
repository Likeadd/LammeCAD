using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Cables;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>P26 armoire : plaques de tailles différentes, fil sans numéro, longueur entre plaques, vues de côté, perçage de porte, estimation thermique.</summary>
public class ArmoireP26Tests
{
    private static EntityId I(int n) => LayoutKit.Id(n);
    private static readonly EntityId Folio = I(2);

    private static InMemorySymbolCatalog Symbols() => new(new[]
    {
        new SymbolDefinition
        {
            Key = "d", Role = SymbolRole.Generic, FunctionLetter = "K",
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "2", Position = new Point2(0, 5) }),
        },
    });

    private static LayoutContext Ctx(IEnumerable<Entity> es, IArticleCatalog? articles = null) => LayoutContext.Create(es, Symbols(), articles ?? new InMemoryArticleCatalog());

    // ---------- 1. plaques de dimensions différentes ----------

    [Fact]
    public void A_plate_has_its_own_size_from_an_attribute_and_the_default_otherwise()
    {
        var enc = LayoutKit.Cabinet() with { Plates = 3 };
        enc = enc with { Attributes = enc.WithPlateSize(2, 400, 300) };
        enc.PlateSize(1).Should().Be((550, 750));
        enc.PlateSize(2).Should().Be((400, 300));
        enc.PlateSize(3).Should().Be((550, 750), "plaque sans attribut = dimensions de l'armoire");
        enc.FaceWidth(LayoutFace.MountingPlate, 2).Should().Be(400);
        enc.FaceHeight(LayoutFace.Front, 2).Should().Be(800, "la porte garde les dimensions de l'armoire");
        enc.Error().Should().BeNull();
        enc.WithPlateSize(2, 550, 750).ContainsKey("plate.size.2").Should().BeFalse("mêmes dimensions que la plaque 1 : attribut retiré");
    }

    [Theory]
    [InlineData("plate.size.2", "abc")]
    [InlineData("plate.size.2", "0;300")]
    [InlineData("plate.size.2", "400;NaN")]
    [InlineData("plate.size.2", "700;300")]       // plus large que l'armoire
    [InlineData("plate.size.5", "400;300")]       // plaque inexistante
    [InlineData("plate.size.x", "400;300")]
    public void A_hostile_plate_size_attribute_makes_the_enclosure_invalid(string key, string value)
    {
        var enc = LayoutKit.Cabinet() with { Plates = 2, Attributes = ValueMap.Empty.With(key, value) };
        enc.Error().Should().NotBeNull();
    }

    [Fact]
    public void The_checker_uses_the_size_of_the_plate_carrying_the_item()
    {
        var enc = LayoutKit.Cabinet(minGap: 0, edgeMargin: 0) with { Plates = 2 };
        enc = enc with { Attributes = enc.WithPlateSize(2, 400, 300) };
        var c1 = LayoutKit.Comp(1, "K1", LayoutKit.Contactor);
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, enc, c1,
            LayoutKit.Item(31, enc, LayoutItemKind.Device, c1.Id, 380, 100, new Dimensions(45, 80, 50)) with { Sheet = 2 } };
        LayoutChecker.Check(Ctx(es), null).Issues.Should().ContainSingle(i => i.Kind == LayoutIssueKind.OutsideFace).Which.Detail.Should().Be("25,0");
        // même position sur la plaque 1 (550 de large) : à l'intérieur
        es[3] = ((LayoutItem)es[3]) with { Sheet = 1 };
        LayoutChecker.Check(Ctx(es), null).Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.OutsideFace);
    }

    // ---------- 2. fil sans numéro ----------

    private static Wire W(int id, string? number, params (double X, double Y)[] p) =>
        new() { Id = I(id), FolioId = Folio, Number = number, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

    /// <summary>K1 (120 ; 140), K2 (225 ; 140), K3 (220 ; 330), goulotte x 50-450 y 200-240 ; fils K1–K2 et K2–K3 <b>sans numéro</b>.</summary>
    private static List<Entity> UnnumberedScene(Func<LayoutItem, LayoutItem>? duct = null)
    {
        var enc = LayoutKit.Cabinet();
        var d = LayoutKit.Item(40, enc, LayoutItemKind.Duct, null, 50, 200, new Dimensions(400, 40, 60), label: "G1");
        if (duct != null) d = duct(d);
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, new Folio { Id = Folio, Number = 1 }, enc, d };
        for (int k = 1; k <= 3; k++)
        {
            es.Add(new Component { Id = I(1000 + k), Tag = "K" + k });
            es.Add(new SymbolInstance { Id = I(10 + k), FolioId = Folio, SymbolKey = "d", Position = new Point2(50 * k, 50), ComponentId = I(1000 + k), Tag = "K" + k });
        }
        es.Add(W(21, null, (50, 55), (50, 70), (100, 70), (100, 55)));
        es.Add(W(22, "", (100, 45), (100, 30), (150, 30), (150, 45)));
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 100, new Dimensions(40, 80, 50)));
        es.Add(LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 200, 100, new Dimensions(50, 80, 50)));
        es.Add(LayoutKit.Item(33, enc, LayoutItemKind.Device, I(1003), 200, 300, new Dimensions(40, 60, 50)));
        return es;
    }

    private static (LayoutContext Ctx, ConnectionReport Conn) Build(List<Entity> es)
    {
        var symbols = Symbols();
        var pot = new PotentialEngine(symbols).Compute(es.OfType<FolioEntity>());
        return (Ctx(es), ConnectionLists.Build(es, symbols, pot));
    }

    [Fact]
    public void An_unnumbered_wire_is_attached_by_its_link_identifier()
    {
        var (ctx0, conn0) = Build(UnnumberedScene());
        var before = WireLengths.Estimate(ctx0, conn0, 0).Rows;
        var k1k2 = before.Single(r => r.From == "K1:2");
        k1k2.WireKey.Should().StartWith("@", "fil sans numéro : identifiant de liaison");
        k1k2.ViaDucts.Should().Be(1, "routage automatique par la goulotte la plus proche");
        DuctWires.NumberError(k1k2.WireKey).Should().BeNull();

        var es = UnnumberedScene(d => d with { Attributes = DuctWires.WithAttached(d.Attributes, new[] { k1k2.WireKey }) });
        var (ctx, conn) = Build(es);
        var after = WireLengths.Estimate(ctx, conn, 0).Rows.Single(r => r.From == "K1:2");
        after.ViaDucts.Should().Be(1, "le fil sans numéro suit la goulotte à laquelle il est rattaché");
        after.Estimated.Should().BeTrue();
        DuctFill.Compute(ctx, conn, new DuctFillSettings()).Of(I(40))!.Wires.Should().Be(2, "K1–K2 par rattachement, K2–K3 par le routage automatique");
    }

    [Fact]
    public void The_key_is_the_number_when_there_is_one_and_stable_whatever_the_end_order()
    {
        var a = new NodeRef(I(11), "2");
        var b = new NodeRef(I(12), "2");
        DuctWires.KeyOf(" A1 ", a, b).Should().Be("A1");
        DuctWires.KeyOf("", a, b).Should().Be(DuctWires.KeyOf(null, b, a));
        DuctWires.KeyOf("", new NodeRef(I(11), "a;b"), b).Should().NotContain(";");
        DuctWires.NumberError(new string('x', 65)).Should().NotBeNull();
        DuctWires.NumberError("@" + new string('x', 150)).Should().BeNull();
        DuctWires.NumberError("@" + new string('x', 200)).Should().NotBeNull();
    }

    // ---------- 3. longueur entre plaques ----------

    [Fact]
    public void A_wire_between_two_plates_goes_through_the_link_points_and_is_estimated()
    {
        // K1 plaque 1 en (100 ; 100) 40 × 80 → centre (120 ; 140) ; K2 plaque 2 en (200 ; 100) 50 × 80 → centre (225 ; 140)
        var enc = LayoutKit.Cabinet() with { Plates = 2 };
        enc = enc with { Attributes = enc.WithPlateSize(2, 400, 300) };
        enc = enc with { Attributes = SheetLinks.With(enc, LayoutFace.MountingPlate, 1, new Point2(500, 50)) };
        enc = enc with { Attributes = SheetLinks.With(enc, LayoutFace.MountingPlate, 2, new Point2(350, 50)) };
        enc = enc with { Attributes = SheetLinks.WithGap(enc, 100) };
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, new Folio { Id = Folio, Number = 1 }, enc };
        for (int k = 1; k <= 2; k++)
        {
            es.Add(new Component { Id = I(1000 + k), Tag = "K" + k });
            es.Add(new SymbolInstance { Id = I(10 + k), FolioId = Folio, SymbolKey = "d", Position = new Point2(50 * k, 50), ComponentId = I(1000 + k), Tag = "K" + k });
        }
        es.Add(W(21, "A1", (50, 55), (50, 70), (100, 70), (100, 55)));
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 100, new Dimensions(40, 80, 50)));
        es.Add(LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 200, 100, new Dimensions(50, 80, 50)) with { Sheet = 2 });
        var (ctx, conn) = Build(es);
        var row = WireLengths.Estimate(ctx, conn, 10).Rows.Single(r => r.WireNumber == "A1");
        // |120 − 500| + |140 − 50| = 470 ; + 100 de passage ; + |350 − 225| + |50 − 140| = 215 ; + 2 × 10 de réserve
        row.Length.Should().Be(805);
        row.Reason.Should().Be(WireLengthReason.None);
        (row.ViaLink, row.Estimated, row.ViaDucts).Should().Be((true, true, 0));

        // sans point de liaison sur la plaque 2 : non calculable, jamais inventé
        var noLink = enc with { Attributes = SheetLinks.With(enc, LayoutFace.MountingPlate, 2, null) };
        es[2] = noLink;
        var (ctx2, conn2) = Build(es);
        var row2 = WireLengths.Estimate(ctx2, conn2, 10).Rows.Single(r => r.WireNumber == "A1");
        (row2.Length, row2.Reason).Should().Be(((double?)null, WireLengthReason.DifferentFaces));
    }

    [Fact]
    public void Link_points_are_read_defensively_and_written_on_the_face_only()
    {
        var enc = LayoutKit.Cabinet() with { Plates = 2 };
        SheetLinks.Get(enc with { Attributes = ValueMap.Empty.With("link.P.1", "x;y") }, LayoutFace.MountingPlate, 1).Should().BeNull();
        SheetLinks.Get(enc with { Attributes = ValueMap.Empty.With("link.P.1", "1;NaN") }, LayoutFace.MountingPlate, 1).Should().BeNull();
        SheetLinks.Gap(enc with { Attributes = ValueMap.Empty.With("link.gap", "-5") }).Should().Be(0);
        SheetLinks.Gap(enc with { Attributes = ValueMap.Empty.With("link.gap", "1e9") }).Should().Be(0);
        FluentActions.Invoking(() => SheetLinks.With(enc, LayoutFace.MountingPlate, 1, new Point2(9999, 0))).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => SheetLinks.WithGap(enc, double.NaN)).Should().Throw<ArgumentOutOfRangeException>();
    }

    // ---------- 4. vues de côté ----------

    private static (List<Entity> Entities, Enclosure Enc) SideScene()
    {
        var enc = LayoutKit.Cabinet();          // 600 × 800 × 250, plaque 550 × 750, profondeur utile 200
        var folio = new Folio { Id = I(900), Number = 1, Kind = FolioKind.Layout };
        var es = new List<Entity> { new ProjectInfo { Id = I(901) }, folio, enc };
        es.Add(LayoutKit.Comp(1, "K1", LayoutKit.Contactor));
        es.Add(LayoutKit.Comp(2, "K2", LayoutKit.NoSize));
        es.Add(LayoutKit.Comp(3, "H1", LayoutKit.Contactor));
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 100, new Dimensions(40, 80, 50)));                        // plaque, profondeur 50
        es.Add(LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 300, 100));                                                    // profondeur inconnue
        es.Add(LayoutKit.Item(33, enc, LayoutItemKind.Device, I(1003), 10, 20, new Dimensions(40, 40, 30), face: LayoutFace.Front));  // porte, profondeur 30
        return (es, enc);
    }

    private static LayoutView SideView(Enclosure enc, LayoutProjection p) =>
        new() { Id = I(500), FolioId = I(900), EnclosureId = enc.Id, Face = LayoutFace.Front, Projection = p, ScaleDenominator = 1, Origin = new Point2(0, 0) };

    private static List<(Point2 A, Point2 B)> Rects(LayoutScene s) =>
        s.Primitives.OfType<GraphicShape>().Where(g => g.Kind == ShapeKind.Rect).Select(g => (g.Points[0], g.Points[1])).ToList();

    [Fact]
    public void Left_right_and_top_views_draw_known_depths_and_mark_unknown_ones()
    {
        var (es, enc) = SideScene();
        var ctx = Ctx(es, LayoutKit.ArticleCatalog());
        var left = LayoutProjector.Project(SideView(enc, LayoutProjection.Left), ctx);
        var rl = Rects(left);
        rl.Should().Contain((new Point2(0, 0), new Point2(250, 800)), "contour : profondeur × hauteur");
        rl.Should().Contain((new Point2(0, 100), new Point2(50, 180)), "appareil de plaque : z 0 à 50, hauteur 100 à 180 (fond à gauche)");
        rl.Should().Contain((new Point2(220, 20), new Point2(250, 60)), "appareil de porte : z 220 à 250 (avant à droite)");
        left.Primitives.OfType<TextItem>().Should().Contain(t => t.Text == "?", "profondeur inconnue : repère, rien n'est dessiné");
        left.Primitives.OfType<TextItem>().Should().Contain(t => t.Text.Contains("profondeur inconnue"));
        rl.Count(r => r.A.X == 0 && r.A.Y == 100).Should().Be(1, "un seul rectangle pour l'appareil connu : l'inconnu n'est pas dessiné");

        var right = Rects(LayoutProjector.Project(SideView(enc, LayoutProjection.Right), ctx));
        right.Should().Contain((new Point2(200, 100), new Point2(250, 180)), "avant à gauche : le fond est à droite");
        right.Should().Contain((new Point2(0, 20), new Point2(30, 60)));

        var top = Rects(LayoutProjector.Project(SideView(enc, LayoutProjection.Top), ctx));
        top.Should().Contain((new Point2(0, 0), new Point2(600, 250)), "contour : largeur × profondeur");
        top.Should().Contain((new Point2(100, 200), new Point2(140, 250)), "fond en haut : la plaque est en bas du dessin à z = 0... profondeur 250 − z");
    }

    [Fact]
    public void The_plate_offset_attribute_moves_the_plate_in_side_views_and_its_absence_is_stated()
    {
        var (es, enc) = SideScene();
        var ctx = Ctx(es, LayoutKit.ArticleCatalog());
        LayoutProjector.Project(SideView(enc, LayoutProjection.Left), ctx).Primitives.OfType<TextItem>().Should().Contain(t => t.Text.Contains("plate.offset"));
        var moved = enc with { Attributes = ValueMap.Empty.With(LayoutProjector.PlateOffsetKey, "20;30") };
        es[2] = moved;
        var scene = LayoutProjector.Project(SideView(moved, LayoutProjection.Left), Ctx(es, LayoutKit.ArticleCatalog()));
        Rects(scene).Should().Contain((new Point2(0, 130), new Point2(50, 210)));
        scene.Primitives.OfType<TextItem>().Should().NotContain(t => t.Text.Contains("plate.offset"));
    }

    [Fact]
    public void A_side_view_is_a_pure_deterministic_projection_with_a_hit_zone()
    {
        var (es, enc) = SideScene();
        var ctx = Ctx(es, LayoutKit.ArticleCatalog());
        var a = LayoutProjector.Project(SideView(enc, LayoutProjection.Top), ctx);
        var b = LayoutProjector.Project(SideView(enc, LayoutProjection.Top), ctx);
        a.Primitives.Should().Equal(b.Primitives);
        a.Hits.Should().ContainSingle(h => h.Source == I(500));
        LayoutProjector.ViewExtent(SideView(enc, LayoutProjection.Left), enc).Should().Be((250, 800));
        LayoutProjector.ViewExtent(SideView(enc, LayoutProjection.Top), enc).Should().Be((600, 250));
    }

    // ---------- 5. perçage de porte ----------

    [Theory]
    [InlineData("22", CutoutShape.Round, 22, 22)]
    [InlineData("22,5", CutoutShape.Round, 22.5, 22.5)]
    [InlineData("Ø22.5 mm", CutoutShape.Round, 22.5, 22.5)]
    [InlineData("ø 30mm", CutoutShape.Round, 30, 30)]
    [InlineData("30 x 40", CutoutShape.Rectangular, 30, 40)]
    [InlineData("92 × 138 mm", CutoutShape.Rectangular, 92, 138)]
    [InlineData("22,5 x 30,5mm", CutoutShape.Rectangular, 22.5, 30.5)]
    public void Cutouts_are_read_from_the_characteristic_text(string raw, CutoutShape shape, double w, double h)
    {
        DoorDrilling.TryParse(raw, out var s, out var ww, out var hh).Should().BeTrue();
        (s, ww, hh).Should().Be((shape, w, h));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("22 x")]
    [InlineData("2001")]
    [InlineData("30 x 0")]
    [InlineData("1e3")]
    public void Unreadable_cutouts_are_refused(string raw) => DoorDrilling.TryParse(raw, out _, out _, out _).Should().BeFalse();

    [Fact]
    public void Door_drilling_reads_the_article_and_flags_what_is_missing()
    {
        var enc = LayoutKit.Cabinet();
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-PB", Designation = "Bouton fictif", Size = new Dimensions(30, 30, 40), Characteristics = ValueMap.Empty.With("Perçage", "22,5") },
            new Article { Reference = "DEMO-HMI", Designation = "IHM fictive", Size = new Dimensions(100, 150, 40), Characteristics = ValueMap.Empty.With("decoupe", "92 x 138") },
            new Article { Reference = "DEMO-BAD", Designation = "Illisible", Size = new Dimensions(30, 30, 40), Characteristics = ValueMap.Empty.With("Perçage", "beaucoup") },
            new Article { Reference = "DEMO-NONE", Designation = "Sans perçage", Size = new Dimensions(30, 30, 40) },
        });
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, enc };
        void Add(int n, string tag, string? art, double x, double y, Dimensions? size, LayoutFace face = LayoutFace.Front)
        {
            es.Add(LayoutKit.Comp(n, tag, art));
            es.Add(LayoutKit.Item(30 + n, enc, LayoutItemKind.Device, I(1000 + n), x, y, size, face: face));
        }
        Add(1, "S1", "DEMO-PB", 100, 200, new Dimensions(30, 30, 40));
        Add(2, "H1", "DEMO-HMI", 300, 100, new Dimensions(100, 150, 40));
        Add(3, "S2", "DEMO-BAD", 100, 300, new Dimensions(30, 30, 40));
        Add(4, "S3", "DEMO-NONE", 100, 400, new Dimensions(30, 30, 40));
        Add(5, "S4", "DEMO-PB", 100, 500, null);                                   // encombrement : article → connu (30 × 30)
        Add(6, "Q1", "DEMO-PB", 10, 10, new Dimensions(30, 30, 40), LayoutFace.MountingPlate);   // plaque : hors perçage
        var r = DoorDrilling.Compute(Ctx(es, cat));
        r.Rows.Select(x => x.Tag).Should().Equal("H1", "S1", "S2", "S3", "S4");       // tri par porte, Y puis X
        var s1 = r.Rows.Single(x => x.Tag == "S1");
        (s1.Status, s1.Shape, s1.Width, s1.Center).Should().Be((DrillingStatus.Known, CutoutShape.Round, 22.5, new Point2(115, 215)));
        s1.CutoutText.Should().Be("Ø 22,5");
        var h1 = r.Rows.Single(x => x.Tag == "H1");
        (h1.Status, h1.Shape, h1.Width, h1.Height, h1.Center).Should().Be((DrillingStatus.Known, CutoutShape.Rectangular, 92, 138, new Point2(350, 175)));
        r.Rows.Single(x => x.Tag == "S2").Status.Should().Be(DrillingStatus.Unreadable);
        r.Rows.Single(x => x.Tag == "S3").Status.Should().Be(DrillingStatus.Missing);
        r.Unknown.Should().Be(2);
        r.Rows.Where(x => x.Status != DrillingStatus.Known).Should().OnlyContain(x => x.Width == 0 && x.Shape == null, "jamais de valeur inventée");
    }

    [Fact]
    public void An_unknown_footprint_leaves_the_cutout_centre_undetermined()
    {
        var enc = LayoutKit.Cabinet();
        var cat = new InMemoryArticleCatalog(new[] { new Article { Reference = "DEMO-PB", Designation = "Bouton", Characteristics = ValueMap.Empty.With("Perçage", "22") } });
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, enc, LayoutKit.Comp(1, "S1", "DEMO-PB"), LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 200, null, face: LayoutFace.Front) };
        var row = DoorDrilling.Compute(Ctx(es, cat)).Rows.Single();
        (row.Status, row.Shape, row.Width).Should().Be((DrillingStatus.UnknownCenter, (CutoutShape?)null, 0.0));
    }

    [Fact]
    public void The_drilling_plan_draws_cutouts_at_true_position_and_marks_unknown_ones()
    {
        var enc = LayoutKit.Cabinet();
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-PB", Designation = "Bouton", Size = new Dimensions(30, 30, 40), Characteristics = ValueMap.Empty.With("Perçage", "22,5") },
            new Article { Reference = "DEMO-NONE", Designation = "Sans perçage", Size = new Dimensions(30, 30, 40) },
        });
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, enc, LayoutKit.Comp(1, "S1", "DEMO-PB"), LayoutKit.Comp(2, "S2", "DEMO-NONE"),
            LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 200, new Dimensions(30, 30, 40), face: LayoutFace.Front),
            LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 100, 300, new Dimensions(30, 30, 40), face: LayoutFace.Front) };
        var scene = LayoutProjector.Project(SideView(enc, LayoutProjection.Drilling), Ctx(es, cat));
        var circle = scene.Primitives.OfType<GraphicShape>().Single(g => g.Kind == ShapeKind.Circle);
        (circle.Points[0], circle.Radius).Should().Be((new Point2(115, 215), 11.25));
        scene.Primitives.OfType<TextItem>().Should().Contain(t => t.Text == "S1 Ø 22,5");
        scene.Primitives.OfType<TextItem>().Should().Contain(t => t.Text == "?").And.Contain(t => t.Text.Contains("sans découpe connue"));
    }

    // ---------- 6. estimation thermique ----------

    [Theory]
    [InlineData("100", 100)]
    [InlineData("12,5 W", 12.5)]
    [InlineData("0", 0)]
    [InlineData(" 7.25w ", 7.25)]
    public void Dissipated_power_is_read_in_watts(string raw, double expected)
    {
        ThermalEstimate.TryParsePower(raw, out var w).Should().BeTrue();
        w.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("beaucoup")]
    [InlineData("-3")]
    [InlineData("NaN")]
    [InlineData("1e9")]
    public void Unreadable_power_is_refused(string raw) => ThermalEstimate.TryParsePower(raw, out _).Should().BeFalse();

    /// <summary>
    /// Cas doré calculé à la main : armoire 800 × 2 000 × 400 mm au sol, k = 5,5 W/(m²·K). A = 2·(0,8·2 + 0,8·0,4 + 2·0,4) − 0,8·0,4 = 2·(1,6 + 0,32 + 0,8) − 0,32 = 5,44 − 0,32 = 5,12 m².
    /// k·A = 28,16 W/K. P = (100 + 2 × 12,5) + 175 = 300 W → ΔT = 300 / 28,16 = 10,6534 K. Armoire murale : A = 5,12 − 1,6 = 3,52 m² → 300 / 19,36 = 15,4959 K.
    /// </summary>
    [Fact]
    public void Golden_thermal_case_computed_by_hand()
    {
        var enc = LayoutKit.Cabinet() with { Width = 800, Height = 2000, Depth = 400, PlateWidth = 700, PlateHeight = 1900, UsableDepth = 300 };
        enc = enc with { Attributes = ThermalEstimate.WithSettings(enc, 5.5, EnclosureInstall.FreeStanding) };
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-P1", Designation = "A", Characteristics = ValueMap.Empty.With("Puissance dissipée", "100") },
            new Article { Reference = "DEMO-P2", Designation = "B", Characteristics = ValueMap.Empty.With("Pertes", "12,5 W") },
            new Article { Reference = "DEMO-P3", Designation = "C", Characteristics = ValueMap.Empty.With("dissipation", "175") },
        });
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, enc,
            LayoutKit.Comp(1, "K1", "DEMO-P1;2*DEMO-P2"), LayoutKit.Comp(2, "K2", "DEMO-P3"),
            LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 10, 10, new Dimensions(40, 80, 50)),
            LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 100, 10, new Dimensions(40, 80, 50)) };
        var r = ThermalEstimate.Compute(Ctx(es, cat));
        var s = r.Summaries.Single();
        s.Power.Should().Be(300);
        (s.Devices, s.Unknown, s.LowerBound).Should().Be((2, 0, false));
        s.Area.Should().BeApproximately(5.12, 1e-9);
        s.Rise.Should().BeApproximately(10.6534, 1e-4);
        r.Rows.Select(x => (x.Tag, x.Power)).Should().Equal(("K1", 125.0), ("K2", 175.0));
        ThermalEstimate.ExchangeArea(enc, EnclosureInstall.WallMounted).Should().BeApproximately(3.52, 1e-9);
        ThermalEstimate.Rise(300, 5.5, 3.52)!.Value.Should().BeApproximately(15.4959, 1e-4);
        ThermalReport.Disclaimer.Should().Contain("À VALIDER").And.Contain("NON CONFORME");
        ThermalEstimate.Source.Should().Contain("IEC/TR 60890");
    }

    [Fact]
    public void Missing_power_makes_the_sum_a_lower_bound_and_no_rise_is_invented_without_k()
    {
        var enc = LayoutKit.Cabinet();
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-P1", Designation = "A", Characteristics = ValueMap.Empty.With("Puissance dissipée", "40") },
            new Article { Reference = "DEMO-NONE", Designation = "Sans valeur" },
        });
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, enc,
            LayoutKit.Comp(1, "K1", "DEMO-P1"), LayoutKit.Comp(2, "K2", "DEMO-NONE"), LayoutKit.Comp(3, "K3", null),
            LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 10, 10, new Dimensions(40, 80, 50)),
            LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 100, 10, new Dimensions(40, 80, 50)),
            LayoutKit.Item(33, enc, LayoutItemKind.Device, I(1003), 200, 10, new Dimensions(40, 80, 50)) };
        var s = ThermalEstimate.Compute(Ctx(es, cat)).Summaries.Single();
        (s.Power, s.Devices, s.Unknown, s.LowerBound).Should().Be((40, 3, 2, true));
        s.Rise.Should().BeNull("k et le mode de pose ne sont pas renseignés : aucune valeur par défaut");
        s.Note.Should().Contain("renseigner k");
    }

    [Fact]
    public void Thermal_settings_are_validated_and_removed_with_a_null_k()
    {
        var enc = LayoutKit.Cabinet();
        var set = ThermalEstimate.WithSettings(enc, 5.5, EnclosureInstall.WallMounted);
        ThermalEstimate.KOf(enc with { Attributes = set }).Should().Be(5.5);
        ThermalEstimate.InstallOf(enc with { Attributes = set }).Should().Be(EnclosureInstall.WallMounted);
        ThermalEstimate.WithSettings(enc with { Attributes = set }, null, EnclosureInstall.FreeStanding).Count.Should().Be(0);
        FluentActions.Invoking(() => ThermalEstimate.WithSettings(enc, 0, EnclosureInstall.FreeStanding)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => ThermalEstimate.WithSettings(enc, double.NaN, EnclosureInstall.FreeStanding)).Should().Throw<ArgumentOutOfRangeException>();
        ThermalEstimate.KOf(enc with { Attributes = ValueMap.Empty.With("thermal.k", "-2") }).Should().BeNull();
        ThermalEstimate.Rise(100, 0, 3).Should().BeNull();
    }

    // ---------- persistance (membre Projection) ----------

    [Fact]
    public void The_projection_member_is_omitted_for_a_face_view_and_round_trips_otherwise()
    {
        var enc = LayoutKit.Cabinet();
        var face = LayoutKit.View(500, enc, I(900));
        DomainJson.Serialize(face).Should().NotContain("rojection", "vue de face : fichier octet pour octet celui de la v3");
        var side = face with { Projection = LayoutProjection.Left };
        var json = DomainJson.Serialize(side);
        json.Should().Contain("rojection");
        DomainJson.Deserialize(json).Should().Be(side);
        (face with { Projection = (LayoutProjection)9 }).Error().Should().NotBeNull();
        (face with { Projection = LayoutProjection.Drilling, Face = LayoutFace.MountingPlate }).Error().Should().NotBeNull();
        (face with { Projection = LayoutProjection.Drilling, Face = LayoutFace.Front }).Error().Should().BeNull();
    }

    [Fact]
    public void Cooling_need_follows_the_steady_state_balance_computed_by_hand()
    {
        // P = 890 + 110 = 1000 W, k·A = 5,5 × 2 = 11 W/K, 10 K de marge : 110 W évacués par l'enveloppe, 890 W à extraire
        ThermalEstimate.AirFactor.Should().BeApproximately(2.98507, 1e-5, "3600 / (1,2 × 1005)");
        var fan = ThermalEstimate.Cooling(1000, 5.5, 2, 25, 35);
        fan.Needed.Should().BeTrue();
        fan.Power.Should().BeApproximately(890, 1e-9);
        fan.Airflow!.Value.Should().BeApproximately(265.67, 0.01, "2,98507 × 890 / 10");
        ThermalEstimate.Cooling(100, 5.5, 2, 25, 35).Should().Be(new ThermalCooling(false, 0, 0), "110 W évacuables > 100 W dissipés");
        var hot = ThermalEstimate.Cooling(1000, 5.5, 2, 40, 35);
        hot.Airflow.Should().BeNull("air ambiant plus chaud que le maximum intérieur");
        hot.Power.Should().BeApproximately(1055, 1e-9, "l'enveloppe fait entrer 55 W");

        var enc = LayoutKit.Cabinet();
        var attrs = ThermalEstimate.WithTemperatures(ThermalEstimate.WithSettings(enc, 5.5, EnclosureInstall.FreeStanding), 25, 35);
        var e2 = enc with { Attributes = attrs };
        (ThermalEstimate.TemperatureOf(e2, ThermalEstimate.AmbientKey), ThermalEstimate.TemperatureOf(e2, ThermalEstimate.MaxInsideKey)).Should().Be((25.0, 35.0));
        ThermalEstimate.WithTemperatures(attrs, null, null).ContainsKey(ThermalEstimate.AmbientKey).Should().BeFalse();
        FluentActions.Invoking(() => ThermalEstimate.WithTemperatures(attrs, 120, 35)).Should().Throw<ArgumentOutOfRangeException>();
        ThermalEstimate.TemperatureOf(enc with { Attributes = enc.Attributes.With(ThermalEstimate.AmbientKey, "chaud") }, ThermalEstimate.AmbientKey).Should().BeNull();

        var cat = new InMemoryArticleCatalog(new[] { new Article { Reference = "DEMO-VAR", Designation = "Variateur", Characteristics = ValueMap.Empty.With("Puissance dissipée", "600") } });
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, e2, LayoutKit.Comp(1, "U1", "DEMO-VAR"),
            LayoutKit.Item(31, e2, LayoutItemKind.Device, I(1001), 10, 10, new Dimensions(40, 80, 50)) };
        var sum = ThermalEstimate.Compute(Ctx(es, cat)).Summaries.Single();
        (sum.Ambient, sum.MaxInside).Should().Be((25.0, 35.0));
        var expected = ThermalEstimate.Cooling(600, 5.5, sum.Area!.Value, 25, 35);
        sum.Cooling.Should().Be(expected);
        ThermalEstimate.Compute(Ctx(es.Select(x => x is Enclosure en ? en with { Attributes = en.Attributes.Without(ThermalEstimate.MaxInsideKey) } : x).ToList(), cat))
            .Summaries.Single().Cooling.Should().BeNull("température maximale non renseignée : aucune valeur par défaut");
    }
}
