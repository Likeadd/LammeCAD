using FluentAssertions;
using LammeCAD.Application.Navigation;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Reports;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P20/b : commandes « Générer les folios de fin de dossier » et « Mettre à jour », formulaire, refus et détachement, tuiles du rail, indicateur de l'explorateur.</summary>
public class EndFolioUiTests
{
    private static MainViewModel Scene(Rig rig, FakeUi ui)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        var strip = new TerminalStrip { Id = EntityId.New(), Tag = "X1" };
        using var tx = vm.Doc.Begin("seed");
        tx.Add(strip);
        for (int i = 1; i <= 5; i++) tx.Add(new Terminal { Id = EntityId.New(), StripId = strip.Id, Number = i.ToString() });
        tx.Add(new Cable { Id = EntityId.New(), Tag = "W1", Type = "H07RN-F", CoreCount = 3, CrossSection = 1.5 });
        tx.Add(new Component { Id = EntityId.New(), Tag = "K1", FunctionCode = "K", ArticleRef = "DEMO-CONT-9" });
        tx.Commit();
        return vm;
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    [Fact]
    public void Commands_are_registered_in_the_reports_menu_and_the_rail_space_has_the_tiles()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var id in new[] { "report.endfolios.generate", "report.endfolios.update" })
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            vm.Registry.Find(id)!.Menu.Should().Be("Rapports");
            RailCatalog.Find("reports")!.TileCommands.Should().Contain(id);
        }
        vm.Registry.CanExecute("report.endfolios.update").Should().BeFalse("rien à mettre à jour avant la première génération");
    }

    [Fact]
    public void Generate_then_update_are_single_undo_steps_and_update_becomes_available()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Scene(rig, ui);
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;

        vm.Registry.Execute("report.endfolios.generate", new EndFolioRequest(EndFolioRequest.AllKinds)).Should().BeTrue();

        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Folios.Count(EndFolioGenerator.IsGeneratedFolio).Should().BeGreaterThan(2);
        vm.Registry.CanExecute("report.endfolios.update").Should().BeTrue();
        vm.Results.Should().Contain(r => r.Contains("folio(s) générés"));
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before);
        vm.Doc.Redo();

        int after = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("report.endfolios.update").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(after, "mise à jour identique : aucune étape");
        vm.Results.Should().Contain(r => r.Contains("déjà à jour"));
    }

    [Fact]
    public void The_form_picks_types_placement_and_format()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Scene(rig, ui);
        ui.FormEdit = fields =>
        {
            foreach (var f in fields.Take(5)) f.Text = f.Label == "Nomenclature" ? "oui" : "non";
            fields.Single(f => f.Label == "Format").Text = "A4 paysage";
        };

        vm.Registry.Execute("report.endfolios.generate").Should().BeTrue();

        var generated = vm.Doc.Folios.Where(EndFolioGenerator.IsGeneratedFolio).ToList();
        generated.Should().OnlyContain(f => f.Width == 297 && f.Height == 210);
        generated.Select(f => EndFolioMarks.GroupOf(f)).Should().OnlyContain(g => g == "bom");

        ui.FormEdit = fields => { foreach (var f in fields.Take(5)) f.Text = "non"; };
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("report.endfolios.generate").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps, "formulaire refusé : aucun type choisi, rien n'est écrit");
        ui.Messages.Should().Contain(m => m.StartsWith("form: ") && m.Contains("au moins un type"));
    }

    [Fact]
    public void A_folio_modified_by_hand_is_refused_explicitly_and_detached_on_confirmation()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Scene(rig, ui);
        vm.Registry.Execute("report.endfolios.generate", new EndFolioRequest(EndFolioRequest.AllKinds));
        var folio = vm.Doc.Folios.First(f => EndFolioMarks.GroupOf(f) == "cables");
        // un ajout seul est conservé ; un folio ANCIEN (sans relevé gen.items) dont le contenu généré est retouché est refusé
        var generated = vm.Doc.EntitiesOf(folio.Id).OfType<TextItem>().First(t => t.Layer.StartsWith("gen.", StringComparison.Ordinal));
        using (var tx = vm.Doc.Begin("annotation"))
        {
            tx.Add(new TextItem { Id = EntityId.New(), FolioId = folio.Id, Layer = "0", Position = new Point2(30, 200), Text = "note" });
            tx.Update(folio with { Properties = folio.Properties.Without(EndFolioMarks.ItemsKey) });
            tx.Update(generated with { Text = "retouché" });
            tx.Commit();
        }
        var state = Snap(vm);

        ui.YesNo = false;
        vm.Registry.Execute("report.endfolios.update").Should().BeTrue();
        Snap(vm).Should().BeEquivalentTo(state, "refus : rien n'est écrit");
        ui.Questions.Should().BeGreaterThan(0);
        vm.Results.Should().Contain(r => r.Contains("modifiés à la main"));

        ui.YesNo = true;
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("report.endfolios.update").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, "détachement et régénération en une étape");
        vm.Doc.Folios.Where(f => !EndFolioGenerator.IsGeneratedFolio(f)).SelectMany(f => vm.Doc.EntitiesOf(f.Id)).OfType<TextItem>().Should().Contain(t => t.Text == "note");
        EndFolioGenerator.FindModified(vm.Doc.Entities.ToList()).Should().BeEmpty();
    }

    [Fact]
    public void The_explorer_marks_generated_folios()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Scene(rig, ui);
        vm.Registry.Execute("report.endfolios.generate", new EndFolioRequest(new HashSet<EndFolioKind> { EndFolioKind.Cables }));

        var nodes = vm.ProjectExplorer.Folios.Roots.SelectMany(Flatten).Where(n => n.Kind == ExplorerKind.Folio).ToList();
        nodes.Should().Contain(n => n.IsGenerated).And.Contain(n => !n.IsGenerated);
        nodes.First(n => n.IsGenerated).AccessibleText.Should().Contain("folio généré");
    }

    private static IEnumerable<ExplorerNode> Flatten(ExplorerNode n) => new[] { n }.Concat(n.Children.SelectMany(Flatten));
}
