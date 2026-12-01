using System.Globalization;
using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Dossier;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Macros;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>P24 : commandes de macros multi-folios, remplacement, renommage, mise à jour des occurrences, réglage « pose sur fil ».</summary>
public class MacroP24UiTests
{
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm();
        vm.Catalog.Set(Iec.Value);
        vm.MacroWindowOpener = null;
        return vm;
    }

    private static SymbolInstance Add(MainViewModel vm, EntityId folio, string key, double x, double y)
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = folio, SymbolKey = key, Position = new Point2(x, y) };
        using var tx = vm.Doc.Begin("s");
        tx.Add(s);
        tx.Commit();
        return s;
    }

    private static void Click(FolioViewModel f, double x, double y)
    {
        f.PointerMove(new Point2(x, y), ModifierKeys.None);
        f.PointerDown(new Point2(x, y), ModifierKeys.None);
        f.PointerUp(new Point2(x, y), ModifierKeys.None);
    }

    [Fact]
    public void New_commands_and_the_setting_exist_in_both_languages()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        foreach (var id in new[] { "macro.create.folios", "macro.replace", "macro.occurrences.update", "draw.insert.onwire.toggle" })
        {
            vm.Registry.Find(id).Should().NotBeNull(id);
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("en")).Should().NotBe("cmd." + id);
            Text.Get("cmd." + id, CultureInfo.GetCultureInfo("fr")).Should().NotBe("cmd." + id);
        }
        new SettingsViewModel(vm).Definitions().Select(d => d.Key).Should().Contain("draw.insert.onwire");
        Text.Get("set.draw.insert.onwire", CultureInfo.GetCultureInfo("en")).Should().NotBe("set.draw.insert.onwire");
        Text.Get("set.draw.insert.onwire.hint", CultureInfo.GetCultureInfo("fr")).Should().NotBe("set.draw.insert.onwire.hint");
    }

    [Theory]
    [InlineData("3", new[] { 3 })]
    [InlineData("3-5, 7", new[] { 3, 4, 5, 7 })]
    [InlineData("2;2 1", new[] { 1, 2 })]
    public void Folio_numbers_are_parsed_sorted_without_duplicates(string text, int[] expected)
    {
        MainViewModel.ParseFolioNumbers(text).Should().Equal(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("5-3")]
    [InlineData("1-99999")]
    [InlineData("-3")]
    public void Invalid_folio_numbers_are_refused(string text)
    {
        MainViewModel.ParseFolioNumbers(text).Should().BeNull();
    }

    [Fact]
    public void Setting_and_toggle_command_switch_the_wire_cut_of_every_folio_and_persist()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.ActiveFolio!.Context.InsertOnWire.Should().BeTrue("défaut : le fil est coupé");
        new SettingsViewModel(vm).Set("draw.insert.onwire", "false").Should().BeTrue();
        vm.ActiveFolio!.Context.InsertOnWire.Should().BeFalse();
        vm.Registry.Execute("draw.insert.onwire.toggle");
        vm.ActiveFolio!.Context.InsertOnWire.Should().BeTrue();
        vm.Registry.Execute("draw.insert.onwire.toggle");
        vm.ActiveFolio!.Context.InsertOnWire.Should().BeFalse();
        rig.Vm().ActiveFolio!.Context.InsertOnWire.Should().BeFalse("réglage conservé à la réouverture");
    }

    [Fact]
    public void Wire_is_not_cut_when_the_option_is_off_and_is_cut_again_with_it_on()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var w = new Wire { Id = EntityId.New(), FolioId = f.FolioId, Points = ValueList.Of(new Point2(100, 50), new Point2(100, 150)) };
        using (var tx = vm.Doc.Begin("fil")) { tx.Add(w); tx.Commit(); }
        vm.Registry.Execute("draw.insert.onwire.toggle");   // coupe désactivée
        f.SetTool(new LammeCAD.Application.Tools.InsertSymbolTool(f.Context, "iec.contact.no"));
        Click(f, 100, 100);
        vm.Doc.All<Wire>().Should().ContainSingle();
        vm.Registry.Execute("draw.insert.onwire.toggle");
        f.SetTool(new LammeCAD.Application.Tools.InsertSymbolTool(f.Context, "iec.contact.no"));
        Click(f, 100, 100);
        vm.Doc.All<Wire>().Should().HaveCount(2);
    }

    [Fact]
    public void Macro_from_folios_is_created_in_the_project_inserted_linked_and_updated_by_command()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        var f2 = new FolioService(vm.Doc).Insert(f.FolioId, true, "Suite").Id;
        var k = Add(vm, f.FolioId, "iec.coil.contactor", 50, 50);
        vm.Tagging.AutoTag(false);
        Add(vm, f2, "iec.signal.lamp", 80, 80);
        vm.Registry.Execute("macro.create.folios", new MacroFoliosArgs("Deux folios", "1-2", "Essais", "d", InProject: true)).Should().BeTrue();
        var stored = vm.ProjectMacros.Load("Deux folios");
        stored.IsOk.Should().BeTrue(stored.Error);
        stored.Value!.IsMultiFolio.Should().BeTrue();
        vm.Registry.Execute("macro.create.folios", new MacroFoliosArgs("Mauvais", "9", InProject: true));
        vm.Doc.All<ProjectMacro>().Should().ContainSingle("folio 9 inexistant : refus sans écriture");

        vm.ActiveFolio = f;   // créer un folio active le nouveau
        // pose depuis l'interface : l'occurrence est liée
        vm.Registry.Execute("macro.insert", new MacroInsertArgs("Deux folios", new Dictionary<string, string>()));
        Click(f, 200, 100);
        vm.Doc.All<MacroOccurrence>().Should().ContainSingle();
        vm.Doc.Folios.Should().HaveCount(3);

        // remplacement depuis la sélection (autre contenu) puis mise à jour des occurrences
        vm.ActiveFolio = f;
        f.Selection.Set(new[] { k.Id });
        vm.Registry.Execute("macro.replace", new MacroFileArgs("Deux folios", Confirmed: true)).Should().BeTrue();
        vm.Doc.All<ProjectMacro>().Should().ContainSingle("remplacée sans suppression ni recréation");
        vm.ProjectMacros.Load("Deux folios").Value!.IsMultiFolio.Should().BeFalse();
        vm.MacroOccurrences.Outdated(vm.ProjectMacros.Load("Deux folios").Value!).Should().Be(1);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("macro.occurrences.update", new MacroFileArgs("Deux folios", Confirmed: true)).Should().BeTrue();
        vm.LastOccurrenceReport!.Updated.Should().Be(1);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.MacroOccurrences.Outdated(vm.ProjectMacros.Load("Deux folios").Value!).Should().Be(0);
        vm.Doc.Undo();
        vm.MacroOccurrences.Outdated(vm.ProjectMacros.Load("Deux folios").Value!).Should().Be(1, "annulable en une étape");
    }

    [Fact]
    public void Project_macro_can_be_renamed_and_edited_in_place_without_delete_and_recreate()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var f = vm.ActiveFolio!;
        Add(vm, f.FolioId, "iec.signal.lamp", 50, 50);
        f.Selection.Set(vm.Doc.All<FolioEntity>().Select(e => e.Id));
        vm.Registry.Execute("macro.create.project", new MacroCreateArgs("Voyant", "Signalisation", "copie")).Should().BeTrue();
        var id = vm.Doc.All<ProjectMacro>().Single().Id;
        vm.Registry.Execute("macro.rename", new MacroFileArgs("Voyant", "Voyant 2"));
        vm.Doc.All<ProjectMacro>().Should().ContainSingle().Which.Should().Match<ProjectMacro>(m => m.Id == id && m.Name == "Voyant 2");
        vm.Registry.Execute("macro.edit", new MacroEditArgs("Voyant 2", Category: "Autre", Description: "décrite"));
        var h = vm.ProjectMacros.Load("Voyant 2").Value!.Header;
        (h.Category, h.Description).Should().Be(("Autre", "décrite"));
        vm.Doc.All<ProjectMacro>().Single().Id.Should().Be(id);
        vm.Macros.Items.Should().Contain(i => i.Name == "Voyant 2" && i.IsProject);
    }
}

