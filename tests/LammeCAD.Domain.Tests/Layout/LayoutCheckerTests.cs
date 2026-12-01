using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Tests.Terminals;
using Xunit;
using Xunit.Abstractions;
using static LammeCAD.TestSupport.LayoutKit;
using Random = System.Random;

namespace LammeCAD.Domain.Tests.Layout;

/// <summary>Scénarios aléatoires d'implantation (tout l'aléa découle de la graine).</summary>
internal static class LayoutScenario
{
    public static EntityId RId(Random r)
    {
        var b = new byte[16];
        r.NextBytes(b);
        return new EntityId(new Guid(b));
    }

    public static List<Entity> Make(Random r, int n, bool views = true)
    {
        var f = new Folio { Id = RId(r), Number = 1, Kind = FolioKind.Layout };
        var es = new List<Entity> { new ProjectInfo { Id = RId(r) }, f };
        var encs = Enumerable.Range(0, r.Next(1, 3)).Select(i => new Enclosure
        {
            Id = RId(r), Location = "CAB" + (i + 1), Width = 600, Height = 800, Depth = 250, PlateWidth = 550, PlateHeight = 750,
            UsableDepth = r.Next(2) == 0 ? 0 : 100 + r.Next(100), Rules = new LayoutRules(r.Next(3) == 0 ? 0 : r.Next(0, 15), r.Next(3) == 0 ? 0 : r.Next(0, 25)),
        }).ToList();
        es.AddRange(encs);
        var comps = Enumerable.Range(0, Math.Max(1, n / 2)).Select(i => new Component
        {
            Id = RId(r), Tag = "K" + r.Next(1, Math.Max(2, n / 3)), ArticleRef = r.Next(3) == 0 ? null : r.Next(2) == 0 ? "DEMO-CT-45" : "DEMO-NOSIZE",
            Attributes = r.Next(6) == 0 ? ValueMap.Empty.With("location", "CAB" + r.Next(1, 4)) : ValueMap.Empty,
        }).ToList();
        es.AddRange(comps);
        var rails = new List<LayoutItem>();
        for (int i = 0; i < n; i++)
        {
            var enc = encs[r.Next(encs.Count)];
            var face = r.Next(3) == 0 ? LayoutFace.Front : LayoutFace.MountingPlate;
            double x = r.Next(-20, 560), y = r.Next(-20, 760);
            var rot = (Rotation90)(90 * r.Next(4));
            LayoutItem it;
            int k = r.Next(10);
            if (k == 0)
            {
                it = new LayoutItem { Id = RId(r), EnclosureId = enc.Id, Face = face, Kind = LayoutItemKind.Rail, Position = new Point2(x, y), Rotation = rot, Size = new Dimensions(r.Next(50, 400), 35, 7.5), Label = "R" };
                rails.Add(it);
            }
            else if (k == 1)
                it = new LayoutItem { Id = RId(r), EnclosureId = enc.Id, Face = face, Kind = LayoutItemKind.Duct, Position = new Point2(x, y), Rotation = rot, Size = new Dimensions(r.Next(50, 300), 40, 60), ArticleRef = "DEMO-DUCT-40" };
            else
            {
                var target = r.Next(25) == 0 ? RId(r) : comps[r.Next(comps.Count)].Id;
                var mounted = rails.Count > 0 && r.Next(3) == 0 ? rails[r.Next(rails.Count)].Id : (EntityId?)null;
                it = new LayoutItem
                {
                    Id = RId(r), EnclosureId = enc.Id, Face = face, Kind = LayoutItemKind.Device, Target = target, Position = new Point2(x, y), Rotation = rot, MountedOn = mounted,
                    Size = r.Next(5) == 0 ? null : new Dimensions(r.Next(10, 90), r.Next(10, 90), r.Next(10, 210)),
                };
            }
            es.Add(it);
        }
        if (views)
            for (int i = 0; i < r.Next(0, 4); i++)
                es.Add(new LayoutView { Id = RId(r), FolioId = f.Id, EnclosureId = encs[r.Next(encs.Count)].Id, Face = (LayoutFace)r.Next(2), ScaleDenominator = new[] { 1, 2, 5, 10, 20, 25, 50 }[r.Next(7)], Origin = new Point2(r.Next(0, 100), r.Next(0, 100)) });
        for (int i = 0; i < r.Next(0, 3); i++)
            es.Add(new LayoutDimension { Id = RId(r), EnclosureId = encs[r.Next(encs.Count)].Id, Face = (LayoutFace)r.Next(2), Start = new Point2(0, r.Next(0, 100)), End = new Point2(r.Next(10, 500), r.Next(0, 100)), Offset = r.Next(-20, 20) });
        return es;
    }

