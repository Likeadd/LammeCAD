using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Navigation;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P6 : rapports, nomenclature, catalogue d'articles, explorateur, « Aller à » : commandes, ViewModels, erreurs, une étape d'annulation.</summary>
public class ReportsUiTests
{
    private static readonly string[] Commands =
    {
        "report.run", "report.bom", "report.custom.create", "report.definition.load", "report.export", "report.insert", "report.bom.reference", "report.bom.compare",
        "window.catalog", "catalog.open", "catalog.create", "catalog.demo", "catalog.new", "catalog.edit", "catalog.delete", "catalog.import", "catalog.export",
        "catalog.check", "library.update", "catalog.channels", "component.article.assign", "window.data.explorer", "window.goto",
    };

    private static MainViewModel Vm(Rig rig, FakeUi? ui = null)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        return vm;
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    private static void Step(MainViewModel vm, string command, object? p = null)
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

    private static Article Art(string reference, decimal? price = 10m, bool obsolete = false, string replacement = "") =>
        new() { Reference = reference, Manufacturer = "Fabricant A", Family = "Contacteurs", Designation = "Désignation " + reference, Price = price, Obsolete = obsolete, Replacement = replacement };

    private static Component Comp(string tag, string? article) => new() { Id = EntityId.New(), Tag = tag, ArticleRef = article };

    private static void Seed(MainViewModel vm, params Entity[] entities)
    {
        using var tx = vm.Doc.Begin("seed");
        foreach (var e in entities) tx.Add(e);
        tx.Commit();
    }

