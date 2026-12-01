using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P15 / L5-b : commandes de versions, retour arrière, doublons, import tableur et import JSON versionné du catalogue.</summary>
public class CatalogCommandsUiTests
{
    private static Article Art(string reference, string designation = "d") =>
        new() { Reference = reference, Manufacturer = "Fab", Designation = designation };

    private static (MainViewModel Vm, FakeUi Ui) Scene(Rig rig)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "a.vlib"), "EUR")).Should().BeTrue();
        return (vm, ui);
    }

    [Fact]
    public void Commands_are_registered_in_the_catalog_menu_with_titles_in_both_languages_and_need_a_catalog()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var id in new[] { "catalog.import.table", "catalog.versions", "catalog.rollback", "catalog.duplicates" })
        {
            var def = vm.Registry.Find(id)!;
            def.Should().NotBeNull(id);
            def.Menu.Should().Be("Catalogue d'articles");
            def.Module.Should().Be("F-09");
            def.DefaultShortcut.Should().BeNull("aucun raccourci par défaut ajouté");
            vm.Registry.CanExecute(id, null).Should().BeFalse(id + " : aucun catalogue ouvert");
            Text.Get("cmd." + id).Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Import_table_opens_the_import_window_preset_on_articles()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        vm.Registry.Execute("catalog.import.table").Should().BeTrue();
        ui.ImportWindows.Should().Be(1);
        ui.ImportKind.Should().Be(ExchangeKind.Articles);
    }

    [Fact]
    public void Versions_command_logs_the_journal_without_writing()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        vm.ArticleCatalog!.Upsert(Art("A"));
        int count = vm.ArticleCatalog.Versions.Count;
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("catalog.versions").Should().BeTrue();
        vm.Results.Should().Contain(l => l.Contains("Ajout") || l.Contains("Edit") || l.Contains("Modification"));
        vm.ArticleCatalog.Versions.Count.Should().Be(count);
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        ui.Messages.Should().BeEmpty();
    }

    [Fact]
    public void Rollback_asks_confirmation_adds_a_version_and_leaves_the_document_history_alone()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var cat = vm.ArticleCatalog!;
        cat.Upsert(Art("A", "1"));
        cat.Upsert(Art("B"));
        var versions = cat.Versions.Count;
        int steps = vm.Doc.UndoHistory.Count;

        ui.YesNo = false;
        vm.Registry.Execute("catalog.rollback", 1L).Should().BeTrue();
        cat.Find("A").Should().NotBeNull("confirmation refusée : rien n'est écrit");
        cat.Versions.Count.Should().Be(versions);

        ui.YesNo = true;
        vm.Registry.Execute("catalog.rollback", 1L).Should().BeTrue();
        cat.Find("A").Should().BeNull();
        cat.Find("B").Should().BeNull();
        cat.Versions.Count.Should().Be(versions + 1);
        cat.Versions[^1].Kind.Should().Be(CatalogChangeKind.Rollback);
        vm.Doc.UndoHistory.Count.Should().Be(steps, "le catalogue est hors annulation du document");

        // retour vers l'état courant : aucune version
        vm.Registry.Execute("catalog.rollback", (long)cat.Versions[^1].Id).Should().BeTrue();
        cat.Versions.Count.Should().Be(versions + 1);
        vm.Results.Should().Contain(l => l.Contains("rien à faire"));

        // réversible
        vm.Registry.Execute("catalog.rollback", (long)versions).Should().BeTrue();
        cat.Find("A")!.Designation.Should().Be("1");
        cat.Find("B").Should().NotBeNull();
    }

    [Fact]
    public void Rollback_prompt_cancelled_invalid_or_unknown_version_never_writes_and_warns_when_refused()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var cat = vm.ArticleCatalog!;
        cat.Upsert(Art("A"));
        var versions = cat.Versions.Count;

        ui.Prompt = null;
        vm.Registry.Execute("catalog.rollback").Should().BeTrue();
        ui.Prompt = "abc";
        vm.Registry.Execute("catalog.rollback").Should().BeTrue();
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn: ") && m.Contains("abc"));
        ui.Messages.Clear();
        vm.Registry.Execute("catalog.rollback", 999L).Should().BeTrue();
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn: "));
        cat.Versions.Count.Should().Be(versions);
        cat.Find("A").Should().NotBeNull();
    }

    [Fact]
    public void Duplicates_command_lists_groups_in_the_log_and_writes_nothing()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var cat = vm.ArticleCatalog!;
        cat.Upsert(Art("LC1-D09"));
        cat.Upsert(Art("LC1D09"));
        var versions = cat.Versions.Count;
        vm.Registry.Execute("catalog.duplicates").Should().BeTrue();
        vm.Results.Should().Contain(l => l.Contains("LC1D09") && l.Contains("LC1-D09"));
        cat.Versions.Count.Should().Be(versions);

        cat.Remove("LC1D09");
        ui.Messages.Clear();
        vm.Registry.Execute("catalog.duplicates").Should().BeTrue();
        ui.Messages.Should().ContainSingle(m => m.StartsWith("info: "));
    }

    [Fact]
    public void Json_import_goes_through_the_preview_and_creates_an_import_json_version_with_the_file_name_only()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var cat = vm.ArticleCatalog!;
        var json = Path.Combine(rig.Root, "fournisseur.json");
        ArticleLibrary_Write(json, "EUR", Art("X-1"), Art("X1"), new Article { Reference = "S-1", SymbolKeys = new[] { "iec.inconnu" }.ToValueList() });
        var versions = cat.Versions.Count;

        ui.YesNo = false;
        vm.Registry.Execute("catalog.import", json).Should().BeTrue();
        cat.Count.Should().Be(0, "aperçu refusé : rien n'est écrit");

        ui.YesNo = true;
        vm.Registry.Execute("catalog.import", json).Should().BeTrue();
        cat.Count.Should().Be(3);
        cat.Versions.Count.Should().Be(versions + 1);
        cat.Versions[^1].Kind.Should().Be(CatalogChangeKind.ImportJson);
        cat.Versions[^1].Source.Should().Be("fournisseur.json");
        vm.Results.Should().Contain(l => l.Contains("Doublon probable"));
        vm.Results.Should().Contain(l => l.Contains("iec.inconnu"), "clé de symbole inconnue : avertissement, import non bloqué");

        // même fichier : aucun changement, aucune version
        vm.Registry.Execute("catalog.import", json).Should().BeTrue();
        cat.Versions.Count.Should().Be(versions + 1);
    }

    [Fact]
    public void Json_import_with_a_different_currency_is_refused_with_a_message()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var json = Path.Combine(rig.Root, "usd.json");
        ArticleLibrary_Write(json, "USD", Art("U-1"));
        vm.Registry.Execute("catalog.import", json).Should().BeTrue();
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn: ") && m.Contains("devise"));
        vm.ArticleCatalog!.Count.Should().Be(0);
    }

    [Fact]
    public void Assign_article_offers_articles_compatible_with_the_selected_symbol()
    {
        using var rig = new Rig();
        var (vm, ui) = Scene(rig);
        var cat = vm.ArticleCatalog!;
        cat.Upsert(new Article { Reference = "COMPAT-1", SymbolKeys = new[] { "iec.coil.contactor" }.ToValueList() });
        var sym = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = "iec.coil.contactor" };
        using (var tx = vm.Doc.Begin("seed")) { tx.Add(sym); tx.Commit(); }
        vm.SelectLogical(sym.Id);
        ui.Prompt = "COMPAT-1";
        int q = ui.Questions;
        vm.Registry.Execute("component.article.assign").Should().BeTrue();
        ui.Questions.Should().Be(q + 1, "question « proposer les articles compatibles »");

        var other = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = "iec.autre" };
        using (var tx = vm.Doc.Begin("seed2")) { tx.Add(other); tx.Commit(); }
        vm.SelectLogical(other.Id);
        q = ui.Questions;
        vm.Registry.Execute("component.article.assign").Should().BeTrue();
        ui.Questions.Should().Be(q, "aucun article compatible : pas de question");
    }

    private static void ArticleLibrary_Write(string path, string currency, params Article[] articles) =>
        LammeCAD.Infrastructure.Articles.ArticleLibrary.WriteJsonFile(path, new ArticleFile { Currency = currency, Articles = articles.ToValueList() });
}