    public static LayoutContext Ctx(IEnumerable<Entity> es) => LayoutContext.Create(es, SymbolCatalog(), ArticleCatalog());

    public static List<Entity> Shuffle(List<Entity> es, Random r) => es.OrderBy(_ => r.Next()).ToList();
}

/// <summary>T4 [CRITIQUE] : contrôles géométriques, cas dorés G2 et G3, propriétés et performance.</summary>

public class LayoutCheckerTests
{
    private static LayoutContext Ctx(IEnumerable<Entity> es) => LayoutScenario.Ctx(es);
    private static LayoutReport Check(IEnumerable<Entity> es, EntityId? enc = null) => LayoutChecker.Check(Ctx(es), enc);
    private static List<(LayoutIssueKind, EntityId, EntityId?, string)> Tuples(LayoutReport r) => r.Issues.Select(i => (i.Kind, i.Subject, i.Other, i.Detail)).ToList();

    [Fact]
    public void G2_eight_hand_placed_devices_give_exactly_the_expected_issues()
    {
        var (es, _, rail, _) = G2();
        var r = Check(es);
        // Id : Q1…Q8 = Id(11…18), rail = Id(100)
        Tuples(r).Should().Equal(new (LayoutIssueKind, EntityId, EntityId?, string)[]
        {
            (LayoutIssueKind.OutsideFace, Id(11), null, "12,0"),
            (LayoutIssueKind.Overlap, Id(12), Id(13), "20 × 40"),
            (LayoutIssueKind.GapViolation, Id(13), Id(14), "6,000"),
            (LayoutIssueKind.EdgeMarginViolation, Id(15), null, "10,000"),
            (LayoutIssueKind.DepthExceeded, Id(16), null, "202,5 > 200"),
            (LayoutIssueKind.NotOnRail, Id(18), rail.Id, "l'appareil n'est pas sur l'axe du rail ou dépasse ses extrémités"),
        });
        r.Issues.Should().NotContain(i => i.Subject == Id(17) || i.Other == Id(17), "Q7 est jointif de Q6 sur le même rail");
        r.Issues.Should().NotContain(i => i.Subject == rail.Id, "un élément et son rail ne s'excluent pas");
        LayoutReport.Disclaimer.Should().Contain("ni vérification IEC 61439").And.Contain("distance d'isolement");
    }

    [Fact]
    public void G2_is_the_same_with_the_enclosure_filter_and_unknown_enclosure_gives_nothing()
    {
        var (es, enc, _, _) = G2();
        Check(es, enc.Id).Should().Be(Check(es));
        Check(es, Id(777)).Issues.Should().BeEmpty();
    }

