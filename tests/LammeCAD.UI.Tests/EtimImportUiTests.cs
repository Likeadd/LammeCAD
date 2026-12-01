using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Import d'un modèle ETIM depuis le catalogue (DONNÉES FICTIVES : « EC9999xx », « Classe de test »).</summary>
public class EtimImportUiTests
{
    private static string StartFolder()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "assets", "articles-start"))) d = d.Parent;
        return d == null ? throw new DirectoryNotFoundException("assets/articles-start") : Path.Combine(d.FullName, "assets", "articles-start");
    }

    private static MainViewModel Vm(Rig rig, FakeUi ui) => new(new MainViewModelOptions
    {
        SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, InterfaceMode = "classic", AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
        Ui = ui, AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, ArticleAssetsDirectory = Path.Combine(rig.Root, "none"),
        ArticleStartDirectory = StartFolder(), CrossRefDebounce = TimeSpan.Zero, Clipboard = new FakeClipboard(), BlocksDirectory = Path.Combine(rig.Root, "blocks"),
    });

    [Fact]
    public void Import_shows_the_class_label_filters_by_class_and_reports_the_empty_state()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        try
        {
            vm.Registry.Execute("catalog.starter").Should().BeTrue();
            vm.Registry.Find("catalog.import.etim").Should().NotBeNull();
            Text.Has("cmd.catalog.import.etim", Text.French).Should().BeTrue();
            var cat = vm.ArticleCatalog!;
            var two = cat.All.Take(2).ToList();
            cat.Upsert(two[0] with { Characteristics = new LammeCAD.Domain.ValueMap(two[0].Characteristics.Append(new("Classe ETIM", "EC999901"))) });
            cat.Upsert(two[1] with { Characteristics = new LammeCAD.Domain.ValueMap(two[1].Characteristics.Append(new("Classe ETIM", "EC999902"))) });
            vm.CatalogPanel.Refresh();

            // aucun modèle : message clair, classe affichée en code seul
            vm.CatalogPanel.EtimNotice.Should().Be(Text.Get("etim.none"));
            vm.CatalogPanel.Articles.Single(a => a.Reference == two[0].Reference).EtimClass.Should().Be("EC999901");

            var path = Path.Combine(rig.Root, "modele-fictif.csv");
            File.WriteAllText(path, "ARTCLASSID;ARTCLASSDESC\nEC999901;Classe de test A\nEC999902;Classe de test B\nEC1;mauvais\n");
            vm.Registry.Execute("catalog.import.etim", path).Should().BeTrue();
            cat.Etim.Classes.Count.Should().Be(2);
            vm.CatalogPanel.EtimNotice.Should().Contain("2").And.Contain("modele-fictif.csv");
            vm.CatalogPanel.Articles.Single(a => a.Reference == two[0].Reference).EtimClass.Should().Be("EC999901 — Classe de test A");
            vm.CatalogPanel.EtimClasses.Should().Contain(["", "EC999901 — Classe de test A", "EC999902 — Classe de test B"]);

            vm.CatalogPanel.EtimClass = "EC999902 — Classe de test B";
            vm.CatalogPanel.Articles.Select(a => a.Reference).Should().Equal(two[1].Reference);
            vm.CatalogPanel.EtimClass = "";
            vm.CatalogPanel.Articles.Count.Should().BeGreaterThan(2);

            // fichier invalide : message d'erreur, modèle inchangé
            var bad = Path.Combine(rig.Root, "mauvais.csv");
            File.WriteAllText(bad, "A;B\nx;y\n");
            ui.Messages.Clear();
            vm.ImportEtimModel(bad).Should().Be(0);
            ui.Messages.Should().Contain(m => m.Contains("non reconnue"));
            cat.Etim.Classes.Count.Should().Be(2);
        }
        finally { vm.Shutdown(); }
    }
}
