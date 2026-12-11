using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>
/// Jeu d'icônes (spec 17 § L6-e, règle de propriété spec 12 § 0) : une icône par commande des barres d'outils, géométries dans la grille de 16,
/// surfaces fermées pour le style « plein », grille 16/20/24 selon l'échelle. Aucun rendu de pixels n'est vérifié ici.
/// </summary>
[Collection("MainWindow")]
public class IconSetTests
{
    private static InterfaceTokens Tokens(Func<InterfaceAppearance, InterfaceAppearance> f) =>
        AppearanceComposer.Tokens(AppearanceSettings.Default with { Interface = f(AppearanceSettings.Default.Interface) }, ThemeMode.Light);

    private static ResourceDictionary Icons() => MenuBuilder.LoadIcons();

    [Fact]
    public void Application_resources_carry_the_domain_icons_used_by_resource_references()
    {
        StaHost.Run(() =>
        {
            var app = new ResourceDictionary();
            ChromeResources.Apply(app, Tokens(i => i));
            // barre de vue (bouton Grille) et autres SetResourceReference : clés des dictionnaires de domaine (Canvas, Shell)
            foreach (var key in new[] { "Icon.view.grid.toggle", "Icon.rail.plcs", "Icon.view.zoom.fit" })
                app[key].Should().BeAssignableTo<Geometry>(key);
            return 0;
        });
    }

    [Fact]
    public void Every_toolbar_command_has_an_icon_and_an_outline_inside_the_16_grid()
    {
        StaHost.Run(() =>
        {
            var icons = Icons();
            foreach (var id in MenuBuilder.ToolbarIds)
            {
                icons[MenuBuilder.IconKey(id)].Should().BeAssignableTo<Geometry>($"Icon.{id}");
                var g = (Geometry)icons[MenuBuilder.IconKey(id)];
                g.Bounds.Left.Should().BeGreaterOrEqualTo(0, id);
                g.Bounds.Top.Should().BeGreaterOrEqualTo(0, id);
                g.Bounds.Right.Should().BeLessOrEqualTo(16, id);
                g.Bounds.Bottom.Should().BeLessOrEqualTo(16, id);
                g.Bounds.IsEmpty.Should().BeFalse(id);
            }
            return 0;
        });
    }

    [Fact]
    public void Window_buttons_application_mark_and_every_fill_geometry_stay_inside_the_grid()
    {
        StaHost.Run(() =>
        {
            var icons = Icons();
            string[] required = { "Icon.window.minimize", "Icon.window.maximize", "Icon.window.restore", "Icon.window.close", "Icon.app" };
            foreach (var k in required) icons.Contains(k).Should().BeTrue(k);
            foreach (var key in icons.Keys.OfType<string>())
            {
                var g = icons[key].Should().BeAssignableTo<Geometry>(key).Subject;
                var b = g.Bounds;
                (b.Left >= 0 && b.Top >= 0 && b.Right <= 16 && b.Bottom <= 16).Should().BeTrue($"{key} dans [0 ; 16] : {b}");
                if (key.EndsWith(".fill", StringComparison.Ordinal)) icons.Contains(key[..^5]).Should().BeTrue($"{key} a une icône à trait");
            }
            return 0;
        });
    }

    [Fact]
    public void Toolbar_buttons_draw_the_icon_in_a_viewbox_sized_by_the_grid_token()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        StaHost.Run(() =>
        {
            foreach (var (scale, grid) in new[] { (1.0, 16.0), (1.25, 20.0), (1.5, 24.0), (2.0, 24.0) })
            {
                ChromeResources.Apply(Tokens(i => i with { Scale = scale }));
                var buttons = MenuBuilder.BuildToolbar(vm).OfType<Button>().ToList();
                buttons.Count.Should().Be(MenuBuilder.ToolbarIds.Count());
                foreach (var button in buttons)
                {
                    var box = button.Content.Should().BeOfType<Viewbox>(button.ToString()).Subject;
                    box.Width.Should().Be(grid, $"échelle {scale}");
                    box.Height.Should().Be(grid);
                    box.Child.Should().BeOfType<Canvas>().Which.Children.OfType<System.Windows.Shapes.Path>().Last().StrokeThickness.Should().Be(1.3);
                }
            }
            ChromeResources.Apply(Tokens(i => i));
            return 0;
        });
    }

    [Fact]
    public void Filled_style_fills_closed_surfaces_and_outline_style_leaves_them_transparent()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        StaHost.Run(() =>
        {
            ChromeResources.Apply(Tokens(i => i with { Icons = IconStyle.Filled }));
            var save = MenuBuilder.BuildToolbar(vm).OfType<Button>().First(b => ((Viewbox)b.Content).Child is Canvas { Children.Count: 2 });
            var host = new Window { Content = save, Width = 100, Height = 60, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = 0, Top = 0 };   // dans l'arbre : les références dynamiques suivent la bascule
            host.Show();
            var canvas = (Canvas)((Viewbox)save.Content).Child;
            var area = (System.Windows.Shapes.Path)canvas.Children[0];
            area.Opacity.Should().BeGreaterThan(0, "style plein : aplat visible");
            ((System.Windows.Shapes.Path)canvas.Children[1]).StrokeThickness.Should().Be(1.3);
            ChromeResources.Apply(Tokens(i => i with { Icons = IconStyle.Thin }));
            area.Opacity.Should().Be(0, "style contour : aucun aplat");
            ((System.Windows.Shapes.Path)canvas.Children[1]).StrokeThickness.Should().Be(1.0);
            host.Close();
            ChromeResources.Apply(Tokens(i => i));
            return 0;
        });
    }

    [Fact]
    public void Menu_items_show_the_icon_of_their_command_when_one_exists()
    {
        using var rig = new Rig();
        var vm = rig.Vm();
        StaHost.Run(() =>
        {
            ChromeResources.Apply(Tokens(i => i));
            var items = MenuBuilder.BuildMenuList(vm).SelectMany(m => m.Items.OfType<MenuItem>()).ToList();
            var withIcon = items.Where(i => i.Icon is Viewbox).ToList();
            withIcon.Should().NotBeEmpty("Fichier, Édition, Affichage… ont des commandes à icône");
            var ids = MenuBuilder.ToolbarIds.ToHashSet();
            withIcon.Count.Should().BeGreaterOrEqualTo(ids.Count / 2);
            items.Where(i => i.Icon is Viewbox).Should().OnlyContain(i => i.Command != null);
            return 0;
        });
    }
}
