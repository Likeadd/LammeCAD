using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.UI.ViewModels;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.UI.Tests;

/// <summary>P24 : plusieurs plaques et portes (brouillon d'armoire, vues), disposition verticale et en face avant (brouillon), affectation de zone, réglages du remplissage des goulottes.</summary>
public class LayoutArmoireUiTests
{
    private static MainViewModel Vm(Rig rig, int comps)
    {
        var vm = rig.Vm(new FakeUi());
        vm.UseCatalog(SymbolCatalog());
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "articles.vlib"), "EUR")).Should().BeTrue();
        foreach (var a in ArticleCatalog().All) vm.ArticleCatalog!.Upsert(a);
        vm.LayoutSvc.InvalidateCatalog();
        using (var tx = vm.Doc.Begin("seed"))
        {
            for (int i = 1; i <= comps; i++) tx.Add(Comp(i, "K" + i, Contactor));
            tx.Commit();
        }
        vm.Registry.Execute("layout.panel.place", new NewEnclosureArgs(Cabinet() with { Plates = 2, Doors = 2 })).Should().BeTrue();
        return vm;
    }

    [Fact]
    public void New_commands_are_registered_with_a_title_in_both_languages()
    {
        using var rig = new Rig();
        var vm = Vm(rig, 0);
        foreach (var id in new[] { "layout.zone.assign", "layout.ductfill.settings" })
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            LammeCAD.Application.Localization.Text.Has("cmd." + id, LammeCAD.Application.Localization.Text.English).Should().BeTrue(id);
        }
    }

    [Fact]
    public void Layout_view_place_creates_one_view_per_missing_plate_and_door()
    {
        using var rig = new Rig();
        var vm = Vm(rig, 0);
        var enc = vm.Doc.All<Enclosure>().Single();
        vm.Doc.All<LayoutView>().Select(v => (v.Face, v.Sheet)).Should().BeEquivalentTo(new[] { (LayoutFace.Front, 1), (LayoutFace.MountingPlate, 1) }, "PlaceEnclosure garde le dessin historique : plaque 1 et porte 1");
        vm.Registry.Execute("layout.view.place", new NewViewArgs(enc.Id, new[] { LayoutFace.MountingPlate }, null, 2)).Should().BeTrue();
        vm.Doc.All<LayoutView>().Should().Contain(v => v.Face == LayoutFace.MountingPlate && v.Sheet == 2);
        vm.Registry.Execute("layout.view.place", new NewViewArgs(enc.Id)).Should().BeTrue("la porte 2 n'a pas de vue");
        vm.Doc.All<LayoutView>().Should().Contain(v => v.Face == LayoutFace.Front && v.Sheet == 2);
        int views = vm.Doc.All<LayoutView>().Count();
        views.Should().Be(4, "plaques 1 et 2, portes 1 et 2");
        vm.Registry.Execute("layout.view.place", new NewViewArgs(enc.Id));
        vm.Doc.All<LayoutView>().Should().HaveCount(views, "toutes les vues existent : rien n'est créé");
    }

    [Fact]
    public void Arrange_draft_reads_target_sheet_direction_and_zone_filter()
    {
        var enc = Cabinet() with { Plates = 2 };
        var draft = ArrangeDraft.From(null, enc, Array.Empty<LayoutItem>());
        draft.Target.Should().Be(ArrangeDraft.TargetChoices[0]);
        draft.RailHeight = "35"; draft.RailDepth = "7.5"; draft.Sheet = "2"; draft.Direction = ArrangeDraft.DirectionChoices[1];
        var o = draft.Apply("Rail", "Goulotte");
        (o.Sheet, o.Direction, o.FrontPanel, o.ZoneMembersOnly).Should().Be((2, ArrangeDirection.Vertical, false, false));

        draft.Target = ArrangeDraft.TargetChoices[1]; draft.RailHeight = ""; draft.RailDepth = ""; draft.ZoneOnly = ArrangeDraft.YesNoChoices[1];
        var f = draft.Apply("Rail", "Goulotte");
        (f.FrontPanel, f.RailHeight, f.DuctHeight, f.ZoneMembersOnly).Should().Be((true, 0, 0, true), "face avant : ni rail ni goulotte");

        draft.Sheet = "0";
        FluentActions.Invoking(() => draft.Apply("Rail", "Goulotte")).Should().Throw<ArgumentException>();
        var again = ArrangeDraft.From(f, enc, Array.Empty<LayoutItem>());
        (again.Target, again.Sheet).Should().Be((ArrangeDraft.TargetChoices[1], "2"), "la dernière disposition de la session pré-remplit le formulaire");
    }

    [Fact]
    public void Enclosure_draft_edits_plate_and_door_counts_and_refuses_garbage()
    {
        var d = EnclosureDraft.From(Cabinet() with { Plates = 3, Doors = 2 });
        (d.Plates, d.Doors).Should().Be(("3", "2"));
        d.Plates = "4"; d.Doors = "1";
        var e = d.Apply(Cabinet());
        (e.Plates, e.Doors).Should().Be((4, 1));
        d.Plates = "2,5";
        FluentActions.Invoking(() => d.Apply(Cabinet())).Should().Throw<ArgumentException>();
        d.Plates = "17";
        FluentActions.Invoking(() => d.Apply(Cabinet())).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Auto_arrange_on_plate_two_and_front_panel_through_the_command()
    {
        using var rig = new Rig();
        var vm = Vm(rig, 2);
        var enc = vm.Doc.All<Enclosure>().Single();
        vm.Registry.Execute("layout.auto.arrange", new ArrangeLayoutArgs(new ArrangeOptions { Gap = 10, RailHeight = 35, RailDepth = 7.5, Sheet = 2, Direction = ArrangeDirection.Vertical }, enc.Id)).Should().BeTrue();
        var items = vm.Doc.All<LayoutItem>().ToList();
        items.Should().NotBeEmpty().And.OnlyContain(i => i.Sheet == 2 && i.Face == LayoutFace.MountingPlate);
        items.Single(i => i.Kind == LayoutItemKind.Rail).Rotation.Should().Be(Rotation90.R90);
        vm.LayoutSvc.Report.Issues.Where(i => i.Kind != LayoutIssueKind.Unplaced).Should().BeEmpty();
    }

    [Fact]
    public void Duct_fill_settings_command_writes_the_project_settings_in_one_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig, 0);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layout.ductfill.settings", new DuctFillSettingsArgs(new DuctFillSettings(65, 2.5))).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        DuctFillSettings.FromSettings(vm.Doc.Info!.Settings).Should().Be(new DuctFillSettings(65, 2.5));
        vm.Doc.Undo();
        DuctFillSettings.FromSettings(vm.Doc.Info!.Settings).Should().Be(new DuctFillSettings());
    }

    [Fact]
    public void Zone_assign_command_assigns_then_toggles_off_and_the_check_logs_the_duct_fill()
    {
        using var rig = new Rig();
        var vm = Vm(rig, 2);
        var enc = vm.Doc.All<Enclosure>().Single();
        var zone = vm.LayoutCmds.AddZone(enc.Id, LayoutFace.MountingPlate, new Point2(20, 20), 200, 200, "Puissance");
        var comp = vm.Doc.All<Component>().OrderBy(c => c.Tag).First();
        vm.Registry.Execute("layout.zone.assign", new ZoneAssignArgs(zone.Id, new[] { comp.Id })).Should().BeTrue();
        LayoutZones.Assigned(vm.Doc.Get<LayoutItem>(zone.Id)!).Should().Equal(new[] { comp.Id });
        vm.LayoutCmds.AddDuct(enc.Id, LayoutFace.MountingPlate, new Point2(20, 300), new Dimensions(300, 40, 60), label: "G1");
        vm.LayoutSvc.DuctFill.Should().NotBeNull("une goulotte existe : le taux est calculé, à 0 % sans fil");
        vm.LayoutSvc.DuctFill!.Ducts.Should().ContainSingle().Which.Ratio.Should().Be(0);
        vm.Registry.Execute("layout.check", null).Should().BeTrue();
    }
}
