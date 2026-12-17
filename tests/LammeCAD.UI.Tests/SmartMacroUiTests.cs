using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Macros intelligentes V6 : familles de variantes, filtres, points d'option.</summary>
public class SmartMacroUiTests
{
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static void Click(FolioViewModel f, double x, double y)
    {
        f.PointerMove(new Point2(x, y), ModifierKeys.None);
        f.PointerDown(new Point2(x, y), ModifierKeys.None);
        f.PointerUp(new Point2(x, y), ModifierKeys.None);
    }

    /// <summary>Deux macros utilisateur de la famille « voyants » : A (point d'option « opt » filtré « signal »), B (filtre « signal »).</summary>
    private static MainViewModel Scene(Rig rig)
    {
        var vm = rig.Vm();
        vm.Catalog.Set(Iec.Value);
        vm.MacroWindowOpener = null;
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("macro.insert", new MacroInsertArgs(StarterMacros.PilotLight, new Dictionary<string, string>()));
        Click(f, 50, 50);
        f.ExitTool();
        f.Selection.Set(vm.Doc.All<FolioEntity>().Select(e => e.Id));
        vm.Registry.Execute("macro.create", new MacroCreateArgs("Voyant A")).Should().BeTrue();
        vm.Registry.Execute("macro.create", new MacroCreateArgs("Voyant B")).Should().BeTrue();
        vm.Registry.Execute("macro.smart.edit", new MacroSmartArgs("Voyant A", "voyants", "", "opt@40,0:signal")).Should().BeTrue();
        vm.Registry.Execute("macro.smart.edit", new MacroSmartArgs("Voyant B", "voyants", "signal")).Should().BeTrue();
        return vm;
    }

    private static MacroOccurrence Place(MainViewModel vm, string name, double x, double y)
    {
        var f = vm.ActiveFolio!;
        var before = vm.Doc.All<MacroOccurrence>().Select(o => o.Id).ToHashSet();
        vm.Registry.Execute("macro.insert", new MacroInsertArgs(name, new Dictionary<string, string>())).Should().BeTrue();
        Click(f, x, y);
        f.ExitTool();
        return vm.Doc.All<MacroOccurrence>().Single(o => !before.Contains(o.Id));
    }

    [Fact]
    public void Commands_are_registered_with_fr_en_titles()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in new[] { "macro.smart.edit", "macro.filter", "macro.variant", "macro.option.fill" })
        {
            reg.Find(id).Should().NotBeNull(id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
    }

    [Fact]
    public void Smart_properties_are_saved_and_the_filter_restricts_the_library()
    {
        using var rig = new Rig();
        var vm = Scene(rig);
        var a = vm.FindMacro("Voyant A").Value!;
        (a.Header.Family, a.Options.Single().Name, a.Options.Single().Filter).Should().Be(("voyants", "opt", "signal"));
        vm.Registry.Execute("macro.filter", "signal").Should().BeTrue();
        vm.Macros.Items.Select(i => i.Name).Should().Equal("Voyant B");
        vm.Registry.Execute("macro.filter", "").Should().BeTrue();
        vm.Macros.Items.Should().Contain(i => i.Name == "Voyant A");

        var ui = (FakeUi)vm.Ui;
        vm.Registry.Execute("macro.smart.edit", new MacroSmartArgs("Voyant A", "voyants", "", "opt@x,0"));
        ui.Messages.Should().Contain(m => m.Contains("position invalide"));
    }

    [Fact]
    public void Changing_variant_replaces_the_occurrence_in_one_undo_step_and_keeps_tags()
    {
        using var rig = new Rig();
        var vm = Scene(rig);
        var occ = Place(vm, "Voyant A", 150, 50);
        var tags = occ.Content.Select(vm.Doc.Get).OfType<SymbolInstance>().Select(s => s.Tag).Where(t => t.Length > 0).OrderBy(t => t).ToList();
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("macro.variant", new MacroVariantArgs(occ.Id, "Voyant B")).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var now = vm.Doc.Get<MacroOccurrence>(occ.Id)!;
        now.Macro.Should().Be("Voyant B");
        now.Content.Select(vm.Doc.Get).OfType<SymbolInstance>().Select(s => s.Tag).Where(t => t.Length > 0).OrderBy(t => t).Should().Equal(tags);
        vm.Doc.Undo();
        vm.Doc.Get<MacroOccurrence>(occ.Id)!.Macro.Should().Be("Voyant A");
    }

    [Fact]
    public void An_option_point_receives_a_filtered_sub_macro_at_its_position()
    {
        using var rig = new Rig();
        var vm = Scene(rig);
        var occ = Place(vm, "Voyant A", 150, 50);
        var ui = (FakeUi)vm.Ui;
        vm.Registry.Execute("macro.option.fill", new MacroOptionArgs(occ.Id, "opt", "Voyant A"));
        ui.Messages.Should().Contain(m => m.Contains("signal") || m.Contains("déjà"));
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("macro.option.fill", new MacroOptionArgs(occ.Id, "opt", "Voyant B")).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var sub = vm.Doc.All<MacroOccurrence>().Single(o => o.Macro == "Voyant B");
        var a = vm.FindMacro("Voyant A").Value!;
        var expected = LammeCAD.Domain.Macros.MacroRules.OptionPosition(a, a.Options[0], new Vector2(occ.Offset.X, occ.Offset.Y), 0, false);
        (sub.Offset.X - occ.Offset.X).Should().BeApproximately(expected.X - a.Header.InsertionPoint.X - occ.Offset.X, 1e-9);
    }

    [Fact]
    public void A_moved_occurrence_places_its_option_at_the_moved_position_and_a_deformed_one_is_refused()
    {
        using var rig = new Rig();
        var vm = Scene(rig);
        var occ = Place(vm, "Voyant A", 150, 50);
        var a = vm.FindMacro("Voyant A").Value!;
        using (var tx = vm.Doc.Begin("déplacer"))
        {
            foreach (var e in occ.Content.Select(vm.Doc.Get).OfType<FolioEntity>()) tx.Update(e.Translate(new Vector2(20, 0)));
            tx.Commit();
        }
        vm.Registry.Execute("macro.option.fill", new MacroOptionArgs(occ.Id, "opt", "Voyant B")).Should().BeTrue();
        var sub = vm.Doc.All<MacroOccurrence>().Single(o => o.Macro == "Voyant B");
        var at = LammeCAD.Domain.Macros.MacroRules.OptionPosition(a, a.Options[0], new Vector2(occ.Offset.X + 20, occ.Offset.Y), 0, false);
        sub.Offset.X.Should().BeApproximately(at.X - a.Header.InsertionPoint.X, 1e-9);

        var symbol = occ.Content.Select(vm.Doc.Get).OfType<SymbolInstance>().First();
        using (var tx = vm.Doc.Begin("déformer")) { tx.Update(symbol.Translate(new Vector2(0, 30))); tx.Commit(); }
        var ui = (FakeUi)vm.Ui;
        vm.Registry.Execute("macro.option.fill", new MacroOptionArgs(occ.Id, "opt", "Voyant B"));
        ui.Messages.Should().Contain(m => m.Contains("séparément"));
    }
}
