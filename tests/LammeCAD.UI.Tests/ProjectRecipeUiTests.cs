using System.IO;
using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Génération de projet depuis une description XML (V6) : modèle, options, sous-macros, une seule étape d'annulation.</summary>
public class ProjectRecipeUiTests
{
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm();
        vm.Catalog.Set(Iec.Value);
        vm.MacroWindowOpener = null;
        return vm;
    }

    [Fact]
    public void Commands_are_registered_with_fr_en_titles()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in new[] { "project.recipe.run", "project.recipe.template" })
        {
            reg.Find(id).Should().NotBeNull(id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
    }

    [Fact]
    public void Template_generates_standard_only_or_with_the_option_in_one_undo_step()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var path = Path.Combine(rig.Root, "desc.xml");
        vm.Registry.Execute("project.recipe.template", path).Should().BeTrue();
        File.Exists(path).Should().BeTrue();
        int folios = vm.Doc.Folios.Count(), steps = vm.Doc.UndoHistory.Count;

        vm.Registry.Execute("project.recipe.run", new ProjectRecipeArgs(path, Array.Empty<string>(), Confirmed: true)).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var added = vm.Doc.Folios.Skip(folios).ToList();
        added.Select(f => f.Name).Should().Equal("Alimentation");
        added[0].Properties[FolioProps.Section].Should().Be("Puissance");
        vm.LastRecipeResult!.Errors.Should().Be(0, string.Join(" | ", vm.LastRecipeResult.Rows.Select(r => r.Error)));
        vm.Doc.Info!.Name.Should().Be("Projet généré");
        vm.Doc.Undo();
        vm.Doc.Folios.Should().HaveCount(folios);

        vm.Registry.Execute("project.recipe.run", new ProjectRecipeArgs(path, new[] { "option1" }, Confirmed: true)).Should().BeTrue();
        vm.Doc.Folios.Skip(folios).Select(f => f.Name).Should().Equal("Alimentation", "Départs");
        vm.Doc.All<MacroOccurrence>().Select(o => o.Macro).Should().Contain(StarterMacros.DirectStarter);
    }

    [Fact]
    public void Option_points_receive_their_sub_macro_and_errors_name_the_line()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        vm.Registry.Execute("macro.insert", new MacroInsertArgs(StarterMacros.PilotLight, new Dictionary<string, string>()));
        f.PointerMove(new Point2(50, 50), ModifierKeys.None);
        f.PointerDown(new Point2(50, 50), ModifierKeys.None);
        f.ExitTool();
        f.Selection.Set(vm.Doc.All<FolioEntity>().Select(e => e.Id));
        vm.Registry.Execute("macro.create", new MacroCreateArgs("Voyant A")).Should().BeTrue();
        vm.Registry.Execute("macro.create", new MacroCreateArgs("Voyant B")).Should().BeTrue();
        vm.Registry.Execute("macro.smart.edit", new MacroSmartArgs("Voyant A", "", "", "opt@40,0:signal")).Should().BeTrue();
        vm.Registry.Execute("macro.smart.edit", new MacroSmartArgs("Voyant B", "", "signal")).Should().BeTrue();
        var path = Path.Combine(rig.Root, "opt.xml");
        File.WriteAllText(path, """
            <lammecad-project>
              <folio name="Voyants">
                <macro name="Voyant A"><option-point name="opt" macro="Voyant B"/></macro>
                <macro name="Inconnue"/>
              </folio>
            </lammecad-project>
            """);
        vm.Registry.Execute("project.recipe.run", new ProjectRecipeArgs(path, null, Confirmed: true)).Should().BeTrue();
        var r = vm.LastRecipeResult!;
        r.Inserted.Should().Be(2);
        r.Rows.Single(x => x.Error != null).Line.Should().Be(4);
        vm.Doc.All<MacroOccurrence>().Count(o => o.Macro == "Voyant B").Should().Be(1);
    }
}
