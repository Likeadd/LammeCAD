using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AvalonDock.Layout;
using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Rendering;
using LammeCAD.TestSupport;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 18 § 7 (L7-f) : barre contextuelle, dépôt de symbole, onglets de folios, fond de l'espace CAO.</summary>
[Collection("MainWindow")]
public class CanvasTests
{
    private static T OnSta<T>(Func<T> f) => ThemeHotSwitchTests.OnSta(f);

    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm();
        vm.UseCatalog(ElectricalScene.Catalog());
        return vm;
    }

    private static Dictionary<EntityId, string> Snap(MainViewModel vm) => vm.Doc.Entities.ToDictionary(e => e.Id, e => DomainJson.Serialize(e));

    private static void AddFolios(MainViewModel vm, int count)
    {
        using var tx = vm.Doc.Begin("folios");
        int n = vm.Doc.Folios.Max(f => f.Number);
        for (int i = 1; i <= count; i++) tx.Add(LammeCAD.Domain.Projects.ProjectDefaults.NewFolio(vm.Doc.Info, EntityId.New(), "F" + (n + i), n + i));
        tx.Commit();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in Descendants<T>(c)) yield return x;
        }
    }

    private static int Documents(MainWindow win) => win.Dock.Layout.Descendents().OfType<LayoutDocument>().Count();

    // ---------- catalogue de la barre contextuelle ----------

    [Fact]
    public void Context_catalog_lists_only_registry_commands_for_every_tool()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var tool in new[] { "select", "insert.symbol", "draw.wire", "draw.line", "draw.rect", "draw.circle", "draw.arc", "draw.polyline", "draw.text", "layout.place", "paste", "wire.break", "inconnu" })
        {
            var ids = ContextToolbarCatalog.For(tool);
            ids.Should().OnlyHaveUniqueItems(tool).And.Contain(new[] { "view.zoom.fit", "view.grid.toggle", "view.snap.toggle", "appearance.folio.set" }, tool);
            ids.Where(id => vm.Registry.Find(id) == null).Should().BeEmpty(tool);
        }
        ContextToolbarCatalog.For("insert.symbol").Should().Contain(new[] { "edit.rotate", "edit.mirror", "draw.select" });
        ContextToolbarCatalog.For("draw.wire").Should().Contain(new[] { "wire.break", "draw.select" });
        ContextToolbarCatalog.For("select").Should().Contain("edit.delete").And.NotContain("draw.select");
    }

    [Fact]
    public void Context_toolbar_overlays_the_canvas_follows_the_tool_and_never_resizes_it()
    {
        using var rig = new Rig();
        OnSta(() =>
        {
            var vm = Vm(rig);   // créé sur le thread STA : le document est remplacé plus bas
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                var host = Descendants<FolioHost>(win.Dock).First(h => h.IsVisible);
                var canvas = Descendants<FolioCanvas>(host).Single();
                var bar = Descendants<ContextToolbar>(host).Single();
                var size = new Size(canvas.ActualWidth, canvas.ActualHeight);
                size.Should().Be(new Size(host.ActualWidth, host.ActualHeight), "superposée, le canevas garde tout l'onglet");
                bar.CommandIds.Should().Equal(ContextToolbarCatalog.For("select"));
                bar.ActualHeight.Should().BeInRange(1, 48, "une ligne");
                vm.Registry.Execute("draw.wire");
                ThemeHotSwitchTests.Flush();
                bar.CommandIds.Should().Equal(ContextToolbarCatalog.For("draw.wire"));
                new Size(canvas.ActualWidth, canvas.ActualHeight).Should().Be(size);

                bar.GridSnapBox.IsChecked.Should().Be(vm.Snapper.GridEnabled);
                bool grid = vm.Snapper.GridEnabled, objects = vm.Snapper.ObjectSnapEnabled;
                bar.GridSnapBox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                vm.Snapper.GridEnabled.Should().Be(!grid, "view.snap.toggle");
                bar.GridSnapBox.IsChecked.Should().Be(!grid);
                bar.ObjectSnapBox.IsChecked = !objects;
                bar.ObjectSnapBox.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                vm.Snapper.ObjectSnapEnabled.Should().Be(!objects);
                vm.Registry.Execute("file.new");
                vm.Snapper.ObjectSnapEnabled.Should().Be(!objects, "préférence de vue conservée au changement de document");
                return 0;
            }
            finally { win.Close(); }
        });
    }

    // ---------- dépôt de symbole ----------

    [Fact]
    public void Symbol_drop_is_one_undo_step_at_the_position_the_insert_tool_would_give()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var folio = vm.ActiveFolio!;
        var raw = new Point2(101.3, 77.9);

        // référence : l'outil d'insertion existant au même point
        vm.Registry.Execute("symbol.insert", ElectricalScene.Term);
        folio.PointerMove(raw, ModifierKeys.None);
        var expected = folio.Tool.GhostSymbol!.Position;
        folio.ExitTool();

        int steps = vm.Doc.UndoHistory.Count;
        folio.BeginSymbolDrag(ElectricalScene.Term).Should().BeTrue();
        folio.Tool.Should().BeOfType<InsertSymbolTool>();
        folio.DragSymbol(raw, ModifierKeys.None);
        vm.Doc.UndoHistory.Count.Should().Be(steps, "le survol n'écrit rien");
        folio.DropSymbol(raw, ModifierKeys.None).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.All<SymbolInstance>().Should().ContainSingle().Which.Position.Should().Be(expected);
        folio.Tool.Should().BeOfType<SelectTool>("un glisser-déposer place un seul symbole");
        vm.Doc.Undo();
        vm.Doc.All<SymbolInstance>().Should().BeEmpty();
    }

    [Fact]
    public void Symbol_drag_leaving_cancels_the_tool_and_unknown_key_or_busy_document_is_refused()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var folio = vm.ActiveFolio!;
        int steps = vm.Doc.UndoHistory.Count;

        folio.BeginSymbolDrag(ElectricalScene.Term).Should().BeTrue();
        folio.DragSymbol(new Point2(50, 50), ModifierKeys.None);
        folio.CancelSymbolDrag();
        folio.Tool.Should().BeOfType<SelectTool>();
        folio.DropSymbol(new Point2(50, 50), ModifierKeys.None).Should().BeFalse();

        folio.BeginSymbolDrag("inconnu").Should().BeFalse();
        folio.BeginSymbolDrag(null).Should().BeFalse();
        folio.Tool.Should().BeOfType<SelectTool>();
        using (vm.Doc.Begin("en cours")) folio.BeginSymbolDrag(ElectricalScene.Term).Should().BeFalse();
        vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Canvas_accepts_only_known_symbol_keys_and_leaves_other_drops_to_the_window()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        OnSta(() =>
        {
            var canvas = new FolioCanvas { DataContext = vm.ActiveFolio };
            canvas.AllowDrop.Should().BeTrue();
            canvas.SymbolOver(new DataObject(DragFormats.SymbolKey, ElectricalScene.Term), default, ModifierKeys.None).Should().Be(DragDropEffects.Copy);
            canvas.SymbolLeave();
            canvas.SymbolOver(new DataObject(DragFormats.SymbolKey, "inconnu"), default, ModifierKeys.None).Should().Be(DragDropEffects.None);
            canvas.SymbolOver(new DataObject(DataFormats.FileDrop, new[] { "a.vcad" }), default, ModifierKeys.None).Should().BeNull();
            return 0;
        });
    }

    // ---------- onglets de folios ----------

    [Fact]
    public void Closing_a_tab_never_deletes_the_folio_and_saving_keeps_the_same_entities()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.Execute("folio.add");
        vm.OpenFolios.Should().Equal(vm.Folios);
        var before = Snap(vm);
        var closed = vm.ActiveFolio!;
        int steps = vm.Doc.UndoHistory.Count;
        vm.CloseFolioTab(closed).Should().BeTrue();
        vm.OpenFolios.Should().NotContain(closed);
        vm.ActiveFolio.Should().NotBe(closed);
        vm.Folios.Should().Contain(closed);
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        var path = rig.Project();
        LammeCAD.Infrastructure.Persistence.ProjectStore.Save(vm.Doc, vm.Revisions, path);
        LammeCAD.Infrastructure.Persistence.ProjectStore.OpenProject(path).Document.Entities
            .ToDictionary(e => e.Id, e => DomainJson.Serialize(e)).Should().BeEquivalentTo(before);

        vm.CloseFolioTab(vm.OpenFolios.Single()).Should().BeFalse("le dernier onglet reste");
        vm.ActiveFolio!.CanCloseTab.Should().BeFalse();
        vm.ActiveFolio = closed;
        vm.OpenFolios.Should().Contain(closed, "folio activé = ouvert");
        closed.CanCloseTab.Should().BeTrue();
    }

    [Fact]
    public void Tabs_follow_added_and_deleted_folios_without_reopening_closed_ones()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var first = vm.ActiveFolio!;
        vm.Registry.Execute("folio.add");
        var second = vm.ActiveFolio!;
        vm.OpenFolios.Should().Equal(first, second);
        vm.ActiveFolio = first;
        vm.CloseFolioTab(second);
        vm.Registry.Execute("folio.add");
        var third = vm.ActiveFolio!;
        vm.OpenFolios.Should().Equal(first, third);
        vm.Registry.Execute("folio.delete");
        vm.OpenFolios.Should().Equal(first);
        vm.Doc.Undo();
        vm.OpenFolios.Should().HaveCount(2).And.NotContain(second);
    }

    [Fact]
    public void Five_hundred_folios_open_at_most_thirty_tabs_active_first()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        AddFolios(vm, 499);
        vm.OpenFolios.Count.Should().BeLessOrEqualTo(MainViewModel.MaxFolioTabs);
        vm.OpenFolios.Should().Contain(vm.ActiveFolio!);
        var far = vm.Folios.Single(f => f.Number == 400);
        vm.ActiveFolio = far;
        vm.OpenFolios.Should().Contain(far).And.HaveCount(30);

        var path = rig.Project();
        LammeCAD.Infrastructure.Persistence.ProjectStore.Save(vm.Doc, vm.Revisions, path);
        var reopened = Vm(rig);
        reopened.Open(path);
        reopened.OpenFolios.Select(f => f.Number).Should().Equal(Enumerable.Range(1, 30));
        reopened.OpenFolios.Should().Contain(reopened.ActiveFolio!);
    }

    [Fact]
    public void Window_tabs_close_by_the_dock_and_layout_restore_does_not_reopen_them()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Registry.Execute("folio.add");
        vm.Registry.Execute("folio.add");
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                Documents(win).Should().Be(3);
                var layout = win.CaptureLayout();
                var closed = vm.Folios[2];
                var doc = win.Dock.Layout.Descendents().OfType<LayoutDocument>().Single(d => ReferenceEquals(d.Content, closed));
                var item = (AvalonDock.Controls.LayoutDocumentItem)win.Dock.GetLayoutItemFromModel(doc);
                item.CanClose.Should().BeTrue();
                item.CloseCommand.Execute(null);
                ThemeHotSwitchTests.Flush();
                vm.OpenFolios.Should().NotContain(closed);
                vm.Folios.Should().Contain(closed).And.HaveCount(3);
                Documents(win).Should().Be(2);
                win.ApplyLayout(layout).Should().BeNull();
                ThemeHotSwitchTests.Flush();
                Documents(win).Should().Be(2, "ni la disposition ni le rattachement ne rouvrent un onglet fermé");
                vm.OpenFolios.Should().HaveCount(2);
                win.Dock.Layout.Descendents().OfType<LayoutAnchorable>()
                    .Select(a => win.Dock.GetLayoutItemFromModel(a)).Where(i => i != null).Should().OnlyContain(i => !i!.CanClose, "les panneaux restent non fermables");

                vm.ActiveFolio = closed;
                ThemeHotSwitchTests.Flush();
                Documents(win).Should().Be(3);
                win.Dock.ActiveContent.Should().BeSameAs(closed);
                return 0;
            }
            finally { win.Close(); }
        });
    }

    // ---------- espace CAO ----------

    [Fact]
    public void Pan_does_not_fully_render_the_folio_again()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        ElectricalScene.DrawCabling(vm.Doc, vm.ActiveFolio!.FolioId);
        var folio = vm.ActiveFolio!;
        using var bmp = new SKBitmap(800, 600);
        using var canvas = new SKCanvas(bmp);
        folio.Render(canvas, 800, 600);
        folio.PanByPixels(12, 7);
        folio.Render(canvas, 800, 600);
        folio.RasterCache.LastUpdate.Should().Be(RasterUpdate.Shifted);
        folio.Render(canvas, 800, 600);
        folio.RasterCache.LastUpdate.Should().Be(RasterUpdate.Reused);
    }

    [Fact]
    public void Dark_interface_matches_the_surround_of_the_paper_without_changing_the_folio_palette()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        SKColor Corner()
        {
            using var bmp = new SKBitmap(400, 300);
            using var canvas = new SKCanvas(bmp);
            vm.Options.ShowRulers = false;
            vm.ActiveFolio!.Render(canvas, 400, 300, vm.CanvasTheme(vm.Options.Theme));   // comme FolioCanvas à l'écran
            return bmp.GetPixel(1, 1);
        }

        Corner().Should().Be(AppThemes.Light.Background);
        vm.Registry.Execute("appearance.interface.set", "dark");
        Corner().Should().Be(new SKColor(0x17, 0x1B, 0x23), "jeton Volt.Bg du thème sombre");
        vm.Options.Theme.Should().Be(AppThemes.Dark, "palette de folio, impression et exports inchangés");

        vm.Registry.Execute("appearance.folio.color", "background #303030");
        Corner().Should().Be(new SKColor(0x30, 0x30, 0x30), "une couleur choisie par l'utilisateur prime");
        vm.Registry.Execute("appearance.folio.set", "mono-white-on-black");
        vm.Registry.Execute("appearance.folio.color", "background #1A1A1A");
        Corner().Should().Be(new SKColor(0x1A, 0x1A, 0x1A));
    }
}