    [Fact]
    public void G3_consistency_issues()
    {
        var e1 = Cabinet(1, "CAB1", 0, 0, 0);
        var e2 = Cabinet(2, "+CAB1", 0, 0, 0);
        var es = new List<Entity> { e1, e2 };
        var size = new Dimensions(40, 40, 30);
        var k1 = Comp(10, "K1"); var q1 = Comp(11, "Q1", location: "CAB2"); var k2 = Comp(12, "K2", location: "CAB1");
        var k5a = Comp(13, "K5"); var k5b = Comp(14, "K5");
        es.AddRange(new Entity[] { k1, q1, k2, k5a, k5b });
        es.Add(Item(20, e1, LayoutItemKind.Device, k1.Id, 0, 0, size));
        es.Add(Item(21, e1, LayoutItemKind.Device, k1.Id, 100, 0, size));
        es.Add(Item(22, e1, LayoutItemKind.Device, q1.Id, 0, 100, size));
        es.Add(Item(23, e1, LayoutItemKind.Device, Id(999), 100, 100, size));
        es.Add(Item(24, e1, LayoutItemKind.Device, k5a.Id, 200, 0, size));
        es.Add(Item(25, e1, LayoutItemKind.Device, k5b.Id, 300, 0, size));

        var t = Tuples(Check(es));
        t.Should().BeEquivalentTo(new (LayoutIssueKind, EntityId, EntityId?, string)[]
        {
            (LayoutIssueKind.MissingTarget, Id(23), Id(999), Id(999).ToString()),
            (LayoutIssueKind.DuplicatePlacement, Id(20), Id(21), "K1"),
            (LayoutIssueKind.DuplicatePlacement, Id(21), Id(20), "K1"),
            (LayoutIssueKind.LocationConflict, Id(22), e1.Id, "Q1 : +CAB2 ≠ +CAB1"),
            (LayoutIssueKind.DuplicateTag, Id(24), Id(25), "K5"),
            (LayoutIssueKind.DuplicateTag, Id(25), Id(24), "K5"),
            (LayoutIssueKind.DuplicateEnclosureLocation, e1.Id, e2.Id, "CAB1"),
            (LayoutIssueKind.DuplicateEnclosureLocation, e2.Id, e1.Id, "CAB1"),
            (LayoutIssueKind.Unplaced, k2.Id, e1.Id, "K2 : +CAB1"),
        });
    }

    [Fact]
    public void Item_flush_with_the_face_edge_is_inside()
    {
        var e = Cabinet(1, "CAB1", 0, 0, 0);
        var c = Comp(10, "K1");
        var inside = Item(20, e, LayoutItemKind.Device, c.Id, 500, 700, new Dimensions(50, 50, 10));
        Check(new Entity[] { e, c, inside }).Issues.Should().BeEmpty();
        Check(new Entity[] { e, c, inside with { Position = new Point2(500.01, 700) } }).Issues.Should().ContainSingle(i => i.Kind == LayoutIssueKind.OutsideFace);
        Check(new Entity[] { e, c, inside with { Position = new Point2(-0.5, 0) } }).Issues.Should().ContainSingle(i => i.Kind == LayoutIssueKind.OutsideFace && i.Detail == "0,5");
        Check(new Entity[] { e, c, inside with { Face = LayoutFace.Front } }).Issues.Should().BeEmpty("la face avant mesure 600 × 800");
    }

    [Fact]
    public void Touching_items_do_not_overlap_but_violate_the_minimum_gap()
    {
        var e = Cabinet(1, "CAB1", 5, 0, 0);
        var a = Comp(10, "K1"); var b = Comp(11, "K2");
        var es = new Entity[] { e, a, b, Item(20, e, LayoutItemKind.Device, a.Id, 0, 0, new Dimensions(50, 50, 10)), Item(21, e, LayoutItemKind.Device, b.Id, 50, 0, new Dimensions(50, 50, 10)) };
        var r = Check(es);
        r.Issues.Should().ContainSingle().Which.Should().Match<LayoutIssue>(i => i.Kind == LayoutIssueKind.GapViolation && i.Detail == "0,000");
        Check(es.Select(x => x is Enclosure en ? en with { Rules = new LayoutRules(0, 0) } : x)).Issues.Should().BeEmpty();
    }

    [Fact]
    public void Vertical_rail_uses_the_swapped_axis()
    {
        var e = Cabinet(1, "CAB1", 0, 0, 0);
        var rail = Item(5, e, LayoutItemKind.Rail, null, 100, 100, new Dimensions(500, 35, 7.5), rotation: Rotation90.R90);   // emprise 35 × 500
        var c1 = Comp(10, "K1"); var c2 = Comp(11, "K2"); var c3 = Comp(12, "K3");
        var ok = Item(20, e, LayoutItemKind.Device, c1.Id, 110, 120, new Dimensions(30, 40, 20), rail.Id);          // x 110–140 traverse l'axe 117,5
        var off = Item(21, e, LayoutItemKind.Device, c2.Id, 200, 120, new Dimensions(30, 40, 20), rail.Id);         // axe hors de l'appareil
        var tooLong = Item(22, e, LayoutItemKind.Device, c3.Id, 110, 560, new Dimensions(30, 80, 20), rail.Id);     // dépasse l'extrémité basse (600)
        var r = Check(new Entity[] { e, rail, c1, c2, c3, ok, off, tooLong });
        r.Issues.Where(i => i.Kind == LayoutIssueKind.NotOnRail).Select(i => i.Subject).Should().BeEquivalentTo(new[] { off.Id, tooLong.Id });
    }

