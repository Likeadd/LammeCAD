using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.Application.Tests.Appearance;

public class InterfaceTokensTests
{
    private static readonly ThemeMode[] Resolved = { ThemeMode.Light, ThemeMode.Dark, ThemeMode.Monochrome, ThemeMode.HighContrast };

    private static AppearanceSettings With(Func<InterfaceAppearance, InterfaceAppearance> f, ThemeMode m = ThemeMode.Light) =>
        AppearanceSettings.Default with { Interface = f(AppearanceSettings.Default.Interface with { Mode = m }) };

    private static RgbColor C(string s) => RgbColor.Parse(s);

    // A1 : valeurs figées (littéraux) des 11 couleurs SystemColors ; clair et sombre au thème 2026 (spec 18 § 3, ADR-0021), contraste élevé et noir et blanc inchangés.
    public static IEnumerable<object[]> Frozen() => new[]
    {
        new object[] { ThemeMode.Light, "#FFFFFF", "#1B2430", "#FFFFFF", "#1764C0", "#FFFFFF", "#E9EDF2", "#566273" },
        new object[] { ThemeMode.Dark, "#202733", "#EDF2F7", "#171B23", "#389BFA", "#000000", "#273140", "#A2AEBD" },
        new object[] { ThemeMode.HighContrast, "#000000", "#FFFFFF", "#000000", "#00FFFF", "#000000", "#1F1F1F", "#C0C0C0" },
        new object[] { ThemeMode.Monochrome, "#FFFFFF", "#000000", "#FFFFFF", "#000000", "#FFFFFF", "#F0F0F0", "#595959" },
    };

    [Theory, MemberData(nameof(Frozen))]
    public void A1_default_tokens_give_the_eleven_current_system_colors(ThemeMode m, string surface, string text, string window, string highlight, string highlightText, string controlLight, string gray)
    {
        var t = AppearanceComposer.Tokens(AppearanceSettings.Default, m);
        var sys = t.SystemColors();
        sys.Should().HaveCount(11);
        sys["MenuBrushKey"].Should().Be(C(surface));
        sys["MenuBarBrushKey"].Should().Be(C(surface));
        sys["ControlBrushKey"].Should().Be(C(surface));
        sys["MenuTextBrushKey"].Should().Be(C(text));
        sys["ControlTextBrushKey"].Should().Be(C(text));
        sys["WindowBrushKey"].Should().Be(C(window));
        sys["WindowTextBrushKey"].Should().Be(C(text));
        sys["HighlightBrushKey"].Should().Be(C(highlight));
        sys["HighlightTextBrushKey"].Should().Be(C(highlightText));
        sys["ControlLightBrushKey"].Should().Be(C(controlLight));
        sys["GrayTextBrushKey"].Should().Be(C(gray));
    }

    [Fact]
    public void Default_metrics_match_the_current_chrome()
    {
        var t = AppearanceComposer.Tokens(AppearanceSettings.Default, ThemeMode.Light);
        (t.FontSize, t.IconSize, t.IconStroke, t.Radius, t.Pad, t.RowHeight, t.FocusThickness, t.Scale).Should().Be((13.0, 16.0, 1.3, 4.0, 4.0, 24.0, 1.0, 1.0));
        t.FontFamily.Should().BeNull("police du système par défaut");
    }

    [Fact]
    public void Tokens_derive_from_palette_and_accent()
    {
        var accent = C("#C04000");
        var t = AppearanceComposer.Tokens(With(i => i with { Accent = accent }), ThemeMode.Light);
        t.Accent.Should().Be(accent);
        t.Selection.Should().Be(accent);
        t.SelectionText.Should().Be(t.OnAccent);
        t.Hover.Should().Be(InterfaceTokens.Blend(t.Bg, accent, 0.15));
        t.Pressed.Should().Be(InterfaceTokens.Blend(t.Bg, accent, 0.30));
        t.Focus.Should().Be(accent);
    }

