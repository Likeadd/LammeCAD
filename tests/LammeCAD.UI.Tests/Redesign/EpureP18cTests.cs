using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FluentAssertions;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.TestSupport;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Spec 19 (P18/c) : finitions du rendu épuré : onglets discrets, mini-barre d'actions, carte lisible, panneau Symboles, dock, barre supérieure, rail.</summary>
[Collection("MainWindow")]
public class EpureP18cTests
{
    private static MainViewModel Vm(Rig rig)
    {
        var vm = rig.Vm(new FakeUi { YesNoCancel = false }, interfaceMode: "epure");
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

    private static void InWindow(MainViewModel vm, Action<MainWindow> body) => StaHost.Run(() =>
    {
        var win = ThemeHotSwitchTests.Show(vm);
        try { body(win); return 0; }
        finally { win.Close(); }
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Descendants(c)) yield return x;
        }
    }

    private static FolioHost Host(MainWindow win) => Descendants(win.Dock).OfType<FolioHost>().First();

    private static void Flush() => ThemeHotSwitchTests.Flush();

    [Fact]
    public void Folio_tabs_are_discreet_pills_and_the_dock_tab_strip_and_frame_are_gone()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = Vm(rig);
            var win = ThemeHotSwitchTests.Show(vm);
            try
            {
            win.FolioTabs.Visibility.Should().Be(Visibility.Visible);
            win.FolioTabs.TabButtons.Should().HaveCount(1);
            win.FolioTabs.TabButtons[0].IsChecked.Should().BeTrue();
            var pane = Descendants(win.Dock).OfType<AvalonDock.Controls.LayoutDocumentPaneControl>().First();
            pane.BorderThickness.Should().Be(new Thickness(0), "aucun cadre autour de la zone CAO");
            Descendants(pane).OfType<AvalonDock.Controls.DocumentPaneTabPanel>().Should().OnlyContain(p => !p.IsVisible, "bande AvalonDock masquée");
            win.DockFrame.Clip.Should().NotBeNull("zone CAO en carte arrondie");

            vm.Registry.Execute("folio.add");
            Flush();
            win.FolioTabs.TabButtons.Should().HaveCount(2);
            win.FolioTabs.TabButtons[1].IsChecked.Should().BeTrue("le nouveau folio est actif");
            win.FolioTabs.TabButtons[0].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Flush();
            vm.ActiveFolio.Should().BeSameAs(vm.OpenFolios[0]);
            win.FolioTabs.TabButtons[0].IsChecked.Should().BeTrue();

            vm.Registry.Execute("view.interface.set", "classic");
            Flush();
            win.FolioTabs.Visibility.Should().Be(Visibility.Collapsed);
            }
            finally { win.Close(); }
            return 0;
        });
    }

    [Fact]
    public void Floating_mini_bar_holds_only_selection_actions_and_the_snap_options_live_in_the_overlay()
    {
        ContextToolbarCatalog.ForFloating("select").Should().Equal("edit.rotate", "edit.mirror", "edit.duplicate", "edit.delete", "macro.create");
        ContextToolbarCatalog.ForFloating("draw.wire").Should().NotContain("view.grid.toggle").And.NotContain("view.snap.toggle");
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Symbol(vm);
        InWindow(vm, win =>
        {
            var host = Host(win);
            vm.ActiveFolio!.Selection.Set(new[] { s.Id });
            Flush();
            host.MiniBar.Floating.Should().BeTrue();
            host.MiniBar.CommandIds.Should().Equal("edit.rotate", "edit.mirror", "edit.duplicate", "edit.delete", "macro.create");
            host.MiniBar.GridSnapBox.Parent.Should().BeNull("aucune case Grille / Objets dans la mini-barre");
            var before = vm.ObjectSnapEnabled;
            host.OverlayObjects.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Flush();
            vm.ObjectSnapEnabled.Should().Be(!before);
            host.OverlayObjectsText.Text.Should().NotBeNullOrWhiteSpace();
        });
    }

    [Fact]
    public void Card_has_a_readable_title_french_labels_above_borderless_fields_and_checkboxes_for_booleans()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        var s = Symbol(vm);
        InWindow(vm, win =>
        {
            vm.ActiveFolio!.Selection.Set(new[] { s.Id });
            Flush();
            var card = Host(win).PropertyCardView;
            card.HeaderText.Should().StartWith("-K1 · ").And.NotContain("iec.");
            card.ShownRows.Select(PropertyCard.LabelOf).Should().NotContain("Tag").And.Contain("Repère");
            var fields = Descendants(card).OfType<TextBox>().ToList();
            fields.Should().NotBeEmpty().And.OnlyContain(f => f.Height == 30);
            Descendants(card).OfType<TextBlock>().Select(t => t.Text).Should().NotContain(new[] { "false", "true" });
            var bools = card.ShownRows.Where(PropertyCard.IsBoolean).ToList();
            bools.Should().NotBeEmpty("« Repère verrouillé » est un booléen");
            Descendants(card).OfType<CheckBox>().Should().HaveCount(bools.Count);
            fields.Select(f => f.DataContext).Should().NotContain(bools);
            var row = bools[0];
            var box = Descendants(card).OfType<CheckBox>().First();
            box.IsChecked = !box.IsChecked;
            box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Flush();
            row.Text.Should().BeOneOf("true", "false");
        });
    }

    [Fact]
    public void Symbols_flyout_has_a_hint_an_icon_no_horizontal_bar_and_airy_rows()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        InWindow(vm, win =>
        {
            vm.Chrome.Open("symbols");
            Flush();
            var lib = win.Flyout.LibraryPanelInstance!;
            lib.SearchHint.Visibility.Should().Be(Visibility.Visible);
            lib.SearchHint.Text.Should().Be("Rechercher un symbole…");
            lib.SearchIcon.Data.Should().NotBeNull("icône loupe");
            lib.LibSearch.BorderThickness.Should().Be(new Thickness(0));
            ScrollViewer.GetHorizontalScrollBarVisibility(lib.LibTree).Should().Be(ScrollBarVisibility.Disabled);
            ((Style)lib.LibTree.ItemContainerStyle).Setters.OfType<Setter>().Should().Contain(x => x.Property == FrameworkElement.MinHeightProperty && (double)x.Value == 28);
            lib.LibSearch.Text = "a";
            Flush();
            lib.SearchHint.Visibility.Should().Be(Visibility.Collapsed);
        });
    }

    [Fact]
    public void Dock_buttons_are_48_by_44_with_20px_icons_a_name_and_the_registry_shortcut_in_the_tooltip()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        InWindow(vm, win =>
        {
            var dock = Host(win).Dock;
            dock.Add.Content.Should().BeOfType<System.Windows.Shapes.Path>().Which.Data.Should().NotBeNull("icône « + »");
            foreach (var (button, id) in dock.ToolButtons.Zip(vm.Chrome.DockTools))
            {
                button.Width.Should().Be(48, id);
                button.Height.Should().Be(44, id);
                ((FrameworkElement)button.Content).Width.Should().Be(20, id);
                var sc = LammeCAD.Application.Commands.ShortcutRules.Display(vm.Registry.ShortcutOf(id));
                ((string)button.Tag).Should().NotBeNullOrWhiteSpace("nom court de l'outil : " + id);
                ((string)button.ToolTip).Should().EndWith(sc == null ? MenuBuilder.PlainName(vm.Registry.Title(id)).Replace("…", "") : $"({sc})", "le raccourci vient du registre : " + id);
            }
        });
    }

    [Fact]
    public void Top_bar_search_has_a_magnifier_and_the_prompt_and_a_disabled_button_is_an_icon_alone()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        InWindow(vm, win =>
        {
            var top = win.TopBar;
            top.EpureSearchText.Text.Should().Be("Que voulez-vous faire ?");
            top.EpureSearchIcon.Data.Should().NotBeNull("icône loupe");
            var redo = top.EpureQuick.Children.OfType<Button>().Single(b => (string)b.Tag == "edit.redo");
            redo.IsEnabled.Should().BeFalse();
            var border = Descendants(redo).OfType<Border>().First();
            ((SolidColorBrush)border.Background).Color.A.Should().Be(0, "pas de fond");
            ((SolidColorBrush)border.BorderBrush).Color.A.Should().Be(0, "pas de cadre");
        });
    }

    [Fact]
    public void Active_rail_space_is_a_surface_pill_with_text_colour_and_icons_are_20px()
    {
        using var rig = new Rig();
        var vm = Vm(rig);
        InWindow(vm, win =>
        {
            vm.Chrome.Open("project");
            Flush();
            var active = win.Rail.SpaceButtons[0];
            active.IsChecked.Should().BeTrue();
            ((SolidColorBrush)active.Foreground).Color.Should().Be(((SolidColorBrush)win.FindResource("Volt.Text")).Color);
            var bd = Descendants(active).OfType<Border>().First();
            ((SolidColorBrush)bd.Background).Color.Should().Be(((SolidColorBrush)win.FindResource("Volt.Surface")).Color);
            ((FrameworkElement)active.Content).Width.Should().Be(20);
        });
    }
}
