using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layout;
using LammeCAD.UI.ViewModels;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.UI.Tests;

/// <summary>P23 : commandes layout.auto.arrange, layout.bom.sync, layout.component.autoplace, layout.zone.create, layout.orphans.remove.</summary>
public class LayoutProUiTests
{
    private static readonly ArrangeOptions Std = new() { Gap = 10, RailHeight = 35, RailDepth = 7.5, DuctHeight = 40, DuctDepth = 60, RailLabel = "Rail", DuctLabel = "Goulotte" };

    private static MainViewModel Vm(Rig rig, FakeUi ui, int comps)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(SymbolCatalog());
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "articles.vlib"), "EUR")).Should().BeTrue();
        foreach (var a in ArticleCatalog().All) vm.ArticleCatalog!.Upsert(a);
        vm.LayoutSvc.InvalidateCatalog();
        using (var tx = vm.Doc.Begin("seed"))
        {
            for (int i = 1; i <= comps; i++) tx.Add(Comp(i, "K" + i, Contactor));
            tx.Commit();
        }
        vm.Registry.Execute("layout.panel.place", new NewEnclosureArgs(Cabinet())).Should().BeTrue();
        return vm;
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    private static void OneStep(MainViewModel vm, string command, object? p = null)
    {
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute(command, p).Should().BeTrue(command);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, $"{command} : une seule étape d'annulation");
        var after = Snap(vm);
        after.Should().NotEqual(before);
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before, $"{command} : annulation");
        vm.Doc.Redo();
        Snap(vm).Should().BeEquivalentTo(after, $"{command} : rétablissement");
    }

    [Fact]
    public void The_five_commands_are_registered_in_the_implantation_menu_with_a_title_in_both_languages()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new FakeUi(), 0);
        foreach (var (id, module) in new[] { ("layout.bom.sync", "F-22"), ("layout.auto.arrange", "F-22"), ("layout.component.autoplace", "F-12"), ("layout.zone.create", "F-12"), ("layout.orphans.remove", "F-12") })
        {
            var def = vm.Registry.Find(id);
            def.Should().NotBeNull(id);
            def!.Menu.Should().Be("Implantation");
            def.Module.Should().Be(module);
            LammeCAD.Application.Localization.Text.Has("cmd." + id, LammeCAD.Application.Localization.Text.English).Should().BeTrue();
        }
        vm.Registry.CanExecute("layout.orphans.remove").Should().BeFalse("aucun orphelin");
    }

    [Fact]
    public void Generate_lays_out_and_dimensions_in_one_undo_step_and_the_dimension_command_replaces_only_its_own()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui, 12);
        foreach (var id in new[] { "layout.generate", "layout.dimension.auto" })
        {
            vm.Registry.Find(id)!.Menu.Should().Be("Implantation");
            LammeCAD.Application.Localization.Text.Has("cmd." + id, LammeCAD.Application.Localization.Text.English).Should().BeTrue();
        }
        int questions = ui.Questions;
        OneStep(vm, "layout.generate", new GenerateLayoutArgs());
        ui.Questions.Should().Be(questions, "paramètre explicite : pas de confirmation");
        vm.Results.Should().Contain(l => l.Contains("Plaque 1 : 12 appareil(s)") && l.Contains("goulottes latérales : oui"));
        vm.LayoutSvc.Report.Issues.Should().BeEmpty();
        var dims = vm.Doc.All<LayoutDimension>().ToList();
        dims.Should().NotBeEmpty().And.OnlyContain(d => d.Auto);
        vm.Registry.Execute("layout.dimension.auto", dims[0].EnclosureId).Should().BeTrue();
        vm.Doc.All<LayoutDimension>().Should().HaveCount(dims.Count).And.NotContain(d => dims.Select(x => x.Id).Contains(d.Id));
    }

    [Fact]
    public void Generate_without_an_enclosure_is_refused_when_called_with_explicit_arguments()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("layout.generate", new GenerateLayoutArgs());
        (vm.Results.Concat(ui.Messages)).Should().Contain(l => l.Contains("Aucune armoire"));
        vm.Doc.All<LayoutItem>().Should().BeEmpty();
    }

    [Fact]
    public void AutoArrange_with_explicit_options_is_one_undo_step_and_reports_in_the_journal()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui, 12);
        int questions = ui.Questions;
        OneStep(vm, "layout.auto.arrange", new ArrangeLayoutArgs(Std));
        vm.Results.Should().Contain(l => l.Contains("12 appareil(s) posé(s) sur 2 rail(s) neuf(s) avec 3 goulotte(s)"));
        vm.Results.Should().Contain(l => l.Contains(LayoutReport.Disclaimer));
        vm.LayoutSvc.Report.Issues.Should().BeEmpty();
        ui.Questions.Should().Be(questions, "des réglages explicites n'ouvrent ni saisie ni confirmation");
    }

    [Fact]
    public void AutoArrange_form_has_no_default_rail_section_asks_for_confirmation_and_remembers_the_settings()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui, 3);
        string railH = "?";
        ui.FormEdit = fields => railH = fields.Single(f => f.Label.StartsWith("Rail : hauteur", StringComparison.Ordinal)).Text;
        vm.Registry.Execute("layout.auto.arrange").Should().BeTrue();
        railH.Should().BeEmpty("aucune section de rail inventée");
        vm.Doc.All<LayoutItem>().Should().BeEmpty("saisie invalide : refusée, rien d'écrit");

        ui.FormEdit = fields =>
        {
            FakeUi.Fill(fields, "Espacement", "10"); FakeUi.Fill(fields, "Rail : hauteur", "35"); FakeUi.Fill(fields, "Rail : profondeur", "7,5");
        };
        ui.YesNo = false;
        vm.Registry.Execute("layout.auto.arrange").Should().BeTrue();
        vm.Doc.All<LayoutItem>().Should().BeEmpty("aperçu refusé : rien n'est écrit");
        ui.YesNo = true;
        vm.Registry.Execute("layout.auto.arrange").Should().BeTrue();
        vm.Doc.All<LayoutItem>().Count(i => i.Kind == LayoutItemKind.Device).Should().Be(3);
        vm.Doc.All<LayoutItem>().Should().NotContain(i => i.Kind == LayoutItemKind.Duct, "hauteur de goulotte vide = sans goulotte");

        // un clic : la dernière disposition de la session est réutilisée, sans formulaire
        using (var tx = vm.Doc.Begin("K4")) { tx.Add(Comp(4, "K4", Contactor)); tx.Commit(); }
        ui.FormEdit = _ => throw new InvalidOperationException("aucun formulaire attendu");
        vm.LayoutPanel.Refresh();
        var k4 = vm.LayoutPanel.ToPlace.Single(r => r.Item.Tag == "K4");
        OneStep(vm, "layout.component.autoplace", k4.Item);
        vm.Doc.All<LayoutItem>().Count(i => i.Kind == LayoutItemKind.Device).Should().Be(4);
    }

    [Fact]
    public void AutoArrange_without_any_placeable_object_explains_and_writes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui, 0);
        int count = vm.Doc.Count;
        vm.Registry.Execute("layout.auto.arrange", new ArrangeLayoutArgs(Std)).Should().BeTrue();
        vm.Doc.Count.Should().Be(count);
        ui.Messages.Should().Contain(m => m.Contains("Aucun appareil ne peut être placé"));
    }

    [Fact]
    public void Zone_create_is_one_undo_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new FakeUi(), 0);
        var enc = vm.Doc.All<Enclosure>().Single();
        OneStep(vm, "layout.zone.create", new NewZoneArgs(enc.Id, LayoutFace.MountingPlate, new Point2(30, 40), 200, 100, "Puissance"));
        var zone = vm.Doc.All<LayoutItem>().Single();
        (zone.Kind, zone.Label, zone.Size).Should().Be((LayoutItemKind.Zone, "Puissance", new LammeCAD.Domain.Articles.Dimensions(200, 100, 0)));
    }

    [Fact]
    public void Sync_logs_the_state_and_opens_the_window_and_orphans_are_removed_only_after_confirmation()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui, 2);
        var enc = vm.Doc.All<Enclosure>().Single();
        var k1 = vm.Doc.All<Component>().Single(c => c.Tag == "K1");
        vm.LayoutCmds.PlaceItem(enc.Id, LayoutFace.MountingPlate, LayoutItemKind.Device, k1.Id, new Point2(100, 100));
        using (var tx = vm.Doc.Begin("supprimer K1")) { tx.Remove(k1.Id); tx.Commit(); }
        vm.Registry.CanExecute("layout.orphans.remove").Should().BeTrue();

        vm.Registry.Execute("layout.bom.sync").Should().BeTrue();
        ui.LayoutWindows.Should().Be(1);
        vm.Results.Should().Contain(l => l.Contains("Synchronisation :") && l.Contains("1 élément(s) orphelin(s)"));
        vm.Results.Should().Contain(l => l.Contains("Élément orphelin"));
        vm.LayoutPanel.Status.Should().Contain("orphelin");

        ui.YesNo = false;
        vm.Registry.Execute("layout.orphans.remove").Should().BeTrue();
        vm.Doc.All<LayoutItem>().Should().ContainSingle("refusé : rien n'est supprimé");
        ui.YesNo = true;
        OneStep(vm, "layout.orphans.remove");
        vm.Doc.All<LayoutItem>().Should().BeEmpty();
    }

    [Fact]
    public void The_to_place_list_marks_the_objects_without_article()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new FakeUi(), 1);
        using (var tx = vm.Doc.Begin("K9")) { tx.Add(Comp(9, "K9", null)); tx.Commit(); }
        vm.LayoutPanel.Refresh();
        vm.LayoutPanel.ToPlace.Select(r => r.Text).Should().Contain(t => t.StartsWith("K9", StringComparison.Ordinal) && t.Contains("sans article"));
        vm.LayoutPanel.ToPlace.Select(r => r.Text).Single(t => t.StartsWith("K1 ", StringComparison.Ordinal)).Should().NotContain("sans article");
    }
}
