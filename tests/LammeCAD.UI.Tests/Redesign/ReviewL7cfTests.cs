using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Défauts de la revue L7-c à f (docs/reviews/review-p18-l7cf.md).</summary>
[Collection("MainWindow")]
public class ReviewL7cfTests
{
    private static T OnSta<T>(Func<T> f) => ThemeHotSwitchTests.OnSta(f);

    private static void Do(MainViewModel vm, Action<LammeCAD.Application.Documents.Transaction> a)
    {
        using var tx = vm.Doc.Begin("test");
        a(tx);
        tx.Commit();
    }

    private static GraphicShape Line(EntityId folio) => new()
    {
        Id = EntityId.New(), FolioId = folio, Kind = ShapeKind.Line, Points = ValueList.Of(new Point2(10, 10), new Point2(20, 10)),
    };

    /// <summary>F1 : deux traits sélectionnés (F1 actif). F2 : un symbole rattaché à KM1. Deux borniers, aucun objet logique désigné.</summary>
    private static (MainViewModel Vm, EntityId[] Lines, SymbolInstance Symbol) Scene(Rig rig)
    {
        var vm = rig.Vm(new FakeUi { YesNoCancel = false, YesNo = false });
        vm.UseCatalog(ElectricalScene.Catalog());
        vm.Registry.Execute("folio.add");
        var folios = vm.Doc.Folios.Select(f => f.Id).ToList();
        var component = new Component { Id = EntityId.New(), Tag = "KM1" };
        var symbol = new SymbolInstance { Id = EntityId.New(), FolioId = folios[1], SymbolKey = ElectricalScene.PlcIn, Position = new Point2(50, 50), ComponentId = component.Id, Tag = "KM1" };
        var lines = new[] { Line(folios[0]), Line(folios[0]) };
        Do(vm, tx => { tx.Add(component); tx.Add(symbol); foreach (var l in lines) tx.Add(l); });
        vm.Registry.Execute("terminal.strip.new", "X1");
        vm.Registry.Execute("terminal.strip.new", "X2");
        vm.SelectLogical(null);
        vm.ActiveFolio = vm.Folios.Single(f => f.FolioId == folios[0]);
        vm.ActiveFolio.Selection.Set(lines.Select(l => l.Id).ToArray());
        return (vm, lines.Select(l => l.Id).ToArray(), symbol);
    }

    // ---------- M2 ----------

    [Fact]
    public void Opening_a_context_menu_changes_neither_the_folio_nor_any_selection()
    {
        using var rig = new Rig();
        var (vm, lines, symbol) = Scene(rig);
        var x = vm.ProjectExplorer;
        var active = vm.ActiveFolio!;
        var layer = vm.Layers.Selected;

        var deviceMenu = x.Menu(x.Components.Roots.Single());
        deviceMenu.Should().NotBeEmpty().And.OnlyContain(m => m.Enabled, "états calculés comme si le symbole était visé");
        x.Menu(x.Folios.Roots[1]).Should().NotBeEmpty();
        x.Menu(x.Terminals.Roots[1]).Single(m => m.CommandId == "terminal.strip.delete").Enabled.Should().BeTrue("cible = le nœud, même sans sélection");
        x.Menu(x.Layers.Roots[0]).Should().NotBeEmpty();

        vm.ActiveFolio.Should().BeSameAs(active);
        active.Selection.Ids.Should().BeEquivalentTo(lines);
        vm.SelectedLogical.Should().BeNull();
        vm.Layers.Selected.Should().BeSameAs(layer);

        // menu fermé sans choix puis Suppr : seule la sélection d'origine part
        vm.Registry.Execute("edit.delete").Should().BeTrue();
        vm.Doc.Contains(symbol.Id).Should().BeTrue();
        lines.Should().OnlyContain(id => !vm.Doc.Contains(id));
    }

    [Fact]
    public void Choosing_a_menu_entry_still_targets_the_node()
    {
        using var rig = new Rig();
        var (vm, lines, symbol) = Scene(rig);
        var x = vm.ProjectExplorer;
        x.Run(x.Components.Roots.Single(), "edit.delete").Should().BeFalse("un composant n'a pas cette action");
        x.Run(x.Components.Roots.Single().Children.Single(), "edit.delete").Should().BeTrue();
        vm.Doc.Contains(symbol.Id).Should().BeFalse();
        lines.Should().OnlyContain(id => vm.Doc.Contains(id));
    }