    /// <summary>Projet : K1-K3 « ct-09 », Q1 obsolète, M1 inconnu ; catalogue ouvert (EUR).</summary>
    private static (MainViewModel Vm, FakeUi Ui, Component[] Comps) Scene(Rig rig)
    {
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "a.vlib"), "EUR")).Should().BeTrue();
        var cat = vm.ArticleCatalog!;
        cat.Upsert(Art("CT-09", 25.40m));
        cat.Upsert(Art("OLD-1", 5m, obsolete: true, replacement: "NEW-1"));
        cat.Upsert(Art("NEW-1", 7m));
        var comps = new[] { Comp("K1", "ct-09"), Comp("K2", "CT-09"), Comp("K3", "CT-09"), Comp("Q1", "OLD-1"), Comp("M1", "UNKNOWN-9") };
        Seed(vm, comps);
        return (vm, ui, comps);
    }

    [Fact]
    public void All_P6_commands_are_registered_and_goto_has_a_free_shortcut()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        foreach (var id in Commands) vm.Registry.Find(id).Should().NotBeNull(id);
        vm.Registry.Find("window.goto")!.DefaultShortcut.Should().Be("Ctrl+G");
        vm.Registry.All.Where(d => d.DefaultShortcut == "Ctrl+G").Should().ContainSingle();
        vm.Registry.Find("report.bom")!.Menu.Should().Be("Rapports");
        vm.Registry.Find("library.update")!.Menu.Should().Be("Catalogue d'articles");
        vm.Registry.Find("window.data.explorer")!.Module.Should().Be("F-20");
    }

    // ---------- catalogue ----------

    [Fact]
    public void Catalog_create_open_edit_delete_import_export_and_cancelled_dialogs()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        vm.ArticleCatalog!.Currency.Should().Be("EUR");
        vm.Settings.ArticleCatalogPath.Should().Be(vm.ArticleCatalogPath);
        vm.IsDemoCatalog.Should().BeFalse();
        vm.CatalogPanel.Notice.Should().Contain("immédiatement");

        // création directe d'un article (paramètre) puis par formulaire
        var explorerBefore = vm.NavSvc.Explorer;
        vm.Registry.Execute("catalog.new", Art("RL-1", 3m)).Should().BeTrue();
        vm.ArticleCatalog.Find("rl-1").Should().NotBeNull();
        vm.NavSvc.Explorer.Should().NotBeSameAs(explorerBefore, "NotifyCatalogChanged après modification du catalogue");
        ui.FormEdit = f => { FakeUi.Fill(f, "Désignation", "Relais modifié"); FakeUi.Fill(f, "Prix", "4,5"); };
        vm.Registry.Execute("catalog.edit", "RL-1").Should().BeTrue();
        vm.ArticleCatalog.Find("RL-1")!.Should().Match<Article>(a => a.Designation == "Relais modifié" && a.Price == 4.5m);

        // référence modifiée ou en double : refus avec message, rien n'est écrit
        ui.FormEdit = f => FakeUi.Fill(f, "Référence", "RL-2");
        vm.Registry.Execute("catalog.edit", "RL-1");
        vm.ArticleCatalog.Find("RL-2").Should().BeNull();
        ui.Messages.Should().Contain(m => m.Contains("ne se modifie pas"));
        ui.FormEdit = f => FakeUi.Fill(f, "Référence", "ct-09");
        vm.Registry.Execute("catalog.new");
        ui.Messages.Should().Contain(m => m.Contains("existe déjà"));
        ui.FormEdit = f => FakeUi.Fill(f, "Référence", "BAD;REF");
        vm.Registry.Execute("catalog.new");
        ui.Messages.Should().Contain(m => m.Contains("Article invalide") || m.Contains("invalide"));
        ui.FormEdit = null;
        int count = vm.ArticleCatalog.Count;
        vm.Registry.Execute("catalog.new").Should().BeTrue();
        vm.ArticleCatalog.Count.Should().Be(count, "formulaire annulé");

        // export / import aller-retour
        var json = Path.Combine(rig.Root, "out.json");
        vm.Registry.Execute("catalog.export", json).Should().BeTrue();
        File.Exists(json).Should().BeTrue();
        ui.YesNo = false;
        vm.Registry.Execute("catalog.delete", "RL-1");
        vm.ArticleCatalog.Find("RL-1").Should().NotBeNull("suppression refusée");
        ui.YesNo = true;
        vm.Registry.Execute("catalog.delete", "RL-1");
        vm.ArticleCatalog.Find("RL-1").Should().BeNull();
        vm.Registry.Execute("catalog.import", json).Should().BeTrue();
        vm.ArticleCatalog.Find("RL-1").Should().NotBeNull();

        // sélecteurs annulés : rien ne change
        ui.OpenFile = null; ui.SaveFile = null;
        vm.Registry.Execute("catalog.import");
        vm.Registry.Execute("catalog.export");
        vm.Registry.Execute("catalog.open");
        vm.ArticleCatalog.Count.Should().Be(count);

        // réouverture
        var path = vm.ArticleCatalogPath;
        vm.Registry.Execute("catalog.open", path).Should().BeTrue();
        vm.ArticleCatalog!.Find("RL-1").Should().NotBeNull();
    }

    [Fact]
    public void Catalog_file_errors_give_french_messages_and_never_crash()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        var path = vm.ArticleCatalogPath;
        var junk = Path.Combine(rig.Root, "junk.vlib");
        File.WriteAllText(junk, "ceci n'est pas une base SQLite");
        var badJson = Path.Combine(rig.Root, "bad.json");
        File.WriteAllText(badJson, "{ \"format\": \"autre\" ");
        var wrongFormat = Path.Combine(rig.Root, "wrong.json");
        File.WriteAllText(wrongFormat, "{ \"format\": \"lammecad-articles/2\", \"articles\": [] }");

        foreach (var (cmd, arg) in new[] { ("catalog.open", junk), ("catalog.open", Path.Combine(rig.Root, "absent.vlib")), ("catalog.import", badJson), ("catalog.import", wrongFormat) })
        {
            int n = ui.Messages.Count;
            vm.Registry.Execute(cmd, arg).Should().BeTrue(cmd);
            ui.Messages.Skip(n).Should().ContainSingle(m => m.StartsWith("warn: ")).Which.Should().NotBeNullOrWhiteSpace();
        }
        vm.ArticleCatalogPath.Should().Be(path, "le catalogue courant est conservé");
        ui.Messages.Should().Contain(m => m.Contains("corrompu") || m.Contains("illisible"));
        ui.Messages.Should().Contain(m => m.Contains("introuvable"));
        ui.Messages.Should().Contain(m => m.Contains("refusés") || m.Contains("invalide"));

        // export vers un dossier inexistant : erreur de fichier
        int before = ui.Messages.Count;
        vm.Registry.Execute("catalog.export", Path.Combine(rig.Root, "nope", "x", "out.json")).Should().BeTrue();
        ui.Messages.Skip(before).Should().ContainSingle(m => m.StartsWith("warn: "));

        // sans catalogue : message d'invite
        var vm2 = Vm(rig, new FakeUi());
        vm2.Registry.Execute("catalog.edit", "X").Should().BeFalse("commande inactive sans catalogue");
        vm2.Registry.Execute("report.bom").Should().BeTrue();
        vm2.ReportPanel.Notice.Should().Contain("Aucune base");
    }

    [Fact]
    public void First_start_proposes_the_demo_catalog_once_and_shows_the_fictitious_data_notice()
    {
        using var rig = new Rig();
        var assets = Path.Combine(rig.Root, "assets-articles");
        Directory.CreateDirectory(assets);
        File.WriteAllText(Path.Combine(assets, "demo.json"), ArticleJson.Write(new ArticleFile { Currency = "EUR", Articles = ValueList.Of(Art("DEMO-1", 1m), Art("DEMO-2", 2m)) }));

        var declined = new FakeUi { YesNo = false };
        var vm = Vm(rig, declined);
        vm.StartArticleCatalog();
        declined.Questions.Should().Be(1);
        vm.ArticleCatalog.Should().BeNull();
        vm.StartArticleCatalog();
        declined.Questions.Should().Be(1, "refus mémorisé : pas de nouvelle proposition");

        var ui = new FakeUi();
        var vm2 = Vm(rig, ui);
        vm2.Settings.ArticleDemoDeclined = false;
        vm2.StartArticleCatalog();
        ui.Questions.Should().Be(1);
        vm2.ArticleCatalog!.Count.Should().Be(2);
        vm2.IsDemoCatalog.Should().BeTrue();
        vm2.CatalogPanel.Notice.Should().Contain("fictives");
        vm2.ReportPanel.Notice.Should().Contain("fictives");
        vm2.Results.Should().Contain(r => r.Contains("fictives"));

        // deuxième démarrage : rouvre sans question
        var ui3 = new FakeUi();
        var vm3 = Vm(rig, ui3);
        vm3.StartArticleCatalog();
        ui3.Questions.Should().Be(0);
        vm3.IsDemoCatalog.Should().BeTrue();

        // dossier d'assets invalide : message, pas de plantage
        File.WriteAllText(Path.Combine(assets, "bad.json"), "{ nope");
        var ui4 = new FakeUi();
        var vm4 = Vm(rig, ui4);
        vm4.Registry.Execute("catalog.demo").Should().BeTrue();
        ui4.Messages.Should().Contain(m => m.StartsWith("warn: "));
    }

    // ---------- rapports ----------

    [Fact]
    public void Report_run_preview_flags_unknown_prices_and_rejects_unknown_templates()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        vm.Registry.Execute("report.bom").Should().BeTrue();
        ui.ReportsWindows.Should().Be(1);
        var p = vm.ReportPanel;
        p.Headers.Should().NotBeEmpty();
        var ct = p.Rows.Single(r => r.Cells.Contains("CT-09"));
        ct.Cells.Should().Contain("76,20");
        var unknown = p.Rows.Single(r => r.Cells.Any(c => c == "UNKNOWN-9"));
        unknown.IsWarning.Should().BeTrue();
        unknown.Cells.Should().Contain("", "prix inconnu = cellule vide, jamais 0");
        p.Rows.Last().Kind.Should().Be(LammeCAD.Infrastructure.Reports.ExportRowKind.Total);
        p.Status.Should().Contain("ligne(s)");

        foreach (var t in p.Templates)
        {
            vm.Registry.Execute("report.run", t.Key).Should().BeTrue(t.Key);
            p.Definition.Key.Should().Be(t.Key);
        }
        int n = ui.Messages.Count;
        vm.Registry.Execute("report.run", "inconnu").Should().BeTrue();
        ui.Messages.Skip(n).Should().ContainSingle(m => m.Contains("inconnu"));
        vm.Registry.Execute("report.run", LammeCAD.Domain.Reports.ReportTemplates.Errors).Should().BeTrue();
        p.Definition.Key.Should().Be("errors");
    }

    [Fact]
    public void Report_definition_load_and_errors()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        var path = Path.Combine(rig.Root, "def.json");
        LammeCAD.Infrastructure.Reports.ReportDefinitionStore.Write(path, LammeCAD.Domain.Reports.ReportTemplates.Components with { Key = "mes-composants", Title = "Mes composants" });
        vm.Registry.Execute("report.definition.load", path).Should().BeTrue();
        vm.ReportPanel.Loaded.Should().ContainSingle(d => d.Key == "mes-composants");
        vm.ReportPanel.Definition.Title.Should().Be("Mes composants");
        vm.ReportPanel.Select("mes-composants").Should().BeTrue();

        var bad = Path.Combine(rig.Root, "bad-def.json");
        File.WriteAllText(bad, "{ \"format\": \"lammecad-report/1\", \"key\": \"X Y\" }");
        int n = ui.Messages.Count;
        vm.Registry.Execute("report.definition.load", bad).Should().BeTrue();
        ui.Messages.Skip(n).Should().ContainSingle(m => m.StartsWith("warn: "));
        File.WriteAllText(bad, "pas du json");
        vm.Registry.Execute("report.definition.load", bad).Should().BeTrue();
        vm.Registry.Execute("report.definition.load", Path.Combine(rig.Root, "absent.json")).Should().BeTrue();
        vm.ReportPanel.Loaded.Should().HaveCount(1);
        ui.OpenFile = null;
        vm.Registry.Execute("report.definition.load").Should().BeTrue();
    }

    [Theory]
    [InlineData("rapport.xlsx")]
    [InlineData("rapport.csv")]
    [InlineData("rapport.pdf")]
    public void Report_export_writes_the_file(string name)
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        vm.Registry.Execute("report.bom");
        var path = Path.Combine(rig.Root, name);
        vm.Registry.Execute("report.export", path).Should().BeTrue();
        new FileInfo(path).Length.Should().BeGreaterThan(0);
        ui.Messages.Where(m => m.StartsWith("warn")).Should().BeEmpty();
        if (name.EndsWith("csv")) File.ReadAllText(path).Should().Contain("CT-09");
    }

    [Fact]
    public void Report_export_cancelled_or_failing_never_throws()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        ui.SaveFile = null;
        vm.Registry.Execute("report.export").Should().BeTrue();
        int n = ui.Messages.Count;
        Directory.CreateDirectory(Path.Combine(rig.Root, "r.xlsx"));
        vm.Registry.Execute("report.export", Path.Combine(rig.Root, "r.xlsx")).Should().BeTrue();
        ui.Messages.Skip(n).Should().ContainSingle(m => m.StartsWith("warn: "));
    }

    [Fact]
    public void Report_insert_warns_about_hand_written_text_is_one_undo_step_and_idempotent()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        vm.Registry.Execute("report.bom");
        vm.ReportPanel.Warning.Should().Contain("supprimé à la régénération");

        ui.YesNo = false;
        int steps = vm.Doc.UndoHistory.Count, folios = vm.Doc.Folios.Count();
        vm.Registry.Execute("report.insert").Should().BeTrue();
        ui.Questions.Should().BeGreaterThan(0);
        vm.Doc.UndoHistory.Count.Should().Be(steps, "refusé : rien n'est écrit");

        ui.YesNo = true;
        Step(vm, "report.insert");
        vm.Doc.Folios.Count().Should().BeGreaterThan(folios);
        vm.Results.Should().Contain(r => r.Contains("supprimé à la régénération"));
        int after = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("report.insert").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(after, "régénération identique : aucune étape");
        // les folios générés ne comptent pas dans la nomenclature
        vm.ReportPanel.Run();
        vm.ReportPanel.Rows.Single(r => r.Cells.Contains("CT-09")).Cells.Should().Contain("76,20");
    }

    [Fact]
    public void Bom_compare_needs_a_reference_then_lists_added_removed_and_changed_lines()
    {
        using var rig = new Rig();
        var (vm, ui, comps) = Scene(rig);
        int n = ui.Messages.Count;
        vm.Registry.Execute("report.bom.compare").Should().BeTrue();
        ui.Messages.Skip(n).Should().ContainSingle(m => m.Contains("mémorisez"));

        vm.Registry.Execute("report.bom.reference").Should().BeTrue();
        vm.ReportPanel.Reference.Should().NotBeNull();
        vm.Registry.Execute("report.bom.compare");
        vm.ReportPanel.DiffSummary.Should().Contain("Aucun écart");

        Seed(vm, Comp("K4", "CT-09"), Comp("R1", "NEW-1"));
        using (var tx = vm.Doc.Begin("retrait")) { tx.Remove(comps[4].Id); tx.Commit(); }
        vm.Registry.Execute("report.bom.compare").Should().BeTrue();
        ui.ReportsWindows.Should().BeGreaterThan(0);
        var d = vm.ReportPanel.Diff;
        d.Should().Contain(r => r.Reference == "CT-09" && r.Kind == "Modifié" && r.NewQuantity == "4" && r.OldQuantity == "3" && r.DeltaTotal == "25,40");
        d.Should().Contain(r => r.Reference == "NEW-1" && r.Kind == "Ajouté");
        d.Should().Contain(r => r.Reference == "UNKNOWN-9" && r.Kind == "Retiré");
        vm.ReportPanel.DiffSummary.Should().Contain("écart");
    }

    // ---------- explorateur ----------

    [Fact]
    public void Explorer_lists_search_sort_and_open_rows_without_drawing()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        vm.Registry.Execute("window.data.explorer").Should().BeTrue();
        ui.ExplorerWindows.Should().Be(1);
        var p = vm.ExplorerPanel;
        foreach (var l in ExplorerViewModel.Lists) { p.SelectedList = l; p.Headers.Should().NotBeNull(); p.Status.Should().Contain("ligne(s)"); }
        p.SelectedList = ExplorerList.Components;
        p.Rows.Should().HaveCount(5);
        p.Search = "q1";
        p.Rows.Should().ContainSingle().Which.Cells.Should().Contain("Q1");
        p.Search = "";
        p.SortBy(0);
        var asc = p.Rows.Select(r => r.Cells[0]).ToList();
        p.SortBy(0);
        p.Rows.Select(r => r.Cells[0]).Should().Equal(asc.AsEnumerable().Reverse());
        p.SortBy(999);

        var row = p.Rows.First();
        p.Open(row).Should().BeFalse("composant sans représentation dessinée");
        p.Status.Should().Contain("pas de représentation");
    }

    [Fact]
    public void Explorer_double_click_goes_to_the_drawn_symbol()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var folio = vm.Folios[0].FolioId;
        var d = ElectricalScene.DrawCabling(vm.Doc, folio);
        vm.ExplorerPanel.SelectedList = ExplorerList.Wires;
        var rows = vm.ExplorerPanel.Rows.ToList();
        rows.Should().NotBeEmpty();
        var withSymbol = rows.FirstOrDefault(r => r.Entities.Any(e => vm.Doc.Get<FolioEntity>(e) != null));
        withSymbol.Should().NotBeNull();
        vm.ExplorerPanel.Open(withSymbol!).Should().BeTrue();
        vm.ActiveFolio!.FolioId.Should().Be(folio);
        vm.ActiveFolio.Selection.Count.Should().Be(1);
    }

    [Fact]
    public void Bulk_edit_preview_apply_is_one_undo_step_and_reserved_fields_are_refused()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        var p = vm.ExplorerPanel;
        p.SelectedList = ExplorerList.Components;
        p.Refresh();
        p.SelectedRows = p.Rows.Where(r => r.Cells.Contains("K1")).ToList();

        // champ réservé : refusé avec message, aucun plan
        foreach (var f in new[] { "attr.tagLocked", "ATTR.ARTICLE", "inconnu" })
        {
            p.BulkField = f; p.BulkValue = "x";
            p.PlanBulk();
            p.Plan.Should().BeNull(f);
            p.Status.Should().Match(s => s.Contains("réservé") || s.Contains("non éditable"));
        }
        p.BulkField = "attr.tagLocked";
        p.PlanBulk();
        p.Status.Should().Contain("réservé");

        // aucune ligne sélectionnée
        p.SelectedRows = Array.Empty<PreviewRow>();
        p.BulkField = "tag";
        p.PlanBulk();
        p.Status.Should().Contain("Sélectionnez");
        p.ApplyBulk();
        p.Status.Should().Contain("Aucun plan");

        // aperçu puis application
        p.SelectedRows = p.Rows.Where(r => r.Cells.Contains("K1")).ToList();
        p.BulkValue = "K9";
        int steps = vm.Doc.UndoHistory.Count;
        p.PlanBulk();
        p.Plan!.Changes.Should().ContainSingle();
        p.PlanLines.Should().Contain(l => l.Contains("K1") && l.Contains("K9"));
        vm.Doc.UndoHistory.Count.Should().Be(steps, "l'aperçu n'écrit rien");
        var before = Snap(vm);
        p.ApplyBulk();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.All<Component>().Should().Contain(c => c.Tag == "K9").And.NotContain(c => c.Tag == "K1");
        p.Rows.Should().Contain(r => r.Cells.Contains("K9"));
        var after = Snap(vm);
        vm.Doc.Undo();
        Snap(vm).Should().BeEquivalentTo(before);
        vm.Doc.Redo();
        Snap(vm).Should().BeEquivalentTo(after);
    }

    [Fact]
    public void Bulk_edit_stale_plan_says_recalculate_and_changes_nothing()
    {
        using var rig = new Rig();
        var (vm, ui, comps) = Scene(rig);
        var p = vm.ExplorerPanel;
        p.SelectedList = ExplorerList.Components;
        p.Refresh();
        p.SelectedRows = p.Rows.Where(r => r.Cells.Contains("K1")).ToList();
        p.BulkField = "tag"; p.BulkValue = "K9";
        p.PlanBulk();
        using (var tx = vm.Doc.Begin("concurrent")) { tx.Update(comps[0] with { Tag = "K7" }); tx.Commit(); }
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        p.ApplyBulk();
        p.Status.Should().Contain("recalculez le plan");
        ui.Messages.Should().Contain(m => m.Contains("recalculez le plan"));
        Snap(vm).Should().BeEquivalentTo(before);
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        p.Plan.Should().BeNull();

        // rejets : repère déjà verrouillé / contenu non modifiable sont listés dans l'aperçu
        p.Refresh();
        p.SelectedRows = p.Rows.Where(r => r.Cells.Contains("K7")).ToList();
        p.BulkValue = "";
        p.PlanBulk();
        p.PlanLines.Should().NotBeEmpty();
    }

    // ---------- Aller à ----------

    [Fact]
    public void GoTo_resolves_folio_numbers_shows_a_list_and_centres_the_view()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.Execute("folio.add");
        vm.Folios.Count.Should().Be(2);
        var first = vm.Folios.OrderBy(f => f.Number).First();
        vm.ActiveFolio = vm.Folios.OrderBy(f => f.Number).Last();

        vm.Registry.Execute("window.goto", $"/{first.Number}").Should().BeTrue();
        ui.GoToWindows.Should().Be(0, "une seule cible : on y va directement");
        vm.ActiveFolio.Should().BeSameAs(first);

        int n = ui.Messages.Count;
        vm.Registry.Execute("window.goto", "introuvable-xyz").Should().BeTrue();
        ui.Messages.Skip(n).Should().ContainSingle(m => m.Contains("Aucun élément"));

        vm.Registry.Execute("window.goto").Should().BeTrue();
        ui.GoToWindows.Should().Be(1);

        // saisie de la fenêtre : liste, ouverture, cible périmée
        var g = vm.GoToPanel;
        g.Text = "/1";
        g.Search();
        g.Results.Should().NotBeEmpty();
        g.Status.Should().Contain("élément");
        g.Open(g.Results[0]).Should().BeTrue();
        var stale = new TargetRow(new NavigationTarget(EntityId.New(), null, null, NavigationKind.Folio, "x"), "Folio", "x");
        g.Open(stale).Should().BeFalse();
        g.Text = "";
        g.Search();
        g.Results.Should().BeEmpty();
    }

    // ---------- articles du projet ----------

    [Fact]
    public void Check_reports_obsolete_unknown_and_opens_the_catalog_window()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        vm.Registry.Execute("catalog.check").Should().BeTrue();
        ui.CatalogWindows.Should().Be(1);
        vm.CatalogPanel.Issues.Should().Contain(i => i.Kind == "Article obsolète" && i.Subject == "Q1");
        vm.CatalogPanel.Issues.Should().Contain(i => i.Kind == "Article inconnu" && i.Subject == "M1");
        vm.CatalogPanel.CheckStatus.Should().Contain("obsolète");
        vm.Registry.Execute("window.catalog").Should().BeTrue();
        vm.CatalogPanel.Articles.Should().HaveCount(3);
        vm.CatalogPanel.Text = "old";
        vm.CatalogPanel.Search();
        vm.CatalogPanel.Articles.Should().ContainSingle().Which.State.Should().Be("Obsolète");
        vm.CatalogPanel.IncludeObsolete = false;
        vm.CatalogPanel.Search();
        vm.CatalogPanel.Articles.Should().BeEmpty();
    }

    [Fact]
    public void Library_update_previews_then_applies_in_one_undo_step()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        ui.YesNo = false;
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("library.update").Should().BeTrue();
        ui.Questions.Should().BeGreaterThan(0);
        vm.Doc.UndoHistory.Count.Should().Be(steps, "aperçu refusé : rien n'est modifié");
        vm.CatalogPanel.PlanRows.Should().Contain(r => r.Subject == "Q1" && r.Old == "OLD-1" && r.New == "NEW-1");

        ui.YesNo = true;
        Step(vm, "library.update");
        vm.Doc.All<Component>().Single(c => c.Tag == "Q1").ArticleRef.Should().Be("NEW-1");
        vm.Registry.Execute("library.update").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, "rien à mettre à jour : aucune étape");
        vm.Results.Should().Contain(r => r.Contains("Aucune mise à jour"));
    }

    [Fact]
    public void Library_update_stale_plan_is_refused_with_the_recalculate_message()
    {
        using var rig = new Rig();
        var (vm, ui, comps) = Scene(rig);
        vm.CatalogPanel.PlanUpdate();
        vm.CatalogPanel.Plan!.Changes.Should().NotBeEmpty();
        using (var tx = vm.Doc.Begin("concurrent")) { tx.Update(comps[3] with { ArticleRef = "AUTRE" }); tx.Commit(); }
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.CatalogPanel.ApplyUpdate().Should().Be(0);
        vm.CatalogPanel.PlanStatus.Should().Contain("recalculez le plan");
        ui.Messages.Should().Contain(m => m.Contains("recalculez le plan"));
        Snap(vm).Should().BeEquivalentTo(before);
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        vm.CatalogPanel.ApplyUpdate().Should().Be(0);
        vm.CatalogPanel.PlanStatus.Should().Contain("calculez d'abord");
    }

    [Fact]
    public void Channels_link_is_read_only()
    {
        using var rig = new Rig();
        var (vm, ui, _) = Scene(rig);
        var before = Snap(vm);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("catalog.channels").Should().BeTrue();
        ui.CatalogWindows.Should().Be(1);
        vm.CatalogPanel.ChannelStatus.Should().Contain("Lecture seule");
        Snap(vm).Should().BeEquivalentTo(before);
        vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Assign_article_to_the_selected_object_is_one_undo_step_with_warnings_and_cancel()
    {
        using var rig = new Rig();
        var (vm, ui, comps) = Scene(rig);
        vm.Registry.Execute("component.article.assign", "NEW-1").Should().BeFalse("rien n'est sélectionné");

        vm.SelectLogical(comps[0].Id);
        ui.Prompt = null;
        vm.Registry.Execute("component.article.assign").Should().BeTrue();
        vm.Doc.Get<Component>(comps[0].Id)!.ArticleRef.Should().Be("ct-09", "invite annulée");

        Step(vm, "component.article.assign", "NEW-1");
        vm.Doc.Get<Component>(comps[0].Id)!.ArticleRef.Should().Be("NEW-1");

        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("component.article.assign", "NEW-1").Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps, "déjà affecté : aucun changement");
        int n = ui.Messages.Count;
        vm.Registry.Execute("component.article.assign", "a*b").Should().BeTrue();
        ui.Messages.Skip(n).Should().Contain(m => m.StartsWith("warn: "));
        vm.Doc.Get<Component>(comps[0].Id)!.ArticleRef.Should().Be("NEW-1");

        ui.Prompt = "CT-09";
        Step(vm, "component.article.assign");
        vm.Doc.Get<Component>(comps[0].Id)!.ArticleRef.Should().Be("CT-09");
    }

    [Fact]
    public void Custom_report_is_built_from_two_forms_runs_and_can_be_saved_then_reloaded()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false };
        var vm = Vm(rig, ui);
        LammeCAD.Application.Localization.Text.Get("cmd.report.custom.create").Should().NotBeNullOrWhiteSpace();
        MainViewModel.CustomReportKey("Liste des relais été").Should().Be("custom.liste-des-relais-ete");
        MainViewModel.CustomReportKey("!!!").Should().Be("custom.rapport");

        int form = 0;
        ui.FormEdit = f =>
        {
            if (form++ == 0) { FakeUi.Fill(f, LammeCAD.Application.Localization.Text.Get("customreport.f.title"), "Relais"); return; }
            FakeUi.Fill(f, LammeCAD.Application.Localization.Text.Get("customreport.f.columns"), "tag, name, attr.Calibre");
            FakeUi.Fill(f, LammeCAD.Application.Localization.Text.Get("customreport.f.sort"), "Repère (tag)");
            FakeUi.Fill(f, LammeCAD.Application.Localization.Text.Get("customreport.f.desc"), LammeCAD.Application.Localization.Text.Get("customreport.yes"));
        };
        vm.Registry.Execute("report.custom.create").Should().BeTrue();
        var def = vm.ReportPanel.Definition;
        def.Key.Should().Be("custom.relais");
        def.Source.Should().Be(LammeCAD.Domain.Reports.ReportSource.Components);
        def.Columns.Select(c => c.Field).Should().Equal("tag", "name", "attr.Calibre");
        def.Sort.Should().ContainSingle().Which.Should().Be(new LammeCAD.Domain.Reports.ReportSort("tag", true));
        vm.ReportPanel.Table.Should().NotBeNull();

        // champ inconnu : refusé par le formulaire, rien n'est créé
        form = 0;
        ui.FormEdit = f =>
        {
            if (form++ == 0) return;
            FakeUi.Fill(f, LammeCAD.Application.Localization.Text.Get("customreport.f.columns"), "pas_un_champ");
        };
        vm.Registry.Execute("report.custom.create");
        ui.Messages.Should().Contain(m => m.StartsWith("form: ") && m.Contains("pas_un_champ"));

        var path = Path.Combine(Path.GetTempPath(), $"lammecad-report-{Guid.NewGuid():N}.json");
        try
        {
            vm.Registry.Execute("report.custom.create", new CustomReportArgs("Câbles longs", LammeCAD.Domain.Reports.ReportSource.Cables, new[] { "tag", "length" },
                Totals: true, SavePath: path));
            File.Exists(path).Should().BeTrue();
            vm.Registry.Execute("report.definition.load", path);
            vm.ReportPanel.Definition.Key.Should().Be("custom.cables-longs");
            vm.ReportPanel.Definition.Totals.Should().BeTrue();
        }
        finally { File.Delete(path); }
    }
}