    [Fact]
    public void Missing_rail_when_mounted_on_another_face_or_on_a_deleted_rail_or_a_non_rail()
    {
        var e = Cabinet(1, "CAB1", 0, 0, 0);
        var otherFaceRail = Item(5, e, LayoutItemKind.Rail, null, 0, 100, new Dimensions(500, 35, 7.5), face: LayoutFace.Front);
        var duct = Item(6, e, LayoutItemKind.Duct, null, 0, 300, new Dimensions(500, 40, 60));
        var c = Comp(10, "K1"); var c2 = Comp(11, "K2"); var c3 = Comp(12, "K3");
        var a = Item(20, e, LayoutItemKind.Device, c.Id, 0, 100, new Dimensions(30, 40, 20), otherFaceRail.Id);
        var b = Item(21, e, LayoutItemKind.Device, c2.Id, 100, 100, new Dimensions(30, 40, 20), Id(888));
        var d = Item(22, e, LayoutItemKind.Device, c3.Id, 200, 100, new Dimensions(30, 40, 20), duct.Id);
        var r = Check(new Entity[] { e, otherFaceRail, duct, c, c2, c3, a, b, d });
        r.Issues.Where(i => i.Kind == LayoutIssueKind.MissingRail).Select(i => (i.Subject, i.Other)).Should().BeEquivalentTo(new (EntityId, EntityId?)[] { (a.Id, otherFaceRail.Id), (b.Id, Id(888)), (d.Id, duct.Id) });
        r.Issues.Should().NotContain(i => i.Kind == LayoutIssueKind.NotOnRail, "pas de rail valable : MissingRail seul");
    }

    [Fact]
    public void Unknown_size_is_reported_and_excluded_from_geometry()
    {
        var e = Cabinet(1, "CAB1", 10, 20, 100);
        var known = Comp(10, "K1", Contactor); var unknown = Comp(11, "K2", NoSize);
        var a = Item(20, e, LayoutItemKind.Device, known.Id, 100, 100);
        var b = Item(21, e, LayoutItemKind.Device, unknown.Id, 100, 100);   // même position : aucun Overlap, car dimension inconnue
        var r = Check(new Entity[] { e, known, unknown, a, b });
        r.Issues.Should().ContainSingle().Which.Should().Match<LayoutIssue>(i => i.Kind == LayoutIssueKind.UnknownSize && i.Subject == b.Id && i.Detail.Contains(NoSize));
    }

    [Fact]
    public void Wrong_target_type_is_an_invalid_target_and_a_strip_is_not_a_device()
    {
        var e = Cabinet(1, "CAB1", 0, 0, 0);
        var strip = new TerminalStrip { Id = Id(30), Tag = "X1" };
        var bad = Item(20, e, LayoutItemKind.Device, strip.Id, 0, 0, new Dimensions(10, 10, 10));
        Tuples(Check(new Entity[] { e, strip, bad })).Should().Contain(t => t.Item1 == LayoutIssueKind.InvalidTarget && t.Item2 == bad.Id);
    }

    [Fact]
    public void Forged_data_is_reported_never_thrown()
    {
        var bad = Cabinet(1) with { Width = -1 };
        var good = Cabinet(2, "CAB2");
        var c = Comp(10, "K1");
        var es = new List<Entity>
        {
            bad, good, c,
            Item(20, bad, LayoutItemKind.Device, c.Id, 0, 0, new Dimensions(10, 10, 10)),                          // armoire invalide : ignoré
            Item(21, good, LayoutItemKind.Device, c.Id, 0, 0, new Dimensions(10, 10, 10)) with { EnclosureId = Id(555) },   // armoire absente
            Item(22, good, LayoutItemKind.Device, c.Id, 0, 0, new Dimensions(10, 10, 10)) with { Position = new Point2(double.NaN, 0) },   // élément invalide
            new LayoutView { Id = Id(40), FolioId = Id(900), EnclosureId = Id(556) },
            new LayoutDimension { Id = Id(41), EnclosureId = Id(557), Start = new Point2(0, 0), End = new Point2(1, 0) },
            good with { Id = Id(3), Location = "CAB3", BoardId = Id(666) },
        };
        var kinds = Check(es).Issues.Select(i => i.Kind).ToList();
        kinds.Should().BeEquivalentTo(new[]
        {
            LayoutIssueKind.MissingEnclosure, LayoutIssueKind.InvalidEnclosure, LayoutIssueKind.InvalidItem, LayoutIssueKind.MissingEnclosure,
            LayoutIssueKind.MissingEnclosure, LayoutIssueKind.MissingBoard,
        });
        kinds.Should().BeInAscendingOrder();
    }

