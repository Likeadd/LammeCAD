using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Choix d'un disjoncteur par fabricant, pôles, calibre et courbe dans la base de départ : la référence va au composant (nomenclature).</summary>
public class BreakerChoiceUiTests
{
    private static string StartFolder()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "assets", "articles-start"))) d = d.Parent;
        return d == null ? throw new DirectoryNotFoundException("assets/articles-start") : Path.Combine(d.FullName, "assets", "articles-start");
    }

    [Fact]
    public void Schneider_1P_N_2A_curve_C_gives_the_iDT40_reference_on_the_component()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = new MainViewModel(new MainViewModelOptions
        {
            SettingsDirectory = rig.Settings, UiSettingsDirectory = rig.UiDir, InterfaceMode = "classic", AutosaveDirectory = rig.Autosave, LibraryDirectory = Path.Combine(rig.Root, "lib"),
            Ui = ui, AutosaveTimer = false, LoadLibrary = false, LoadArticles = false, ArticleAssetsDirectory = Path.Combine(rig.Root, "none"),
            ArticleStartDirectory = StartFolder(), CrossRefDebounce = TimeSpan.Zero, Clipboard = new FakeClipboard(), BlocksDirectory = Path.Combine(rig.Root, "blocks"),
        });
        try
        {
            vm.Registry.Execute("catalog.starter").Should().BeTrue();
            vm.UseCatalog(RealSymbols.Catalog());
            var f = vm.ActiveFolio!;
            var comp = new Component { Id = EntityId.New(), Tag = "Q1" };
            var q = new SymbolInstance { Id = EntityId.New(), FolioId = f.FolioId, SymbolKey = "iec.prot.breaker1pn", Position = new Point2(100, 100), Tag = "Q1", ComponentId = comp.Id };
            using (var tx = vm.Doc.Begin("init")) { tx.Add(comp); tx.Add(q); tx.Commit(); }
            f.Selection.Set(new[] { q.Id });

            vm.Registry.Execute("component.breaker.choose", new BreakerChoiceArgs("Schneider", "1P+N", 2, "C")).Should().BeTrue();
            vm.Doc.All<Component>().Should().Contain(c => c.ArticleRef == "A9P22602");

            int n = ui.Messages.Count;
            vm.Registry.Execute("component.breaker.choose", new BreakerChoiceArgs("Schneider", "1P+N", 7, "C"));
            ui.Messages.Skip(n).Should().Contain(m => m.StartsWith("warn: "), "aucune référence inventée pour un calibre absent de la base");
            vm.Doc.All<Component>().Should().Contain(c => c.ArticleRef == "A9P22602");
        }
        finally { vm.Shutdown(); }
    }
}
