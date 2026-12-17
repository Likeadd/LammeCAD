using FluentAssertions;
using LammeCAD.Domain.Articles;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Base d'articles (P19/b) : base de départ au premier lancement, recherche instantanée, duplication, indicateur de la carte.</summary>
public class ArticleDatabaseUiTests
{
    private static MainViewModel Vm(Rig rig, bool loadArticles) => new(new MainViewModelOptions
    {
        SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, InterfaceMode = "classic", AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
        Ui = new FakeUi(), AutosaveTimer = false, LoadLibrary = false, LoadArticles = loadArticles, ArticleAssetsDirectory = Path.Combine(rig.Root, "none"),
        ArticleStartDirectory = FictiveEquipment.StartFolder, CrossRefDebounce = TimeSpan.Zero, Clipboard = new FakeClipboard(), BlocksDirectory = Path.Combine(rig.Root, "blocks"),
    });

    [Fact]
    public void First_launch_builds_the_starter_database_silently_and_reopens_it_next_time()
    {
        using var rig = new Rig();
        var vm = Vm(rig, loadArticles: true);
        vm.StartArticleCatalog();
        try
        {
            vm.ArticleCatalog.Should().NotBeNull();
            vm.ArticleCatalog!.Count.Should().Be(190);
            Path.GetFileName(vm.ArticleCatalogPath).Should().Be(MainViewModel.StarterCatalogFile);
            vm.IsDemoCatalog.Should().BeFalse();
            vm.ArticleCatalog.Upsert(new Article { Reference = "PERSO-1", Designation = "ajout utilisateur" });
        }
        finally { vm.Shutdown(); }
        var again = Vm(rig, loadArticles: true);
        again.StartArticleCatalog();
        try { again.ArticleCatalog!.Find("PERSO-1").Should().NotBeNull("la base de départ n'est jamais reconstruite par-dessus les ajouts"); }
        finally { again.Shutdown(); }
    }

    /// <summary>Contenu réellement livré : aucun catalogue fabricant, le démarrage et la relance s'en passent.</summary>
    [Fact]
    public void Application_starts_twice_on_the_shipped_starter_base_without_any_catalogue_folder()
    {
        using var rig = new Rig();
        var start = Path.Combine(FictiveEquipment.RepoAssets(), "articles-start");
        for (int run = 0; run < 2; run++)
        {
            var ui = new FakeUi();
            var vm = new MainViewModel(new MainViewModelOptions
            {
                SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, InterfaceMode = "classic", AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
                Ui = ui, AutosaveTimer = false, LoadLibrary = false, LoadArticles = true, ArticleAssetsDirectory = Path.Combine(rig.Root, "none"),
                ArticleStartDirectory = start, ArticleCatalogueDirectory = Path.Combine(rig.Root, "absent"), CrossRefDebounce = TimeSpan.Zero, Clipboard = new FakeClipboard(), BlocksDirectory = Path.Combine(rig.Root, "blocks"),
            });
            vm.StartArticleCatalog();
            try
            {
                vm.ArticleCatalog!.Count.Should().Be(41, "nomenclature utilisateur seule");
                vm.Settings.ShippedCatalogVersion.Should().Be(0, "aucun catalogue livré : rien n'est mémorisé");
                vm.Registry.Execute("catalog.starter").Should().BeTrue();
                vm.ArticleCatalog!.Count.Should().Be(41);
                ui.Messages.Should().NotContain(m => m.StartsWith("error: ") || m.StartsWith("warn: "));
            }
            finally { vm.Shutdown(); }
        }
    }

    [Fact]
    public void Search_is_instant_filters_are_listed_and_duplicate_creates_a_free_copy()
    {
        using var rig = new Rig();
        var vm = Vm(rig, loadArticles: false);
        try
        {
            vm.Registry.Execute("catalog.starter").Should().BeTrue();
            var p = vm.CatalogPanel;
            p.Articles.Count.Should().Be(190);

            p.Text = "demo-var02";
            p.Articles.Select(a => a.Reference).Should().Equal("DEMO-VAR02X");
            p.Text = "";
            p.Manufacturer = "LEGRAND";
            p.Articles.Count.Should().Be(3, "nomenclature utilisateur");
            p.Manufacturer = FictiveEquipment.Modular;
            p.Articles.Count.Should().Be(11, "6 disjoncteurs + 5 interrupteurs différentiels fictifs");
            p.Manufacturers.Should().Contain("LEGRAND").And.Contain("IFM").And.StartWith("");
            p.Families.Should().Contain("Contacteur");
            p.Family = "Contacteur";
            p.Articles.Should().BeEmpty();
            p.Manufacturer = "";
            p.Articles.Select(a => a.Reference).Should().Contain("LC1D09BL").And.Contain("DEMO-CT-05").And.Contain("DEMO-MC-01").And.HaveCount(20, "LC1D09BL + 10 et 9 contacteurs fictifs de deux fabricants");

            vm.DuplicateArticle("LC1D09BL").Should().Be("LC1D09BL-COPIE");
            vm.ArticleCatalog!.Find("LC1D09BL-COPIE")!.Designation.Should().Be(vm.ArticleCatalog.Find("LC1D09BL")!.Designation);
            p.Articles.Count.Should().Be(21);
            vm.DuplicateArticle("LC1D09BL").Should().Be("LC1D09BL-COPIE2");
        }
        finally { vm.Shutdown(); }
    }

    [Fact]
    public void Card_indicator_shows_manufacturer_reference_designation_or_the_missing_reference()
    {
        var cat = new InMemoryArticleCatalog(new[] { new Article { Reference = "LC1D09BL", Manufacturer = "SCHNEIDER ELECTRIC", Designation = "CONTACTEUR 9A" } });
        var ok = ArticleIndicator.Describe("lc1d09bl", cat);
        ok.State.Should().Be(ArticleIndicatorState.Known);
        ok.Message.Should().Contain("SCHNEIDER ELECTRIC LC1D09BL").And.Contain("CONTACTEUR 9A");
        ArticleIndicator.Describe("2*LC1D09BL", cat).Message.Should().Contain("2 ×");
        ArticleIndicator.Describe("XYZ-1", cat).State.Should().Be(ArticleIndicatorState.Unknown);
        ArticleIndicator.Describe("", cat).State.Should().Be(ArticleIndicatorState.None);
        ArticleIndicator.Describe("LC1D09BL", null).State.Should().Be(ArticleIndicatorState.NoCatalog);
    }
}