    [Fact]
    public void Extreme_dimensions_do_not_overflow()
    {
        var e = new Enclosure { Id = Id(1), Width = 100_000, Height = 100_000, Depth = 100_000, PlateWidth = 100_000, PlateHeight = 100_000 };
        var c = Comp(10, "K1");
        var it = Item(20, e, LayoutItemKind.Device, c.Id, 99_990, 99_990, new Dimensions(100_000, 100_000, 100_000));
        var r = Check(new Entity[] { e, c, it });
        r.Issues.Should().ContainSingle(i => i.Kind == LayoutIssueKind.OutsideFace && i.Detail == "99990,0");
    }

    [Fact]
    public void Same_face_in_two_enclosures_and_two_faces_do_not_interfere()
    {
        var e1 = Cabinet(1, "CAB1", 0, 0, 0); var e2 = Cabinet(2, "CAB2", 0, 0, 0);
        var a = Comp(10, "K1"); var b = Comp(11, "K2");
        var sz = new Dimensions(50, 50, 10);
        var es = new Entity[]
        {
            e1, e2, a, b,
            Item(20, e1, LayoutItemKind.Device, a.Id, 0, 0, sz), Item(21, e2, LayoutItemKind.Device, b.Id, 0, 0, sz),
            Item(22, e1, LayoutItemKind.Accessory, null, 0, 0, sz, face: LayoutFace.Front),
        };
        Check(es).Issues.Should().BeEmpty();
    }

    [Fact]
    public void Depth_is_only_checked_on_the_mounting_plate_with_a_positive_usable_depth()
    {
        var e = Cabinet(1, "CAB1", 0, 0, 100);
        var c = Comp(10, "K1");
        var deep = Item(20, e, LayoutItemKind.Device, c.Id, 0, 0, new Dimensions(10, 10, 101));
        Check(new Entity[] { e, c, deep }).Issues.Should().ContainSingle(i => i.Kind == LayoutIssueKind.DepthExceeded);
        Check(new Entity[] { e, c, deep with { Face = LayoutFace.Front } }).Issues.Should().BeEmpty();
        Check(new Entity[] { e with { UsableDepth = 0 }, c, deep }).Issues.Should().BeEmpty();
        Check(new Entity[] { e, c, deep with { Size = new Dimensions(10, 10, 100) } }).Issues.Should().BeEmpty();
    }

    // ---------- propriétés ----------

    [Property(MaxTest = 120)]
    public Property Results_are_identical_for_any_permutation_of_the_input(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = LayoutScenario.Make(r, r.Next(5, 40));
        var a = LayoutScenario.Ctx(es);
        var b = LayoutScenario.Ctx(LayoutScenario.Shuffle(es, r));
        var c = LayoutScenario.Ctx(Enumerable.Reverse(es).ToList());
        var ra = LayoutChecker.Check(a);
        bool ok = ra == LayoutChecker.Check(b) && ra == LayoutChecker.Check(c)
            && LayoutTable.Build(a, ra) == LayoutTable.Build(b, LayoutChecker.Check(b)) && LayoutTable.Build(a, ra) == LayoutTable.Build(c, ra)
            && a.Items.All(i => LayoutSizes.Resolve(i, a) == LayoutSizes.Resolve(i, b) && LayoutSizes.Resolve(i, a) == LayoutSizes.Resolve(i, c));
        foreach (var v in a.Views)
            ok &= LayoutProjector.Project(v, a, ra) == LayoutProjector.Project(v, b, ra) && LayoutProjector.Project(v, a, ra) == LayoutProjector.Project(v, c, ra);
        return ok.Label($"graine {graine.Item}");
    }

