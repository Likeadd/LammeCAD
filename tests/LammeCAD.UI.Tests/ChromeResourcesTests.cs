using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Jetons <c>Volt.*</c> en ressources d'application (spec 17 § 4) : clés, types, remplacement à rang constant, gabarits sans couleur littérale.</summary>
[Collection("MainWindow")]
public class ChromeResourcesTests
{
    private static InterfaceTokens Tokens(ThemeMode m, Func<InterfaceAppearance, InterfaceAppearance>? f = null) =>
        AppearanceComposer.Tokens(AppearanceSettings.Default with { Interface = (f ?? (i => i))(AppearanceSettings.Default.Interface with { Mode = m }) }, m);

    private static Color Rgb(RgbColor c) => Color.FromRgb(c.R, c.G, c.B);

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.Monochrome)] [InlineData(ThemeMode.HighContrast)]
    public void Apply_publishes_every_token_as_frozen_application_resource(ThemeMode mode)
    {
        var t = Tokens(mode);
        StaHost.Run(() =>
        {
            var app = System.Windows.Application.Current;
            ChromeResources.Apply(t);
            var expected = new Dictionary<string, RgbColor>
            {
                ["Volt.Bg"] = t.Bg, ["Volt.Surface"] = t.Surface, ["Volt.SurfaceAlt"] = t.SurfaceAlt, ["Volt.Text"] = t.Text, ["Volt.TextMuted"] = t.TextMuted,
                ["Volt.Border"] = t.Border, ["Volt.Accent"] = t.Accent, ["Volt.OnAccent"] = t.OnAccent, ["Volt.Hover"] = t.Hover, ["Volt.Pressed"] = t.Pressed,
                ["Volt.Selection"] = t.Selection, ["Volt.SelectionText"] = t.SelectionText, ["Volt.Focus"] = t.Focus, ["Volt.Disabled"] = t.Disabled,
                ["Volt.TitleBar"] = t.TitleBar, ["Volt.TitleBarText"] = t.TitleBarText,
                ["Volt.Highlight"] = t.Highlight, ["Volt.HighlightText"] = t.HighlightText, ["Volt.HoverFill"] = t.HoverFill, ["Volt.HoverText"] = t.HoverText,
                ["Volt.ErrorBg"] = t.ErrorBg, ["Volt.ErrorText"] = t.ErrorText, ["Volt.WarningBg"] = t.WarningBg, ["Volt.WarningText"] = t.WarningText,
                ["Volt.Field"] = t.Field, ["Volt.BorderStrong"] = t.BorderStrong, ["Volt.Success"] = t.Success, ["Volt.Warning"] = t.Warning, ["Volt.Error"] = t.Error, ["Volt.ErrorInk"] = t.ErrorInk,
            };
            expected.Keys.Should().BeEquivalentTo(ChromeResources.BrushKeys);
            foreach (var (key, color) in expected)
            {
                var brush = app.Resources[key].Should().BeOfType<SolidColorBrush>(key).Subject;
                brush.IsFrozen.Should().BeTrue(key);
                brush.Color.Should().Be(Rgb(color), key);
            }
            foreach (var key in ChromeResources.MetricKeys) app.Resources.Contains(key).Should().BeTrue(key);
            app.Resources["Volt.FontSize"].Should().Be(t.FontSize);
            app.Resources["Volt.IconSize"].Should().Be(t.IconSize);
            app.Resources["Volt.IconStroke"].Should().Be(t.IconStroke);
            app.Resources["Volt.Pad"].Should().Be(t.Pad);
            app.Resources["Volt.RowHeight"].Should().Be(t.RowHeight);
            app.Resources["Volt.FocusThickness"].Should().Be(t.FocusThickness);
            app.Resources["Volt.Radius"].Should().Be(new CornerRadius(t.Radius));
            app.Resources["Volt.FontFamily"].Should().BeOfType<FontFamily>();
            var sys = t.SystemColors();
            ((SolidColorBrush)app.Resources[SystemColors.MenuBrushKey]).Color.Should().Be(Rgb(sys["MenuBrushKey"]));
            ((SolidColorBrush)app.Resources[SystemColors.HighlightBrushKey]).Color.Should().Be(Rgb(sys["HighlightBrushKey"]));
            ((SolidColorBrush)app.Resources[SystemColors.GrayTextBrushKey]).Color.Should().Be(Rgb(sys["GrayTextBrushKey"]));
            return 0;
        });
    }

    [Fact]
    public void Apply_replaces_the_token_dictionary_in_place_and_merges_the_templates_once()
    {
        StaHost.Run(() =>
        {
            var app = System.Windows.Application.Current;
            ChromeResources.Apply(Tokens(ThemeMode.Light));
            var count = app.Resources.MergedDictionaries.Count;
            var controls = app.Resources.MergedDictionaries.Count(d => d.Source?.OriginalString.EndsWith("Themes/Controls.xaml", StringComparison.Ordinal) == true);
            controls.Should().Be(1);
            var before = app.Resources["Volt.Bg"];
            for (int i = 0; i < 5; i++) ChromeResources.Apply(Tokens(i % 2 == 0 ? ThemeMode.Dark : ThemeMode.Light));
            app.Resources.MergedDictionaries.Count.Should().Be(count);
            app.Resources["Volt.Bg"].Should().NotBeSameAs(before);
            ChromeResources.Current.Should().NotBeNull();
            return 0;
        });
    }

    [Fact]
    public void Custom_accent_scale_and_density_reach_the_resources_and_high_contrast_ignores_them()
    {
        StaHost.Run(() =>
        {
            var app = System.Windows.Application.Current;
            ChromeResources.Apply(Tokens(ThemeMode.Light, i => i with { Accent = RgbColor.Parse("#C04000"), Scale = 1.5, Density = Density.Comfortable }));
            ((SolidColorBrush)app.Resources["Volt.Selection"]).Color.Should().Be(Color.FromRgb(0xC0, 0x40, 0x00));
            app.Resources["Volt.Pad"].Should().Be(9.0);
            app.Resources["Volt.RowHeight"].Should().Be(45.0);
            app.Resources["Volt.FocusThickness"].Should().Be(1.0);
            ChromeResources.Apply(Tokens(ThemeMode.HighContrast, i => i with { Accent = RgbColor.Parse("#C04000"), Density = Density.Compact }));
            ((SolidColorBrush)app.Resources["Volt.Accent"]).Color.Should().Be(Color.FromRgb(0, 0xFF, 0xFF));
            ((SolidColorBrush)app.Resources["Volt.Focus"]).Color.Should().Be(Color.FromRgb(0xFF, 0xFF, 0x00));
            app.Resources["Volt.FocusThickness"].Should().Be(2.0);
            app.Resources["Volt.Pad"].Should().Be(4.0);
            ChromeResources.Apply(Tokens(ThemeMode.Light));
            return 0;
        });
    }

    [Fact]
    public void Templates_contain_no_literal_colour_and_no_system_colour_reference()
    {
        var text = StaHost.Run(() =>
        {
            var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/LammeCAD;component/Themes/Controls.xaml", UriKind.Absolute));
            using var reader = new StreamReader(info.Stream);
            return reader.ReadToEnd();
        });
        Regex.Matches(text, "#[0-9A-Fa-f]{3,8}\\b").Should().BeEmpty("aucune couleur littérale : uniquement les jetons");
        text.Should().NotContain("SystemColors.", "les gabarits lisent les jetons, pas les couleurs système");
        text.Should().NotContain("StaticResource Volt.Bg").And.NotContain("StaticResource Volt.Text");
        Regex.Matches(text, "\\{StaticResource Volt\\.(Bg|Surface|SurfaceAlt|Text|TextMuted|Border|Accent|OnAccent|Hover|Pressed|Selection|SelectionText|Focus|Disabled)\\}").Should().BeEmpty("jetons de couleur toujours par DynamicResource");
    }

    [Fact]
    public void Editable_combo_keeps_its_text_box_in_the_themed_template()
    {
        StaHost.Run(() =>
        {
            ChromeResources.Apply(Tokens(ThemeMode.Dark));
            var combo = new System.Windows.Controls.ComboBox { IsEditable = true, Text = "abc", Width = 120, ItemsSource = new[] { "un", "deux" } };
            var win = new Window { Content = combo, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None, Left = 0, Top = 0 };
            win.Show();
            combo.ApplyTemplate();
            var box = combo.Template.FindName("PART_EditableTextBox", combo).Should().BeOfType<System.Windows.Controls.TextBox>().Subject;
            box.IsVisible.Should().BeTrue();
            box.Text.Should().Be("abc");
            box.Text = "xyz";
            combo.Text.Should().Be("xyz");
            win.Close();
            ChromeResources.Apply(Tokens(ThemeMode.Light));
            return 0;
        });
    }
}
