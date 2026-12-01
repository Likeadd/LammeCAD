using FluentAssertions;
using LammeCAD.Application.Layout;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Application.Tests;

/// <summary>P24 : plusieurs plaques et portes, disposition verticale et en face avant, zones affectées, réglages du remplissage des goulottes.</summary>
public class LayoutSheetsTests
{
    private static readonly ArrangeOptions Std = new() { Gap = 10, RailHeight = 35, RailDepth = 7.5 };

    private static (LayoutEnv Env, Enclosure Enc, List<Component> Comps) Env(int n, Enclosure? enc = null)
    {
        var env = new LayoutEnv(false);
        enc ??= Cabinet();
        var comps = Enumerable.Range(1, n).Select(i => Comp(i, "K" + i, Contactor)).ToList();
        env.Add(new Entity[] { enc }.Concat(comps).ToArray());
        return (env, enc, comps);
    }

    [Fact]
    public void Sheet_count_is_bounded_and_a_used_plate_cannot_be_removed_silently()
    {
        var (env, enc, _) = Env(0);
        env.Cmd.SetSheetCount(enc.Id, plates: 2, doors: 3);
        var e2 = env.Get<Enclosure>(enc.Id);
        (e2.Plates, e2.Doors).Should().Be((2, 3));
        env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(20, 20), new Dimensions(100, 35, 7.5), sheet: 2);
        FluentActions.Invoking(() => env.Cmd.SetSheetCount(enc.Id, plates: 1)).Should().Throw<InvalidOperationException>().WithMessage("*plaque 2*");
        FluentActions.Invoking(() => env.Cmd.EditEnclosure(e2 with { Plates = 1 })).Should().Throw<InvalidOperationException>().WithMessage("*plaque 2*");
        FluentActions.Invoking(() => env.Cmd.SetSheetCount(enc.Id, plates: 17)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => env.Cmd.SetSheetCount(enc.Id, doors: 0)).Should().Throw<ArgumentException>();
        env.Cmd.SetSheetCount(enc.Id, doors: 1).Doors.Should().Be(1, "la porte 3 est libre");
        env.Get<Enclosure>(enc.Id).Plates.Should().Be(2, "le refus n'a rien écrit");
    }

    [Fact]
    public void Placing_on_an_absent_plate_is_refused_and_each_plate_has_its_own_rails()
    {
        var (env, enc, comps) = Env(1, Cabinet() with { Plates = 2 });
        FluentActions.Invoking(() => env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(20, 20), new Dimensions(100, 35, 7.5), sheet: 3))
            .Should().Throw<InvalidOperationException>().WithMessage("*plaque 3 absente*");
        FluentActions.Invoking(() => env.Cmd.AddRail(enc.Id, LayoutFace.Front, new Point2(20, 20), new Dimensions(100, 35, 7.5), sheet: 2))
            .Should().Throw<InvalidOperationException>().WithMessage("*porte 2 absente*");
        var rail1 = env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(20, 100), new Dimensions(200, 35, 7.5));
        var rail2 = env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(20, 100), new Dimensions(200, 35, 7.5), sheet: 2);
        rail1.Sheet.Should().Be(1);
        rail2.Sheet.Should().Be(2);
        env.Service.Report.Issues.Should().BeEmpty("deux rails superposés mais sur deux plaques");
        var dev = env.Cmd.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, comps[0].Id, new Point2(30, 80), sheet: 2);
        dev.Sheet.Should().Be(2);
        FluentActions.Invoking(() => env.Cmd.Mount(dev.Id, rail1.Id)).Should().Throw<InvalidOperationException>().WithMessage("*même plaque*");
        env.Cmd.Mount(dev.Id, rail2.Id);
        env.Get<LayoutItem>(dev.Id).MountedOn.Should().Be(rail2.Id);
    }

    [Fact]
    public void A_view_per_plate_and_the_projected_scene_shows_that_plate_only()
    {
        var (env, enc, _) = Env(0, Cabinet() with { Plates = 2 });
        env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(20, 100), new Dimensions(200, 35, 7.5), label: "R1");
        var rail2 = env.Cmd.AddRail(enc.Id, LayoutFace.MountingPlate, new Point2(20, 300), new Dimensions(200, 35, 7.5), label: "R2", sheet: 2);
        var v2 = env.Cmd.AddView(enc.Id, LayoutFace.MountingPlate, env.Folio.Id, sheet: 2);
        v2.Sheet.Should().Be(2);
        FluentActions.Invoking(() => env.Cmd.AddView(enc.Id, LayoutFace.MountingPlate, env.Folio.Id, sheet: 5)).Should().Throw<InvalidOperationException>();
        LayoutProjector.Project(v2, env.Service.Context).Hits.Select(h => h.Source).Should().Contain(rail2.Id).And.HaveCount(2, "face + rail 2");
        env.Doc.Undo();
        env.Doc.All<LayoutView>().Should().BeEmpty("une vue = une étape d'annulation");
    }

    [Fact]
    public void Vertical_arrangement_stacks_devices_on_a_vertical_rail_and_the_check_is_clean()
    {
        var (env, enc, _) = Env(3);
        var plan = env.Cmd.AutoArrange(enc.Id, Std with { Direction = ArrangeDirection.Vertical });
        plan.Rails.Should().ContainSingle().Which.Should().Be(new ArrangedRail(0, new Point2(25, 20), 260, true), "3 × 80 de haut + 2 écarts de 10, axe du rail sur l'axe des appareils");
        plan.Devices.Select(d => d.Position).Should().Equal(new Point2(20, 20), new Point2(20, 110), new Point2(20, 200));
        var rail = env.Doc.All<LayoutItem>().Single(i => i.Kind == LayoutItemKind.Rail);
        (rail.Rotation, rail.Position, rail.Size).Should().Be((Rotation90.R90, new Point2(25, 20), new Dimensions(260, 35, 7.5)));
        env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Device).Should().OnlyContain(i => i.MountedOn == rail.Id);
        env.Service.Report.Issues.Should().BeEmpty();
    }

    [Fact]
    public void Vertical_arrangement_opens_a_second_column_when_the_first_is_full_and_completes_an_existing_vertical_rail()
    {
        var (env, enc, _) = Env(10);
        var plan = env.Cmd.PlanArrangement(enc.Id, Std with { Direction = ArrangeDirection.Vertical });
        plan.Rails.Should().HaveCount(2, "8 appareils de 80 mm + écarts de 10 mm tiennent sur 710 mm de haut : les 2 suivants ouvrent une colonne");
        plan.Rails.Should().OnlyContain(r => r.Vertical);
        plan.Rails[1].Position.X.Should().BeGreaterThan(plan.Rails[0].Position.X);

        var (env2, enc2, _) = Env(2);
        var rail = RailItem(100, enc2, 25, 20, 300) with { Rotation = Rotation90.R90 };
        env2.Add(rail);
        var plan2 = env2.Cmd.AutoArrange(enc2.Id, Std with { Direction = ArrangeDirection.Vertical });
        plan2.Rails.Should().BeEmpty();
        plan2.Devices.Should().OnlyContain(d => d.ExistingRail == rail.Id);
        env2.Service.Report.Issues.Should().BeEmpty();
    }

    [Fact]
    public void Vertical_arrangement_with_ducts_creates_vertical_ducts_full_height_and_the_check_is_clean()
    {
        var (env, enc, _) = Env(12);
        var plan = env.Cmd.AutoArrange(enc.Id, Std with { Direction = ArrangeDirection.Vertical, DuctHeight = 40, DuctDepth = 60 });
        plan.NotPlaced.Should().BeEmpty();
        plan.Ducts.Should().NotBeEmpty().And.OnlyContain(d => d.Vertical && d.Length == 710, "pleine hauteur de la zone utile (750 - 2 × 20)");
        var ducts = env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Duct).ToList();
        ducts.Should().OnlyContain(d => d.Rotation == Rotation90.R90 && d.Size!.Width == 710 && d.Size.Height == 40);
        env.Service.Report.Issues.Should().BeEmpty();
    }

    [Fact]
    public void Arrangement_on_plate_two_writes_plate_two()
    {
        var (env, enc, _) = Env(2, Cabinet() with { Plates = 2 });
        env.Cmd.AutoArrange(enc.Id, Std with { Sheet = 2 });
        env.Doc.All<LayoutItem>().Should().OnlyContain(i => i.Sheet == 2 && i.Face == LayoutFace.MountingPlate);
        FluentActions.Invoking(() => env.Cmd.PlanArrangement(enc.Id, Std with { Sheet = 3 })).Should().Throw<InvalidOperationException>().WithMessage("*plaque 3*");
        env.Service.Report.Issues.Should().BeEmpty();
    }

    private static (LayoutEnv Env, Enclosure Enc) FrontEnv(int buttons, bool contactor = true)
    {
        var env = new LayoutEnv(false);
        env.Articles.Upsert(new Article { Reference = "DEMO-PB-22", Family = "Boutons-voyants", Designation = "Bouton poussoir fictif", Size = new Dimensions(22, 22, 40), Price = 1m });
        env.Articles.Upsert(new Article { Reference = "DEMO-HMI-7", Family = "IHM", Designation = "Écran tactile fictif", LayoutKey = "hmi", Size = new Dimensions(200, 140, 40), Price = 1m });
        var enc = Cabinet();
        var es = new List<Entity> { enc };
        for (int i = 1; i <= buttons; i++) es.Add(Comp(i, "S" + i, "DEMO-PB-22"));
        es.Add(Comp(50, "A1", "DEMO-HMI-7"));
        if (contactor) es.Add(Comp(60, "K1", Contactor));
        env.Add(es.ToArray());
        return (env, enc);
    }

    [Fact]
    public void Front_panel_arrangement_places_buttons_and_hmi_in_a_grid_without_rails_and_the_plate_keeps_the_rest()
    {
        var (env, enc) = FrontEnv(3);
        var front = env.Cmd.PlanArrangement(enc.Id, new ArrangeOptions { Gap = 10, FrontPanel = true });
        front.Rails.Should().BeEmpty();
        front.Ducts.Should().BeEmpty();
        front.Face.Should().Be(LayoutFace.Front);
        front.Devices.Select(d => d.Placeable.Tag).Should().BeEquivalentTo(new[] { "A1", "S1", "S2", "S3" }, "boutons et IHM seulement, pas le contacteur");
        var plate = env.Cmd.PlanArrangement(enc.Id, Std);
        plate.Devices.Select(d => d.Placeable.Tag).Should().Equal("K1");

        env.Cmd.AutoArrange(enc.Id, new ArrangeOptions { Gap = 10, FrontPanel = true });
        var items = env.Doc.All<LayoutItem>().ToList();
        items.Should().HaveCount(4).And.OnlyContain(i => i.Face == LayoutFace.Front && i.Sheet == 1 && i.MountedOn == null);
        env.Service.Report.Issues.Where(i => i.Kind != LayoutIssueKind.Unplaced).Should().BeEmpty("grille jointive à 10 mm, marges respectées");
    }

    [Fact]
    public void Front_panel_reports_what_does_not_fit_with_a_reason()
    {
        var tooSmall = Cabinet() with { Width = 150, PlateWidth = 150 };
        var env2 = new LayoutEnv(false);
        env2.Articles.Upsert(new Article { Reference = "DEMO-HMI-7", Family = "IHM", Designation = "Écran tactile fictif", Size = new Dimensions(200, 140, 40), Price = 1m });
        env2.Add(tooSmall, Comp(50, "A1", "DEMO-HMI-7"));
        var plan = env2.Cmd.PlanArrangement(tooSmall.Id, new ArrangeOptions { FrontPanel = true });
        plan.NotPlaced.Should().ContainSingle().Which.Reason.Should().Be(ArrangeReason.TooWide);
        env2.Cmd.AutoArrange(tooSmall.Id, new ArrangeOptions { FrontPanel = true }).IsEmpty.Should().BeTrue();
        env2.Doc.All<LayoutItem>().Should().BeEmpty("rien n'est écrit si rien ne tient");
    }

    [Fact]
    public void Zone_filter_arranges_only_the_assigned_devices_inside_the_zone_in_one_undo_step()
    {
        var (env, enc, comps) = Env(4);
        var zone = env.Cmd.AddZone(enc.Id, LayoutFace.MountingPlate, new Point2(20, 20), 250, 300, "Puissance");
        env.Cmd.AssignZone(zone.Id, new[] { comps[0].Id, comps[2].Id });
        LayoutZones.Assigned(env.Get<LayoutItem>(zone.Id)).Should().Equal(new[] { comps[0].Id, comps[2].Id }.OrderBy(i => i.Value));
        env.Doc.UndoName.Should().Be("Affecter des appareils à la zone");
        FluentActions.Invoking(() => env.Cmd.PlanArrangement(enc.Id, Std with { ZoneMembersOnly = true })).Should().Throw<ArgumentException>().WithMessage("*exige une zone*");

        var plan = env.Cmd.AutoArrange(enc.Id, Std with { Zone = zone.Id, ZoneMembersOnly = true });
        plan.Devices.Select(d => d.Placeable.DeviceId).Should().BeEquivalentTo(new[] { comps[0].Id, comps[2].Id });
        env.Doc.All<LayoutItem>().Where(i => i.Kind == LayoutItemKind.Device).Should().OnlyContain(i => i.Position.X >= 20 && i.Position.X + 45 <= 270 && i.Position.Y >= 20);
        LayoutZones.Members(env.Service.Context, env.Get<LayoutItem>(zone.Id)).Should().Contain(new[] { comps[0].Id, comps[2].Id });
        env.Cmd.AssignZone(zone.Id, Array.Empty<EntityId>());
        LayoutZones.Assigned(env.Get<LayoutItem>(zone.Id)).Should().BeEmpty();
        FluentActions.Invoking(() => env.Cmd.AssignZone(zone.Id, new[] { Id(9999) })).Should().Throw<InvalidOperationException>().WithMessage("*inconnu*");
        FluentActions.Invoking(() => env.Cmd.AssignZone(Id(9998), Array.Empty<EntityId>())).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Duct_fill_settings_are_written_to_the_project_settings_in_one_undo_step_and_refused_out_of_bounds()
    {
        var (env, _, _) = Env(0);
        env.Cmd.SetDuctFillSettings(new DuctFillSettings(60, 2.5)).Should().BeTrue();
        DuctFillSettings.FromSettings(env.Doc.Info!.Settings).Should().Be(new DuctFillSettings(60, 2.5));
        env.Doc.UndoName.Should().Be("Réglages du remplissage des goulottes");
        env.Cmd.SetDuctFillSettings(new DuctFillSettings(60, 2.5)).Should().BeFalse("valeur effective inchangée : aucune étape");
        FluentActions.Invoking(() => env.Cmd.SetDuctFillSettings(new DuctFillSettings(0, 1.5))).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => env.Cmd.SetDuctFillSettings(new DuctFillSettings(70, 5000))).Should().Throw<ArgumentOutOfRangeException>();
        env.Doc.Undo();
        DuctFillSettings.FromSettings(env.Doc.Info!.Settings).Should().Be(new DuctFillSettings());
    }

    [Fact]
    public void The_service_exposes_the_fill_only_when_a_source_is_set_and_a_duct_exists_and_survives_a_bad_setting()
    {
        var (env, enc, _) = Env(0);
        int calls = 0;
        env.Service.DuctFillSource = _ => { calls++; return new DuctFillReport(ValueList<DuctFillRow>.Empty, 0.7, 1.5, 0, 0, 0, "test"); };
        env.Service.DuctFill.Should().BeNull("aucune goulotte : rien à calculer");
        calls.Should().Be(0);
        env.Cmd.AddDuct(enc.Id, LayoutFace.MountingPlate, new Point2(20, 20), new Dimensions(200, 40, 60));
        env.Service.DuctFill.Should().NotBeNull();
        env.Service.DuctFill.Should().BeSameAs(env.Service.DuctFill);
        calls.Should().Be(1, "mis en cache par révision");
        env.Service.DuctFillSource = _ => throw new FormatException("réglage illisible");
        env.Cmd.AddDuct(enc.Id, LayoutFace.MountingPlate, new Point2(20, 200), new Dimensions(200, 40, 60));
        env.Service.DuctFill.Should().BeNull();
        env.Service.Report.Should().NotBeNull("un réglage illisible n'empêche pas le contrôle géométrique");
    }
}