    [Property(MaxTest = 120)]
    public Property Checks_do_not_depend_on_views_or_scale(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var es = LayoutScenario.Make(r, r.Next(5, 40));
        var reference = LayoutChecker.Check(LayoutScenario.Ctx(es));
        var without = es.Where(e => e is not LayoutView).ToList();
        var rescaled = es.Select(e => e is LayoutView v ? v with { ScaleDenominator = v.ScaleDenominator == 1 ? 50 : 1 } : e).ToList();
        var extra = new List<Entity>(es) { new LayoutView { Id = LayoutScenario.RId(r), FolioId = es.OfType<Folio>().First().Id, EnclosureId = es.OfType<Enclosure>().First().Id, ScaleDenominator = 20 } };
        bool ok = reference == LayoutChecker.Check(LayoutScenario.Ctx(without)) && reference == LayoutChecker.Check(LayoutScenario.Ctx(rescaled)) && reference == LayoutChecker.Check(LayoutScenario.Ctx(extra));
        return ok.Label($"graine {graine.Item}");
    }

    [Property(MaxTest = 60)]
    public Property Sweep_equals_the_quadratic_reference_on_200_elements(DoNotSize<int> graine)
    {
        var r = new Random(graine.Item);
        var e = new Enclosure { Id = LayoutScenario.RId(r), Location = "CAB1", Width = 600, Height = 800, Depth = 250, PlateWidth = 550, PlateHeight = 750, Rules = new LayoutRules(r.Next(0, 12), r.Next(0, 20)) };
        var es = new List<Entity> { e };
        for (int i = 0; i < 200; i++)
            es.Add(new LayoutItem
            {
                Id = LayoutScenario.RId(r), EnclosureId = e.Id, Face = LayoutFace.MountingPlate, Kind = LayoutItemKind.Accessory, Position = new Point2(r.Next(-10, 520), r.Next(-10, 720)),
                Rotation = (Rotation90)(90 * r.Next(4)), Size = new Dimensions(r.Next(5, 60), r.Next(5, 60), r.Next(5, 60)),
            });
        var ctx = LayoutScenario.Ctx(es);
        var fast = LayoutChecker.Check(ctx);
        return (fast == LayoutChecker.CheckExhaustive(ctx) && fast.Issues.Count > 0).Label($"graine {graine.Item}, {fast.Issues.Count} anomalies");
    }

}

/// <summary>2 000 éléments sur une face (médiane de 5, Debug) : Check &lt; 200 ms, Project &lt; 100 ms, Table &lt; 100 ms.</summary>
[Collection(P5PerformanceCollection.Name)]
public class LayoutPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void Performance_on_2000_elements_on_one_face()
    {
        var e = Cabinet(1, "CAB1", 3, 10, 200) with { PlateWidth = 600, PlateHeight = 800 };
        var es = new List<Entity> { e, new Folio { Id = Id(900), Kind = FolioKind.Layout } };
        for (int i = 0; i < 2000; i++)
        {
            var c = Comp(i + 1, "K" + i, i % 3 == 0 ? Contactor : null);
            es.Add(c);
            es.Add(Item(10_000 + i, e, LayoutItemKind.Device, c.Id, 10 + (i % 50 * 11), 10 + (i / 50 * 19), i % 3 == 0 ? null : new Dimensions(10, 14, 30)));
        }
        var view = View(5_000, e, Id(900), LayoutFace.MountingPlate, 5);
        es.Add(view);
        long M(string name, Action a) => TerminalPerformanceTests.Median(output, name, a);

        LayoutContext ctx = null!;
        M("LayoutContext.Create", () => ctx = LayoutScenario.Ctx(es));
        M("LayoutChecker.Check (contexte neuf)", () => LayoutChecker.Check(LayoutScenario.Ctx(es))).Should().BeLessThan(200);
        var report = LayoutChecker.Check(ctx);
        report.Issues.Should().NotBeEmpty();
        M("LayoutProjector.Project", () => LayoutProjector.Project(view, ctx, report)).Should().BeLessThan(100);
        M("LayoutTable.Build", () => LayoutTable.Build(ctx, report)).Should().BeLessThan(100);
    }
}