    [Fact]
    public void Blend_is_linear_and_exact_at_the_endpoints()
    {
        InterfaceTokens.Blend(C("#000000"), C("#FFFFFF"), 0.5).Should().Be(C("#808080"));
        InterfaceTokens.Blend(C("#102030"), C("#FFFFFF"), 0).Should().Be(C("#102030"));
        InterfaceTokens.Blend(C("#102030"), C("#FFFFFF"), 1).Should().Be(C("#FFFFFF"));
    }

    [Fact]
    public void A6_high_contrast_ignores_accent_small_font_compact_density_and_thickens_focus()
    {
        var s = With(i => i with { Accent = C("#C04000"), FontSize = 10, Density = Density.Compact, Scale = 1.0 }, ThemeMode.HighContrast);
        var t = AppearanceComposer.Tokens(s, ThemeMode.HighContrast);
        t.Accent.Should().Be(C("#00FFFF"));
        t.Focus.Should().Be(C("#FFFF00"));
        t.FocusThickness.Should().Be(2);
        t.FontSize.Should().BeGreaterOrEqualTo(12, "police réduite ignorée");
        t.Pad.Should().Be(4, "densité compacte ignorée");
        t.RowHeight.Should().Be(24);
        var big = AppearanceComposer.Tokens(With(i => i with { FontSize = 16 }, ThemeMode.HighContrast), ThemeMode.HighContrast);
        big.FontSize.Should().Be(16, "une police plus grande est conservée");
    }

    [Fact]
    public void Monochrome_forces_a_black_accent()
    {
        var t = AppearanceComposer.Tokens(With(i => i with { Accent = C("#C04000") }, ThemeMode.Monochrome), ThemeMode.Monochrome);
        t.Accent.Should().Be(C("#000000"));
        t.Selection.Should().Be(C("#000000"));
    }

    [Theory]
    [InlineData(Density.Compact, 2, 20)] [InlineData(Density.Normal, 4, 24)] [InlineData(Density.Comfortable, 6, 30)]
    public void Density_and_scale_multiply_metrics(Density d, double pad, double row)
    {
        var t = AppearanceComposer.Tokens(With(i => i with { Density = d, Scale = 1.5, FontSize = 14, CornerRadius = 4, Icons = IconStyle.Bold, FontFamily = "Consolas" }), ThemeMode.Light);
        t.Pad.Should().BeApproximately(pad * 1.5, 1e-9);
        t.RowHeight.Should().BeApproximately(row * 1.5, 1e-9);
        t.FontSize.Should().BeApproximately(21, 1e-9);
        t.IconSize.Should().BeApproximately(24, 1e-9);
        t.IconStroke.Should().Be(1.7);
        t.Radius.Should().Be(4);
        t.FontFamily.Should().Be("Consolas");
        t.Scale.Should().Be(1.5);
    }

    [Theory]
    [InlineData(IconStyle.Thin, 1.0)] [InlineData(IconStyle.Regular, 1.3)] [InlineData(IconStyle.Bold, 1.7)]
    public void Icon_stroke_follows_the_style(IconStyle s, double stroke) =>
        AppearanceComposer.Tokens(With(i => i with { Icons = s }), ThemeMode.Light).IconStroke.Should().Be(stroke);