    [Fact]
    public void A_right_click_in_the_explorer_or_the_layers_list_selects_nothing()
    {
        using var rig = new Rig();
        var (vm, lines, _) = Scene(rig);
        vm.Registry.Execute("layer.new", new LayerNewArgs("Puissance"));
        var active = vm.ActiveFolio!;
        active.Selection.Set(lines);
        var layer = vm.Layers.Selected;
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                void RightClick(UIElement item)
                {
                    var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = Mouse.PreviewMouseDownEvent };
                    item.RaiseEvent(down);
                    if (!down.Handled) item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = Mouse.MouseDownEvent });
                    ThemeHotSwitchTests.Flush();
                }
                void Realize() { ThemeHotSwitchTests.Flush(); win.UpdateLayout(); ThemeHotSwitchTests.Flush(); }

                win.ExplorerTabs.SelectedIndex = (int)ExplorerView.Folios;
                Realize();
                RightClick((ListBoxItem)win.FolioList.ItemContainerGenerator.ContainerFromIndex(1));
                vm.ActiveFolio.Should().BeSameAs(active, "liste des folios");

                win.ExplorerTabs.SelectedIndex = (int)ExplorerView.Terminals;
                Realize();
                RightClick((TreeViewItem)win.StripTree.ItemContainerGenerator.ContainerFromIndex(0));
                vm.SelectedLogical.Should().BeNull("arbre des borniers");

                win.LayersPane.IsActive = true;
                Realize();
                RightClick((ListViewItem)win.LayersList.ItemContainerGenerator.ContainerFromIndex(1));
                vm.Layers.Selected.Should().BeSameAs(layer, "liste des calques");
                active.Selection.Ids.Should().BeEquivalentTo(lines);
                return 0;
            }
            finally { win.Close(); }
        });
    }

    // ---------- M1 ----------

    [Fact]
    public void A_transaction_builds_each_view_once_when_cross_references_are_debounced()
    {
        using var rig = new Rig();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
        MainViewModel vm;
        // le service de renvois capture le contexte à la création du document et diffère son recalcul
        try { vm = rig.Vm(crossRefDebounce: TimeSpan.FromHours(1)); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        var x = vm.ProjectExplorer;
        int components = x.ComponentBuilds, views = x.ViewBuilds;
        Do(vm, tx => tx.Add(new Component { Id = EntityId.New(), Tag = "KM1" }));
        vm.CrossRefs.IsStale.Should().BeTrue();
        vm.CrossRefs.Flush();
        (x.ViewBuilds - views).Should().Be(1);
        (x.ComponentBuilds - components).Should().Be(1);
        x.Components.Count.Should().Be(1);
    }

    [Fact]
    public void A_hidden_explorer_is_not_rebuilt_and_catches_up_when_shown()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { YesNoCancel = false });
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                var x = vm.ProjectExplorer;
                vm.Registry.Execute("window.panel.explorer");
                ThemeHotSwitchTests.Flush();
                int components = x.ComponentBuilds, views = x.ViewBuilds;
                Do(vm, tx => tx.Add(new Component { Id = EntityId.New(), Tag = "KM1" }));
                vm.Registry.Execute("layer.new", new LayerNewArgs("Puissance"));
                ThemeHotSwitchTests.Flush();
                (x.ViewBuilds, x.ComponentBuilds).Should().Be((views, components), "panneau masqué");
                vm.Layers.Rows.Single(r => r.Name == "Puissance").IsModified.Should().BeTrue("le panneau des calques reste à jour");
                vm.Registry.Execute("window.panel.explorer");
                ThemeHotSwitchTests.Flush();
                win.UpdateLayout();
                ThemeHotSwitchTests.Flush();
                (x.ViewBuilds - views).Should().Be(1);
                x.Components.Count.Should().Be(1);
                x.Layers.Roots.Select(n => n.Name).Should().Contain("Puissance");
                return 0;
            }
            finally { win.Close(); }
        });
    }

    // ---------- mineurs ----------

    [Fact]
    public void Hovering_with_a_dragged_symbol_keeps_the_current_tool_and_its_points()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(ElectricalScene.Catalog());
        vm.Registry.Execute("draw.polyline");
        var folio = vm.ActiveFolio!;
        folio.PointerDown(new Point2(20, 20), ModifierKeys.None);
        folio.PointerDown(new Point2(60, 20), ModifierKeys.None);
        var polyline = folio.Tool;

        folio.BeginSymbolDrag(ElectricalScene.Term).Should().BeTrue();
        folio.CancelSymbolDrag();
        folio.Tool.Should().BeSameAs(polyline);
        folio.ToolName.Should().Be(polyline.Name);
        folio.SendKey(ToolKey.Enter);
        vm.Doc.All<GraphicShape>().Should().ContainSingle().Which.Points.Should().HaveCount(2);

        folio.BeginSymbolDrag(ElectricalScene.Term).Should().BeTrue();
        folio.DropSymbol(new Point2(100, 100), ModifierKeys.None).Should().BeTrue();
        folio.Tool.Should().BeOfType<SelectTool>("un dépôt ramène à la sélection");
    }

    [Theory]
    [InlineData("file.save")]
    [InlineData("edit.undo")]
    public void A_pending_inspector_draft_is_applied_before_saving_or_undoing(string command)
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { SaveFile = rig.Project(), YesNoCancel = false });
        vm.Registry.Execute("folio.add");
        var id = vm.ActiveFolio!.FolioId;
        var before = vm.Doc.Get<Folio>(id)!.Name;
        var row = vm.Properties.Rows.Single(r => r.Text == before);
        row.Draft = "Saisie";
        vm.Registry.Execute(command).Should().BeTrue();
        row.HasPending.Should().BeFalse();
        if (command == "file.save")
        {
            vm.Doc.Get<Folio>(id)!.Name.Should().Be("Saisie");
            vm.Doc.IsDirty.Should().BeFalse("la valeur saisie est dans le fichier");
        }
        else
        {
            vm.Doc.Get<Folio>(id)!.Name.Should().Be(before, "la saisie est appliquée puis annulée");
            vm.Doc.CanRedo.Should().BeTrue("le rétablissement n'est pas perdu");
        }
    }

    [Fact]
    public void Ctrl_and_shift_clicks_in_a_diagnostic_list_do_not_navigate()
    {
        using var rig = new Rig();
        var (vm, _, symbol) = Scene(rig);
        var active = vm.ActiveFolio!;
        OnSta(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                vm.TagIssues.Clear();
                vm.TagIssues.Add(new TagIssueRow(default, "k", "s", "f", "d", symbol.Id));
                win.ResultsTabs.SelectedIndex = 1;
                ThemeHotSwitchTests.Flush();
                win.UpdateLayout();
                ThemeHotSwitchTests.Flush();
                var item = (ListViewItem)win.TagIssuesList.ItemContainerGenerator.ContainerFromIndex(0);
                void Click() => item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseUpEvent });
                foreach (var keys in new[] { ModifierKeys.Control, ModifierKeys.Shift })
                {
                    win.Diagnostics.Modifiers = () => keys;
                    Click();
                    vm.ActiveFolio.Should().BeSameAs(active, keys.ToString());
                }
                win.Diagnostics.Modifiers = () => ModifierKeys.None;
                Click();
                vm.ActiveFolio!.FolioId.Should().Be(symbol.FolioId);
                return 0;
            }
            finally { win.Close(); }
        });
    }

    [Theory]
    [InlineData("check.project", 4)]
    [InlineData("check.duplicate.tags", 4)]
    [InlineData("wire.length.calc", 5)]
    public void A_command_shows_the_diagnostic_tab_holding_its_results(string command, int expected)
    {
        using var rig = new Rig();
        var (vm, _, _) = Scene(rig);
        int tab = -1;
        vm.ResultsTabRequested += i => tab = i;
        vm.Registry.Execute(command, command == "wire.length.calc" ? 0d : null).Should().BeTrue();
        tab.Should().Be(expected, "4 = Vérification, 5 = Journal");
    }
}
