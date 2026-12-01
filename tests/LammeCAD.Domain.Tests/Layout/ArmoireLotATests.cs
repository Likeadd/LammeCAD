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

/// <summary>Lot A armoire : dimensions propres des portes, cotes des vues de côté, rotation des découpes de porte, rattachement de fil orphelin.</summary>
public class ArmoireLotATests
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

    private static LayoutView SpecialView(Enclosure enc, LayoutProjection p, int sheet = 1) =>
        new() { Id = I(500), FolioId = I(900), EnclosureId = enc.Id, Face = LayoutFace.Front, Sheet = sheet, Projection = p, ScaleDenominator = 1, Origin = new Point2(0, 0) };

    private static List<string> Texts(LayoutScene s) => s.Primitives.OfType<TextItem>().Select(t => t.Text).ToList();

    // ---------- 1. dimensions propres des portes ----------

    [Fact]
    public void A_door_has_the_enclosure_size_by_default_and_its_own_size_from_an_attribute()
    {
        var enc = LayoutKit.Cabinet() with { Doors = 2 };
        enc.DoorSize(1).Should().Be((600, 800));
        enc.FaceWidth(LayoutFace.Front, 2).Should().Be(600, "sans attribut : comportement antérieur");
        enc = enc with { Attributes = enc.WithDoorSize(2, 300, 800) };
        enc.Error().Should().BeNull();
        enc.DoorSize(2).Should().Be((300, 800));
        enc.HasOwnDoorSize(2).Should().BeTrue();
        (enc.FaceWidth(LayoutFace.Front, 2), enc.FaceHeight(LayoutFace.Front, 2)).Should().Be((300, 800));
        enc.FaceWidth(LayoutFace.Front, 1).Should().Be(600);
        enc.FaceWidth(LayoutFace.MountingPlate, 2).Should().Be(550, "la plaque n'est pas concernée");
        enc.WithDoorSize(2, 600, 800).ContainsKey("door.size.2").Should().BeFalse("mêmes dimensions que l'armoire : attribut retiré");
        (enc with { Attributes = enc.WithDoorSize(1, 590, 790) }).DoorSize(1).Should().Be((590, 790), "la porte 1 peut aussi avoir ses dimensions");
        FluentActions.Invoking(() => enc.WithDoorSize(0, 100, 100)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData("door.size.1", "abc")]
    [InlineData("door.size.1", "0;300")]
    [InlineData("door.size.1", "300;Infinity")]
    [InlineData("door.size.1", "700;300")]      // plus large que l'armoire
    [InlineData("door.size.1", "300;900")]      // plus haute que l'armoire
    [InlineData("door.size.3", "300;300")]      // porte inexistante
    [InlineData("door.size.0", "300;300")]
    [InlineData("door.size.x", "300;300")]
    public void A_hostile_door_size_attribute_makes_the_enclosure_invalid(string key, string value)
    {
        var enc = LayoutKit.Cabinet() with { Doors = 2, Attributes = ValueMap.Empty.With(key, value) };
        enc.Error().Should().NotBeNull();
    }

    [Fact]
    public void Removing_doors_prunes_their_sizes()
    {
        var enc = LayoutKit.Cabinet() with { Doors = 3 };
        enc = enc with { Attributes = enc.WithDoorSize(3, 200, 400) };
        enc = enc with { Attributes = enc.WithDoorSize(1, 400, 800) };
        var fewer = enc with { Doors = 2 };
        fewer.Error().Should().NotBeNull("l'attribut de la porte 3 n'a plus de porte");
        var pruned = fewer with { Attributes = SheetLinks.Prune(fewer) };
        pruned.Error().Should().BeNull();
        pruned.Attributes.ContainsKey("door.size.3").Should().BeFalse();
        pruned.DoorSize(1).Should().Be((400, 800));
    }

    [Fact]
    public void The_checker_and_the_face_view_use_the_size_of_the_door()
    {
        var enc = LayoutKit.Cabinet(minGap: 0, edgeMargin: 0) with { Doors = 2 };
        enc = enc with { Attributes = enc.WithDoorSize(2, 300, 800) };
        var c1 = LayoutKit.Comp(1, "S1", LayoutKit.Contactor);
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, enc, c1,
            LayoutKit.Item(31, enc, LayoutItemKind.Device, c1.Id, 280, 100, new Dimensions(45, 80, 50), face: LayoutFace.Front) with { Sheet = 2 } };
        LayoutChecker.Check(Ctx(es)).Issues.Should().ContainSingle(i => i.Kind == LayoutIssueKind.OutsideFace).Which.Detail.Should().Be("25,0");
        es[3] = ((LayoutItem)es[3]) with { Sheet = 1 };
        LayoutChecker.Check(Ctx(es)).Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.OutsideFace, "porte 1 : 600 de large");

        var view = LayoutKit.View(500, enc, I(900), LayoutFace.Front, scale: 1, ox: 0, oy: 0) with { Sheet = 2 };
        var scene = LayoutProjector.Project(view, Ctx(es));
        scene.Primitives.OfType<GraphicShape>().Should().Contain(g => g.Kind == ShapeKind.Rect && g.Points[0] == new Point2(0, 0) && g.Points[1] == new Point2(300, 800), "contour de la porte 2");
        Texts(scene).Should().Contain("300", "cote hors-tout de la porte");
    }

    // ---------- 2. cotes des vues de côté ----------

    private static (List<Entity> Entities, Enclosure Enc) SideScene()
    {
        var enc = LayoutKit.Cabinet();          // 600 × 800 × 250
        var es = new List<Entity> { new ProjectInfo { Id = I(901) }, new Folio { Id = I(900), Number = 1, Kind = FolioKind.Layout }, enc };
        es.Add(LayoutKit.Comp(1, "K1", LayoutKit.Contactor));
        es.Add(LayoutKit.Comp(3, "H1", LayoutKit.Contactor));
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 100, new Dimensions(40, 80, 50)));                        // plaque, z 0-50
        es.Add(LayoutKit.Item(33, enc, LayoutItemKind.Device, I(1003), 10, 20, new Dimensions(40, 40, 30), face: LayoutFace.Front));  // porte, z 220-250
        es.Add(LayoutKit.Item(40, enc, LayoutItemKind.Duct, null, 50, 300, new Dimensions(400, 40, 60), label: "G1"));               // goulotte : pas de cote
        return (es, enc);
    }

    [Fact]
    public void Side_views_dimension_the_enclosure_and_the_depth_and_position_of_each_device()
    {
        var (es, enc) = SideScene();
        var ctx = Ctx(es, LayoutKit.ArticleCatalog());
        var left = Texts(LayoutProjector.Project(SpecialView(enc, LayoutProjection.Left), ctx));
        left.Should().Contain(new[] { "250", "800" }, "cotes hors-tout : profondeur × hauteur");
        left.Should().Contain(new[] { "50", "30" }, "profondeurs des appareils de plaque et de porte");
        left.Should().Contain(new[] { "100", "20" }, "positions depuis le bord haut");
        left.Should().NotContain("60", "la goulotte n'est pas un appareil : pas de cote");

        var top = Texts(LayoutProjector.Project(SpecialView(enc, LayoutProjection.Top), ctx));
        top.Should().Contain(new[] { "600", "250", "50", "30", "100", "10" }, "vue de dessus : largeur × profondeur, positions depuis le bord gauche");
    }

    [Fact]
    public void Side_view_dimensions_are_placed_outside_the_view_and_deduplicated_and_capped()
    {
        var enc = LayoutKit.Cabinet() with { Height = 2000, PlateHeight = 1900 };
        var es = new List<Entity> { new ProjectInfo { Id = I(901) }, enc };
        for (int k = 0; k < 15; k++)
        {
            es.Add(LayoutKit.Comp(k + 1, "K" + (k + 1), LayoutKit.Contactor));
            es.Add(LayoutKit.Item(100 + k, enc, LayoutItemKind.Device, I(1001 + k), 20, 20 + (k * 100), new Dimensions(40, 80, 50)));
        }
        var scene = LayoutProjector.Project(SpecialView(enc, LayoutProjection.Left), Ctx(es, LayoutKit.ArticleCatalog()));
        var texts = scene.Primitives.OfType<TextItem>().ToList();
        texts.Count(t => t.Text == "50").Should().Be(1, "une seule cote pour une même profondeur");
        texts.Should().Contain(t => t.Text.StartsWith("Cotes limitées aux 12", StringComparison.Ordinal), "les positions au-delà de 12 sont signalées");
        // cote de position la plus proche : à droite de la vue (x > profondeur 250), valeur 20
        texts.Single(t => t.Text == "20").Position.X.Should().BeGreaterThan(250);
        // cote de profondeur : sous la vue (y > hauteur 2000)
        texts.Single(t => t.Text == "50").Position.Y.Should().BeGreaterThan(2000);
    }

    // ---------- 3. rotation des découpes de porte ----------

    private static InMemoryArticleCatalog DrillCatalog() => new(new[]
    {
        new Article { Reference = "DEMO-HMI", Designation = "IHM fictive", Size = new Dimensions(100, 150, 40), Characteristics = ValueMap.Empty.With("Découpe", "92 x 138") },
        new Article { Reference = "DEMO-PB", Designation = "Bouton fictif", Size = new Dimensions(30, 30, 40), Characteristics = ValueMap.Empty.With("Perçage", "22,5") },
    });

    private static List<Entity> DrillScene(Rotation90 rotation, Enclosure? enclosure = null)
    {
        var enc = enclosure ?? LayoutKit.Cabinet();
        return new List<Entity> { new ProjectInfo { Id = I(900) }, enc, LayoutKit.Comp(1, "H1", "DEMO-HMI"),
            LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 300, 100, new Dimensions(100, 150, 40), face: LayoutFace.Front, rotation: rotation) };
    }

    [Theory]
    [InlineData(Rotation90.R0, 350, 175, 92, 138)]
    [InlineData(Rotation90.R90, 375, 150, 138, 92)]
    [InlineData(Rotation90.R180, 350, 175, 92, 138)]
    [InlineData(Rotation90.R270, 375, 150, 138, 92)]
    public void A_cutout_turns_with_its_device_and_its_centre_follows_the_rotated_footprint(Rotation90 rotation, double cx, double cy, double pw, double ph)
    {
        var row = DoorDrilling.Compute(Ctx(DrillScene(rotation), DrillCatalog())).Rows.Single();
        (row.Status, row.Rotation, row.Center).Should().Be((DrillingStatus.Known, rotation, new Point2(cx, cy)));
        (row.Width, row.Height).Should().Be((92, 138), "dimensions de l'article inchangées");
        (row.PlacedWidth, row.PlacedHeight).Should().Be((pw, ph));
        row.CutoutText.Should().Be("92 × 138");
        row.PlacedText.Should().Be($"{pw} × {ph}");
        row.RotationDegrees.Should().Be((int)rotation);
        (row.DoorWidth, row.DoorHeight).Should().Be((600, 800));
        row.OutsideDoor.Should().BeFalse();
    }

    [Fact]
    public void The_drilling_plan_draws_a_turned_cutout_in_the_door_axes()
    {
        var enc = LayoutKit.Cabinet();
        var scene = LayoutProjector.Project(SpecialView(enc, LayoutProjection.Drilling), Ctx(DrillScene(Rotation90.R90), DrillCatalog()));
        var cut = scene.Primitives.OfType<GraphicShape>().Where(g => g.Kind == ShapeKind.Rect).Select(g => (g.Points[0], g.Points[1])).ToList();
        cut.Should().Contain((new Point2(375 - 69, 150 - 46), new Point2(375 + 69, 150 + 46)), "138 × 92 centré en (375 ; 150)");
        Texts(scene).Should().Contain("H1 138 × 92 (90°)");
    }

    [Fact]
    public void A_cutout_outside_a_smaller_door_is_flagged_and_drawn_in_the_issue_colour()
    {
        var enc = LayoutKit.Cabinet();
        enc = enc with { Attributes = enc.WithDoorSize(1, 380, 800) };
        var report = DoorDrilling.Compute(Ctx(DrillScene(Rotation90.R0, enc), DrillCatalog()));
        var row = report.Rows.Single();
        (row.DoorWidth, row.DoorHeight).Should().Be((380, 800));
        row.OutsideDoor.Should().BeTrue("350 + 46 > 380");
        row.Status.Should().Be(DrillingStatus.Known, "la découpe reste connue : seule la position est signalée");
        row.Detail.Should().Contain("dépasse de la porte");
        report.Outside.Should().Be(1);
        report.Unknown.Should().Be(0);
        var scene = LayoutProjector.Project(SpecialView(enc, LayoutProjection.Drilling), Ctx(DrillScene(Rotation90.R0, enc), DrillCatalog()));
        scene.Primitives.OfType<GraphicShape>().Should().Contain(g => g.Kind == ShapeKind.Rect && g.Points[1] == new Point2(380, 800), "contour de la porte à ses dimensions propres");
        Texts(scene).Should().Contain(t => t.Contains("dépassant de la porte"));
    }

    // ---------- 4. rattachement orphelin (DuctWireOrphan) ----------

    private static Wire W(int id, string? number, params (double X, double Y)[] p) =>
        new() { Id = I(id), FolioId = Folio, Number = number, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

    /// <summary>K1, K2 reliés par un fil sans numéro ; goulotte G1 (Id 40) ; <paramref name="attach"/> = clés rattachées à la goulotte.</summary>
    private static List<Entity> OrphanScene(params string[] attach)
    {
        var enc = LayoutKit.Cabinet();
        var duct = LayoutKit.Item(40, enc, LayoutItemKind.Duct, null, 50, 200, new Dimensions(400, 40, 60), label: "G1");
        duct = duct with { Attributes = DuctWires.WithAttached(duct.Attributes, attach) };
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, new Folio { Id = Folio, Number = 1 }, enc, duct };
        for (int k = 1; k <= 2; k++)
        {
            es.Add(new Component { Id = I(1000 + k), Tag = "K" + k });
            es.Add(new SymbolInstance { Id = I(10 + k), FolioId = Folio, SymbolKey = "d", Position = new Point2(50 * k, 50), ComponentId = I(1000 + k), Tag = "K" + k });
        }
        es.Add(W(21, null, (50, 55), (50, 70), (100, 70), (100, 55)));
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 100, new Dimensions(40, 80, 50)));
        es.Add(LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 200, 100, new Dimensions(50, 80, 50)));
        return es;
    }

    private static (LayoutContext Ctx, DuctFillReport Fill) Fill(List<Entity> es)
    {
        var symbols = Symbols();
        var pot = new PotentialEngine(symbols).Compute(es.OfType<FolioEntity>());
        var ctx = Ctx(es);
        return (ctx, DuctFill.Compute(ctx, ConnectionLists.Build(es, symbols, pot), new DuctFillSettings()));
    }

    [Fact]
    public void A_wire_attached_to_a_duct_whose_device_disappeared_is_reported_as_orphan()
    {
        var key = DuctWires.KeyOf(null, new NodeRef(I(11), "2"), new NodeRef(I(12), "2"));
        key.Should().StartWith("@");
        var (ctx, fill) = Fill(OrphanScene(key));
        fill.Orphans!.Value.ToList().Should().BeEmpty("la liaison existe : rattachement valide");
        LayoutChecker.Check(ctx, null, fill).Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.DuctWireOrphan);

        // l'appareil K1 disparaît (symbole, composant et élément d'implantation) : la liaison n'existe plus, la goulotte garde la clé
        var es = OrphanScene(key).Where(e => e.Id != I(11) && e.Id != I(1001) && e.Id != I(31)).ToList();
        var (ctx2, fill2) = Fill(es);
        fill2.Orphans!.Value.ToList().Should().ContainSingle().Which.Should().Be(new DuctOrphan(I(40), LayoutKit.Cabinet().Id, key));
        var issue = LayoutChecker.Check(ctx2, null, fill2).Issues.Should().ContainSingle(i => i.Kind == LayoutIssueKind.DuctWireOrphan).Which;
        (issue.Subject, issue.Detail).Should().Be((I(40), key));
        LayoutChecker.Check(ctx2, null, null).Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.DuctWireOrphan, "sans calcul de remplissage, rien n'est signalé");
    }

    [Fact]
    public void A_vanished_duct_takes_its_attachments_with_it_and_numbered_keys_are_never_orphans()
    {
        var key = DuctWires.KeyOf(null, new NodeRef(I(11), "2"), new NodeRef(I(12), "2"));
        var es = OrphanScene(key).Where(e => e.Id != I(40)).ToList();
        var (ctx, fill) = Fill(es);
        fill.Orphans!.Value.ToList().Should().BeEmpty("la goulotte a disparu avec ses rattachements");
        LayoutChecker.Check(ctx, null, fill).Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.DuctWireOrphan);

        var (_, numbered) = Fill(OrphanScene("Z99"));
        numbered.Orphans!.Value.ToList().Should().BeEmpty("un numéro de fil inconnu n'est pas un identifiant de liaison : non signalé comme orphelin");
    }
}
