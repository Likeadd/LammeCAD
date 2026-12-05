using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Navigation;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.TestSupport;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 19 (P18/b) : dock d'outils flottant, mini-barre contextuelle, carte de propriétés, options Affichage › Interface, captures.</summary>
[Collection("MainWindow")]
public class EpureFloatingTests
{
    private static MainViewModel Vm(Rig rig, string? mode = "epure")
    {
        var vm = rig.Vm(new FakeUi { YesNoCancel = false }, interfaceMode: mode);
        vm.UseCatalog(RealSymbols.Catalog());
        return vm;
    }

    private static SymbolInstance Symbol(MainViewModel vm, double x, double y, string tag = "K1", string key = RealSymbols.Coil)
    {
        var s = new SymbolInstance { Id = EntityId.New(), FolioId = vm.ActiveFolio!.FolioId, SymbolKey = key, Position = new Point2(x, y), Tag = tag };
        using var tx = vm.Doc.Begin("test");
        tx.Add(s);
        tx.Commit();
        return s;
    }

    private static void Select(MainViewModel vm, params Entity[] entities) => vm.ActiveFolio!.Selection.Set(entities.Select(e => e.Id).ToArray());

    private static void InWindow(MainViewModel vm, Action<MainWindow> body, double width = 1366, double height = 768) => StaHost.Run(() =>
    {
        var win = ThemeHotSwitchTests.Show(vm, width, height);
        try { body(win); return 0; }
        finally { win.Close(); }
    });

    private static void Run(MainViewModel vm, string id, object? p = null)
    {
        vm.Registry.Execute(id, p).Should().BeTrue("commande " + id);
        ThemeHotSwitchTests.Flush();
    }

