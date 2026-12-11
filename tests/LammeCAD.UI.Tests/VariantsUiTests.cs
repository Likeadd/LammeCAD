using System.Windows.Controls;
using FluentAssertions;
using LammeCAD.Application.Variants;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Variantes dans l'interface : fenêtre, présence, matériel propre, barre d'état, enregistrement séparé.</summary>
[Collection("MainWindow")]
public class VariantsUiTests
{
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static (MainViewModel Vm, SymbolInstance Symbol, Component Component) Vm(Rig rig, FakeUi ui)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(Iec.Value);
        vm.VariantsOpener = null;
        var c = new Component { Id = EntityId.New(), Tag = "Q1", ArticleRef = "BASE" };
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, Position = new Point2(100, 100), SymbolKey = "iec.prot.breaker3p", ComponentId = c.Id };
        using (var tx = vm.Doc.Begin("init")) { tx.Add(c); tx.Add(s); tx.Commit(); }
        vm.ActiveFolio!.Selection.Set(new[] { s.Id });
        return (vm, s, c);
    }

    private static VariantTable Table(MainViewModel vm) => VariantTable.Of(vm.Doc.Info);

    [Fact]
    public void The_window_creates_duplicates_activates_compares_and_deletes()
    {
        using var rig = new Rig();
        var ui = new FakeUi { Prompt = "4 kW", YesNo = true };
        var (vm, s, _) = Vm(rig, ui);
        var w = new VariantsViewModel(vm);
        w.Rows.Should().ContainSingle();
        w.Create(copy: false);
        w.Selected.Name.Should().Be("4 kW");
        vm.StatusBarState.HasVariants.Should().BeTrue();
        vm.Variants.Assign(new[] { s.Id }, Array.Empty<string>());
        ui.Prompt = "7,5 kW";
        w.Create(copy: true);
        Table(vm).Members[s.Id].Should().BeEmpty("la copie reprend les absences");
        w.Refresh();
        w.Diff.Should().ContainSingle(d => d.Reference == "BASE");
        w.Activate(w.Selected.Id);
        vm.StatusBarState.VariantText.Should().Contain("7,5 kW");
        w.Delete();
        Table(vm).Active.Should().BeNull();
        Table(vm).Variants.Should().ContainSingle();
    }

    [Fact]
    public void Presence_and_own_equipment_are_set_from_the_selection_or_the_folio()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false };
        var (vm, s, c) = Vm(rig, ui);
        vm.Registry.Execute("variant.assign");
        ui.Questions.Should().Be(1, "sans variante, on propose d'en créer une");
        var a = vm.Variants.Create("A");
        vm.Variants.Create("B");
        ui.FormEdit = f => FakeUi.Fill(f, "B", "Non");
        vm.Registry.Execute("variant.assign").Should().BeTrue();
        Table(vm).Members[s.Id].Should().Equal(a.Id);
        ui.FormEdit = f => { f.Single(x => x.Label == "B").Get().Should().Be("Non"); FakeUi.Fill(f, "B", "Oui"); };
        vm.Registry.Execute("variant.assign");
        Table(vm).Members.Should().BeEmpty("présent partout : aucune entrée");

        vm.Registry.CanExecute("variant.article").Should().BeFalse();
        vm.Registry.Execute("variant.activate", a.Id);
        ui.Prompt = "GV2-4KW";
        ui.EquipmentPick = p => { p.SearchText = "GV2"; return false; };
        vm.Registry.Execute("variant.article").Should().BeTrue();
        if (vm.ArticleCatalog == null) Table(vm).Articles[(a.Id, c.Id)].Should().Be("GV2-4KW");
        vm.Variants.SetArticle(a.Id, c.Id, "GV2-4KW");
        ui.YesNoCancel = true;
        vm.Registry.Execute("variant.article");
        Table(vm).Articles.Should().BeEmpty("retour au matériel commun");

        vm.ActiveFolio!.Selection.Clear();
        ui.FormEdit = f => FakeUi.Fill(f, "B", "Non");
        vm.Registry.Execute("variant.assign");
        Table(vm).Members[vm.ActiveFolio.FolioId].Should().Equal(a.Id);
    }

    [Fact]
    public void A_variant_is_saved_as_a_plain_project()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var (vm, s, _) = Vm(rig, ui);
        var a = vm.Variants.Create("A");
        vm.Variants.Assign(new[] { s.Id }, Array.Empty<string>());
        ui.SaveFile = rig.Project("a.vcad");
        vm.Registry.Execute("variant.extract", a.Id);
        var saved = ProjectStore.OpenReadOnly(ui.SaveFile, false).Document;
        saved.Contains(s.Id).Should().BeFalse();
        VariantTable.Of(saved.Info).Variants.Should().BeEmpty();
        vm.Doc.Contains(s.Id).Should().BeTrue();
        vm.Doc.Info!.Name.Should().NotBe(saved.Info!.Name);
    }

    [Fact]
    public void The_real_window_and_the_status_menu_are_built()
    {
        StaHost.Run(() =>
        {
            using var rig = new Rig();
            var (vm, _, _) = Vm(rig, new FakeUi { Prompt = "A" });
            var model = new VariantsViewModel(vm);
            var win = new VariantsWindow(model);
            win.VariantList.Children.Count.Should().Be(1);
            model.Create(copy: false);
            win.VariantList.Children.Count.Should().Be(2);
            win.Head.Children.OfType<WrapPanel>().Single().Children.Count.Should().Be(5);
            win.CompareBox.Items.Count.Should().Be(2);
            var menu = VariantMenu.Build(vm);
            menu.Items.OfType<MenuItem>().Select(m => m.Header).Should().ContainInOrder("Tout le projet", "A");
            win.Close();
            return true;
        });
    }
}
