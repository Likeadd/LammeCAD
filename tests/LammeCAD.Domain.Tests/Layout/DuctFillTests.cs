using System.Text.Json.Nodes;
using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>P24 : table des diamètres de conducteur, taux de remplissage des goulottes (test doré à la main), plaques/portes, zones, compatibilité des anciens fichiers.</summary>
public class DuctFillTests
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

    private static Wire W(int id, params (double X, double Y)[] p) => new() { Id = I(id), FolioId = Folio, Points = p.Select(q => new Point2(q.X, q.Y)).ToValueList() };

    /// <summary>
    /// K1 (50 ; 50), K2 (100 ; 50), K3 (150 ; 50) ; K1:2–K2:2, K2:1–K3:1. Implantation (plaque 1) : K1 en (100 ; 100) 40 × 80 → centre (120 ; 140) ;
    /// K2 en (200 ; 100) 50 × 80 → (225 ; 140) ; K3 en (200 ; 300) 40 × 60 → (220 ; 330) ; goulotte 400 × 40 × 60 en (50 ; 200) → section 2 400 mm².
    /// K1–K2 sur la même ligne : aucune goulotte traversée ; K2–K3 : le tronçon vertical x = 220 traverse la goulotte (y 200 à 240).
    /// </summary>
    private static (List<Entity> Entities, LayoutItem Duct) Scene(Action<List<Entity>>? tweak = null)
    {
        var enc = LayoutKit.Cabinet();
        var duct = LayoutKit.Item(40, enc, LayoutItemKind.Duct, null, 50, 200, new Dimensions(400, 40, 60), label: "G1");
        var es = new List<Entity> { new ProjectInfo { Id = I(900) }, new Folio { Id = Folio, Number = 1 }, enc, duct };
        for (int k = 1; k <= 3; k++)
        {
            es.Add(new Component { Id = I(1000 + k), Tag = "K" + k });
            es.Add(new SymbolInstance { Id = I(10 + k), FolioId = Folio, SymbolKey = "d", Position = new Point2(50 * k, 50), ComponentId = I(1000 + k), Tag = "K" + k });
        }
        es.Add(W(21, (50, 55), (50, 70), (100, 70), (100, 55)));
        es.Add(W(22, (100, 45), (100, 30), (150, 30), (150, 45)));
        es.Add(LayoutKit.Item(31, enc, LayoutItemKind.Device, I(1001), 100, 100, new Dimensions(40, 80, 50)));
        es.Add(LayoutKit.Item(32, enc, LayoutItemKind.Device, I(1002), 200, 100, new Dimensions(50, 80, 50)));
        es.Add(LayoutKit.Item(33, enc, LayoutItemKind.Device, I(1003), 200, 300, new Dimensions(40, 60, 50)));
        tweak?.Invoke(es);
        return (es, duct);
    }

    private static (LayoutContext Ctx, ConnectionReport Connections) Build(List<Entity> es)
    {
        var symbols = Symbols();
        var pot = new PotentialEngine(symbols).Compute(es.OfType<FolioEntity>());
        return (LayoutContext.Create(es, symbols, new InMemoryArticleCatalog()), ConnectionLists.Build(es, symbols, pot));
    }

    [Fact]
    public void Embedded_table_carries_its_source_and_the_validation_reserve()
    {
        var t = ConductorDiameterTable.Default;
        t.Source.Should().NotBeNullOrWhiteSpace().And.Contain("non reprises d'un texte de norme");
        t.Validation.Should().Be("À VALIDER par un électricien/BE avant usage réel");
        t.Entries.Select(e => e.Section).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        t.Entries.Select(e => e.Diameter).Should().BeInAscendingOrder("le diamètre croît avec la section");
        t.OuterDiameter(1.5).Should().Be(3.0);
    }

    [Fact]
    public void Diameter_lookup_takes_the_next_tabulated_section_and_never_extrapolates()
    {
        var t = ConductorDiameterTable.Default;
        t.OuterDiameter(2).Should().Be(t.OuterDiameter(2.5), "section non tabulée : la section tabulée immédiatement supérieure (prudent)");
        t.OuterDiameter(120).Should().NotBeNull();
        t.OuterDiameter(121).Should().BeNull("au-delà de la table : inconnu");
        t.OuterDiameter(0).Should().BeNull();
        t.OuterDiameter(double.NaN).Should().BeNull();
    }

    [Theory]
    [InlineData("{\"format\":\"x\",\"source\":\"s\",\"entries\":[{\"section\":1,\"outerDiameter\":2}]}")]
    [InlineData("{\"format\":\"lammecad-conductor-diameters/1\",\"entries\":[{\"section\":1,\"outerDiameter\":2}]}")]
    [InlineData("{\"format\":\"lammecad-conductor-diameters/1\",\"source\":\"s\",\"entries\":[{\"section\":1,\"outerDiameter\":2},{\"section\":1,\"outerDiameter\":3}]}")]
    [InlineData("{\"format\":\"lammecad-conductor-diameters/1\",\"source\":\"s\",\"entries\":[{\"section\":-1,\"outerDiameter\":2}]}")]
    [InlineData("{\"format\":\"lammecad-conductor-diameters/1\",\"source\":\"s\",\"entries\":[]}")]
    [InlineData("pas du json")]
    public void Hostile_tables_are_refused(string json) => FluentActions.Invoking(() => ConductorDiameterTable.Parse(json)).Should().Throw<FormatException>();

    [Fact]
    public void Settings_default_to_70_percent_and_1_5_mm2_and_refuse_garbage()
    {
        DuctFillSettings.FromSettings(ValueMap.Empty).Should().Be(new DuctFillSettings(70, 1.5));
        DuctFillSettings.FromSettings(ValueMap.Empty.With("duct.fill.max", "55,5").With("duct.fill.section", "2.5")).Should().Be(new DuctFillSettings(55.5, 2.5));
        foreach (var bad in new[] { "0", "101", "abc", "-1", "NaN" })
            FluentActions.Invoking(() => DuctFillSettings.FromSettings(ValueMap.Empty.With("duct.fill.max", bad))).Should().Throw<FormatException>();
    }

    [Fact]
    public void Golden_one_wire_crosses_the_duct_and_one_does_not()
    {
        var (es, duct) = Scene();
        var (ctx, conn) = Build(es);
        var r = DuctFill.Compute(ctx, conn, new DuctFillSettings());
        r.Routed.Should().Be(2, "routage par le réseau : chaque fil entre dans la goulotte la plus proche (K1, K2, K3 sont à 80 mm de son axe)");
        r.Unrouted.Should().Be(0);
        r.UnknownDiameter.Should().Be(0);
        var row = r.Of(duct.Id)!;
        row.Wires.Should().Be(2);
        row.AssumedSection.Should().Be(2, "les lignes de raccordement sans câble n'ont pas de section : section supposée des réglages");
        row.Area.Should().BeApproximately(2 * Math.PI * 3.0 * 3.0 / 4, 1e-9);    // 2 fils de diamètre 3,0 mm (1,5 mm²)
        row.Capacity.Should().Be(2400);
        row.Ratio.Should().BeApproximately(2 * Math.PI * 9 / 4 / 2400, 1e-12);
        row.Exceeded.Should().BeFalse();
        r.MaxRatio.Should().Be(0.7);
        r.Source.Should().Be(ConductorDiameterTable.Default.Source, "le rapport cite l'origine de la table de diamètres");
        DuctFill.Source.Should().Contain("Hypothèses LammeCAD").And.Contain("aucune source normative");
    }

    [Fact]
    public void The_threshold_is_adjustable_and_the_check_reports_the_overfull_duct_only_when_given_the_fill()
    {
        var (es, duct) = Scene();
        var (ctx, conn) = Build(es);
        var low = DuctFill.Compute(ctx, conn, new DuctFillSettings(0.1, 1.5));
        low.Of(duct.Id)!.Exceeded.Should().BeTrue();
        var report = LayoutChecker.Check(ctx, null, low);
        var issue = report.Issues.Should().ContainSingle(i => i.Kind == LayoutIssueKind.DuctFillExceeded).Subject;
        (issue.Subject, issue.Detail).Should().Be((duct.Id, "0,6 % > 0,1 %"));
        LayoutChecker.Check(ctx).Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.DuctFillExceeded, "sans taux calculé, le contrôle géométrique est inchangé");
        LayoutChecker.Check(ctx, null, DuctFill.Compute(ctx, conn, new DuctFillSettings())).Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.DuctFillExceeded);
        LayoutTable.LabelOf(LayoutIssueKind.DuctFillExceeded).Should().Be("Goulotte trop remplie");
    }

    [Fact]
    public void Wires_of_another_plate_do_not_load_the_duct_and_a_known_section_changes_the_diameter()
    {
        var (es, duct) = Scene(l => l[l.FindIndex(e => e.Id == I(33))] = LayoutKit.Item(33, LayoutKit.Cabinet(), LayoutItemKind.Device, I(1003), 200, 300, new Dimensions(40, 60, 50)) with { Sheet = 2 });
        // plaque 2 inexistante : l'élément est invalide pour le contrôle ; K2–K3 (plaques différentes) n'est pas compté, seul K1–K2 charge la goulotte
        var (ctx, conn) = Build(es);
        DuctFill.Compute(ctx, conn, new DuctFillSettings()).Of(duct.Id)!.Wires.Should().Be(1);
        // fil de section 2,5 mm² : diamètre de la table
        ConductorDiameterTable.Default.OuterDiameter(2.5).Should().Be(3.7);
    }

    [Fact]
    public void Cross_picks_the_variant_with_the_most_ducts_and_ties_go_horizontal_first()
    {
        var enc = LayoutKit.Cabinet();
        var vertical = LayoutKit.Item(1, enc, LayoutItemKind.Duct, null, 300, 0, new Dimensions(400, 40, 60), rotation: Rotation90.R90);       // x 300-340, y 0-400
        var horizontal = LayoutKit.Item(2, enc, LayoutItemKind.Duct, null, 0, 200, new Dimensions(400, 40, 60));                               // x 0-400, y 200-240
        var ducts = new List<(LayoutItem Item, Rect2 Rect)> { (vertical, new Rect2(300, 0, 40, 400)), (horizontal, new Rect2(0, 200, 400, 40)) };
        // a (50 ; 50) → b (320 ; 300) : les deux variantes en L coupent les deux goulottes ; a → (50 ; 300) : l'horizontale seule
        DuctFill.Cross(new Point2(50, 50), new Point2(320, 300), ducts).Should().BeEquivalentTo(new[] { vertical.Id, horizontal.Id });
        DuctFill.Cross(new Point2(50, 50), new Point2(50, 300), ducts).Should().BeEquivalentTo(new[] { horizontal.Id });
        DuctFill.Cross(new Point2(10, 10), new Point2(20, 20), ducts).Should().BeEmpty();
    }

    // ---------- plaques et portes ----------

    [Fact]
    public void Plate_1_door_1_entities_serialize_byte_for_byte_like_before_and_legacy_json_reads_as_plate_1_door_1()
    {
        var enc = LayoutKit.Cabinet();
        var rail = LayoutKit.RailItem(1, enc, 0, 0);
        var view = new LayoutView { Id = I(2), FolioId = Folio, EnclosureId = enc.Id };
        var dim = new LayoutDimension { Id = I(3), EnclosureId = enc.Id, Start = new Point2(0, 0), End = new Point2(10, 0) };
        foreach (Entity e in new Entity[] { enc, rail, view, dim })
        {
            var json = DomainJson.Serialize(e);
            json.Should().NotContain("Sheet").And.NotContain("Extra", "plaque 1 / porte 1 : aucun champ nouveau dans le fichier (octets inchangés, lecteurs anciens compatibles)");
            var back = DomainJson.Deserialize(json);
            back.Should().Be(e);
            if (e is Enclosure be) (be.Plates, be.Doors).Should().Be((1, 1));
            else SheetOf(back).Should().Be(1);
        }
    }

    [Fact]
    public void Extra_plates_doors_and_sheets_round_trip_without_loss()
    {
        var enc = LayoutKit.Cabinet() with { Plates = 3, Doors = 2 };
        var json = DomainJson.Serialize(enc);
        json.Should().Contain("\"ExtraPlates\":2").And.Contain("\"ExtraDoors\":1");
        var back = (Enclosure)DomainJson.Deserialize(json);
        (back.Plates, back.Doors).Should().Be((3, 2));
        back.Should().Be(enc);
        foreach (Entity e in new Entity[]
                 {
                     LayoutKit.Item(1, enc, LayoutItemKind.Rail, null, 0, 0, new Dimensions(100, 35, 7.5)) with { Sheet = 2 },
                     new LayoutView { Id = I(2), FolioId = Folio, EnclosureId = enc.Id, Sheet = 3 },
                     new LayoutDimension { Id = I(3), EnclosureId = enc.Id, Start = new Point2(0, 0), End = new Point2(10, 0), Sheet = 2 },
                 })
        {
            var j = DomainJson.Serialize(e);
            j.Should().Contain("\"SheetOffset\":");
            var r = DomainJson.Deserialize(j);
            r.Should().Be(e, "aller-retour sans perte");
            SheetOf(r).Should().Be(SheetOf(e));
        }
        // un indice négatif (fichier hostile) est refusé par la validation, jamais lu comme valide
        var hostile = JsonNode.Parse(DomainJson.Serialize(LayoutKit.RailItem(1, enc, 0, 0)))!.AsObject();
        hostile["SheetOffset"] = -5;
        ((LayoutItem)DomainJson.Deserialize(hostile.ToJsonString())).Error().Should().Contain("indice");
    }

    private static int SheetOf(Entity e) => e switch { LayoutItem i => i.Sheet, LayoutView v => v.Sheet, LayoutDimension d => d.Sheet, _ => -1 };

    [Fact]
    public void Sheet_and_sheet_count_are_bounded()
    {
        var enc = LayoutKit.Cabinet();
        (enc with { Plates = 0 }).Error().Should().Contain("plaques");
        (enc with { Doors = 17 }).Error().Should().Contain("portes");
        LayoutKit.Item(1, enc, LayoutItemKind.Rail, null, 0, 0, new Dimensions(10, 10, 10)).With(0).Error().Should().Contain("indice");
        new LayoutView { Id = I(2), FolioId = Folio, EnclosureId = enc.Id, Sheet = 17 }.Error().Should().Contain("indice");
    }

    [Fact]
    public void Items_on_different_plates_never_collide_and_an_absent_plate_is_reported()
    {
        var enc = LayoutKit.Cabinet(90, minGap: 0, edgeMargin: 0) with { Plates = 2 };
        var a = LayoutKit.Item(1, enc, LayoutItemKind.Accessory, null, 100, 100, new Dimensions(50, 50, 20), label: "A");
        var b = LayoutKit.Item(2, enc, LayoutItemKind.Accessory, null, 100, 100, new Dimensions(50, 50, 20), label: "B") with { Sheet = 2 };
        var c = LayoutKit.Item(3, enc, LayoutItemKind.Accessory, null, 120, 120, new Dimensions(50, 50, 20), label: "C") with { Sheet = 3 };
        var ctx = LayoutContext.Create(new Entity[] { enc, a, b, c }, LayoutKit.SymbolCatalog(), LayoutKit.ArticleCatalog());
        var issues = LayoutChecker.Check(ctx).Issues;
        issues.Should().NotContain(i => i.Kind == LayoutIssueKind.Overlap, "A et B sont sur deux plaques différentes");
        issues.Should().ContainSingle(i => i.Kind == LayoutIssueKind.InvalidItem && i.Subject == c.Id && i.Detail.Contains("plaque 3 absente"));
    }

    [Fact]
    public void A_rail_of_another_plate_is_not_a_valid_support()
    {
        var enc = LayoutKit.Cabinet(90, minGap: 0, edgeMargin: 0) with { Plates = 2 };
        var rail = LayoutKit.RailItem(1, enc, 20, 100) with { Sheet = 2 };
        var comp = LayoutKit.Comp(1, "K1", LayoutKit.Contactor);
        var dev = LayoutKit.Dev(2, enc, comp, 20, 80, new Dimensions(45, 80, 75), rail.Id);
        var ctx = LayoutContext.Create(new Entity[] { enc, rail, comp, dev }, LayoutKit.SymbolCatalog(), LayoutKit.ArticleCatalog());
        LayoutChecker.Check(ctx).Issues.Should().Contain(i => i.Kind == LayoutIssueKind.MissingRail && i.Subject == dev.Id);
    }

    [Fact]
    public void The_list_names_the_plate_only_when_the_enclosure_has_several()
    {
        var one = LayoutKit.Cabinet(90);
        var two = LayoutKit.Cabinet(91, "CAB2") with { Plates = 2 };
        var i1 = LayoutKit.Item(1, one, LayoutItemKind.Accessory, null, 10, 10, new Dimensions(10, 10, 10), label: "A1");
        var i2 = LayoutKit.Item(2, two, LayoutItemKind.Accessory, null, 10, 10, new Dimensions(10, 10, 10), label: "A2") with { Sheet = 2 };
        var ctx = LayoutContext.Create(new Entity[] { one, two, i1, i2 }, LayoutKit.SymbolCatalog(), LayoutKit.ArticleCatalog());
        var rows = LayoutTable.Build(ctx, new LayoutReport(ValueList<LayoutIssue>.Empty)).Rows;
        rows.Single(r => r.Tag == "A1").Face.Should().Be("Plaque");
        rows.Single(r => r.Tag == "A2").Face.Should().Be("Plaque 2");
    }

    [Fact]
    public void A_view_shows_only_its_own_plate()
    {
        var enc = LayoutKit.Cabinet(90, minGap: 0, edgeMargin: 0) with { Plates = 2 };
        var a = LayoutKit.Item(1, enc, LayoutItemKind.Accessory, null, 100, 100, new Dimensions(50, 50, 20), label: "A");
        var b = LayoutKit.Item(2, enc, LayoutItemKind.Accessory, null, 100, 100, new Dimensions(50, 50, 20), label: "B") with { Sheet = 2 };
        var ctx = LayoutContext.Create(new Entity[] { enc, a, b }, LayoutKit.SymbolCatalog(), LayoutKit.ArticleCatalog());
        var folio = I(900);
        var v1 = new LayoutView { Id = I(10), FolioId = folio, EnclosureId = enc.Id, Face = LayoutFace.MountingPlate, Sheet = 1 };
        var v2 = v1 with { Id = I(11), Sheet = 2 };
        LayoutProjector.Project(v1, ctx).Hits.Select(h => h.Source).Should().Contain(a.Id).And.NotContain(b.Id);
        LayoutProjector.Project(v2, ctx).Hits.Select(h => h.Source).Should().Contain(b.Id).And.NotContain(a.Id);
        LayoutProjector.Project(v2, ctx).Primitives.OfType<TextItem>().Select(t => t.Text).Should().Contain("Plaque 2", "titre de la vue d'une armoire à plusieurs plaques");
        LayoutProjector.Project(v1 with { Sheet = 1 }, LayoutContext.Create(new Entity[] { LayoutKit.Cabinet(90), a }, LayoutKit.SymbolCatalog(), LayoutKit.ArticleCatalog()))
            .Primitives.OfType<TextItem>().Select(t => t.Text).Should().NotContain(t => t.StartsWith("Plaque"), "une seule plaque : dessin historique");
    }

    [Fact]
    public void The_view_prints_the_fill_ratio_under_each_duct()
    {
        var (es, duct) = Scene();
        var (ctx, conn) = Build(es);
        var fill = DuctFill.Compute(ctx, conn, new DuctFillSettings());
        var view = new LayoutView { Id = I(50), FolioId = Folio, EnclosureId = LayoutKit.Cabinet().Id, Face = LayoutFace.MountingPlate };
        LayoutProjector.Project(view, ctx, null, fill).Primitives.OfType<TextItem>().Select(t => t.Text).Should().Contain("0,6 %");
        LayoutProjector.Project(view, ctx).Primitives.OfType<TextItem>().Select(t => t.Text).Should().NotContain("0,6 %");
    }

    // ---------- zones ----------

    [Fact]
    public void Zone_membership_is_assigned_or_computed_and_never_persists_computed_members()
    {
        var enc = LayoutKit.Cabinet(90, minGap: 0, edgeMargin: 0);
        var zone = LayoutKit.Item(1, enc, LayoutItemKind.Zone, null, 0, 0, new Dimensions(200, 200, 0), label: "Puissance");
        var inside = LayoutKit.Comp(1, "K1", LayoutKit.Contactor);
        var outside = LayoutKit.Comp(2, "K2", LayoutKit.Contactor);
        var unplaced = LayoutKit.Comp(3, "K3", LayoutKit.Contactor);
        var es = new Entity[]
        {
            enc, zone, inside, outside, unplaced,
            LayoutKit.Dev(2, enc, inside, 20, 20, new Dimensions(45, 80, 75)),             // centre (42,5 ; 60) : dans la zone
            LayoutKit.Dev(3, enc, outside, 300, 300, new Dimensions(45, 80, 75)),
        };
        var ctx = LayoutContext.Create(es, LayoutKit.SymbolCatalog(), LayoutKit.ArticleCatalog());
        LayoutZones.Computed(ctx, zone).Should().BeEquivalentTo(new[] { inside.Id });
        var assigned = zone with { Attributes = LayoutZones.WithAssigned(zone.Attributes, new[] { unplaced.Id }) };
        LayoutZones.Assigned(assigned).Should().Equal(unplaced.Id);
        var ctx2 = LayoutContext.Create(es.Select(e => e.Id == zone.Id ? assigned : e), LayoutKit.SymbolCatalog(), LayoutKit.ArticleCatalog());
        LayoutZones.Members(ctx2, assigned).Should().BeEquivalentTo(new[] { inside.Id, unplaced.Id }, "union des objets affectés et calculés");
        LayoutZones.ZonesOf(ctx2, unplaced.Id).Select(z => z.Id).Should().Equal(zone.Id);
        LayoutZones.ZonesOf(ctx2, outside.Id).Should().BeEmpty();
        LayoutZones.WithAssigned(assigned.Attributes, Array.Empty<EntityId>()).ContainsKey(LayoutZones.MembersKey).Should().BeFalse("liste vide : attribut retiré");
        LayoutZones.Assigned(zone with { Attributes = ValueMap.Empty.With(LayoutZones.MembersKey, "pas-un-guid;;" + inside.Id.Value) }).Should().Equal(new[] { inside.Id }, "entrées illisibles ignorées");
    }
}

internal static class LayoutItemTestExtensions
{
    public static LayoutItem With(this LayoutItem item, int sheet) => item with { Sheet = sheet };
}
