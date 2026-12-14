using LammeCAD.Application.Appearance;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AvalonDock.Layout;
using AvalonDock.Layout.Serialization;
using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Infrastructure.Libraries;
using LammeCAD.Rendering;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Theory ignorée (skip réel xUnit, résolu à la découverte) quand aucun rendu WPF utilisable n'est disponible (pas de session interactive).</summary>
public sealed class ScreenTheoryAttribute : TheoryAttribute
{
    private static readonly Lazy<string?> Reason = new(Probe);

    public ScreenTheoryAttribute() { if (Reason.Value is { } r) Skip = r; }

    private static string? Probe()
    {
        if (!Environment.UserInteractive) return "Aucune session Windows interactive (Environment.UserInteractive = false) : rendu WPF indisponible.";
        bool ok = false; Exception? error = null;
        var th = new Thread(() =>
        {
            try
            {
                var visual = new System.Windows.Shapes.Rectangle { Width = 32, Height = 32, Fill = Brushes.Red };
                var root = new Grid { Width = 64, Height = 64, Background = Brushes.White };
                root.Children.Add(visual);
                root.Measure(new Size(64, 64)); root.Arrange(new Rect(0, 0, 64, 64)); root.UpdateLayout();
                var bmp = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(root);
                var px = new byte[64 * 64 * 4];
                bmp.CopyPixels(px, 64 * 4, 0);
                ok = px.Chunk(4).Select(p => (p[0], p[1], p[2])).Distinct().Count() > 1;
            }
            catch (Exception ex) { error = ex; }
        }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.STA); th.Start();
        if (!th.Join(TimeSpan.FromSeconds(15))) return "Sonde de rendu WPF sans réponse (15 s) : aucun écran utilisable.";
        if (error != null) return "Sonde de rendu WPF en échec : " + error.Message;
        return ok ? null : "Rendu WPF uniforme (aucun écran utilisable) : capture hors écran impossible.";
    }
}

/// <summary>Spec 12 : disposition de la fenêtre principale (barres d'outils, panneaux ancrés, historique, barre d'état) et captures hors écran (U4).</summary>
[Collection("MainWindow")]
public class MainLayoutTests
{
    /// <summary>Icône dessinée par nous : une grille de 16 (Viewbox) contenant au moins un tracé vectoriel.</summary>
    private static bool HasVectorIcon(System.Windows.Controls.Button b) =>
        b.Content is System.Windows.Controls.Viewbox { Child: System.Windows.Controls.Canvas canvas } && canvas.Children.OfType<System.Windows.Shapes.Path>().Any();

    private static T OnSta<T>(Func<T> f)
    {
        return StaHost.Run(f);
    }

    private static void Flush()
    {
        // jusqu à ApplicationIdle : AvalonDock crée le contenu des panneaux de façon différée (le démarrage différé de la fenêtre est sans effet avec les doublures du Rig)
        for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    [Fact]
    public void U2_Every_toolbar_button_is_a_registry_command_with_a_vector_icon_and_a_tooltip()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        MenuBuilder.ToolbarIds.Should().OnlyContain(id => vm.Registry.Find(id) != null, "uniquement des commandes existantes");
        OnSta(() =>
        {
            var icons = new ResourceDictionary { Source = new Uri("pack://application:,,,/LammeCAD;component/Themes/Icons.xaml", UriKind.Absolute) };
            foreach (var id in MenuBuilder.ToolbarIds) icons.Contains(MenuBuilder.IconKey(id)).Should().BeTrue("icône " + id);
            foreach (var bar in new[] { MenuBuilder.BuildFileToolbar(vm), MenuBuilder.BuildDrawToolbar(vm) })
            {
                var buttons = bar.OfType<Button>().ToList();
                buttons.Should().NotBeEmpty();
                buttons.Should().OnlyContain(b => HasVectorIcon(b) && b.ToolTip is string && b.Command != null);
                bar.First().Should().NotBeOfType<Separator>();
                bar.Last().Should().NotBeOfType<Separator>();
            }
            return 0;
        });
    }

