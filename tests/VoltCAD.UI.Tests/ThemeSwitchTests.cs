using VoltCAD.Application.Appearance;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FluentAssertions;
using VoltCAD.TestSupport;
using VoltCAD.UI.ViewModels;
using Xunit;

namespace VoltCAD.UI.Tests;

/// <summary>Bascule de thème à chaud : menus, barres d'outils, barre d'état et panneau Calques suivent le thème (cycle complet).</summary>
[Collection("MainWindow")]
public class ThemeSwitchTests
{
    private static T OnSta<T>(Func<T> f)
    {
        return StaHost.Run(f);
    }

    private static void Flush()
    {
        for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static MainWindow Show(MainViewModel vm)
    {
        var win = new MainWindow(vm, null)
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = 1366, Height = 768,
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0,
        };
        win.Show();
        Flush();
        return win;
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

    private static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static double Luma(Brush? b) => b is SolidColorBrush s ? Luma(s.Color) : -1;

    private static Color AppColor(object key) => ((SolidColorBrush)System.Windows.Application.Current.Resources[key]).Color;

    private static double ExpectedChromeLuma(ThemeMode m) => Luma(AppColor(System.Windows.SystemColors.MenuBrushKey));

    /// <summary>Luminance moyenne du rendu de la zone occupée par <paramref name="e"/> (échantillonnage en grille, hors bords).</summary>
    private static double RenderedLuma(FrameworkElement root, FrameworkElement e, Rect? area = null)
    {
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        var stride = bmp.PixelWidth * 4;
        var px = new byte[stride * bmp.PixelHeight];
        bmp.CopyPixels(px, stride, 0);
        var r = e.TransformToAncestor(root).TransformBounds(area ?? new Rect(0, 0, e.ActualWidth, e.ActualHeight));
        double sum = 0; int n = 0;
        for (double y = r.Top + 2; y < r.Bottom - 2 && y < bmp.PixelHeight; y += 3)
            for (double x = r.Left + 2; x < r.Right - 2 && x < bmp.PixelWidth; x += 3)
            {
                int o = (int)y * stride + (int)x * 4;
                sum += Luma(Color.FromRgb(px[o + 2], px[o + 1], px[o])); n++;
            }
        n.Should().BeGreaterThan(0, "zone non vide : " + e.Name);
        return sum / n;
    }

    private static FrameworkElement[] Zones(MainWindow w) => new FrameworkElement[] { w.MainMenu, w.MainToolBar, w.DrawToolBar, w.MainStatusBar, w.LayersList };

    /// <summary>Bandeau (titre / onglets) du panneau AvalonDock qui héberge LayersList : rectangle du panneau hors contenu (thème AvalonDock).</summary>
    private static (FrameworkElement Pane, Rect Area) LayersHeaderStrip(MainWindow w)
    {
        DependencyObject? d = w.LayersList;
        while (d != null && d is not AvalonDock.Controls.LayoutAnchorablePaneControl) d = VisualTreeHelper.GetParent(d);
        var pane = (FrameworkElement)d!;
        var top = w.LayersList.TransformToAncestor(pane).Transform(new Point(0, 0)).Y;
        var area = top > 6 ? new Rect(0, 0, pane.ActualWidth, top) : new Rect(0, top + w.LayersList.ActualHeight, pane.ActualWidth, pane.ActualHeight - top - w.LayersList.ActualHeight);
        return (pane, area);
    }

    private static void ToggleTo(MainViewModel vm, ThemeMode target)
    {
        while (vm.ThemeSetting != target) vm.Registry.Execute("view.theme.toggle");
    }

    // Light -> Dark -> HighContrast -> System(Light sur l'hôte de test) -> Light : propriétés WPF de chaque élément.
    [Fact]
    public void Live_switch_repaints_every_chrome_element_through_the_full_cycle_properties()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        while (vm.ThemeSetting != ThemeMode.Light) vm.Registry.Execute("view.theme.toggle");
        OnSta(() =>
        {
            var win = Show(vm);
            win.LayersPane.IsActive = true;
            Flush();
            foreach (var target in new[] { ThemeMode.Dark, ThemeMode.HighContrast, ThemeMode.Light, ThemeMode.Dark })
            {
                ToggleTo(vm, target);
                Flush();
                var expected = ExpectedChromeLuma(vm.ActiveThemeMode);
                var combo = win.MainToolBar.Items.OfType<ComboBox>().Single();
                foreach (var c in new Control[] { win.MainMenu, win.MainToolBar, win.DrawToolBar, win.MainStatusBar })
                    Luma(c.Background).Should().BeApproximately(expected, 0.01, $"{c.Name}/{c.GetType().Name} en {target}");
                Luma(combo.Background).Should().BeApproximately(Luma(AppColor(System.Windows.SystemColors.ControlLightBrushKey)), 0.01, $"liste de langue en {target}");
                foreach (var c in new Control[] { win.LayersList, win.FolioList })
                    Luma(c.Background).Should().BeApproximately(Luma(AppColor(System.Windows.SystemColors.WindowBrushKey)), 0.01, $"{c.Name} en {target}");
                foreach (var pane in Descendants(win.Dock).OfType<AvalonDock.Controls.LayoutAnchorablePaneControl>())
                    (Luma(pane.Background) > 0.5).Should().Be(!vm.IsDark, $"panneau AvalonDock en {target}");
                foreach (var m in win.MainMenu.Items.OfType<MenuItem>())
                    Luma(m.Background).Should().BeApproximately(expected, 0.01, $"menu {m.Header} en {target}");
                foreach (var b in win.MainToolBar.Items.OfType<Button>().Concat(win.DrawToolBar.Items.OfType<Button>()))
                    Luma(b.Foreground).Should().BeApproximately(Luma(AppColor(b.IsEnabled ? System.Windows.SystemColors.MenuTextBrushKey : System.Windows.SystemColors.GrayTextBrushKey)), 0.01, $"bouton {b.ToolTip} en {target}");
            }
            win.Close();
            return 0;
        });
    }

