using FluentAssertions;
using LammeCAD.Application.DataExplorer;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Saut par renvoi contact ↔ bobine, pastilles de la vérification en continu et tableur du projet.</summary>
public class SeeFeaturesUiTests
{
    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm(new FakeUi());
        vm.UseCatalog(RealSymbols.Catalog());
        return vm;
    }

    private static (Component K1, SymbolInstance Coil, SymbolInstance No) CoilAndContact(MainViewModel vm)
    {
        vm.Registry.Execute("folio.add").Should().BeTrue();
        var (f1, f2) = (vm.Folios[0].FolioId, vm.Folios[1].FolioId);
        var k1 = new Component { Id = EntityId.New(), Tag = "-K1" };
        var coil = new SymbolInstance { Id = EntityId.New(), FolioId = f1, SymbolKey = RealSymbols.Coil, Position = new Point2(60, 100), ComponentId = k1.Id, Tag = "-K1" };
        var no = new SymbolInstance { Id = EntityId.New(), FolioId = f2, SymbolKey = RealSymbols.ContactNo, Position = new Point2(120, 100), ComponentId = k1.Id, Tag = "-K1" };
        using var tx = vm.Doc.Begin("seed");
        tx.Add(k1); tx.Add(coil); tx.Add(no);
        tx.Commit();
        return (k1, coil, no);
    }

    [Fact]
    public void Go_to_cross_reference_jumps_from_contact_to_coil_and_back()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var (_, coil, no) = CoilAndContact(vm);
        vm.NavigateTo(no.Id).Should().BeTrue();
        vm.Registry.Execute("tag.xref.goto").Should().BeTrue();
        vm.ActiveFolio!.FolioId.Should().Be(coil.FolioId);
        vm.ActiveFolio.Selection.Ids.Should().Equal(coil.Id);
        vm.Registry.Execute("tag.xref.goto").Should().BeTrue();
        vm.ActiveFolio!.FolioId.Should().Be(no.FolioId);
        vm.ActiveFolio.Selection.Ids.Should().Equal(no.Id);
        vm.Registry.ShortcutOf("tag.xref.goto").Should().Be("Ctrl+Shift+X");
    }

    [Fact]
    public void Live_check_puts_markers_in_the_render_options_and_clears_them_when_turned_off()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        using (var tx = vm.Doc.Begin("fil seul"))
        {
            tx.Add(new Wire { Id = EntityId.New(), FolioId = vm.Folios[0].FolioId, Points = ValueList.Of(new Point2(40, 40), new Point2(80, 40)) });
            tx.Commit();
        }
        var digest = vm.RunLiveCheckNow();
        (digest.Errors + digest.Warnings).Should().BeGreaterThan(0, "un fil sans broche est signalé");
        vm.Options.Markers.Should().NotBeNull();
        vm.Options.Markers!.Count.Should().BeGreaterThan(0);
        if (!vm.LiveCheckEnabled) vm.Registry.Execute("check.live.toggle");
        vm.Registry.Execute("check.live.toggle");
        vm.LiveCheckEnabled.Should().BeFalse();
        vm.Options.Markers.Should().BeNull("vérification en continu coupée : aucune pastille");
    }

    [Fact]
    public void Data_table_window_lists_filters_and_bulk_edits_in_one_undo_step()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = Vm(rig);
            var (k1, _, _) = CoilAndContact(vm);
            var k2 = new Component { Id = EntityId.New(), Tag = "-K2" };
            using (var tx = vm.Doc.Begin("k2")) { tx.Add(k2); tx.Commit(); }
            vm.Registry.CanExecute("window.data.table").Should().BeTrue();
            var win = new DataExplorerWindow(vm);
            try
            {
                win.Kind.Should().Be(DataTableKind.Components);
                win.Rows.Select(r => r.Cells[0]).Should().Equal("-K1", "-K2");
                win.Grid.SelectAll();
                int steps = vm.Doc.UndoHistory.Count;
                win.SetEdit("article", "LC1D09");
                win.ApplyValue();
                vm.Doc.Get<Component>(k1.Id)!.ArticleRef.Should().Be("LC1D09");
                vm.Doc.Get<Component>(k2.Id)!.ArticleRef.Should().Be("LC1D09");
                vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
                win.Grid.SelectedItems.Count.Should().Be(2, "sélection gardée après la modification");
                vm.Registry.Execute("edit.undo");
                win.Rebuild(keepSelection: true);
                win.Rows.Select(r => r.Cells[2]).Should().Equal("", "");
            }
            finally { win.Close(); }
            return 0;
        });
    }
}