    private static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        ThemeHotSwitchTests.Flush();
    }

    private static FolioHost Host(MainWindow win) => Descendants(win.Dock).OfType<FolioHost>().First();

    private static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Descendants(c)) yield return x;
        }
    }

    // ---------- dock : ViewModel ----------

    [Fact]
    public void Dock_defaults_exist_in_the_registry_and_take_their_shortcut_from_it()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Chrome.DockTools.Should().Equal(DockCatalog.Defaults);
        vm.Chrome.DockTools.Should().OnlyContain(id => vm.Registry.Find(id) != null);
        vm.Registry.ShortcutOf("draw.wire").Should().Be("W");
        vm.Registry.ShortcutOf("draw.text").Should().Be("T");
    }

    [Fact]
    public void Dock_add_remove_move_reset_and_persistence()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Chrome.IconPredicate = id => !id.StartsWith("file.", StringComparison.Ordinal);
        vm.Chrome.AddDockTool("draw.line").Should().BeTrue();
        vm.Chrome.DockTools.Last().Should().Be("draw.line");
        vm.Chrome.AddDockTool("draw.line").Should().BeFalse("déjà présent");
        vm.Chrome.AddDockTool("commande.inconnue").Should().BeFalse();
        vm.Chrome.AddDockTool("file.save").Should().BeFalse("sans icône");
        vm.Chrome.RemoveDockTool("draw.text").Should().BeTrue();
        vm.Chrome.RemoveDockTool("draw.text").Should().BeFalse();
        vm.Chrome.DockTools.Should().NotContain("draw.text");
        vm.Chrome.MoveDockTool("draw.line", -2).Should().BeTrue();
        vm.Chrome.DockTools.Should().Equal("draw.select", "symbol.insert", "draw.wire", "draw.line", "cable.new", "tag.auto");
        vm.Chrome.MoveDockTool("draw.select", -1).Should().BeFalse("déjà en tête");
        vm.Chrome.MoveDockTool("absent", 1).Should().BeFalse();
        var order = vm.Chrome.DockTools.ToList();

        var again = Vm(rig);
        again.Chrome.DockTools.Should().Equal(order, "ordre et contenu persistés dans ui.json");

        again.Chrome.ResetDockTools();
        again.Chrome.DockTools.Should().Equal(DockCatalog.Defaults);
        again.UiPrefs.DockTools.Should().BeNull();
        Vm(rig).Chrome.DockTools.Should().Equal(DockCatalog.Defaults);
    }

    [Fact]
    public void Dock_refuses_more_than_the_maximum_and_ignores_unknown_saved_commands()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Chrome.IconPredicate = _ => true;
        foreach (var id in vm.Chrome.DockCandidates()) vm.Chrome.AddDockTool(id);
        vm.Chrome.DockTools.Count.Should().Be(DockCatalog.MaxTools);
        vm.Chrome.AddDockTool(vm.Chrome.DockCandidates().First(id => !vm.Chrome.DockTools.Contains(id))).Should().BeFalse("dock plein");

        Directory.CreateDirectory(rig.UiDir);
        File.WriteAllText(Path.Combine(rig.UiDir, "ui.json"), "{ \"Interface\": \"epure\", \"DockTools\": [\"disparue\", \"draw.line\", \"draw.line\"] }");
        Vm(rig).Chrome.DockTools.Should().Equal("draw.line");
        File.WriteAllText(Path.Combine(rig.UiDir, "ui.json"), "{ \"Interface\": \"epure\", \"DockTools\": [\"disparue\"] }");
        Vm(rig).Chrome.DockTools.Should().Equal(DockCatalog.Defaults, "aucune commande valide : valeurs par défaut");
    }

    [Fact]
    public void Dock_candidates_are_registry_commands_with_an_icon_in_menu_order()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Chrome.IconPredicate = id => id.StartsWith("draw.", StringComparison.Ordinal);
        var c = vm.Chrome.DockCandidates();
        c.Should().NotBeEmpty().And.OnlyContain(id => id.StartsWith("draw.", StringComparison.Ordinal) && vm.Registry.Find(id) != null);
        c.Should().Equal(vm.MenuOrder.Where(c.Contains), "ordre des menus");
    }

    [Fact]
    public void Real_icons_make_every_default_tool_and_every_rail_tile_addable()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        StaHost.Run(() =>
        {
            var candidates = vm.Chrome.DockCandidates();
            candidates.Should().Contain(DockCatalog.Defaults, "chaque outil par défaut a une icône");
            candidates.Should().Contain(RailCatalog.Spaces.SelectMany(s => s.TileCommands), "chaque tuile du rail a une icône");
            return 0;
        });
    }

    // ---------- options ----------

    [Fact]
    public void Interface_options_default_values_toggle_and_persist()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var c = vm.Chrome;
        (c.ShowDock, c.ShowCard, c.ShowMiniBar, c.ShowStatusBar, c.ShowRailLabels, c.CardPinned).Should().Be((true, true, true, false, true, true));
        foreach (var id in new[] { "view.dock.toggle", "view.card.toggle", "view.minibar.toggle", "view.statusbar.toggle", "view.rail.labels.toggle" })
            vm.Registry.Execute(id).Should().BeTrue(id);
        (c.ShowDock, c.ShowCard, c.ShowMiniBar, c.ShowStatusBar, c.ShowRailLabels).Should().Be((false, false, false, true, false));
        c.CardPinned = false;
        var again = Vm(rig).Chrome;
        (again.ShowDock, again.ShowCard, again.ShowMiniBar, again.ShowStatusBar, again.ShowRailLabels, again.CardPinned).Should().Be((false, false, false, true, false, false));
    }

    [Fact]
    public void Interface_commands_exist_in_the_view_menu_with_translations()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        foreach (var id in new[] { "view.interface.set", "view.dock.toggle", "view.card.toggle", "view.minibar.toggle", "view.statusbar.toggle", "view.rail.labels.toggle", "view.dock.reset" })
        {
            vm.Registry.Find(id)!.Menu.Should().Be("Affichage", id);
            LammeCAD.Application.Localization.Text.Has("cmd." + id, LammeCAD.Application.Localization.Text.French).Should().BeTrue(id);
            LammeCAD.Application.Localization.Text.Has("cmd." + id, LammeCAD.Application.Localization.Text.English).Should().BeTrue(id);
        }
        vm.Registry.Execute("view.interface.set", "inconnu").Should().BeTrue();
        vm.Chrome.IsEpure.Should().BeTrue("valeur inconnue ignorée");
    }

    [Fact]
    public void View_menu_has_an_Interface_submenu_with_choices_options_and_reset()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        StaHost.Run(() =>
        {
            var view = MenuBuilder.BuildMenuList(vm).Single(m => MenuBuilder.PlainName((string)m.Header) == "Affichage");
            var sub = view.Items.OfType<MenuItem>().Single(i => (string)i.Header == LammeCAD.Application.Localization.Text.Get("chrome.interface.menu"));
            var items = sub.Items.OfType<MenuItem>().ToList();
            items.Should().HaveCount(8);
            items.Select(i => i.Command).Should().OnlyContain(c => c != null);
            items[0].IsChecked.Should().BeTrue("épuré");
            items[1].IsChecked.Should().BeFalse();
            items[2].IsChecked.Should().BeTrue("dock");
            items[5].IsChecked.Should().BeFalse("barre d'état masquée par défaut en épuré");
            // aucune commande n'a disparu des menus à plat
            view.Items.OfType<MenuItem>().Select(i => i.Command).Should().NotContain(vm.Cmd["view.dock.toggle"]);
            return 0;
        });
    }

    // ---------- dock : fenêtre ----------

    [Fact]
    public void Dock_shows_in_epure_with_icon_shortcut_tooltip_and_highlights_the_active_tool()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        InWindow(vm, win =>
        {
            var dock = Host(win).Dock;
            dock.Visibility.Should().Be(Visibility.Visible);
            dock.ToolButtons.Should().HaveCount(DockCatalog.Defaults.Count);
            var wire = dock.ToolButtons[DockCatalog.Defaults.ToList().IndexOf("draw.wire")];
            wire.Tag.Should().Be("Fil", "nom de l'outil sous l'icône ; le raccourci est dans l'infobulle");
            wire.ToolTip.Should().Be("Fil (W)");
            wire.Command.Should().BeSameAs(vm.Cmd["draw.wire"]);
            wire.Content.Should().BeOfType<Viewbox>("icône");
            dock.ToolButtons[0].IsChecked.Should().BeTrue("outil de sélection actif au départ");
            Run(vm, "draw.wire");
            dock.ToolButtons[0].IsChecked.Should().BeFalse();
            wire.IsChecked.Should().BeTrue("outil actif surligné");
            Run(vm, "symbol.insert", RealSymbols.Coil);
            dock.ToolButtons[DockCatalog.Defaults.ToList().IndexOf("symbol.insert")].IsChecked.Should().BeTrue("insertion = symbol.insert");
            dock.Add.Visibility.Should().Be(Visibility.Visible);
        });
    }

    [Fact]
    public void Dock_is_hidden_in_classic_and_when_turned_off_and_customization_menu_edits_it()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        InWindow(vm, win =>
        {
            var dock = Host(win).Dock;
            // menu « + » : commandes à icône par menu, cochées si présentes
            var menu = dock.BuildAddMenu();
            var all = menu.Items.OfType<MenuItem>().Where(i => i.Items.Count > 0).SelectMany(i => i.Items.OfType<MenuItem>()).ToList();
            all.Count(i => i.IsChecked).Should().Be(DockCatalog.Defaults.Count);
            var line = all.First(i => (string)i.Header == vm.Registry.Title("draw.line"));
            line.IsChecked = true;
            line.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ThemeHotSwitchTests.Flush();
            vm.Chrome.DockTools.Should().Contain("draw.line");
            dock.ToolButtons.Should().HaveCount(DockCatalog.Defaults.Count + 1);
            // « Réinitialiser » du menu
            var reset = dock.BuildAddMenu().Items.OfType<MenuItem>().Last();
            reset.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ThemeHotSwitchTests.Flush();
            vm.Chrome.DockTools.Should().Equal(DockCatalog.Defaults);
            dock.ToolButtons.Should().HaveCount(DockCatalog.Defaults.Count);
            // déplacement par le menu contextuel d'un bouton
            var first = dock.ToolButtons[0];
            var moveRight = first.ContextMenu!.Items.OfType<MenuItem>().First(i => (string)i.Header == LammeCAD.Application.Localization.Text.Get("chrome.dock.moveright"));
            moveRight.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            ThemeHotSwitchTests.Flush();
            vm.Chrome.DockTools[1].Should().Be("draw.select");
            vm.Chrome.ResetDockTools();

            Run(vm, "view.dock.toggle");
            dock.Visibility.Should().Be(Visibility.Collapsed, "option Affichage › Interface");
            Run(vm, "view.dock.toggle");
            dock.Visibility.Should().Be(Visibility.Visible);
            Run(vm, "view.interface.set", "classic");
            Host(win).Dock.Visibility.Should().Be(Visibility.Collapsed, "habillage classique : pas de dock (la disposition recrée l'onglet)");
        });
    }

    // ---------- mini-barre ----------

    [Fact]
    public void Mini_bar_floats_above_the_selection_hides_without_selection_and_during_a_zoom()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Symbol(vm, 100, 100);
        InWindow(vm, win =>
        {
            var host = Host(win);
            var bar = host.MiniBar;
            bar.Visibility.Should().Be(Visibility.Collapsed, "aucune sélection : masquée");
            Select(vm, s);
            ThemeHotSwitchTests.Flush();
            bar.Visibility.Should().Be(Visibility.Visible);
            var sel = host.SelectionOnScreen()!.Value;
            var canvas = host.Canvas;
            bar.Margin.Top.Should().BeLessThan(sel.Top, "au-dessus de la sélection");
            bar.Margin.Top.Should().BeGreaterOrEqualTo(8);
            bar.Margin.Left.Should().BeGreaterOrEqualTo(8);
            (bar.Margin.Left + bar.ActualWidth).Should().BeLessOrEqualTo(canvas.ActualWidth, "recalée dans le canevas");
            (sel.Left + sel.Right).Should().BeApproximately(2 * (bar.Margin.Left + (bar.ActualWidth / 2)), 1.5, "centrée sur la sélection");

            vm.ActiveFolio!.ZoomPreviewAt(200, 200, 1.1);
            ThemeHotSwitchTests.Flush();
            bar.Visibility.Should().Be(Visibility.Collapsed, "masquée pendant un zoom");
            vm.ActiveFolio.EndZoomPreview();
            ThemeHotSwitchTests.Flush();
            bar.Visibility.Should().Be(Visibility.Visible);

            Select(vm);
            ThemeHotSwitchTests.Flush();
            bar.Visibility.Should().Be(Visibility.Collapsed);

            Run(vm, "draw.wire");   // outil de dessin sans sélection : ses options restent atteignables
            bar.Visibility.Should().Be(Visibility.Visible);
            Run(vm, "draw.select");
            bar.Visibility.Should().Be(Visibility.Collapsed);

            Select(vm, s);
            ThemeHotSwitchTests.Flush();
            Run(vm, "view.minibar.toggle");
            bar.Visibility.Should().Be(Visibility.Collapsed, "option désactivée");
        });
    }

    [Fact]
    public void Mini_bar_keeps_the_classic_top_left_place_in_classic_chrome()
    {
        using var rig = new Rig();
        var vm = Vm(rig, "classic");
        InWindow(vm, win =>
        {
            var bar = Host(win).MiniBar;
            bar.Visibility.Should().Be(Visibility.Visible);
            bar.Margin.Should().Be(new Thickness(28, 28, 8, 0));
        });
    }

    // ---------- carte de propriétés ----------

    [Fact]
    public void Card_rows_are_the_first_essential_rows_without_position_and_attributes()
    {
        PropertyRow R(string name, string section) => new(name, "x", _ => null) { SectionId = section };
        var rows = new[]
        {
            R("pos", InspectorSectionIds.Position), R("a1", InspectorSectionIds.Attributes), R("g1", InspectorSectionIds.General), R("t1", InspectorSectionIds.Tagging),
            R("t2", InspectorSectionIds.Tagging), R("m1", InspectorSectionIds.Material), R("e1", InspectorSectionIds.Electrical), R("e2", InspectorSectionIds.Electrical),
            R("c1", InspectorSectionIds.Connections),
        };
        PropertyCardRows.Pick(rows).Select(r => r.Name).Should().Equal("t1", "t2", "m1", "g1", "e1");
        PropertyCardRows.Pick(rows.Take(2)).Should().BeEmpty();
        PropertyCardRows.Pick(Array.Empty<PropertyRow>()).Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, true, true, 1, false, true)]
    [InlineData(true, true, true, 0, false, false)]
    [InlineData(true, true, true, 0, true, true)]
    [InlineData(true, false, true, 3, true, false)]
    [InlineData(false, true, true, 3, false, false)]
    [InlineData(true, true, false, 3, false, false)]
    public void Card_is_visible_only_with_a_selection_or_pinned(bool epure, bool enabled, bool active, int selected, bool pinned, bool expected) =>
        PropertyCard.ShouldShow(epure, enabled, active, selected, pinned).Should().Be(expected);

    [Fact]
    public void Docked_card_is_a_full_height_right_panel_with_an_empty_state_and_the_sheet_fit_leaves_it_free()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Chrome.CardPinned.Should().BeTrue("panneau Propriétés ancré par défaut");
        var s = Symbol(vm, 100, 100, "K1");
        InWindow(vm, win =>
        {
            var host = Host(win);
            var card = host.PropertyCardView;
            ThemeHotSwitchTests.Flush();
            card.Visibility.Should().Be(Visibility.Visible, "ancré : visible sans sélection");
            card.IsDocked.Should().BeTrue();
            card.VerticalAlignment.Should().Be(VerticalAlignment.Stretch);
            card.ActualHeight.Should().BeApproximately(host.ActualHeight, 1);
            card.EmptyText.Visibility.Should().Be(Visibility.Visible);
            card.AllPropertiesButton.Visibility.Should().Be(Visibility.Collapsed);
            vm.ActiveFolio!.RightInset.Should().BeApproximately(card.ActualWidth, 1);
            Select(vm, s);
            ThemeHotSwitchTests.Flush();
            card.EmptyText.Visibility.Should().Be(Visibility.Collapsed);
            card.ShownRows.Count.Should().BeGreaterThan(0);
            vm.Chrome.CardPinned = false;
            ThemeHotSwitchTests.Flush();
            card.IsDocked.Should().BeFalse();
            card.VerticalAlignment.Should().Be(VerticalAlignment.Top);
            vm.ActiveFolio!.RightInset.Should().Be(0, "carte flottante : la feuille occupe toute la largeur");
        });
    }

    [Fact]
    public void Card_shows_the_essential_fields_of_the_selection_edits_through_the_inspector_rules_and_links_to_the_full_inspector()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        vm.Chrome.CardPinned = false;   // carte flottante (non ancrée)
        var s = Symbol(vm, 100, 100, "K1");
        InWindow(vm, win =>
        {
            var card = Host(win).PropertyCardView;
            card.Visibility.Should().Be(Visibility.Collapsed, "sans sélection");
            Select(vm, s);
            ThemeHotSwitchTests.Flush();
            card.Visibility.Should().Be(Visibility.Visible);
            card.ShownRows.Count.Should().BeInRange(3, 5);
            card.FieldBoxes.Count.Should().BeLessOrEqualTo(card.ShownRows.Count, "les booléens sont des cases à cocher");
            card.HeaderText.Should().StartWith("-K1").And.NotContain("iec.coil");
            card.ShownRows.Select(r => r.SectionId).Should().OnlyContain(id => id != InspectorSectionIds.Position && id != InspectorSectionIds.Attributes);
            card.LinkText.Should().Contain(vm.Properties.Rows.Count.ToString()).And.Contain("›");
            card.Focusable.Should().BeFalse("la carte ne prend jamais le focus du canevas");
            card.Pin.Focusable.Should().BeFalse();
            card.AllPropertiesButton.Focusable.Should().BeFalse();

            // saisie : mêmes règles et même transaction que l'inspecteur
            var tagRow = card.ShownRows.First(r => !r.ReadOnly && r.Text == "K1");
            var box = card.FieldBoxes.First(b => ReferenceEquals(b.DataContext, tagRow));
            box.Text = "K9";
            box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            ThemeHotSwitchTests.Flush();
            vm.Doc.Get<SymbolInstance>(s.Id)!.Tag.Should().Be("K9");

            // lien : ouvre l'inspecteur complet (panneau ancrable existant), sans jamais le masquer
            win.IsPanelShown("properties").Should().BeFalse();
            card.AllPropertiesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            ThemeHotSwitchTests.Flush();
            win.IsPanelShown("properties").Should().BeTrue();
            card.AllPropertiesButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            win.IsPanelShown("properties").Should().BeTrue();

            Select(vm);
            ThemeHotSwitchTests.Flush();
            card.Visibility.Should().Be(Visibility.Collapsed, "disparaît sans sélection");
        });
    }

    [Fact]
    public void Card_can_be_pinned_and_turned_off()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Symbol(vm, 100, 100);
        InWindow(vm, win =>
        {
            var card = Host(win).PropertyCardView;
            card.Pin.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            card.Pin.IsChecked = true;
            card.Pin.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            ThemeHotSwitchTests.Flush();
            vm.Chrome.CardPinned.Should().BeTrue();
            card.Visibility.Should().Be(Visibility.Visible, "épinglée : reste ouverte sans sélection");
            Select(vm, s);
            ThemeHotSwitchTests.Flush();
            Select(vm);
            ThemeHotSwitchTests.Flush();
            card.Visibility.Should().Be(Visibility.Visible);
            Run(vm, "view.card.toggle");
            card.Visibility.Should().Be(Visibility.Collapsed, "option désactivée");
        });
    }

    // ---------- options de fenêtre ----------

    [Fact]
    public void Status_bar_and_rail_labels_options_act_on_the_window_and_interface_command_switches_chrome()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        InWindow(vm, win =>
        {
            win.Status.Visibility.Should().Be(Visibility.Collapsed);
            Run(vm, "view.statusbar.toggle");
            win.Status.Visibility.Should().Be(Visibility.Visible, "barre d'état affichable via Affichage");
            Run(vm, "view.statusbar.toggle");
            win.Status.Visibility.Should().Be(Visibility.Collapsed);

            win.Rail.SpaceButtons.Should().OnlyContain(b => ((string)b.Tag).Length > 0);
            Run(vm, "view.rail.labels.toggle");
            win.Rail.SpaceButtons.Should().OnlyContain(b => ((string)b.Tag).Length == 0, "libellés masqués");
            Run(vm, "view.rail.labels.toggle");
            win.Rail.SpaceButtons.Should().OnlyContain(b => ((string)b.Tag).Length > 0);

            Run(vm, "view.interface.set", "classic");
            vm.Chrome.IsClassic.Should().BeTrue();
            win.Rail.Visibility.Should().Be(Visibility.Collapsed);
            Run(vm, "view.interface.set", "epure");
            vm.Chrome.IsEpure.Should().BeTrue();
            win.Rail.Visibility.Should().Be(Visibility.Visible);
        });
    }

    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    [InlineData(ThemeMode.Monochrome)]
    [InlineData(ThemeMode.HighContrast)]
    public void Floating_elements_use_only_theme_tokens_in_the_four_themes(ThemeMode mode)
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Symbol(vm, 100, 100);
        InWindow(vm, win =>
        {
            ThemeHotSwitchTests.SetMode(vm, mode);
            Select(vm, s);
            ThemeHotSwitchTests.Flush();
            var host = Host(win);
            host.Dock.Visibility.Should().Be(Visibility.Visible);
            host.PropertyCardView.Visibility.Should().Be(Visibility.Visible);
            host.MiniBar.Visibility.Should().Be(Visibility.Visible);
            var stale = ThemeAudit.FindStaleBrushes(win, vm.Tokens);
            stale.Should().BeEmpty(ThemeHotSwitchTests.Summary(stale));
        });
    }

    // ---------- captures ----------

    private static string ShotDirectory() => Path.Combine(RealSymbols.Root(), "artifacts", "ui-shots");

    /// <summary>
    /// Captures de l'interface épurée (rendu hors écran de la fenêtre, RenderTargetBitmap, comme U4) : bibliothèque ouverte dans le panneau volant, symboles posés,
    /// un symbole sélectionné (mini-barre et carte de propriétés), dock d'outils et surimpression d'état.
    /// </summary>
    [ScreenTheory]
    [InlineData(ThemeMode.Dark, "dark")]
    [InlineData(ThemeMode.Light, "light")]
    public void Shot_epure_1920x1080(ThemeMode mode, string name)
    {
        const int w = 1920, h = 1080;
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { YesNoCancel = false }, interfaceMode: "epure");
        var vlib = Path.Combine(rig.Root, "shots.vlib");
        LibraryBuilder.Build(Path.Combine(RealSymbols.Root(), "assets"), vlib);
        var catalog = new SqliteSymbolCatalog(vlib);
        vm.UseCatalog(catalog);
        vm.Library.SetCatalog(catalog);
        var coil = Symbol(vm, 60, 80, "K1", RealSymbols.Coil);
        Symbol(vm, 120, 80, "K1", RealSymbols.ContactNo);
        Symbol(vm, 160, 80, "K1", RealSymbols.ContactNc);
        Symbol(vm, 60, 150, "Q1", RealSymbols.Power3P);
        vm.ActiveFolio!.PointerMove(new Point2(100, 100), System.Windows.Input.ModifierKeys.None);
        while (vm.ThemeSetting != mode) vm.Registry.Execute("view.theme.toggle");
        vm.Library.SelectedKey = RealSymbols.Coil;
        foreach (var c in vm.Library.Categories) c.IsExpanded = true;
        vm.Chrome.Open("symbols");

        var png = StaHost.Run(() =>
        {
            var win = ThemeHotSwitchTests.Show(vm, w, h);
            win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            Select(vm, coil);
            ThemeHotSwitchTests.Flush();
            var root = (FrameworkElement)win.Content;
            root.Measure(new Size(w, h)); root.Arrange(new Rect(0, 0, w, h)); root.UpdateLayout();
            ThemeHotSwitchTests.Flush();
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            win.Close();
            return ms.ToArray();
        });
        using var decoded = SkiaSharp.SKBitmap.Decode(png);
        (decoded.Width, decoded.Height).Should().Be((w, h));
        var colors = new HashSet<SkiaSharp.SKColor>();
        for (int y = 0; y < h; y += 7) for (int x = 0; x < w; x += 7) colors.Add(decoded.GetPixel(x, y));
        colors.Count.Should().BeGreaterThan(8, "le rendu n'est pas un aplat");
        // l'image n'est écrite qu'une fois le rendu vérifié : un rendu uniforme (session déconnectée) n'écrase jamais une bonne capture
        Directory.CreateDirectory(ShotDirectory());
        File.WriteAllBytes(Path.Combine(ShotDirectory(), $"epure-{w}x{h}-{name}.png"), png);
    }
}
