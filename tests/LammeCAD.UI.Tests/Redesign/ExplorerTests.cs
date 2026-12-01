using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 18 § 5 (L7-d) : explorateur à sept vues, calques, historique, indicateurs de modification, réordonnancement des folios.</summary>
[Collection("MainWindow")]
public class ExplorerTests
{
    private static EntityId FolioId(MainViewModel vm, int i) => vm.Doc.Folios.ElementAt(i).Id;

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

    private static ExplorerNode FolioNode(MainViewModel vm, EntityId id) => vm.ProjectExplorer.Folios.Roots.Single(n => n.Entity == id);

    private static IEnumerable<ExplorerNode> Flatten(IEnumerable<ExplorerNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(Flatten(n.Children)));

    /// <summary>Projet : deux folios, un bornier à deux bornes, un composant, un calque.</summary>
    private static (Rig Rig, MainViewModel Vm, FakeUi Ui) Sample()
    {
        var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        vm.Registry.Execute("terminal.strip.new", "X1").Should().BeTrue();
        vm.Registry.Execute("terminal.add", "2").Should().BeTrue();
        Do(vm, tx => tx.Add(new Component { Id = EntityId.New(), Tag = "KM1" }));
        vm.Registry.Execute("layer.new", new LayerNewArgs("Puissance")).Should().BeTrue();
        return (rig, vm, ui);
    }

    // ---------- vues ----------

