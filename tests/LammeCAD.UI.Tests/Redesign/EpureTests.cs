using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using LammeCAD.Application.Navigation;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;
using LammeCAD.UI.Workspaces;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 19 (P18/a) : interface épurée « Rail + dock » : barre supérieure une rangée, rail, panneau volant, préréglages Épuré / Classique, surimpression.</summary>
[Collection("MainWindow")]
public class EpureTests
{
    private static readonly string[] Panels = { "explorer", "history", "layers", "results", "properties", "library", "preview" };

    private static void InWindow(Rig rig, string? mode, Action<MainViewModel, MainWindow> body, double width = 1366, double height = 768) => StaHost.Run(() =>
    {
        var vm = rig.Vm(interfaceMode: mode);
        var win = ThemeHotSwitchTests.Show(vm, width, height);
        try { body(vm, win); return 0; }
        finally { win.Close(); }
    });

    private static void Run(MainViewModel vm, string id, object? p = null)
    {
        vm.Registry.Execute(id, p).Should().BeTrue("commande " + id);
        ThemeHotSwitchTests.Flush();
    }

    private static void Click(ButtonBase button)
    {
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        ThemeHotSwitchTests.Flush();
    }

    /// <summary>Clic réel d'un bouton à commande (ButtonBase.OnClick exécute la commande ; RaiseEvent(Click) seul ne le fait pas).</summary>
    private static void Invoke(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        ThemeHotSwitchTests.Flush();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Descendants(c)) yield return x;
        }
    }

    // ---------- ViewModel ----------

    [Fact]
    public void Rail_catalog_has_the_nine_spaces_and_tiles_only_for_existing_commands()
    {
        using var rig = new Rig();
        var vm = rig.Vm(interfaceMode: "epure");
        RailCatalog.Spaces.Select(s => s.Id).Should().Equal("project", "symbols", "macros", "terminals", "cables", "plcs", "layout", "reports", "check");
        foreach (var space in RailCatalog.Spaces)
            vm.Chrome.TilesOf(space).Should().Equal(space.TileCommands.Where(id => vm.Registry.Find(id) != null), space.Id);
        // le catalogue ne référence que des commandes réelles : aucune tuile n'est silencieusement perdue
        RailCatalog.Spaces.SelectMany(s => s.TileCommands).Where(id => vm.Registry.Find(id) == null).Should().BeEmpty();
        // une commande absente du registre ne produit pas de tuile
        vm.Chrome.TilesOf(new RailSpace("x", new[] { "folio.add", "commande.inconnue" }, null)).Should().Equal("folio.add");
        vm.Chrome.TilesOf(RailCatalog.Find("symbols")!).Should().Equal("symbol.editor.new", "symbol.bases", "symbol.user.import");
        vm.Chrome.TilesOf(RailCatalog.Find("project")!).Should().HaveCount(4);
        vm.Chrome.TileTitle("folio.add").Should().NotBeNullOrWhiteSpace();
        vm.Chrome.TileTitle("window.layout").Should().Be(MenuBuilder.PlainName(vm.Registry.Title("window.layout")).Replace("…", ""), "repli sur le titre du registre");
    }

    [Fact]
    public void Rail_opens_closes_toggles_ignores_unknown_spaces_and_remembers_the_choice()
    {
        using var rig = new Rig();
        var vm = rig.Vm(interfaceMode: "epure");
        vm.Chrome.OpenSpaceId.Should().BeNull();
        vm.Chrome.IsFlyoutOpen.Should().BeFalse();
        vm.Chrome.Open("cables").Should().BeTrue();
        vm.Chrome.OpenSpaceId.Should().Be("cables");
        vm.Chrome.IsFlyoutOpen.Should().BeTrue();
        vm.Chrome.Open("inconnu").Should().BeFalse();
        vm.Chrome.OpenSpaceId.Should().Be("cables");
        vm.Chrome.Toggle("cables");
        vm.Chrome.OpenSpaceId.Should().BeNull("re-clic sur l'espace actif : fermeture");
        vm.Chrome.Toggle("plcs");
        vm.Chrome.Toggle("check");
        vm.Chrome.OpenSpaceId.Should().Be("check", "un autre espace remplace le premier");
        vm.Chrome.Close();
        vm.Chrome.Toggle("symbols");
        vm.Chrome.Flush();   // l'écriture du rail est regroupée
        var again = rig.Vm(interfaceMode: "epure");
        again.Chrome.OpenSpaceId.Should().Be("symbols", "mémorisé dans ui.json");
        again.Chrome.Close();
        again.Chrome.Flush();
        rig.Vm(interfaceMode: "epure").Chrome.OpenSpaceId.Should().BeNull();
    }

    [Fact]
    public void Space_command_toggles_through_the_registry()
    {
        using var rig = new Rig();
        var vm = rig.Vm(interfaceMode: "epure");
        vm.Registry.Find("window.space.toggle").Should().NotBeNull();
        vm.Registry.Execute("window.space.toggle", "reports").Should().BeTrue();
        vm.Chrome.OpenSpaceId.Should().Be("reports");
        vm.Registry.Execute("window.space.toggle", "reports");
        vm.Chrome.OpenSpaceId.Should().BeNull();
        vm.Registry.Execute("window.space.toggle", "inconnu");
        vm.Chrome.OpenSpaceId.Should().BeNull();
    }

    [Fact]
    public void First_launch_is_epure_without_touching_saved_layouts_and_a_saved_choice_is_kept()
    {
        using var rig = new Rig();
        var first = rig.Vm(interfaceMode: null);
        first.Chrome.IsFirstRun.Should().BeTrue();
        first.Chrome.IsEpure.Should().BeTrue();
        first.Chrome.SetMode(InterfaceMode.Classic);
        first.Chrome.IsFirstRun.Should().BeFalse();
        var second = rig.Vm(interfaceMode: null);
        second.Chrome.IsFirstRun.Should().BeFalse();
        second.Chrome.IsClassic.Should().BeTrue("choix mémorisé");
        File.Exists(Path.Combine(rig.UiDir, "ui.json")).Should().BeTrue();
    }

    [Fact]
    public void Unreadable_interface_values_fall_back_to_first_launch()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.UiDir);
        File.WriteAllText(Path.Combine(rig.UiDir, "ui.json"), "{ \"Interface\": \"futur\", \"RailSpace\": \"inconnu\" }");
        var vm = rig.Vm(interfaceMode: null);
        vm.Chrome.IsFirstRun.Should().BeTrue();
        vm.Chrome.IsEpure.Should().BeTrue();
        vm.Chrome.OpenSpaceId.Should().BeNull();
    }

    [Fact]
    public void Presets_epure_and_classic_exist_and_the_four_p17_presets_use_the_classic_chrome()
    {
        LayoutPresets.Find("epure")!.Interface.Should().Be(InterfaceMode.Epure);
        foreach (var id in new[] { "classic", "schematic", "layout", "verification", "wiring" }) LayoutPresets.Find(id)!.Interface.Should().Be(InterfaceMode.Classic, id);
        LayoutPresets.Xml("classic").Should().Be(LayoutPresets.Xml("schematic"), "Classique = disposition P17 par défaut");
        var epure = LayoutPresets.Xml("epure");
        foreach (var panel in Panels) epure.Should().Contain($"ContentId=\"{panel}\"");
        WorkspaceStore.CheckXml(epure).Should().BeNull();
    }

    // ---------- fenêtre ----------

    [Fact]
    public void First_launch_shows_one_44px_row_rail_and_no_panels_without_overflow_at_1366()
    {
        using var rig = new Rig();
        InWindow(rig, null, (vm, win) =>
        {
            vm.Chrome.IsEpure.Should().BeTrue();
            win.TopBar.EpureBar.Visibility.Should().Be(Visibility.Visible);
            win.TopBar.EpureBar.ActualHeight.Should().BeApproximately(44, 0.5);
            win.TopBar.ClassicRow1.Visibility.Should().Be(Visibility.Collapsed);
            win.TopBar.ClassicRow2.Visibility.Should().Be(Visibility.Collapsed);
            win.Status.Visibility.Should().Be(Visibility.Collapsed);
            win.Rail.Visibility.Should().Be(Visibility.Visible);
            win.Rail.ActualWidth.Should().BeApproximately(64, 0.5);
            win.Flyout.Visibility.Should().Be(Visibility.Collapsed, "panneau volant fermé au premier lancement");
            win.Rail.SpaceButtons.Should().HaveCount(9);
            Panels.Where(win.IsPanelShown).Should().BeEmpty("aucun panneau ancré en épuré");
            var bar = win.TopBar.EpureBar;
            foreach (var child in Descendants(bar).OfType<FrameworkElement>().Where(c => c.IsVisible && c.ActualWidth > 0 && c.Parent is Grid))
            {
                var b = child.TransformToAncestor(bar).TransformBounds(new Rect(child.RenderSize));
                b.Left.Should().BeGreaterOrEqualTo(-0.5, child.GetType().Name);
                b.Right.Should().BeLessOrEqualTo(bar.ActualWidth + 0.5, child.GetType().Name);
            }
            var tabs = Descendants(win.Dock).OfType<AvalonDock.Controls.LayoutDocumentPaneControl>().First();
            tabs.Tag.Should().Be("tabs-custom", "bande AvalonDock remplacée par les onglets discrets");
        });
    }

    [Fact]
    public void Top_bar_epure_content_search_undo_redo_settings_and_full_menu()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            var top = win.TopBar;
            top.EpureSearch.Command.Should().BeSameAs(vm.Cmd["tools.search"]);
            top.EpureSearchKey.Text.Should().Contain("Ctrl").And.Contain("K");
            top.EpureQuick.Children.OfType<Button>().Select(b => b.Tag).Should().Equal("edit.undo", "edit.redo");
            top.EpureSettings.Items.Count.Should().Be(1);
            var classic = MenuBuilder.BuildMenus(vm)[0].Items.Count;
            ((MenuItem)top.EpureMenu.Items[0]).Items.Count.Should().Be(classic, "le menu « ≡ » contient tous les menus classiques");
            top.EpureProjectName.Text.Should().NotBeNullOrWhiteSpace();
            top.EpureProject.ToolTip.ToString().Should().NotBeNullOrEmpty();
            // pastille : enregistré (vert) puis modifié (orange)
            ((SolidColorBrush)top.EpureState.Fill).Color.Should().Be(((SolidColorBrush)win.FindResource("Volt.Success")).Color);
            Run(vm, "folio.add");
            vm.IsModified.Should().BeTrue();
            ((SolidColorBrush)top.EpureState.Fill).Color.Should().Be(((SolidColorBrush)win.FindResource("Volt.Warning")).Color);
            top.EpureFolioName.Text.Should().Contain(vm.ActiveFolio!.Title);
        });
    }

    [Fact]
    public void Rail_click_opens_the_flyout_that_pushes_the_canvas_and_a_second_click_or_escape_closes_it()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            double before = win.DockFrame.ActualWidth;
            Click(win.Rail.SpaceButtons[0]);
            vm.Chrome.OpenSpaceId.Should().Be("project");
            win.Flyout.Visibility.Should().Be(Visibility.Visible);
            win.Flyout.ActualWidth.Should().BeApproximately(248, 0.5);
            (before - win.DockFrame.ActualWidth).Should().BeApproximately(248 + 8, 0.5, "le panneau pousse le canevas (largeur + écart de 8 px)");
            win.Rail.SpaceButtons[0].IsChecked.Should().BeTrue();
            win.Flyout.TileButtons.Should().HaveCount(4);
            win.Flyout.TileButtons.Select(b => b.Command).Should().OnlyContain(c => c != null);
            win.Flyout.ExplorerPanelInstance.Should().NotBeNull();
            win.Flyout.ExplorerPanelInstance!.ExplorerTabs.SelectedIndex.Should().Be((int)ExplorerView.Folios);

            Click(win.Rail.SpaceButtons[0]);
            vm.Chrome.OpenSpaceId.Should().BeNull();
            win.Flyout.Visibility.Should().Be(Visibility.Collapsed);
            win.Rail.SpaceButtons[0].IsChecked.Should().BeFalse();
            win.DockFrame.ActualWidth.Should().BeApproximately(before, 0.5);

            Click(win.Rail.SpaceButtons[8]);
            win.Flyout.DiagnosticsPanelInstance.Should().NotBeNull("l'espace Contrôle montre le centre de diagnostic");
            win.Flyout.TileButtons.Select(b => (string)b.Tag!).Should().HaveCount(2);
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(win), 0, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent };
            win.Flyout.RaiseEvent(escape);
            ThemeHotSwitchTests.Flush();
            vm.Chrome.OpenSpaceId.Should().BeNull("Échap ferme le panneau");
        });
    }

    [Fact]
    public void Each_space_shows_its_list_and_symbols_space_has_the_library_and_the_symbol_editor_tiles()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            Run(vm, "window.space.toggle", "symbols");
            win.Flyout.LibraryPanelInstance.Should().NotBeNull();
            win.Flyout.TileButtons.Should().HaveCount(3, "Nouveau symbole, Bases de symboles, Importer");
            win.Flyout.Tiles.Visibility.Should().Be(Visibility.Visible);
            foreach (var (id, view) in new[] { ("terminals", ExplorerView.Terminals), ("cables", ExplorerView.Cables), ("plcs", ExplorerView.Plcs) })
            {
                Run(vm, "window.space.toggle", id);
                win.Flyout.ExplorerPanelInstance!.ExplorerTabs.SelectedIndex.Should().Be((int)view, id);
                win.Flyout.TileButtons.Count.Should().Be(3, id);
            }
            foreach (var id in new[] { "layout", "reports" })
            {
                Run(vm, "window.space.toggle", id);
                win.Flyout.TileButtons.Should().NotBeEmpty(id);
                win.Flyout.TitleText.Should().NotBeNullOrWhiteSpace(id);
            }
        });
    }

    [Fact]
    public void Library_request_opens_the_symbols_space_in_epure()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            Run(vm, "symbol.insert");   // sans paramètre : demande d'affichage de la bibliothèque
            vm.Chrome.OpenSpaceId.Should().Be("symbols");
        });
    }

    [Fact]
    public void Classic_preset_restores_the_previous_layout_and_epure_preset_brings_the_rail_back()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            Run(vm, "window.workspace.preset", "classic");
            vm.Chrome.IsClassic.Should().BeTrue();
            win.Rail.Visibility.Should().Be(Visibility.Collapsed);
            win.Flyout.Visibility.Should().Be(Visibility.Collapsed);
            win.Status.Visibility.Should().Be(Visibility.Visible);
            win.TopBar.ClassicRow1.Visibility.Should().Be(Visibility.Visible);
            win.TopBar.EpureBar.Visibility.Should().Be(Visibility.Collapsed);
            win.DockFrame.Margin.Should().Be(new Thickness(0));
            new[] { "explorer", "properties", "library" }.Should().OnlyContain(p => win.IsPanelShown(p));
            Descendants(win.Dock).OfType<AvalonDock.Controls.LayoutDocumentPaneControl>().First().Tag.Should().Be("tabs-bottom");

            Run(vm, "window.workspace.preset", "epure");
            vm.Chrome.IsEpure.Should().BeTrue();
            win.Rail.Visibility.Should().Be(Visibility.Visible);
            win.Status.Visibility.Should().Be(Visibility.Collapsed);
            Panels.Where(win.IsPanelShown).Should().BeEmpty();
            Descendants(win.Dock).OfType<AvalonDock.Controls.LayoutDocumentPaneControl>().First().Tag.Should().Be("tabs-custom");

            Run(vm, "window.workspace.preset", "wiring");   // un préréglage P17 impose ses panneaux ancrés : habillage classique
            vm.Chrome.IsClassic.Should().BeTrue();
        });
    }

    [Fact]
    public void Panels_stay_reachable_in_epure_through_the_panel_commands()
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            Run(vm, "window.panel.properties");
            win.IsPanelShown("properties").Should().BeTrue();
            Run(vm, "window.panel.properties");
            win.IsPanelShown("properties").Should().BeFalse();
        });
    }

    [Fact]
    public void Bottom_left_overlay_shows_in_epure_only_and_its_buttons_use_the_existing_commands()
    {
        using var rig = new Rig();
        foreach (var (mode, expected) in new[] { ("epure", Visibility.Visible), ("classic", Visibility.Collapsed) })
            InWindow(rig, mode, (vm, win) =>
            {
                var host = Descendants(win.Dock).OfType<FolioHost>().First();
                host.StatusOverlay.Visibility.Should().Be(expected, mode);
                if (expected == Visibility.Collapsed) return;
                host.OverlayZoom.Text.Should().NotBeNullOrWhiteSpace();
                host.OverlayGrid.Command.Should().BeSameAs(vm.Cmd["view.grid.toggle"]);
                host.OverlaySnap.Command.Should().BeSameAs(vm.Cmd["view.snap.toggle"]);
                var grid = vm.Options.ShowGrid;
                Invoke(host.OverlayGrid);
                vm.Options.ShowGrid.Should().Be(!grid);
            });
    }

    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    [InlineData(ThemeMode.Monochrome)]
    [InlineData(ThemeMode.HighContrast)]
    public void Epure_chrome_uses_only_theme_tokens_in_the_four_themes(ThemeMode mode)
    {
        using var rig = new Rig();
        InWindow(rig, "epure", (vm, win) =>
        {
            ThemeHotSwitchTests.SetMode(vm, mode);
            Run(vm, "window.space.toggle", "project");
            Run(vm, "window.space.toggle", "reports");
            var stale = ThemeAudit.FindStaleBrushes(win, vm.Tokens);
            stale.Should().BeEmpty(ThemeHotSwitchTests.Summary(stale));
            // rail et tuiles lisibles : le texte du rail n'est jamais de la couleur de son fond
            var railFg = ((SolidColorBrush)win.Rail.SpaceButtons[1].Foreground).Color;
            railFg.Should().NotBe(((SolidColorBrush)win.FindResource("Volt.Bg")).Color);
        });
    }
}