    [Fact]
    public void History_lists_undo_steps_and_double_click_goes_back_to_a_step()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.History.Rows.Should().BeEmpty();
        for (int i = 0; i < 3; i++) vm.Registry.Execute("folio.add");
        vm.History.Rows.Select(r => r.Number).Should().Equal(1, 2, 3);
        vm.History.Rows.Should().OnlyContain(r => r.Action.Length > 0);
        vm.Folios.Should().HaveCount(4);
        vm.History.UndoTo(1).Should().BeTrue();
        vm.Folios.Should().HaveCount(2);
        vm.History.Rows.Should().HaveCount(1);
        vm.History.UndoTo(5).Should().BeFalse();
    }

    [Fact]
    public void Explorer_filter_restricts_the_folio_list_without_touching_the_document_tabs()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.Registry.Execute("folio.add");
        vm.FolioListView.Cast<object>().Count().Should().Be(2);
        vm.ExplorerFilter = vm.Folios[1].Title;
        vm.FolioListView.Cast<object>().Count().Should().Be(1);
        vm.Folios.Should().HaveCount(2);
        vm.ExplorerFilter = "";
        vm.FolioListView.Cast<object>().Count().Should().Be(2);
    }

    [Fact]
    public void Status_bar_data_follows_path_and_selection()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        vm.ProjectPathText.Should().NotBeNullOrEmpty();
        vm.SelectionText.Should().Contain("0");
        vm.ActiveFolio!.Selection.Set(new[] { EntityId.New(), EntityId.New() });
        vm.SelectionText.Should().Contain("2");
    }

    private static MainWindow Show(MainViewModel vm, int w, int h)
    {
        var win = new MainWindow(vm, null)
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = w, Height = h,
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0,
        };
        win.Show();
        Flush();
        return win;
    }

    [Fact]
    public void Tile_puts_each_open_sheet_in_its_own_pane_and_grouping_brings_them_back_as_tabs()
    {
        using var rig = new Rig();
        var r = OnSta(() =>
        {
            var vm = rig.Vm();   // créé sur le fil STA : ses collections sont liées à ce répartiteur
            vm.Registry.Execute("folio.add");
            vm.Registry.Execute("folio.add");
            foreach (var f in vm.Folios) vm.ActiveFolio = f;
            int open = vm.OpenFolios.Count;
            var win = Show(vm, 1366, 768);
            vm.ActiveFolio = vm.OpenFolios[1];   // état stable avant la disposition (l'ouverture de la fenêtre active son premier document)
            Flush();
            var active = vm.ActiveFolio;
            int Panes() => win.Dock.Layout.Descendents().OfType<LayoutDocumentPane>().Count(p => p.ChildrenCount > 0);
            bool tiledOk = vm.Registry.Execute("window.tile");
            Flush();
            int t = Panes();
            bool groupedOk = vm.Registry.Execute("window.cascade");
            Flush();
            int g = Panes();
            bool kept = ReferenceEquals(vm.ActiveFolio, active) && ReferenceEquals(win.Dock.ActiveContent, active);
            vm.Registry.Execute("view.interface.set", "classic");
            vm.Registry.Execute("view.toolbar.toggle");
            Flush();
            var tb = win.MainToolBar.Visibility;
            vm.Registry.Execute("view.toolbar.toggle");
            vm.Registry.Execute("view.interface.set", "epure");
            var first = vm.Doc.Folios.OrderBy(f => f.Number).First();
            bool switched = vm.Registry.Execute("window.switch.sheet", first.Number) && vm.ActiveFolio!.FolioId == first.Id;
            Flush();
            win.Close();
            Keyboard.ClearFocus();   // fil STA partagé : ne pas laisser le focus clavier sur un canevas de la fenêtre fermée
            return (open, tiledOk, t, groupedOk, g, kept, tb, switched);
        });
        r.open.Should().BeGreaterThanOrEqualTo(3);
        r.tiledOk.Should().BeTrue();
        r.t.Should().Be(r.open);
        r.groupedOk.Should().BeTrue();
        r.g.Should().Be(1);
        r.kept.Should().BeTrue("le folio actif reste actif après mosaïque puis regroupement");
        r.tb.Should().Be(Visibility.Collapsed);
        r.switched.Should().BeTrue();
    }

    [Fact]
    public void U3_Serialized_dock_layout_contains_the_five_panels_with_the_expected_placement()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var xml = OnSta(() =>
        {
            var win = Show(vm, 1366, 768);
            var sw = new StringWriter();
            new XmlLayoutSerializer(win.Dock).Serialize(sw);
            win.Close();
            return sw.ToString();
        });
        foreach (var id in new[] { "explorer", "history", "properties", "library", "preview" }) xml.Should().Contain($"ContentId=\"{id}\"");
        int Pos(string id) => xml.IndexOf($"ContentId=\"{id}\"", StringComparison.Ordinal);
        Pos("explorer").Should().BeLessThan(Pos("properties"), "explorateur à gauche, propriétés à droite");
        Pos("properties").Should().BeLessThan(Pos("library"));
        Pos("library").Should().BeLessThan(Pos("preview"));
    }

    [Fact]
    public void Explorer_tabs_sit_on_the_left_and_the_top_bar_shows_the_quick_actions()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var (placement, quick, domains) = OnSta(() =>
        {
            var win = Show(vm, 1366, 768);
            var r = (win.ExplorerTabs.TabStripPlacement, win.MainToolBar.Items.OfType<Button>().Count(), win.TopBar.DomainButtons.Count);
            win.Close();
            return r;
        });
        placement.Should().Be(Dock.Left);
        quick.Should().Be(6, "enregistrer, annuler, rétablir, ouvrir, imprimer, zoom ajusté");
        domains.Should().Be(9);
    }

    [Fact]
    public void Folio_document_tabs_sit_below_the_canvas()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        var (tabsRow, contentRow) = OnSta(() =>
        {
            var win = Show(vm, 1366, 768);
            var pane = Descendants(win.Dock).OfType<AvalonDock.Controls.LayoutDocumentPaneControl>().First();
            DependencyObject? d = pane.Template.FindName("HeaderPanel", pane) as DependencyObject;
            while (d != null && VisualTreeHelper.GetParent(d) is { } p && p is not Grid { RowDefinitions.Count: 2 }) d = p;
            var r = (Grid.GetRow((UIElement)d!), Grid.GetRow(Descendants(pane).OfType<ContentPresenter>().First(c => c.Name == "PART_SelectedContentHost")));
            win.Close();
            return r;
        });
        tabsRow.Should().Be(1);
        contentRow.Should().Be(0);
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

    private static string ShotDirectory() => Path.Combine(RealSymbols.Root(), "artifacts", "ui-shots");

    /// <summary>
    /// U4 : rendu hors écran de MainWindow (fenêtre sans bordure affichée sans activation, puis RenderTargetBitmap du contenu), 2 tailles x 2 thèmes.
    /// Projet de démonstration : symboles réels de assets/symbols posés par l'outil du registre (bobine, contacts) et bibliothèque réelle chargée.
    /// </summary>
    [ScreenTheory]
    [InlineData(1366, 768, ThemeMode.Light, "light")]
    [InlineData(1366, 768, ThemeMode.Dark, "dark")]
    [InlineData(1920, 1080, ThemeMode.Light, "light")]
    [InlineData(1920, 1080, ThemeMode.Dark, "dark")]
    public void U4_Offscreen_screenshots_of_the_main_window(int w, int h, ThemeMode mode, string themeName)
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi { YesNoCancel = false });   // projet modifié : la fermeture de la fenêtre abandonne les changements
        var vlib = Path.Combine(rig.Root, "shots.vlib");
        LibraryBuilder.Build(Path.Combine(RealSymbols.Root(), "assets"), vlib);
        var catalog = new SqliteSymbolCatalog(vlib);
        vm.UseCatalog(catalog);
        vm.Library.SetCatalog(catalog);
        var f = vm.Folios[0];
        Place(vm, f, RealSymbols.Coil, 60, 80);
        Place(vm, f, RealSymbols.ContactNo, 120, 80);
        Place(vm, f, RealSymbols.ContactNc, 160, 80);
        Place(vm, f, RealSymbols.Power3P, 60, 150);
        vm.ActiveFolio = f;
        f.PointerMove(new Point2(100, 100), ModifierKeys.None);
        while (vm.ThemeSetting != mode) vm.Registry.Execute("view.theme.toggle");
        vm.Library.SelectedKey = RealSymbols.Coil;
        foreach (var c in vm.Library.Categories) c.IsExpanded = true;

        var png = OnSta(() =>
        {
            var win = Show(vm, w, h);
            win.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            win.UpdateLayout();
            var root = (FrameworkElement)win.Content;
            root.Measure(new Size(w, h)); root.Arrange(new Rect(0, 0, w, h)); root.UpdateLayout();
            Flush();
            var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            win.Close();
            return ms.ToArray();
        });
        Directory.CreateDirectory(ShotDirectory());
        File.WriteAllBytes(Path.Combine(ShotDirectory(), $"main-{w}x{h}-{themeName}.png"), png);
        using var decoded = SkiaSharp.SKBitmap.Decode(png);
        (decoded.Width, decoded.Height).Should().Be((w, h));
        var colors = new HashSet<SkiaSharp.SKColor>();
        for (int y = 0; y < h; y += 7) for (int x = 0; x < w; x += 7) colors.Add(decoded.GetPixel(x, y));
        colors.Count.Should().BeGreaterThan(8, "le rendu n'est pas un aplat");
    }

    private static void Place(MainViewModel vm, FolioViewModel folio, string key, double x, double y)
    {
        vm.ActiveFolio = folio;
        vm.Registry.Execute("symbol.insert", key);
        var p = new Point2(x, y);
        folio.PointerMove(p, ModifierKeys.None);
        folio.PointerDown(p, ModifierKeys.None);
        folio.PointerUp(p, ModifierKeys.None);
        folio.ExitTool();
    }
}
