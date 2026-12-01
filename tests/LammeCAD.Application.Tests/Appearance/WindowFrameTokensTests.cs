using System.Text;
using System.Text.Json;
using FluentAssertions;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.Application.Tests.Appearance;

/// <summary>Réglage du cadre de fenêtre, grille et style plein des icônes, hauteur de barre de titre (spec 17 § L6-e, ADR-0020).</summary>
public class WindowFrameTokensTests
{
    private static readonly ThemeMode[] Resolved = { ThemeMode.Light, ThemeMode.Dark, ThemeMode.Monochrome, ThemeMode.HighContrast };

    private static AppearanceSettings With(Func<InterfaceAppearance, InterfaceAppearance> f, ThemeMode m = ThemeMode.Light) =>
        AppearanceSettings.Default with { Interface = f(AppearanceSettings.Default.Interface with { Mode = m }) };

    [Fact]
    public void Native_frame_is_the_default_until_the_user_validates_the_custom_one()
    {
        AppearanceSettings.Default.Interface.WindowFrame.Should().Be(WindowFrameMode.Native);
        new InterfaceAppearance().WindowFrame.Should().Be(WindowFrameMode.Native);
        foreach (var m in Resolved) AppearanceComposer.Tokens(AppearanceSettings.Default, m).CustomFrame.Should().BeFalse(m.ToString());
    }

    [Theory]
    [InlineData(ThemeMode.Light, true)] [InlineData(ThemeMode.Dark, true)] [InlineData(ThemeMode.Monochrome, true)] [InlineData(ThemeMode.HighContrast, false)]
    public void Custom_frame_is_forced_native_in_high_contrast(ThemeMode mode, bool expected) =>
        AppearanceComposer.Tokens(With(i => i with { WindowFrame = WindowFrameMode.Custom }, mode), mode).CustomFrame.Should().Be(expected);

    [Fact]
    public void Out_of_range_frame_value_comes_back_to_native() =>
        new InterfaceAppearance { WindowFrame = (WindowFrameMode)9 }.Validated().WindowFrame.Should().Be(WindowFrameMode.Native);

    [Fact]
    public void Frame_round_trips_through_ui_json_and_unknown_values_fall_back_to_native()
    {
        var custom = With(i => i with { WindowFrame = WindowFrameMode.Custom });
        var json = AppearanceJson.Serialize(custom);
        json.Should().Contain("\"WindowFrame\":\"Custom\"");
        AppearanceJson.TryRead(JsonDocument.Parse(json).RootElement, out var back).Should().BeTrue();
        back.Validated().Should().Be(custom);
        AppearanceJson.TryRead(JsonDocument.Parse("{\"Interface\":{\"Mode\":\"Dark\",\"WindowFrame\":\"Glass\"}}").RootElement, out var odd).Should().BeTrue();
        odd.Validated().Interface.WindowFrame.Should().Be(WindowFrameMode.Native);
        AppearanceJson.TryRead(JsonDocument.Parse("{\"Interface\":{\"Mode\":\"Dark\"}}").RootElement, out var old).Should().BeTrue();
        old.Validated().Interface.WindowFrame.Should().Be(WindowFrameMode.Native, "ui.json antérieur à L6-e");
    }

    [Fact]
    public void Frame_is_a_workstation_setting_absent_from_theme_files_and_kept_when_a_theme_is_applied()
    {
        var current = With(i => i with { WindowFrame = WindowFrameMode.Custom, Mode = ThemeMode.Dark });
        var theme = ThemeFile.From("Mien", current);
        var text = Encoding.UTF8.GetString(ThemeFileCodec.Serialize(theme));
        text.ToLowerInvariant().Should().NotContain("frame");
        var other = ThemeFile.From("Autre", With(i => i with { Mode = ThemeMode.Monochrome }));
        other.ToAppearance().Interface.WindowFrame.Should().Be(WindowFrameMode.Native);
        var applied = other.ToAppearance(current);
        applied.Interface.WindowFrame.Should().Be(WindowFrameMode.Custom);
        applied.Interface.Mode.Should().Be(ThemeMode.Monochrome);
    }

    [Theory]
    [InlineData(0.8, 16)] [InlineData(1.0, 16)] [InlineData(1.1, 16)] [InlineData(1.25, 20)] [InlineData(1.3, 20)] [InlineData(1.4, 24)] [InlineData(1.5, 24)] [InlineData(2.0, 24)]
    public void Icon_grid_snaps_to_16_20_or_24_pixels(double scale, double grid)
    {
        InterfaceTokens.IconGridFor(scale).Should().Be(grid);
        AppearanceComposer.Tokens(With(i => i with { Scale = scale }), ThemeMode.Light).IconGrid.Should().Be(grid);
    }

    [Fact]
    public void Filled_icon_style_keeps_the_regular_stroke_and_flags_the_fill()
    {
        var filled = AppearanceComposer.Tokens(With(i => i with { Icons = IconStyle.Filled }), ThemeMode.Light);
        var regular = AppearanceComposer.Tokens(AppearanceSettings.Default, ThemeMode.Light);
        filled.IconFilled.Should().BeTrue();
        regular.IconFilled.Should().BeFalse();
        filled.IconStroke.Should().Be(regular.IconStroke);
        new InterfaceAppearance { Icons = IconStyle.Filled }.Validated().Icons.Should().Be(IconStyle.Filled);
    }

    [Theory]
    [InlineData(1.0, 32)] [InlineData(1.5, 48)] [InlineData(0.8, 26)] [InlineData(2.0, 64)]
    public void Title_bar_height_scales_with_the_interface(double scale, double height) =>
        AppearanceComposer.Tokens(With(i => i with { Scale = scale }), ThemeMode.Light).TitleBarHeight.Should().Be(height);

    [Fact]
    public void Defaults_of_the_existing_tokens_are_untouched()
    {
        var t = AppearanceComposer.Tokens(AppearanceSettings.Default, ThemeMode.Light);
        (t.IconSize, t.IconStroke, t.Radius, t.RowHeight).Should().Be((16.0, 1.3, 4.0, 24.0));
    }
}
