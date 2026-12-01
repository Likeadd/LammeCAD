using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.UI.Tests.Redesign;

/// <summary>Thème 2026 côté UI (spec 18 § 3, L7-b) : jetons publiés, champs et contours de contrôle, typographie, coin des barres de défilement, audit de bascule.</summary>
[Collection("MainWindow")]
public class Theme2026Tests
{
    private static InterfaceTokens Tokens(ThemeMode m, Func<InterfaceAppearance, InterfaceAppearance>? f = null) =>
        AppearanceComposer.Tokens(AppearanceSettings.Default with { Interface = (f ?? (i => i))(AppearanceSettings.Default.Interface with { Mode = m }) }, m);

    private static Color Rgb(RgbColor c) => Color.FromRgb(c.R, c.G, c.B);

    private static Color Of(Brush? b, string what = "") => b.Should().BeOfType<SolidColorBrush>(what).Subject.Color;

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.Monochrome)] [InlineData(ThemeMode.HighContrast)]
    public void New_tokens_are_published_as_frozen_brushes_and_typography_as_metrics(ThemeMode m)
    {
        var t = Tokens(m);
        StaHost.Run(() =>
        {
            var app = System.Windows.Application.Current;
            ChromeResources.Apply(t);
            var expected = new Dictionary<string, RgbColor>
            {
                ["Volt.Field"] = t.Field, ["Volt.BorderStrong"] = t.BorderStrong, ["Volt.Success"] = t.Success, ["Volt.Warning"] = t.Warning,
                ["Volt.Error"] = t.Error, ["Volt.ErrorInk"] = t.ErrorInk,
            };
            foreach (var (key, color) in expected)
            {
                ChromeResources.BrushKeys.Should().Contain(key);
                var brush = app.Resources[key].Should().BeOfType<SolidColorBrush>(key).Subject;
                brush.IsFrozen.Should().BeTrue(key);
                brush.Color.Should().Be(Rgb(color), key);
            }
            ((SolidColorBrush)app.Resources[SystemColors.WindowBrushKey]).Color.Should().Be(Rgb(t.Field), "SystemColors.Window = Field");
            app.Resources["Volt.FontTitle"].Should().Be(t.FontTitle);
            app.Resources["Volt.FontSection"].Should().Be(t.FontSection);
            app.Resources["Volt.FontValue"].Should().Be(t.FontValue);
            app.Resources["Volt.FontSecondary"].Should().Be(t.FontSecondary);
            foreach (var k in new[] { "Volt.FontTitle", "Volt.FontSection", "Volt.FontValue", "Volt.FontSecondary" }) ChromeResources.MetricKeys.Should().Contain(k);
            return 0;
        });
    }

    [Fact]
    public void Default_font_family_is_the_declared_constant_and_a_user_family_wins()
    {
        ChromeResources.DefaultFontFamily.Should().Be("Segoe UI Variable Text, Segoe UI");
        StaHost.Run(() =>
        {
            var app = System.Windows.Application.Current;
            ChromeResources.Apply(Tokens(ThemeMode.Light));
            ((FontFamily)app.Resources["Volt.FontFamily"]).Source.Should().Be(ChromeResources.DefaultFontFamily);
            ChromeResources.Apply(Tokens(ThemeMode.Light, i => i with { FontFamily = "Consolas" }));
            ((FontFamily)app.Resources["Volt.FontFamily"]).Source.Should().Be("Consolas");
            ChromeResources.Apply(Tokens(ThemeMode.Light));
            return 0;
        });
    }

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.Monochrome)] [InlineData(ThemeMode.HighContrast)]
    public void Fields_use_Field_and_control_outlines_use_BorderStrong_while_separators_keep_Border(ThemeMode m)
    {
        var t = Tokens(m);
        StaHost.Run(() =>
        {
            ChromeResources.Apply(t);
            var box = new TextBox(); var list = new ListBox(); var tree = new TreeView(); var button = new Button(); var combo = new ComboBox(); var sep = new Separator();
            var panel = new StackPanel();
            foreach (var c in new Control[] { box, list, tree, button, combo, sep }) panel.Children.Add(c);
            var win = new Window { Content = panel, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            win.Show();
            try
            {
            foreach (var c in new Control[] { box, list, tree })
            {
                Of(c.Background, c.GetType().Name + " fond").Should().Be(Rgb(t.Field), c.GetType().Name + " fond");
                Of(c.BorderBrush, c.GetType().Name + " contour").Should().Be(Rgb(t.BorderStrong), c.GetType().Name + " contour");
            }
            Of(button.BorderBrush, "bouton").Should().Be(Rgb(t.BorderStrong), "bouton");
            Of(combo.BorderBrush, "combo").Should().Be(Rgb(t.BorderStrong), "liste déroulante");
            Of(sep.Background, "sep").Should().Be(Rgb(t.Border), "séparateur décoratif");
            }
            finally { win.Close(); ChromeResources.Apply(Tokens(ThemeMode.Light)); }
            return 0;
        });
    }

    [Fact]
    public void Control_templates_stay_free_of_literal_colours_and_use_dynamic_resources_for_the_new_tokens()
    {
        var text = StaHost.Run(() =>
        {
            var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/LammeCAD;component/Themes/Controls.xaml", UriKind.Absolute));
            using var reader = new StreamReader(info.Stream);
            return reader.ReadToEnd();
        });
        Regex.Matches(text, "#[0-9A-Fa-f]{3,8}\\b").Should().BeEmpty();
        Regex.Matches(text, "\\{StaticResource Volt\\.(Field|BorderStrong|Success|Warning|Error|ErrorInk)\\}").Should().BeEmpty();
        text.Should().Contain("Volt.Field").And.Contain("Volt.BorderStrong");
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in Descendants<T>(c)) yield return d;
        }
    }

    [Theory]
    [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.Light)]
    public void Scroll_viewer_corner_between_the_bars_follows_the_tokens_in_list_views_and_plain_scroll_viewers(ThemeMode m)
    {
        var t = Tokens(m);
        StaHost.Run(() =>
        {
            ChromeResources.Apply(t);
            var grid = new GridView();
            grid.Columns.Add(new GridViewColumn { Header = "A", Width = 400, DisplayMemberBinding = new System.Windows.Data.Binding(".") });
            var lv = new ListView { View = grid, Width = 200, Height = 100, ItemsSource = Enumerable.Range(0, 200).Select(_ => new string('x', 80)).ToList() };
            var sv = new ScrollViewer
            {
                Width = 200, Height = 100, HorizontalScrollBarVisibility = ScrollBarVisibility.Visible, VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
                Content = new Border { Width = 600, Height = 600 },
            };
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(lv); panel.Children.Add(sv);
            var win = new Window { Content = panel, Width = 500, Height = 200, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            win.Show();
            try
            {
                panel.UpdateLayout();
                foreach (var host in new DependencyObject[] { lv, sv })
                {
                    var corners = Descendants<Rectangle>(host).Where(r => Grid.GetRow(r) == 1 && Grid.GetColumn(r) == 1).ToList();
                    corners.Should().NotBeEmpty(host.GetType().Name + " : coin présent");
                    var tokenColors = new[] { Rgb(t.Field), Rgb(t.Surface), Rgb(t.SurfaceAlt), Rgb(t.Bg), Rgb(t.Border), Rgb(t.BorderStrong) };
                    foreach (var any in Descendants<Rectangle>(host).Where(r => r.Fill is SolidColorBrush { Color.A: > 0 }))
                        tokenColors.Should().Contain(Of(any.Fill, "rectangle"), host.GetType().Name + " : aucun filet ni coin en couleur littérale (blanc du thème système)");
                    foreach (var r in corners)
                        new[] { Rgb(t.Field), Rgb(t.Surface), Rgb(t.SurfaceAlt), Rgb(t.Bg) }.Should().Contain(Of(r.Fill, "coin"), host.GetType().Name + " : coin aux couleurs des jetons");
                }
            }
            finally { win.Close(); ChromeResources.Apply(Tokens(ThemeMode.Light)); }
            return 0;
        });
    }

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.Monochrome)] [InlineData(ThemeMode.HighContrast)]
    public void Theme_audit_is_empty_for_themed_controls_with_the_new_tokens(ThemeMode m)
    {
        var t = Tokens(m);
        StaHost.Run(() =>
        {
            ChromeResources.Apply(t);
            var panel = new StackPanel();
            panel.Children.Add(new TextBox { Text = "x" }); panel.Children.Add(new ListBox()); panel.Children.Add(new Button { Content = "ok" });
            var win = new Window { Content = panel, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            win.Show();
            try { ThemeAudit.FindStaleBrushes(win, t).Should().BeEmpty(); }
            finally { win.Close(); ChromeResources.Apply(Tokens(ThemeMode.Light)); }
            return 0;
        });
    }
}
