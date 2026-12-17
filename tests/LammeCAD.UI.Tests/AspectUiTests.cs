using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Tagging;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Aspects IEC 81346 V6 : réglages d'ordre et de préfixes, sélecteur d'aspect, vue par aspect.</summary>
public class AspectUiTests
{
    private static (MainViewModel Vm, FakeUi Ui, SymbolInstance A, SymbolInstance B) Scene(Rig rig)
    {
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(RealSymbols.Catalog());
        var f = vm.ActiveFolio!;
        SymbolInstance Place(double x)
        {
            vm.Registry.Execute("symbol.insert", RealSymbols.Coil);
            var p = new Point2(x, 100);
            f.PointerMove(p, System.Windows.Input.ModifierKeys.None);
            f.PointerDown(p, System.Windows.Input.ModifierKeys.None);
            f.ExitTool();
            return vm.Doc.All<SymbolInstance>().Single(s => s.Position == p);
        }
        return (vm, ui, Place(50), Place(150));
    }

    [Fact]
    public void Commands_are_registered_with_fr_en_titles()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in new[] { "tag.aspects.settings", "tag.aspect.pick", "tag.aspect.view" })
        {
            reg.Find(id).Should().NotBeNull(id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
            using (Text.Use(Text.French)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
    }

    [Fact]
    public void Pick_sets_the_aspect_of_several_devices_in_one_step_and_the_view_shows_the_tree()
    {
        using var rig = new Rig();
        var (vm, _, a, b) = Scene(rig);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("tag.aspect.pick", new AspectPickArgs(AspectKind.Location, "ARM1.PL2", new[] { a.Id, b.Id })).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Registry.Execute("tag.aspect.view", AspectKind.Location).Should().BeTrue();
        vm.LastAspectTree!.Children.Single().Children.Single().Devices.Should().HaveCount(2);
        vm.Registry.Execute("tag.aspect.pick", new AspectPickArgs(AspectKind.Location, "ARM1.PL2", new[] { a.Id, b.Id })).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1, "valeur déjà en place : aucune étape");
    }

    [Fact]
    public void Settings_form_writes_order_and_prefixes_and_refuses_invalid_ones()
    {
        using var rig = new Rig();
        var (vm, ui, _, _) = Scene(rig);
        vm.Registry.Execute("tag.aspects.settings", new AspectSettingsArgs(true)).Should().BeTrue();
        vm.Tagging.CurrentTagSettings.LocationFirst.Should().BeTrue();

        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("tag.aspects.settings", new AspectSettingsArgs(true, Product: "#"));
        vm.Doc.UndoHistory.Count.Should().Be(steps, "préfixe non normalisé : refusé, rien n'est écrit");
        ui.Messages.Should().Contain(m => m.Contains("normalisé"));

        vm.Registry.Execute("tag.aspects.settings", new AspectSettingsArgs(false)).Should().BeTrue();
        vm.Doc.Info!.Settings.Keys.Should().NotContain(k => k.StartsWith("tag.aspect.", StringComparison.Ordinal), "valeurs par défaut : clés retirées");
    }
}
