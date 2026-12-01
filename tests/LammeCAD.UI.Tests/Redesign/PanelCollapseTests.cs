using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvalonDock.Controls;
using AvalonDock.Layout;
using FluentAssertions;
using LammeCAD.UI.ViewModels;
using LammeCAD.UI.Workspaces;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>P26 : masquage rapide d'un panneau seul dans son volet (repli à l'écran, modèle AvalonDock intact, sérialisé comme un masquage réel).</summary>
[Collection("MainWindow")]
public class PanelCollapseTests
{
    private static void InWindow(Action<MainViewModel, MainWindow> body)
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = rig.Vm(new FakeUi { YesNoCancel = false });
            var win = ThemeHotSwitchTests.Show(vm);
            try { body(vm, win); return 0; }
            finally { win.Close(); }
        });
    }

    private static void Run(MainViewModel vm, string id)
    {
        vm.Registry.Execute(id).Should().BeTrue("commande " + id);
        ThemeHotSwitchTests.Flush();
    }

    private static LayoutAnchorable Panel(MainWindow win, string id) => win.Dock.Layout.Descendents().OfType<LayoutAnchorable>().Single(a => a.ContentId == id);

    private static IEnumerable<T> Descendants<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) yield return t;
            foreach (var x in Descendants<T>(c)) yield return x;
        }
    }

    private static FrameworkElement Control(MainWindow win, ILayoutElement model) =>
        Descendants<FrameworkElement>(win.Dock.LayoutRootPanel).Where(e => e is ILayoutControl lc && ReferenceEquals(lc.Model, model)).Prepend(win.Dock.LayoutRootPanel).First(e => ReferenceEquals(((ILayoutControl)e).Model, model));

    /// <summary>Lignes et colonnes de toutes les grilles d'AvalonDock, dans l'ordre (taille / minimum).</summary>
    private static string Grids(MainWindow win) => string.Join(" | ", Descendants<Grid>(win.Dock.LayoutRootPanel).Prepend(win.Dock.LayoutRootPanel).Where(g => g is ILayoutControl)
        .Select(g => string.Join(",", g.ColumnDefinitions.Select(c => c.Width + "/" + c.MinWidth).Concat(g.RowDefinitions.Select(r => r.Height + "/" + r.MinHeight)))));

    private static int VisibleSplitters(MainWindow win) => Descendants<LayoutGridResizerControl>(win.Dock.LayoutRootPanel).Count(r => r.IsVisible && r.ActualWidth > 0 && r.ActualHeight > 0);

    [Fact]
    public void Toggling_a_lone_panel_collapses_its_pane_without_touching_the_model_and_restores_it_exactly()
    {
        InWindow((vm, win) =>
        {
            var library = Panel(win, "library");
            var pane = (LayoutAnchorablePane)library.Parent!;
            var properties = Control(win, Panel(win, "properties").Parent!);
            var grids = Grids(win);
            int splitters = VisibleSplitters(win);
            double before = properties.ActualHeight;

            Run(vm, "window.panel.library");
            win.IsPanelShown("library").Should().BeFalse();
            library.IsHidden.Should().BeFalse("le modèle n'est pas touché");
            library.Parent.Should().BeSameAs(pane);
            var control = Control(win, pane);
            control.Visibility.Should().Be(Visibility.Collapsed);
            control.ActualHeight.Should().Be(0);
            ((FrameworkElement)library.Content).IsVisible.Should().BeFalse();
            properties.ActualHeight.Should().BeGreaterThan(before, "les volets voisins reprennent la place");
            VisibleSplitters(win).Should().Be(splitters - 1, "un seul séparateur reste entre les deux volets voisins");

            Run(vm, "window.panel.library");
            win.IsPanelShown("library").Should().BeTrue();
            control.Visibility.Should().Be(Visibility.Visible);
            Grids(win).Should().Be(grids, "lignes, colonnes et minimums sont rétablis à l'identique");
            VisibleSplitters(win).Should().Be(splitters);
            properties.ActualHeight.Should().BeApproximately(before, 1);
        });
    }

    /// <summary>Disposition sans les horodatages d'activation (à la seconde près).</summary>
    private static string Stamp(string xml) => System.Text.RegularExpressions.Regex.Replace(xml, " LastActivationTimeStamp=\"[^\"]*\"", "");

    [Fact]
    public void A_collapsed_pane_matches_avalondock_hiding_on_screen_and_in_the_saved_layout()
    {
        InWindow((vm, win) =>
        {
            var library = Panel(win, "library");
            library.Hide();
            ThemeHotSwitchTests.Flush();
            var hiddenGrids = Grids(win);
            var hiddenXml = Stamp(win.CaptureLayout());
            library.Show();
            ThemeHotSwitchTests.Flush();

            Run(vm, "window.panel.library");
            Grids(win).Should().Be(hiddenGrids, "le repli donne à l'écran la même grille qu'un masquage AvalonDock");
            var xml = Stamp(win.CaptureLayout());
            xml.Should().Be(hiddenXml, "un panneau replié est enregistré comme un panneau masqué");
            win.IsPanelShown("library").Should().BeFalse("la capture ne montre pas le panneau");
            Run(vm, "window.panel.library");
            win.IsPanelShown("library").Should().BeTrue();
        });
    }

    [Fact]
    public void A_collapsed_pane_stays_collapsed_when_avalondock_rebuilds_its_grid()
    {
        InWindow((vm, win) =>
        {
            var library = Panel(win, "library");
            var height = ((LayoutAnchorablePane)library.Parent!).DockHeight;
            Run(vm, "window.panel.library");
            var collapsed = Grids(win);
            // redimensionnement d'un voisin (ce que fait un séparateur) : AvalonDock reconstruit les lignes de la grille
            ((LayoutAnchorablePane)Panel(win, "properties").Parent!).DockHeight = new GridLength(2, GridUnitType.Star);
            ThemeHotSwitchTests.Flush();
            win.IsPanelShown("library").Should().BeFalse();
            Control(win, library.Parent!).ActualHeight.Should().Be(0);
            Grids(win).Should().NotBe(collapsed).And.Contain("0/0");
            ((LayoutAnchorablePane)library.Parent!).DockHeight.Should().Be(height, "la taille du volet replié est conservée");
            Run(vm, "window.panel.library");
            Control(win, library.Parent!).ActualHeight.Should().BeGreaterThan(0);
        });
    }

    [Fact]
    public void Collapsing_every_pane_of_a_group_collapses_the_group_and_its_splitter()
    {
        InWindow((vm, win) =>
        {
            var group = Panel(win, "library").Parent!.Parent!;
            var grids = Grids(win);
            int splitters = VisibleSplitters(win);
            foreach (var id in new[] { "properties", "library", "preview" }) Run(vm, "window.panel." + id);
            var control = Control(win, group);
            control.Visibility.Should().Be(Visibility.Collapsed);
            control.ActualWidth.Should().Be(0);
            VisibleSplitters(win).Should().Be(splitters - 3, "les deux séparateurs internes et celui de la colonne disparaissent");
            foreach (var id in new[] { "preview", "properties", "library" }) Run(vm, "window.panel." + id);
            Grids(win).Should().Be(grids);
            VisibleSplitters(win).Should().Be(splitters);
        });
    }

    [Fact]
    public void Shared_panes_floating_panels_and_loaded_layouts_keep_the_avalondock_behaviour()
    {
        InWindow((vm, win) =>
        {
            // onglet d'un volet partagé : masquage AvalonDock (le volet reste visible)
            Panel(win, "layers").IsSelected = true;
            Run(vm, "window.panel.layers");
            Panel(win, "layers").IsHidden.Should().BeTrue();
            win.Collapse.Collapsed.Should().BeEmpty();
            Run(vm, "window.panel.layers");
            win.IsPanelShown("layers").Should().BeTrue();

            // un préréglage chargé remplace l'état replié
            Run(vm, "window.panel.library");
            win.Collapse.Collapsed.Should().HaveCount(1);
            win.ApplyLayout(LayoutPresets.Xml("classic")).Should().BeNull();
            ThemeHotSwitchTests.Flush();
            win.Collapse.Collapsed.Should().BeEmpty();
            win.IsPanelShown("library").Should().BeTrue("la disposition classique montre la bibliothèque");
            Descendants<FrameworkElement>(win.Dock.LayoutRootPanel).Count(e => e.Visibility == Visibility.Collapsed && e is ILayoutControl or LayoutGridResizerControl
                && System.Windows.DependencyPropertyHelper.GetValueSource(e, UIElement.VisibilityProperty).BaseValueSource == BaseValueSource.Local).Should().Be(0);
        });
    }

    /// <summary>Disposition enregistrée masquant la bibliothèque (masquage AvalonDock réel), puis chargée.</summary>
    private static string LayoutHiding(MainWindow win, string id)
    {
        var panel = Panel(win, id);
        panel.Hide();
        ThemeHotSwitchTests.Flush();
        var xml = win.CaptureLayout();
        panel.Show();
        ThemeHotSwitchTests.Flush();
        return xml;
    }

    [Fact]
    public void A_panel_hidden_by_a_loaded_layout_is_preloaded_as_collapsed_and_saved_as_hidden()
    {
        InWindow((vm, win) =>
        {
            var xml = LayoutHiding(win, "library");
            win.ApplyLayout(xml).Should().BeNull();
            ThemeHotSwitchTests.Flush();   // préchargement à l'inactivité
            win.IsPanelShown("library").Should().BeFalse();
            Panel(win, "library").IsHidden.Should().BeFalse("le panneau est préchargé puis replié");
            win.Collapse.Collapsed.Should().ContainSingle();
            ((FrameworkElement)Panel(win, "library").Content).IsLoaded.Should().BeTrue("le contenu est déjà créé et mesuré");
            string Anon(string x) => System.Text.RegularExpressions.Regex.Replace(Stamp(x), " (Previous)?(Container)?Id=\"[0-9a-f-]{36}\"", "");   // identifiants de volets : aléatoires, écrits seulement pour les volets référencés
            Anon(win.CaptureLayout()).Should().Be(Anon(xml), "la disposition enregistrée est celle du masquage réel");
            Panel(win, "library").IsHidden.Should().BeTrue();
            Run(vm, "window.panel.library");
            win.IsPanelShown("library").Should().BeTrue();
        });
    }

    [ReleaseFact]
    [Trait("Category", "Perf")]
    public void First_opening_of_a_panel_hidden_by_a_loaded_layout_takes_under_50_ms()
    {
        InWindow((vm, win) =>
        {
            var xml = LayoutHiding(win, "library");
            double best = double.MaxValue;
            for (int run = 0; run < 3; run++)   // meilleur de 3 : insensible à une pause de la machine
            {
                win.ApplyLayout(xml).Should().BeNull();
                ThemeHotSwitchTests.Flush();
                win.IsPanelShown("library").Should().BeFalse();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                vm.Registry.Execute("window.panel.library");
                ThemeHotSwitchTests.Flush();
                best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
                win.IsPanelShown("library").Should().BeTrue();
            }
            best.Should().BeLessThan(50, "première ouverture après chargement d'une disposition masquant le panneau");
        });
    }

    [Fact]
    public void A_collapsed_panel_joined_by_another_panel_is_hidden_for_real()
    {
        InWindow((vm, win) =>
        {
            var library = Panel(win, "library");
            var pane = (LayoutAnchorablePane)library.Parent!;
            Run(vm, "window.panel.library");
            var explorer = Panel(win, "explorer");
            pane.Children.Add(explorer);   // glisser d'un autre panneau dans le volet
            ThemeHotSwitchTests.Flush();
            win.IsPanelShown("library").Should().BeFalse("le panneau masqué par l'utilisateur ne réapparaît pas");
            library.IsHidden.Should().BeTrue();
            win.IsPanelShown("explorer").Should().BeTrue();
            Control(win, pane).Visibility.Should().Be(Visibility.Visible);
            Control(win, pane).ActualHeight.Should().BeGreaterThan(0);
        });
    }
}