    [Fact]
    public void The_seven_views_are_listed_in_order_with_their_counters()
    {
        var (rig, vm, _) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            x.Branches.Select(b => b.View).Should().Equal(ExplorerView.Project, ExplorerView.Folios, ExplorerView.Components, ExplorerView.Terminals,
                ExplorerView.Cables, ExplorerView.Plcs, ExplorerView.Layers);
            x.Folios.Count.Should().Be(2);
            x.Components.Count.Should().Be(1);
            x.Terminals.Count.Should().Be(1);
            x.Cables.Count.Should().Be(0);
            x.Layers.Roots.Select(n => n.Name).Should().Contain(new[] { "0", "Puissance" });
            x.Folios.Header.Should().Contain("2");
            x.Terminals.Roots.Single().Children.Should().HaveCount(2);
        }
    }

    [Fact]
    public void The_project_view_groups_folios_by_dossier_section_with_a_counter()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("folio.add");
        Do(vm, tx => tx.Add(new Folio { Id = EntityId.New(), Name = "Armoire", Number = 3, Kind = FolioKind.Layout }));
        var groups = vm.ProjectExplorer.Project.Roots;
        groups.Select(g => g.Kind).Should().OnlyContain(k => k == ExplorerKind.FolioGroup);
        groups.Select(g => g.Text).Should().Equal(
            Text.Format("explorer.count", Text.Get("dossier.section.schematic"), 2),
            Text.Format("explorer.count", Text.Get("dossier.section.layout"), 1));
        groups[1].Children.Single().Text.Should().Be("3 - Armoire");
        groups.Should().OnlyContain(g => g.IsExpanded);
    }

    // ---------- indicateurs de modification ----------

    [Fact]
    public void A_mark_is_set_by_a_change_and_cleared_by_exact_undo_and_by_saving()
    {
        using var rig = new Rig();
        var ui = new FakeUi { SaveFile = rig.Project(), Prompt = "Renommé" };
        var vm = rig.Vm(ui);
        var id = FolioId(vm, 0);
        FolioNode(vm, id).IsModified.Should().BeFalse();
        vm.Registry.Execute("folio.rename");
        FolioNode(vm, id).IsModified.Should().BeTrue();
        vm.Registry.Execute("edit.undo");
        FolioNode(vm, id).IsModified.Should().BeFalse("annulation exacte");
        vm.Registry.Execute("edit.redo");
        FolioNode(vm, id).IsModified.Should().BeTrue();
        vm.Registry.Execute("file.save").Should().BeTrue();
        FolioNode(vm, id).IsModified.Should().BeFalse("enregistrement");
        vm.Registry.Execute("edit.undo");
        FolioNode(vm, id).IsModified.Should().BeTrue("en deçà de la version enregistrée");
        vm.Registry.Execute("edit.redo");
        FolioNode(vm, id).IsModified.Should().BeFalse();
    }

    [Fact]
    public void A_drawing_change_or_deletion_marks_its_folio_only()
    {
        using var rig = new Rig();
        var ui = new FakeUi { SaveFile = rig.Project() };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        var line = Line(FolioId(vm, 0));
        Do(vm, tx => tx.Add(line));
        FolioNode(vm, FolioId(vm, 0)).IsModified.Should().BeTrue();
        vm.Registry.Execute("file.save").Should().BeTrue();
        Do(vm, tx => tx.Remove(line.Id));
        FolioNode(vm, FolioId(vm, 0)).IsModified.Should().BeTrue();
        FolioNode(vm, FolioId(vm, 1)).IsModified.Should().BeFalse();
        Flatten(vm.ProjectExplorer.Project.Roots).Single(n => n.Entity == FolioId(vm, 0)).IsModified.Should().BeTrue();
    }

    [Fact]
    public void A_new_project_resets_the_marks()
    {
        var (rig, vm, ui) = Sample();
        using (rig)
        {
            ui.YesNoCancel = false;
            vm.Registry.Execute("file.new").Should().BeTrue();
            vm.ProjectExplorer.Branches.SelectMany(b => Flatten(b.Roots)).Should().OnlyContain(n => !n.IsModified);
            vm.ProjectExplorer.Components.Count.Should().Be(0);
            vm.ProjectExplorer.Terminals.Count.Should().Be(0);
        }
    }

    [Fact]
    public void History_rows_after_the_last_save_are_flagged_unsaved()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { SaveFile = rig.Project() });
        vm.Registry.Execute("folio.add");
        vm.History.Rows.Select(r => r.IsUnsaved).Should().Equal(true);
        vm.Registry.Execute("file.save").Should().BeTrue();
        vm.History.Rows.Select(r => r.IsUnsaved).Should().Equal(false);
        vm.Registry.Execute("folio.add");
        vm.History.Rows.Select(r => r.IsUnsaved).Should().Equal(false, true);
        vm.Registry.Execute("edit.undo");
        vm.History.Rows.Select(r => r.IsUnsaved).Should().Equal(false);
        vm.Registry.Execute("edit.undo");
        vm.Registry.Execute("folio.add");
        vm.History.Rows.Select(r => r.IsUnsaved).Should().Equal(new[] { true }, "nouvelle étape après annulation en deçà de l'enregistrement");
    }

    [Fact]
    public void Layer_rows_and_nodes_follow_changes_and_marks()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { SaveFile = rig.Project() });
        vm.Registry.Execute("layer.new", new LayerNewArgs("Puissance"));
        vm.ProjectExplorer.Layers.Roots.Single(n => n.Name == "Puissance").IsModified.Should().BeTrue();
        vm.Layers.Rows.Single(r => r.Name == "Puissance").IsModified.Should().BeTrue();
        vm.Registry.Execute("file.save");
        vm.Layers.Rows.Should().OnlyContain(r => !r.IsModified);
        vm.ProjectExplorer.Layers.Roots.Should().OnlyContain(n => !n.IsModified);
        vm.Registry.Execute("layer.current", new LayerCurrentArgs("Puissance"));
        vm.ProjectExplorer.Layers.Roots.Single(n => n.Name == "Puissance").Text.Should().Contain(Text.Get("explorer.layer.current"));
    }

    // ---------- recherche, développement, mise à jour ----------

    [Fact]
    public void Search_keeps_ancestors_hides_the_rest_and_restores_expansion()
    {
        var (rig, vm, _) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            var strip = x.Terminals.Roots.Single();
            strip.IsExpanded.Should().BeFalse();
            var second = strip.Children[1];
            vm.ExplorerFilter = second.Text.ToLowerInvariant();
            x.Terminals.Roots.Should().ContainSingle().Which.Should().BeSameAs(strip);
            strip.IsExpanded.Should().BeTrue("ancêtre d'un résultat");
            strip.Children.Should().ContainSingle().Which.Should().BeSameAs(second);
            x.Components.Roots.Should().BeEmpty();
            vm.ExplorerFilter = "";
            strip.IsExpanded.Should().BeFalse("expansion d'avant la recherche");
            strip.Children.Should().HaveCount(2);
            x.Components.Roots.Should().ContainSingle();
        }
    }

    [Fact]
    public void Search_ignores_case_and_diacritics()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { Prompt = "Départ moteur é" });
        vm.Registry.Execute("folio.rename");
        vm.ExplorerFilter = "DEPART MOTEUR E";
        vm.ProjectExplorer.Folios.Roots.Should().ContainSingle();
    }

    [Fact]
    public void Expand_all_and_collapse_all_apply_to_one_view()
    {
        var (rig, vm, _) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            x.ExpandAll(x.Terminals);
            Flatten(x.Terminals.Roots).Where(n => n.Children.Count > 0).Should().OnlyContain(n => n.IsExpanded);
            x.CollapseAll(x.Terminals);
            Flatten(x.Terminals.Roots).Should().OnlyContain(n => !n.IsExpanded);
            Flatten(x.Project.Roots).Where(n => n.Kind == ExplorerKind.FolioGroup).Should().OnlyContain(n => n.IsExpanded);
        }
    }

    [Fact]
    public void Updates_keep_the_same_node_objects_with_their_selection_and_expansion()
    {
        var (rig, vm, _) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            var strip = x.Terminals.Roots.Single();
            strip.IsExpanded = true;
            var second = strip.Children[1];
            second.IsSelected = true;
            vm.Registry.Execute("terminal.add", "1");
            x.Terminals.Roots.Single().Should().BeSameAs(strip);
            strip.IsExpanded.Should().BeTrue();
            strip.Children.Should().HaveCount(3);
            strip.Children[1].Should().BeSameAs(second);
            second.IsSelected.Should().BeTrue();
        }
    }

    // ---------- actions ----------

    [Fact]
    public void Every_action_of_every_node_kind_is_a_registered_command()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        foreach (var kind in Enum.GetValues<ExplorerKind>())
            ExplorerActions.For(kind).Where(id => vm.Registry.Find(id) == null).Should().BeEmpty(kind.ToString());
        ExplorerActions.For(ExplorerKind.UnusedComponent).Should().BeEmpty("pas de commande = pas d'action affichée");
        ExplorerActions.Rename(ExplorerKind.Strip).Should().BeNull();
        ExplorerActions.Delete(ExplorerKind.Device).Should().BeNull();
    }

    [Fact]
    public void The_context_menu_lists_the_node_commands_with_their_state_without_activating_it()
    {
        var (rig, vm, _) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            var node = FolioNode(vm, FolioId(vm, 1));
            var active = vm.ActiveFolio;
            var menu = x.Menu(node);
            vm.ActiveFolio.Should().BeSameAs(active);
            menu.Select(m => m.CommandId).Should().Equal(ExplorerActions.For(ExplorerKind.Folio));
            menu.Single(m => m.CommandId == "folio.rename").Gesture.Should().Be(Text.Get("explorer.key.rename"));
            menu.Single(m => m.CommandId == "folio.delete").Enabled.Should().BeTrue();
            menu.Should().OnlyContain(m => m.Title == vm.Registry.Title(m.CommandId, null));
            var unused = x.Components.Roots.Single();
            x.Menu(unused).Should().BeEmpty();
        }
    }

    [Fact]
    public void F2_renames_the_folio_and_delete_asks_for_the_usual_confirmation()
    {
        var (rig, vm, ui) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            var second = FolioId(vm, 1);
            ui.Prompt = "Commande";
            x.HandleKey(FolioNode(vm, second), Key.F2).Should().BeTrue();
            vm.Doc.Get<Folio>(second)!.Name.Should().Be("Commande");

            ui.YesNo = false;
            int questions = ui.Questions;
            x.HandleKey(FolioNode(vm, second), Key.Delete).Should().BeTrue();
            ui.Questions.Should().Be(questions + 1);
            vm.Doc.Folios.Should().HaveCount(2);
            ui.YesNo = true;
            x.HandleKey(FolioNode(vm, second), Key.Delete);
            vm.Doc.Folios.Should().HaveCount(1);
        }
    }

    [Fact]
    public void Delete_on_a_strip_node_removes_that_strip_and_a_layer_node_targets_that_layer()
    {
        var (rig, vm, ui) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            vm.Registry.Execute("terminal.strip.new", "X2");
            var first = x.Terminals.Roots.First();
            x.HandleKey(first, Key.Delete);
            x.Terminals.Roots.Should().ContainSingle().Which.Entity.Should().NotBe(first.Entity);

            ui.Prompt = "Commande";
            x.HandleKey(x.Layers.Roots.Single(n => n.Name == "Puissance"), Key.F2).Should().BeTrue();
            x.Layers.Roots.Select(n => n.Name).Should().Contain("Commande").And.NotContain("Puissance");
        }
    }

    [Fact]
    public void Activating_a_logical_node_selects_it_and_activating_a_layer_makes_it_current()
    {
        var (rig, vm, _) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            var terminal = x.Terminals.Roots.Single().Children[0];
            x.Activate(terminal);
            vm.SelectedLogical.Should().Be(terminal.Entity);
            x.Activate(x.Layers.Roots.Single(n => n.Name == "Puissance"));
            vm.Layers.Rows.Single(r => r.Name == "Puissance").IsCurrent.Should().BeTrue();
            x.Select(FolioNode(vm, FolioId(vm, 0)));
            vm.ActiveFolio!.FolioId.Should().Be(FolioId(vm, 0));
            x.SelectedFolioNode!.Entity.Should().Be(FolioId(vm, 0));
        }
    }

    // ---------- glisser-déposer ----------

    [Fact]
    public void Only_folios_can_be_dragged_onto_folios()
    {
        var (rig, vm, _) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            var a = FolioNode(vm, FolioId(vm, 0));
            var b = FolioNode(vm, FolioId(vm, 1));
            ProjectExplorerViewModel.DragData(a).Should().Be(a.Entity!.Value.ToString());
            ProjectExplorerViewModel.DragData(x.Terminals.Roots.Single()).Should().BeNull();
            x.CanDrop(ProjectExplorerViewModel.DragData(a), b).Should().BeTrue();
            x.CanDrop(ProjectExplorerViewModel.DragData(a), a).Should().BeFalse();
            x.CanDrop(ProjectExplorerViewModel.DragData(a), x.Terminals.Roots.Single()).Should().BeFalse();
            x.CanDrop(ProjectExplorerViewModel.DragData(a), null).Should().BeFalse();
            x.CanDrop("pas un identifiant", b).Should().BeFalse();
            x.CanDrop(x.Terminals.Roots.Single().Entity!.Value.ToString(), b).Should().BeFalse();
            x.CanDrop(null, b).Should().BeFalse();
        }
    }

    [Fact]
    public void A_drop_renumbers_in_one_undoable_step()
    {
        var (rig, vm, _) = Sample();
        using (rig)
        {
            var x = vm.ProjectExplorer;
            vm.Registry.Execute("folio.add");
            var ids = vm.Doc.Folios.Select(f => f.Id).ToList();
            var before = vm.Doc.Folios.ToList();
            int steps = vm.Doc.UndoHistory.Count;
            x.Drop(ids[2].ToString(), FolioNode(vm, ids[0])).Should().BeTrue();
            vm.Doc.Folios.Select(f => f.Id).Should().Equal(ids[2], ids[0], ids[1]);
            vm.Doc.Folios.Select(f => f.Number).Should().Equal(1, 2, 3);
            x.Folios.Roots.Select(n => n.Entity!.Value).Should().Equal(ids[2], ids[0], ids[1]);
            vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
            vm.Registry.Execute("edit.undo");
            vm.Doc.Folios.Should().Equal(before);
            x.Folios.Roots.Select(n => n.Entity!.Value).Should().Equal(ids);
        }
    }

    // ---------- volume ----------

    private static MainViewModel Large(Rig rig, int count)
    {
        var vm = rig.Vm();
        Do(vm, tx => { for (int i = 0; i < count; i++) tx.Add(new Component { Id = EntityId.New(), Tag = $"K{i:0000}" }); });
        return vm;
    }

    [Fact]
    public void Filtering_five_thousand_components_takes_at_most_100_ms()
    {
        using var rig = new Rig();
        var vm = Large(rig, 5000);
        vm.ProjectExplorer.Components.Count.Should().Be(5000);
        var times = new List<double>();
        foreach (var query in new[] { "K1", "K12", "K123", "K4999", "K2" })
        {
            vm.ExplorerFilter = "";
            var sw = Stopwatch.StartNew();
            vm.ExplorerFilter = query;
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        times.Order().ElementAt(2).Should().BeLessOrEqualTo(100, string.Join(" ; ", times.Select(t => t.ToString("F1"))));
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    [Fact]
    public void Five_thousand_components_realize_at_most_200_containers()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNoCancel = false };
        var vm = rig.Vm(ui);
        Do(vm, tx => { for (int i = 0; i < 5000; i++) tx.Add(new Component { Id = EntityId.New(), Tag = $"K{i:0000}" }); });
        var (recycling, containers) = StaHost.Run(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                win.ExplorerTabs.SelectedIndex = (int)ExplorerView.Components;
                ThemeHotSwitchTests.Flush();
                win.UpdateLayout();
                ThemeHotSwitchTests.Flush();
                var tree = win.ComponentTree;
                return (VirtualizingPanel.GetVirtualizationMode(tree), Descendants<TreeViewItem>(tree).Count());
            }
            finally { win.Close(); }
        });
        recycling.Should().Be(VirtualizationMode.Recycling);
        containers.Should().BeInRange(1, 200);
    }

    // ---------- fenêtre ----------

    [Fact]
    public void The_panel_has_seven_named_tabs_and_realizes_each_view()
    {
        var (rig, vm, ui) = Sample();
        ui.YesNoCancel = false;
        using (rig)
        {
            var (names, items) = StaHost.Run(() =>
            {
                var win = ThemeHotSwitchTests.Show(vm);
                try
                {
                    var names = win.ExplorerTabs.Items.Cast<TabItem>().Select(t => System.Windows.Automation.AutomationProperties.GetName(t)).ToList();
                    var items = new List<int>();
                    for (int i = 0; i < 7; i++)
                    {
                        win.ExplorerTabs.SelectedIndex = i;
                        ThemeHotSwitchTests.Flush();
                        win.UpdateLayout();
                        ThemeHotSwitchTests.Flush();
                        var content = (DependencyObject)win.ExplorerTabs.SelectedContent;
                        items.Add(Descendants<TreeViewItem>(content).Count() + Descendants<ListBoxItem>(content).Count());
                    }
                    return (names, items);
                }
                finally { win.Close(); }
            });
            names.Should().Equal(new[] { "project", "folios", "components", "terminals", "cables", "plcs", "layers" }.Select(k => Text.Get("explorer.view." + k)));
            items[0].Should().BeGreaterThan(0);
            items[1].Should().Be(2);
            items[2].Should().Be(1);
            items[3].Should().Be(1);
            items[4].Should().Be(0);
            items[6].Should().Be(2);
        }
    }

    [Fact]
    public void Delete_key_inside_the_explorer_acts_on_the_node_not_on_the_canvas_selection()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false, YesNoCancel = false };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("folio.add");
        var line = Line(FolioId(vm, 0));
        Do(vm, tx => tx.Add(line));
        vm.ActiveFolio = vm.Folios.Single(f => f.FolioId == FolioId(vm, 0));
        vm.ActiveFolio.Selection.Set(new[] { line.Id });
        var (handled, questions) = StaHost.Run(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                win.ExplorerTabs.SelectedIndex = (int)ExplorerView.Folios;
                ThemeHotSwitchTests.Flush();
                win.UpdateLayout();
                ThemeHotSwitchTests.Flush();
                var item = (ListBoxItem)win.FolioList.ItemContainerGenerator.ContainerFromIndex(0);
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(win)!, 0, Key.Delete) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                item.RaiseEvent(args);
                return (args.Handled, ui.Questions);
            }
            finally { win.Close(); }
        });
        handled.Should().BeTrue();
        questions.Should().BeGreaterThan(0, "confirmation de suppression de folio");
        vm.Doc.Get(line.Id).Should().NotBeNull("la sélection du canevas n'est pas touchée");
    }

    [Fact]
    public void History_and_layers_lists_are_virtualized_with_recycling()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { YesNoCancel = false });
        for (int i = 0; i < 300; i++) vm.Registry.Execute("folio.add");
        var (history, layers, rows) = StaHost.Run(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
                win.HistoryPane.IsActive = true;
                ThemeHotSwitchTests.Flush();
                win.UpdateLayout();
                return (VirtualizingPanel.GetVirtualizationMode(win.HistoryList), VirtualizingPanel.GetVirtualizationMode(win.LayersList),
                    Descendants<ListViewItem>(win.HistoryList).Count());
            }
            finally { win.Close(); }
        });
        history.Should().Be(VirtualizationMode.Recycling);
        layers.Should().Be(VirtualizationMode.Recycling);
        rows.Should().BeInRange(1, 100);
    }
}
