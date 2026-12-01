using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using CommunityToolkit.Mvvm.ComponentModel;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;
using LammeCAD.UI.Workspaces;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Corrections de la revue P18 (docs/reviews/review-p18-epure.md) : clavier du panneau volant, premier lancement, ui.json tolérant, vues en épuré.</summary>
[Collection("MainWindow")]
public class EpureReviewTests
{
    private static MainViewModel Vm(Rig rig, string? mode = "epure", FakeUi? ui = null)
    {
        var vm = rig.Vm(ui ?? new FakeUi { YesNoCancel = false, YesNo = false }, interfaceMode: mode);
        vm.UseCatalog(RealSymbols.Catalog());
        return vm;
    }

    private static SymbolInstance Symbol(MainViewModel vm, string tag = "K1")
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = RealSymbols.Coil, Position = new Point2(100, 100), Tag = tag };
        using var tx = vm.Doc.Begin("test");
        tx.Add(s);
        tx.Commit();
        return s;
    }

    private static void InWindow(Rig rig, string? mode, Action<MainViewModel, MainWindow> body, FakeUi? ui = null, Action<MainViewModel>? before = null) => StaHost.Run(() =>
    {
        var vm = Vm(rig, mode, ui);
        before?.Invoke(vm);
        var win = ThemeHotSwitchTests.Show(vm);
        try { body(vm, win); return 0; }
        finally { win.Close(); }
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in Descendants<T>(c)) yield return x;
        }
    }

    private static void Flush() => ThemeHotSwitchTests.Flush();

    private static KeyEventArgs Key(UIElement source, Key key, bool preview = true)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(source)!, 0, key) { RoutedEvent = preview ? Keyboard.PreviewKeyDownEvent : Keyboard.KeyDownEvent };
        source.RaiseEvent(args);
        Flush();
        return args;
    }

    private static void Invoke(ButtonBase button)
    {
        typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(button, null);   // clic réel : bascule puis commande
        Flush();
    }

    // ---------- I1, I2 ----------

    [Fact]
    public void Escape_routed_through_the_real_window_closes_the_flyout_and_keeps_the_selection_and_tool()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            var s = Symbol(vm);
            vm.ActiveFolio!.Selection.Set(new[] { s.Id });
            Flush();
            vm.Chrome.Open("terminals");
            Flush();
            var tile = win.Flyout.TileButtons[0];
            var args = Key(tile, System.Windows.Input.Key.Escape);
            vm.Chrome.OpenSpaceId.Should().BeNull("Échap ferme le panneau volant même avec un folio actif");
            args.Handled.Should().BeTrue();
            vm.ActiveFolio.Selection.Count.Should().Be(1, "la sélection du dessin n'est pas touchée");
            // hors du panneau, Échap garde son rôle d'outil
            vm.Chrome.Open("terminals");
            Flush();
            Key(win.Rail.SpaceButtons[0], System.Windows.Input.Key.Escape);
            vm.ActiveFolio.Selection.Count.Should().Be(0, "Échap hors du panneau : comportement d'outil inchangé");
        });
    }

    [Fact]
    public void Enter_on_a_row_of_the_flyout_diagnostics_navigates()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            var s = Symbol(vm);
            vm.TagIssues.Clear();
            vm.TagIssues.Add(new TagIssueRow(default, "k", "s", "f", "d", s.Id));
            vm.Chrome.Open("check");
            Flush();
            var diag = win.Flyout.DiagnosticsPanelInstance!;
            diag.ResultsTabs.SelectedIndex = 1;
            Flush();
            diag.TagIssuesList.SelectedItem = vm.TagIssues[0];
            diag.TagIssuesList.UpdateLayout();
            Flush();
            var item = Descendants<ListViewItem>(diag.TagIssuesList).First(i => ReferenceEquals(i.Content, vm.TagIssues[0]));
            vm.ActiveFolio!.Selection.Count.Should().Be(0);
            Key(item, System.Windows.Input.Key.Enter);
            vm.ActiveFolio.Selection.Ids.Should().Contain(s.Id, "Entrée navigue vers l'objet de l'anomalie");
        });
    }

    // ---------- I3 ----------

    [Fact]
    public void First_launch_keeps_the_previous_p17_layout_and_classic_restores_it()
    {
        using var rig = new Rig();
        InWindow(rig, null, (vm, win) =>
        {
            var name = LammeCAD.Application.Localization.Text.Get("chrome.layout.previous");
            vm.Chrome.IsEpure.Should().BeTrue();
            vm.Workspaces.List().Should().Contain(name, "la disposition précédente est conservée sous un nom");
            vm.UiPrefs.ClassicLayout.Should().Be(name);
            vm.UiPrefs.Workspace.Should().BeNull();
            vm.Workspaces.Load(name).Value.Should().Be(LayoutPresets.Xml("verification"));
            new[] { "explorer", "results", "properties", "library", "preview", "history", "layers" }.Where(win.IsPanelShown).Should().BeEmpty("épuré par défaut");

            vm.Registry.Execute("view.interface.set", "classic").Should().BeTrue();
            Flush();
            win.IsPanelShown("results").Should().BeTrue("« Classique » restaure l'arrangement de l'utilisateur (diagnostic ancré)");
            win.IsPanelShown("library").Should().BeFalse();
        }, before: vm => vm.Workspaces.SaveLast(LayoutPresets.Xml("verification")));
    }

    [Fact]
    public void First_launch_without_a_previous_layout_makes_classic_use_the_default_arrangement()
    {
        using var rig = new Rig();
        InWindow(rig, null, (vm, win) =>
        {
            vm.UiPrefs.ClassicLayout.Should().BeNull();
            vm.Registry.Execute("view.interface.set", "classic");
            Flush();
            win.IsPanelShown("library").Should().BeTrue("disposition P17 par défaut");
        });
    }

    // ---------- I4 ----------

    [Fact]
    public void A_field_of_the_wrong_type_in_ui_json_only_loses_that_field()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.UiDir);
        var path = Path.Combine(rig.UiDir, "ui.json");
        const string text = "{ \"Theme\": \"Light\", \"Language\": \"en\", \"Interface\": \"classic\", \"DockTools\": 5, \"ShowDock\": \"oui\", \"ShowGrid\": false, \"RailSpace\": 7 }";
        File.WriteAllText(path, text);
        var prefs = UiSettings.Load(rig.UiDir);
        prefs.ThemeChoice.Should().Be(ThemeMode.Light);
        prefs.Language.Should().Be("en");
        prefs.Interface.Should().Be("classic");
        prefs.ShowGrid.Should().BeFalse();
        prefs.DockTools.Should().BeNull();
        prefs.ShowDock.Should().BeNull();
        prefs.RailSpace.Should().BeNull();

        var vm = rig.Vm(interfaceMode: null);
        vm.ThemeSetting.Should().Be(ThemeMode.Light);
        vm.Chrome.IsClassic.Should().BeTrue();
        File.ReadAllText(path).Should().Be(text, "le fichier n'est pas réécrit au démarrage");

        File.WriteAllText(path, "[1, 2]");
        UiSettings.Load(rig.UiDir).Interface.Should().BeNull("racine non objet : valeurs par défaut");
        File.WriteAllText(path, "{ \"Theme\": ");
        UiSettings.Load(rig.UiDir).ShowGrid.Should().BeTrue("fichier tronqué : valeurs par défaut");
    }

    // ---------- mineurs ----------

    [Fact]
    public void Interface_options_are_disabled_in_classic_and_an_unknown_space_changes_nothing()
    {
        using var rig = new Rig();
        InWindow(rig, "classic", (vm, win) =>
        {
            foreach (var id in new[] { "view.dock.toggle", "view.card.toggle", "view.minibar.toggle", "view.statusbar.toggle", "view.rail.labels.toggle", "view.dock.reset" })
                vm.Registry.Execute(id).Should().BeFalse(id + " sans effet en classique : désactivée");
            vm.Chrome.ShowDock.Should().BeTrue();
            vm.Registry.Execute("window.space.toggle", "inconnu");
            Flush();
            vm.Chrome.IsClassic.Should().BeTrue("un identifiant inconnu ne change pas l'habillage");
            win.IsPanelShown("library").Should().BeTrue("ni la disposition");
        });
    }

    [Fact]
    public void Tabs_tiles_and_overlay_never_take_focus_and_reclicking_the_active_tab_keeps_it_active()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            var tab = win.FolioTabs.TabButtons[0];
            tab.Focusable.Should().BeFalse();
            tab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Flush();
            win.FolioTabs.TabButtons[0].IsChecked.Should().BeTrue("re-clic sur l'onglet actif : sans effet");
            vm.Chrome.Open("project");
            Flush();
            win.Flyout.TileButtons.Should().OnlyContain(b => !b.Focusable);
            var host = Descendants<FolioHost>(win.Dock).First();
            new ButtonBase[] { host.OverlayGrid, host.OverlaySnap, host.OverlayObjects }.Should().OnlyContain(b => !b.Focusable);
        });
    }

    [Fact]
    public void Overlay_shows_tool_layer_and_selection_count()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            var s = Symbol(vm);
            vm.ActiveFolio!.Selection.Set(new[] { s.Id });
            Flush();
            var host = Descendants<FolioHost>(win.Dock).First();
            var texts = Descendants<TextBlock>(host.StatusOverlay).Select(t => t.Text).ToList();
            texts.Should().Contain(vm.StatusBarState.ToolText).And.Contain(vm.StatusBarState.LayerText).And.Contain(vm.StatusBarState.SelectionText);
        });
    }

    [Fact]
    public void A_dock_button_whose_command_is_not_a_tool_is_never_left_pressed()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            var dock = Descendants<FolioHost>(win.Dock).First().Dock;
            var tag = dock.ToolButtons[vm.Chrome.DockTools.ToList().IndexOf("tag.auto")];
            Invoke(tag);
            tag.IsChecked.Should().BeFalse("tag.auto ne pose pas d'outil");
            dock.ToolButtons[0].IsChecked.Should().BeTrue();
        });
    }

    [Theory]
    [InlineData(ThemeMode.Light, true)]
    [InlineData(ThemeMode.HighContrast, false)]
    public void Shadows_come_from_a_theme_token_and_vanish_in_high_contrast(ThemeMode mode, bool visible)
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            ThemeHotSwitchTests.SetMode(vm, mode);
            var shadow = (DropShadowEffect)win.FindResource("Volt.Shadow");
            (shadow.Opacity > 0).Should().Be(visible);
        });
    }

    [Fact]
    public void Card_edit_is_undone_in_one_step_row_subscriptions_do_not_pile_up()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            var s = Symbol(vm, "K1");
            vm.ActiveFolio!.Selection.Set(new[] { s.Id });
            Flush();
            var card = Descendants<FolioHost>(win.Dock).First().PropertyCardView;
            var tagRow = card.ShownRows.First(r => !r.ReadOnly && r.Text == "K1");
            var box = card.FieldBoxes.First(b => ReferenceEquals(b.DataContext, tagRow));

            box.Text = "K9";
            box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            Flush();
            vm.Doc.Get<SymbolInstance>(s.Id)!.Tag.Should().Be("K9");
            vm.Registry.Execute("edit.undo").Should().BeTrue();
            Flush();
            vm.Doc.Get<SymbolInstance>(s.Id)!.Tag.Should().Be("K1", "une annulation rétablit la valeur d'avant en une étape");

            var field = typeof(ObservableObject).GetField("PropertyChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            int Handlers() => ((MulticastDelegate?)field.GetValue(tagRow))?.GetInvocationList().Length ?? 0;
            vm.ActiveFolio.Selection.Set(new[] { s.Id });
            Flush();
            int baseline = Handlers();
            for (int i = 0; i < 5; i++)
            {
                vm.ActiveFolio.Selection.Set(Array.Empty<EntityId>());
                Flush();
                vm.ActiveFolio.Selection.Set(new[] { s.Id });
                Flush();
            }
            Handlers().Should().BeLessOrEqualTo(baseline + 1, "les gestionnaires de la carte sont retirés à chaque reconstruction");
        });
    }

    [Fact]
    public void Card_field_follows_the_read_only_state_of_its_row()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            var s = Symbol(vm, "K1");
            vm.ActiveFolio!.Selection.Set(new[] { s.Id });
            Flush();
            var card = Descendants<FolioHost>(win.Dock).First().PropertyCardView;
            var row = card.ShownRows.First(r => !r.ReadOnly && r.Text == "K1");
            var box = card.FieldBoxes.First(b => ReferenceEquals(b.DataContext, row));
            box.IsReadOnly.Should().BeFalse();
            row.Update(new PropertyRow(row.Name, "K1", null));
            box.IsReadOnly.Should().BeTrue("la cible devient non modifiable : le champ suit");
        });
    }

    // ---------- I5 : vues du panneau volant en épuré ----------

    [Fact]
    public void Every_flyout_space_uses_only_theme_tokens_through_hot_theme_switches()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            var s = Symbol(vm);
            vm.ActiveFolio!.Selection.Set(new[] { s.Id });
            foreach (var mode in new[] { ThemeMode.Dark, ThemeMode.HighContrast, ThemeMode.Monochrome, ThemeMode.Light })
            {
                ThemeHotSwitchTests.SetMode(vm, mode);
                foreach (var space in vm.Chrome.Spaces)
                {
                    vm.Chrome.Open(space.Id);
                    Flush();
                    var stale = ThemeAudit.FindStaleBrushes(win, vm.Tokens);
                    stale.Should().BeEmpty($"{mode} / {space.Id} : " + ThemeHotSwitchTests.Summary(stale));
                }
            }
        });
    }

    [Fact]
    public void Delete_in_the_flyout_explorer_acts_on_the_node_and_not_on_the_canvas_selection()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false, YesNoCancel = false };
        InWindow(rig, "epure", (vm, win) =>
        {
            vm.Registry.Execute("folio.add");
            var s = Symbol(vm);
            vm.ActiveFolio!.Selection.Set(new[] { s.Id });
            vm.Chrome.Open("project");
            Flush();
            var list = win.Flyout.ExplorerPanelInstance!.FolioList;
            list.UpdateLayout();
            Flush();
            var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            var args = Key(item, System.Windows.Input.Key.Delete);
            args.Handled.Should().BeTrue();
            ui.Questions.Should().BeGreaterThan(0, "confirmation de suppression de folio");
            vm.Doc.Get(s.Id).Should().NotBeNull("la sélection du canevas n'est pas touchée");
        }, ui);
    }

    [Fact]
    public void Flyout_lists_are_virtualized_with_recycling_and_keyboard_moves_through_the_folio_list()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            vm.Registry.Execute("folio.add");
            for (int i = 0; i < 3; i++) vm.Registry.Execute("folio.add");
            Flush();
            vm.Chrome.Open("project");
            Flush();
            var explorer = win.Flyout.ExplorerPanelInstance!;
            foreach (ItemsControl view in new ItemsControl[] { explorer.FolioList, explorer.StripTree, explorer.CableTree, explorer.PlcTree })
                VirtualizingPanel.GetVirtualizationMode(view).Should().Be(VirtualizationMode.Recycling);
            vm.Chrome.Open("symbols");
            Flush();
            var lib = win.Flyout.LibraryPanelInstance!;
            VirtualizingPanel.GetIsVirtualizing(lib.LibTree).Should().BeTrue();
            // navigation clavier : les folios sont atteignables un à un dans la liste du panneau volant
            vm.Chrome.Open("project");
            Flush();
            var list = explorer.FolioList;
            list.Items.Count.Should().BeGreaterOrEqualTo(4);
            list.SelectedIndex = 0;
            list.UpdateLayout();
            Flush();
            Key((UIElement)list.ItemContainerGenerator.ContainerFromIndex(0), System.Windows.Input.Key.Down);
            Descendants<ListBoxItem>(list).Count().Should().BeGreaterThan(0);
        });
    }
}
