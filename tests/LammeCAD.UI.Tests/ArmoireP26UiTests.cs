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

/// <summary>P26 armoire : commandes de plaque, de liaison, de vues de côté, de perçage et de thermique ; boutons de la fenêtre d'implantation.</summary>
public class ArmoireP26UiTests
{
    private static readonly string[] Ids =
    {
        "layout.plate.size", "layout.sheet.link", "layout.view.side", "layout.view.drilling", "layout.drilling.export",
        "layout.thermal", "layout.thermal.settings", "layout.thermal.export",
    };

    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm(new FakeUi());
        vm.UseCatalog(SymbolCatalog());
        vm.Registry.Execute("catalog.create", new CreateCatalogArgs(Path.Combine(rig.Root, "articles.vlib"), "EUR")).Should().BeTrue();
        foreach (var a in ArticleCatalog().All) vm.ArticleCatalog!.Upsert(a);
        vm.ArticleCatalog!.Upsert(new Article { Reference = "DEMO-PB", Designation = "Bouton fictif", Size = new Dimensions(30, 30, 40),
            Characteristics = ValueMap.Empty.With("Perçage", "22,5").With("Puissance dissipée", "2") });
        vm.LayoutSvc.InvalidateCatalog();
        using (var tx = vm.Doc.Begin("seed"))
        {
            tx.Add(Comp(1, "S1", "DEMO-PB"));
            tx.Add(Comp(2, "S2", NoSize));
            tx.Commit();
        }
        vm.Registry.Execute("layout.panel.place", new NewEnclosureArgs(Cabinet() with { Plates = 2, Doors = 2 })).Should().BeTrue();
        return vm;
    }

    [Fact]
    public void New_commands_are_registered_with_a_title_in_both_languages()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        foreach (var id in Ids)
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            LammeCAD.Application.Localization.Text.Has("cmd." + id, LammeCAD.Application.Localization.Text.English).Should().BeTrue(id);
            LammeCAD.Application.Localization.Text.Has("cmd." + id, LammeCAD.Application.Localization.Text.French).Should().BeTrue(id);
        }
    }

    [Fact]
    public void The_layout_window_carries_a_button_for_every_p26_command()
    {
        var source = File.ReadAllText(FindFile("src/LammeCAD.UI/LayoutWindow.cs"));
        foreach (var id in Ids) source.Should().Contain("\"" + id + "\"", id);
    }

    [Fact]
    public void Plate_size_and_link_point_commands_write_one_undo_step_each()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var enc = vm.Doc.All<Enclosure>().Single();
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layout.plate.size", new PlateSizeArgs(enc.Id, 2, 400, 300)).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Get<Enclosure>(enc.Id)!.PlateSize(2).Should().Be((400, 300));
        vm.Registry.Execute("layout.sheet.link", new SheetLinkArgs(enc.Id, LayoutFace.MountingPlate, 2, new Point2(350, 50), 80)).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 2);
        SheetLinks.Get(vm.Doc.Get<Enclosure>(enc.Id)!, LayoutFace.MountingPlate, 2).Should().Be(new Point2(350, 50));
        vm.Registry.Execute("layout.plate.size", new PlateSizeArgs(enc.Id, 1, 400, 300));   // refus journalisé par Guard
        vm.Doc.Get<Enclosure>(enc.Id)!.PlateSize(1).Should().Be((550, 750), "la plaque 1 a les dimensions de l'armoire");
    }

    [Fact]
    public void Side_views_and_drilling_plans_are_placed_on_the_layout_folio()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var enc = vm.Doc.All<Enclosure>().Single();
        vm.Registry.Execute("layout.view.side", new SideViewsArgs(enc.Id)).Should().BeTrue();
        vm.Doc.All<LayoutView>().Select(v => v.Projection).Where(p => p != LayoutProjection.Face).Should().BeEquivalentTo(new[] { LayoutProjection.Left, LayoutProjection.Right, LayoutProjection.Top });
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("layout.view.drilling", new DrillingViewArgs(enc.Id)).Should().BeTrue();
        vm.Doc.All<LayoutView>().Count(v => v.Projection == LayoutProjection.Drilling).Should().Be(2, "une vue par porte");
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, "une seule étape d'annulation pour toutes les portes");
        // les vues de côté ne sont pas des vues de face : « layout.view.place » ne crée que les faces manquantes
        int before = vm.Doc.All<LayoutView>().Count(v => v.Projection == LayoutProjection.Face);
        vm.Registry.Execute("layout.view.place", new NewViewArgs(enc.Id));
        vm.Doc.All<LayoutView>().Count(v => v.Projection == LayoutProjection.Face).Should().Be(before + 2, "plaque 2 et porte 2 manquantes");
    }

    [Fact]
    public void Drilling_and_thermal_exports_write_csv_with_the_banners()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var enc = vm.Doc.All<Enclosure>().Single();
        vm.LayoutCmds.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, vm.Doc.All<Component>().First(c => c.Tag == "S1").Id, new Point2(100, 200));
        vm.LayoutCmds.PlaceItem(enc.Id, LayoutFace.Front, LayoutItemKind.Device, vm.Doc.All<Component>().First(c => c.Tag == "S2").Id, new Point2(100, 300), size: new Dimensions(30, 30, 40));
        vm.LayoutSvc.InvalidateCatalog();

        var drill = Path.Combine(rig.Root, "percage.csv");
        vm.Registry.Execute("layout.drilling.export", new CabinetExportArgs(drill)).Should().BeTrue();
        var text = File.ReadAllText(drill);
        text.Should().Contain("S1").And.Contain("Ø 22,5").And.Contain("Absente").And.Contain("Avertissement : ");

        var thermal = Path.Combine(rig.Root, "thermique.csv");
        vm.Registry.Execute("layout.thermal.export", new CabinetExportArgs(thermal)).Should().BeTrue();
        File.ReadAllText(thermal).Should().Contain("NON CONFORME").And.Contain("À VALIDER").And.Contain("borne inférieure");

        vm.Registry.Execute("layout.thermal.settings", new ThermalSettingsArgs(enc.Id, 5.5, EnclosureInstall.FreeStanding)).Should().BeTrue();
        vm.Registry.Execute("layout.thermal", new CabinetExportArgs("")).Should().BeTrue();
    }

    private static string FindFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, relative))) dir = dir.Parent;
        return dir == null ? throw new FileNotFoundException(relative) : Path.Combine(dir.FullName, relative);
    }
}