    // Rendu réel : fenêtre créée en clair, bascule à chaud, pixels des zones menu / barres / Calques.
    [ScreenTheory]
    [InlineData(ThemeMode.Dark)]
    [InlineData(ThemeMode.HighContrast)]
    public void Live_switch_renders_dark_pixels_in_menu_toolbars_status_and_layers(ThemeMode target)
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        while (vm.ThemeSetting != ThemeMode.Light) vm.Registry.Execute("view.theme.toggle");
        OnSta(() =>
        {
            var win = Show(vm);
            win.LayersPane.IsActive = true;   // AvalonDock ne crée le contenu d'un onglet qu'une fois sélectionné
            Flush();
            var root = (FrameworkElement)win.Content;
            root.UpdateLayout();
            win.LayersList.IsVisible.Should().BeTrue("panneau Calques affiché");
            // le bandeau d'un panneau ACTIF porte volontairement la couleur d'accent (VoltDockTheme), de luminance moyenne ou vive en sombre et contraste élevé :
            // le bandeau mesuré ici est celui d'un panneau inactif (fond de surface), le contenu Calques restant affiché
            win.PropsPane.IsActive = true;
            Flush();
            root.UpdateLayout();
            win.LayersPane.IsActive.Should().BeFalse();
            foreach (var z in Zones(win)) RenderedLuma(root, z).Should().BeGreaterThan(0.6, $"{z.Name} clair au départ");
            ToggleTo(vm, target);
            Flush();
            root.UpdateLayout();
            foreach (var z in Zones(win)) RenderedLuma(root, z).Should().BeLessThan(0.3, $"{z.Name} doit être sombre en {target}");
            var (pane, strip) = LayersHeaderStrip(win);
            RenderedLuma(root, pane, strip).Should().BeLessThan(0.3, $"bandeau du panneau Calques (AvalonDock) sombre en {target}");
            ToggleTo(vm, ThemeMode.Light);
            Flush();
            root.UpdateLayout();
            foreach (var z in Zones(win)) RenderedLuma(root, z).Should().BeGreaterThan(0.6, $"{z.Name} doit redevenir clair");
            var (pane2, strip2) = LayersHeaderStrip(win);
            RenderedLuma(root, pane2, strip2).Should().BeGreaterThan(0.5, "bandeau du panneau Calques redevenu clair");
            win.Close();
            return 0;
        });
    }
}