    [Fact]
    public void Unresolved_system_mode_is_refused()
    {
        var act = () => AppearanceComposer.Tokens(AppearanceSettings.Default, ThemeMode.System);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    public static readonly string[] Presets = { "#0063B1", "#0E7C3A", "#C04000", "#6B2FA0", "#B00020", "#007C89", "#8A6D00", "#D6336C" };

    public static IEnumerable<object[]> PresetCases() => Resolved.SelectMany(m => Presets.Select(p => new object[] { m, p }));

    [Theory, MemberData(nameof(PresetCases))]
    public void C1_every_mode_and_preset_accent_is_readable(ThemeMode m, string accent) =>
        AssertReadable(AppearanceComposer.Tokens(With(i => i with { Accent = C(accent) }, m), m));

    [Property(MaxTest = 3000)]
    public void C1_random_accent_keeps_text_on_accent_and_focus_readable(byte r, byte g, byte b, int modeIndex, int densityIndex)
    {
        var m = Resolved[Math.Abs(modeIndex % Resolved.Length)];
        var d = (Density)(Math.Abs(densityIndex % 3));
        AssertReadable(AppearanceComposer.Tokens(With(i => i with { Accent = new RgbColor(r, g, b), Density = d }, m), m));
    }

    [Property(MaxTest = 500)]
    public void A9_composition_is_deterministic(byte r, byte g, byte b, int modeIndex)
    {
        var m = Resolved[Math.Abs(modeIndex % Resolved.Length)];
        var s = With(i => i with { Accent = new RgbColor(r, g, b) }, m);
        AppearanceComposer.Tokens(s, m).Should().Be(AppearanceComposer.Tokens(s, m));
    }

    private static void AssertReadable(InterfaceTokens t)
    {
        Contrast.Ratio(t.Text, t.Bg).Should().BeGreaterOrEqualTo(4.5, "texte/fond");
        Contrast.Ratio(t.Text, t.Surface).Should().BeGreaterOrEqualTo(4.5, "texte/surface");
        Contrast.Ratio(t.OnAccent, t.Accent).Should().BeGreaterOrEqualTo(4.5, "texte sur accent");
        Contrast.Ratio(t.SelectionText, t.Selection).Should().BeGreaterOrEqualTo(4.5, "texte sélectionné");
        Contrast.Ratio(t.Focus, t.Bg).Should().BeGreaterOrEqualTo(3, "focus/fond");
        Contrast.Ratio(t.Disabled, t.Bg).Should().BeGreaterOrEqualTo(3, "désactivé/fond");
        // M2 : fonds d'état visibles contre chaque support
        foreach (var (name, fill) in new[] { ("surbrillance", t.Highlight), ("survol", t.HoverFill) })
            foreach (var (sname, support) in new[] { ("surface", t.Surface), ("surfaceAlt", t.SurfaceAlt), ("fond", t.Bg) })
                Contrast.Ratio(fill, support).Should().BeGreaterOrEqualTo(3, $"{name}/{sname}");
        Contrast.Ratio(t.HighlightText, t.Highlight).Should().BeGreaterOrEqualTo(4.5, "texte de surbrillance");
        Contrast.Ratio(t.HoverText, t.HoverFill).Should().BeGreaterOrEqualTo(4.5, "texte de survol");
        // M3 : lignes d'erreur et d'avertissement lisibles
        Contrast.Ratio(t.ErrorText, t.ErrorBg).Should().BeGreaterOrEqualTo(4.5, "erreur");
        Contrast.Ratio(t.WarningText, t.WarningBg).Should().BeGreaterOrEqualTo(4.5, "avertissement");
    }

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.Monochrome)] [InlineData(ThemeMode.HighContrast)]
    public void M2_default_state_fills_are_visible_and_A1_selection_is_unchanged(ThemeMode m)
    {
        var t = AppearanceComposer.Tokens(AppearanceSettings.Default with { Interface = new InterfaceAppearance(m) }, m);
        AssertReadable(t);
        t.Selection.Should().Be(InterfacePalettes.For(m).Highlight);
    }

    [Theory]
    [InlineData(ThemeMode.Light)] [InlineData(ThemeMode.Dark)]
    public void M2_white_imported_accent_does_not_hide_highlights(ThemeMode m)
    {
        var t = AppearanceComposer.Tokens(With(i => i with { Accent = C("#FFFFFF") }, m), m);
        AssertReadable(t);
        Contrast.Ratio(t.Highlight, t.Surface).Should().BeGreaterOrEqualTo(3);
    }

    [Theory]
    [InlineData(ThemeMode.Dark)] [InlineData(ThemeMode.HighContrast)]
    public void M3_signal_rows_are_readable_in_dark_modes(ThemeMode m)
    {
        var t = AppearanceComposer.Tokens(AppearanceSettings.Default, m);
        Contrast.Ratio(t.ErrorText, t.ErrorBg).Should().BeGreaterOrEqualTo(4.5);
        Contrast.Ratio(t.ErrorBg, t.Bg).Should().NotBe(1.0);
    }
}
