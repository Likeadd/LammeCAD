using FluentAssertions;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Printing;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>P23 : disposition automatique (une transaction), synchronisation et orphelins, zones, encombrement réel, nomenclature sur le folio imprimé.</summary>
public class LayoutProTests
{
    private static readonly ArrangeOptions Std = new() { Gap = 10, RailHeight = 35, RailDepth = 7.5, DuctHeight = 40, DuctDepth = 60 };

    /// <summary>Armoire 600 × 800 (plaque 550 × 750, écart 10, marge 20, profondeur utile 200) et <paramref name="n"/> contacteurs K1…Kn de 45 × 80 × 75.</summary>
    private static (LayoutEnv Env, Enclosure Enc, List<Component> Comps) Env(int n, Func<int, string?>? article = null, Enclosure? enc = null)
    {
        var env = new LayoutEnv(false);
        enc ??= Cabinet();
        var comps = Enumerable.Range(1, n).Select(i => Comp(i, "K" + i, article == null ? Contactor : article(i))).ToList();
        env.Add(new Entity[] { enc }.Concat(comps).ToArray());
        return (env, enc, comps);
    }

    [Fact]
    public void AutoArrange_fills_rows_with_new_rails_and_ducts_in_one_undo_step_and_the_check_is_clean()
    {
        var (env, enc, _) = Env(12);
        int before = env.Doc.Count, steps = env.Doc.UndoHistory.Count;
        var plan = env.Cmd.AutoArrange(enc.Id, Std);
        plan.Devices.Should().HaveCount(12);
        plan.Rails.Should().HaveCount(2, "9 contacteurs de 45 mm + écarts de 10 mm tiennent sur 510 mm, les 3 autres ouvrent un second rail");
        plan.Ducts.Should().HaveCount(3, "une goulotte avant la première rangée et après chacune");
        plan.NotPlaced.Should().BeEmpty();
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        env.Doc.UndoName.Should().Be("Disposition automatique");
        env.Doc.Count.Should().Be(before + 12 + 2 + 3);
        env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Device).Should().OnlyContain(i => i.MountedOn != null);
        env.Service.Report.Issues.Should().BeEmpty("rails, goulottes et appareils respectent écart, marge, profondeur et axe de rail");
        env.Service.ToPlace.Should().BeEmpty();
        env.Doc.Undo();
        env.Doc.Count.Should().Be(before);
        env.Doc.Redo();
        env.Doc.Count.Should().Be(before + 17);
    }

    [Fact]
    public void Rails_and_ducts_take_their_section_from_the_options_and_devices_are_centred_on_the_rail_axis()
    {
        var (env, enc, _) = Env(2);
        env.Cmd.AutoArrange(enc.Id, Std with { RailArticle = Rail, RailLabel = "Rail" });
        var rail = env.Doc.All<LayoutItem>().Single(i => i.Kind == LayoutItemKind.Rail);
        rail.Size.Should().Be(new Dimensions(100, 35, 7.5), "longueur = emprise des deux appareils jointifs à 10 mm (45 + 10 + 45)");
        rail.ArticleRef.Should().Be(Rail);
        rail.Label.Should().Be("Rail 1");
        foreach (var d in env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Device))
        {
            d.Position.Y.Should().BeApproximately(rail.Position.Y + 17.5 - 40, 1e-9, "axe du rail = centre vertical de l'appareil (hauteur 80)");
            d.MountedOn.Should().Be(rail.Id);
        }
        env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Duct).Should().OnlyContain(i => i.Size!.Height == 40 && i.Size.Depth == 60 && i.Size.Width == 510);
    }

    [Fact]
    public void Existing_rail_is_completed_before_any_new_row_and_no_rail_is_created_when_it_is_enough()
    {
        var (env, enc, _) = Env(3);
        var rail = RailItem(100, enc, 25, 100);
        env.Add(rail);
        var plan = env.Cmd.AutoArrange(enc.Id, Std with { DuctHeight = 0 });
        plan.Rails.Should().BeEmpty();
        plan.Ducts.Should().BeEmpty();
        plan.Devices.Should().OnlyContain(d => d.ExistingRail == rail.Id && d.NewRail == null);
        env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Device).Select(i => i.Position.X).OrderBy(x => x).Should().Equal(25, 80, 135);
        env.Service.Report.Issues.Should().BeEmpty();
    }

    [Fact]
    public void Order_by_function_groups_the_function_letters_then_the_tag()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet();
        var comps = new[] { Comp(1, "X1", Contactor), Comp(2, "K2", Contactor), Comp(3, "Q1", Contactor), Comp(4, "K10", Contactor), Comp(5, "K1", Contactor) };
        env.Add(new Entity[] { enc }.Concat(comps).ToArray());
        env.Cmd.AutoArrange(enc.Id, Std with { Order = ArrangeOrder.Function, DuctHeight = 0 });
        var tags = env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Device).OrderBy(i => i.Position.X).Select(i => env.Service.Context.Target(i).Tag).ToList();
        tags.Should().Equal("K1", "K2", "K10", "Q1", "X1");
        var byTag = env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Device).OrderBy(i => i.Position.X).ToList();
        byTag.Should().HaveCount(5);
    }

    [Fact]
    public void Unknown_size_too_deep_and_no_room_are_reported_never_invented_and_nothing_is_written_when_nothing_fits()
    {
        var (env, enc, _) = Env(3, i => i switch { 1 => NoSize, 2 => null, _ => Contactor });
        var plan = env.Cmd.PlanArrangement(enc.Id, Std);
        plan.NotPlaced.Select(n => n.Reason).Should().Equal(ArrangeReason.UnknownSize, ArrangeReason.UnknownSize);
        plan.Devices.Should().ContainSingle();

        // plaque trop basse : la première rangée tient (goulottes comprises), pas la seconde
        var small = Cabinet() with { PlateHeight = 200, Height = 300 };
        var (env2, enc2, _) = Env(12, null, small);
        var plan2 = env2.Cmd.AutoArrange(enc2.Id, Std with { DuctHeight = 0 });
        plan2.Devices.Should().HaveCount(9);
        plan2.NotPlaced.Should().HaveCount(3).And.OnlyContain(n => n.Reason == ArrangeReason.NoRoom);

        // aucune place du tout : aucune écriture, aucune étape d'annulation
        var (env3, enc3, _) = Env(2, i => NoSize);
        int steps = env3.Doc.UndoHistory.Count, count = env3.Doc.Count;
        env3.Cmd.AutoArrange(enc3.Id, Std).IsEmpty.Should().BeTrue();
        env3.Doc.UndoHistory.Count.Should().Be(steps);
        env3.Doc.Count.Should().Be(count);

        // profondeur utile : appareil de 195 mm + rail de 7,5 mm > 200 mm
        env.Articles.Upsert(new Article { Reference = "DEMO-DEEP", Size = new Dimensions(40, 60, 195) });
        env.Service.InvalidateCatalog();
        var deep = Comp(9, "D1", "DEMO-DEEP");
        env.Add(deep);
        env.Cmd.PlanArrangement(enc.Id, Std with { Only = new HashSet<EntityId> { deep.Id } }).NotPlaced.Should().ContainSingle().Which.Reason.Should().Be(ArrangeReason.TooDeep);
    }

    [Fact]
    public void Only_places_the_chosen_objects_and_invalid_options_are_refused_without_writing()
    {
        var (env, enc, comps) = Env(4);
        var plan = env.Cmd.AutoArrange(enc.Id, Std with { Only = new HashSet<EntityId> { comps[2].Id } });
        plan.Devices.Should().ContainSingle().Which.Placeable.Target.Should().Be(comps[2].Id);
        env.Service.ToPlace.Should().HaveCount(3);
        int count = env.Doc.Count;
        var act = () => env.Cmd.AutoArrange(enc.Id, Std with { RailHeight = 0 });
        act.Should().Throw<ArgumentException>().WithMessage("*hauteur du rail*");
        env.Doc.Count.Should().Be(count);
    }

    [Fact]
    public void Zone_bounds_the_arrangement_and_creates_no_overlap_nor_bill_of_materials_line()
    {
        var (env, enc, _) = Env(6);
        var zone = env.Cmd.AddZone(enc.Id, LayoutFace.MountingPlate, new Point2(30, 300), 300, 400, "Puissance");
        zone.Kind.Should().Be(LayoutItemKind.Zone);
        zone.Size.Should().Be(new Dimensions(300, 400, 0));
        env.Service.Report.Issues.Should().BeEmpty("une zone ne chevauche rien");
        var plan = env.Cmd.AutoArrange(enc.Id, Std with { Zone = zone.Id, DuctHeight = 0 });
        plan.Devices.Should().HaveCount(6);
        plan.Rails.Should().HaveCount(2, "5 contacteurs de 45 mm tiennent sur 300 mm, le sixième ouvre une rangée");
        var area = new Rect2(30, 300, 300, 400);
        foreach (var d in plan.Devices) area.Contains(new Rect2(d.Position.X, d.Position.Y, d.Size.Width, d.Size.Height)).Should().BeTrue();
        env.Service.Report.Issues.Should().BeEmpty();
        env.Service.Table.Rows.Should().Contain(r => r.Kind == "Zone" && r.Tag == "Puissance");
        var act = () => env.Cmd.AddZone(enc.Id, LayoutFace.MountingPlate, new Point2(0, 0), 0, 10, "x");
        act.Should().Throw<ArgumentException>();
        (zone with { ArticleRef = Rail }).Error().Should().NotBeNull("une zone ne porte pas d'article");
    }

    [Fact]
    public void Zone_outside_the_face_is_flagged()
    {
        var (env, enc, _) = Env(0);
        env.Cmd.AddZone(enc.Id, LayoutFace.MountingPlate, new Point2(500, 700), 100, 100, "Hors");
        env.Service.Report.Issues.Should().ContainSingle().Which.Kind.Should().Be(LayoutIssueKind.OutsideFace);
    }

    [Fact]
    public void Deleting_a_schematic_component_leaves_a_flagged_orphan_removed_only_on_request()
    {
        var (env, enc, comps) = Env(2);
        env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comps[0].Id, new Point2(100, 100));
        env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comps[1].Id, new Point2(200, 100));
        using (var tx = env.Doc.Begin("supprimer K1")) { tx.Remove(comps[0].Id); tx.Commit(); }
        env.Doc.All<LayoutItem>().Should().HaveCount(2, "l'élément n'est pas supprimé en silence");
        var orphan = env.Service.Orphans.Should().ContainSingle().Subject;
        env.Service.Report.Issues.Should().Contain(i => i.Kind == LayoutIssueKind.MissingTarget && i.Subject == orphan.Id);
        var sync = env.Service.Sync();
        sync.Orphans.Should().ContainSingle();
        int steps = env.Doc.UndoHistory.Count;
        env.Cmd.RemoveOrphans().Should().Be(1);
        env.Doc.UndoHistory.Count.Should().Be(steps + 1);
        env.Service.Orphans.Should().BeEmpty();
        env.Doc.All<LayoutItem>().Should().ContainSingle();
        env.Cmd.RemoveOrphans().Should().Be(0);
        env.Doc.UndoHistory.Count.Should().Be(steps + 1, "rien à supprimer : aucune étape");
    }

    [Fact]
    public void Sync_lists_every_schematic_object_with_or_without_article_and_the_unknown_sizes()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet();
        env.Add(enc, Comp(1, "K1", Contactor), Comp(2, "K2", null), Comp(3, "K3", NoSize),
            new TerminalStrip { Id = Id(2000), Tag = "X1" });
        var r = env.Service.Sync();
        r.ToPlace.Select(p => p.Tag).Should().BeEquivalentTo("K1", "K2", "K3", "X1");
        r.WithArticle.Should().Be(2);
        r.WithoutArticle.Should().Be(2);
        r.UnknownSize.Select(u => u.Placeable.Tag).Should().BeEquivalentTo("K2", "K3", "X1");
        r.Orphans.Should().BeEmpty();
    }

    [Fact]
    public void The_printed_layout_folio_carries_dimensions_and_the_layout_bill_of_materials()
    {
        var env = new LayoutEnv(false);
        var enc = Cabinet();
        env.Add(Comp(1, "K1", Contactor), Comp(2, "K2", NoSize));
        var (_, front, plate) = env.Cmd.PlaceEnclosure(enc, env.Folio.Id);
        var created = env.Doc.All<Enclosure>().Single();
        var k1 = env.Doc.All<Component>().Single(c => c.Tag == "K1");
        env.Cmd.PlaceItem(created.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, k1.Id, new Point2(100, 100));
        env.Cmd.PlaceItem(created.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, env.Doc.All<Component>().Single(c => c.Tag == "K2").Id, new Point2(300, 100));
        env.Cmd.AddDimension(created.Id, LayoutFace.MountingPlate, new Point2(100, 50), new Point2(300, 50));

        var print = new PrintService(env.Doc, SymbolCatalog(), () => env.Service);
        var drawing = print.Plan(FolioSelection.All).Pages.Single(p => p.Drawing.FolioId == env.Folio.Id).Drawing;
        var texts = drawing.Items.OfType<DrawText>().Select(t => t.Text).ToList();
        texts.Should().Contain("Nomenclature d'implantation");
        texts.Should().Contain("K1").And.Contain("K2");
        texts.Should().Contain(t => t.Contains("45 × 80 × 75"), "encombrement de l'article");
        texts.Should().Contain("?", "encombrement inconnu signalé dans la nomenclature et par le marqueur");
        texts.Should().Contain("200", "cote recalculée de 200 mm");
        texts.Should().Contain("550").And.Contain("750", "cotes hors-tout de la plaque");
        front.Face.Should().Be(LayoutFace.Front);
        plate.Face.Should().Be(LayoutFace.MountingPlate);
    }
}
