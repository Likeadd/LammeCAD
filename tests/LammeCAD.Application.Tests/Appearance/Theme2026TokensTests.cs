using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.Application.Tests.Appearance;

/// <summary>Thème 2026 (spec 18 § 3, ADR-0021) : jetons ajoutés, rapports de contraste (I5), typographie, défauts 13 / 4, réglages explicites conservés.</summary>
public class Theme2026TokensTests
{
    private static readonly ThemeMode[] Modes = { ThemeMode.Light, ThemeMode.Dark, ThemeMode.HighContrast, ThemeMode.Monochrome };
    private static RgbColor C(string s) => RgbColor.Parse(s);

    private static InterfaceTokens Tokens(ThemeMode m, RgbColor? accent = null, double size = 13, double scale = 1.0, double radius = 4) =>
        AppearanceComposer.Tokens(AppearanceSettings.Default with { Interface = new InterfaceAppearance(m, accent, FontSize: size, Scale: scale, CornerRadius: radius) }, m);

    [Theory]
    [InlineData(ThemeMode.Dark, "#171B23", "#202733", "#273140", "#171B23", "#354153", "#8390A3", "#EDF2F7", "#A2AEBD", "#389BFA", "#31B982", "#E9AD49", "#E45D65", "#EF8087")]
    [InlineData(ThemeMode.Light, "#F3F5F8", "#FFFFFF", "#E9EDF2", "#FFFFFF", "#D5DBE3", "#747F90", "#1B2430", "#566273", "#1764C0", "#1B7A53", "#8A5A00", "#C22F3A", "#C22F3A")]
    public void A1_tokens_equal_the_spec_literals(ThemeMode m, string bg, string surface, string alt, string field, string border, string strong, string text, string muted,
        string accent, string success, string warning, string error, string errorInk)
    {
        var t = Tokens(m);
        (t.Bg, t.Surface, t.SurfaceAlt, t.Field, t.Border, t.BorderStrong, t.Text, t.TextMuted, t.Accent, t.Success, t.Warning, t.Error, t.ErrorInk)
            .Should().Be((C(bg), C(surface), C(alt), C(field), C(border), C(strong), C(text), C(muted), C(accent), C(success), C(warning), C(error), C(errorInk)));
        t.SystemColors()["WindowBrushKey"].Should().Be(t.Field, "SystemColors.Window = Field");
    }

    [Theory]
    [InlineData(ThemeMode.HighContrast)] [InlineData(ThemeMode.Monochrome)]
    public void High_contrast_and_monochrome_keep_their_palette_with_field_equal_to_window(ThemeMode m)
    {
        var t = Tokens(m);
        var p = InterfacePalettes.For(m);
        t.Field.Should().Be(p.Window);
        t.Bg.Should().Be(p.Window);
        t.Border.Should().Be(t.TextMuted);
        t.BorderStrong.Should().Be(t.TextMuted);
        InterfacePalettes.HighContrast.Surface.Should().Be(C("#000000"));
        InterfacePalettes.HighContrast.TextMuted.Should().Be(C("#C0C0C0"));
        InterfacePalettes.Monochrome.TextMuted.Should().Be(C("#595959"));
    }

    [Fact]
    public void Dark_and_light_default_accents_follow_the_new_palette()
    {
        InterfaceTokens.DefaultAccent(ThemeMode.Dark).Should().Be(C("#389BFA"));
        InterfaceTokens.DefaultAccent(ThemeMode.Light).Should().Be(C("#1764C0"));
        InterfaceTokens.DefaultAccent(ThemeMode.HighContrast).Should().Be(C("#00FFFF"));
        InterfaceTokens.DefaultAccent(ThemeMode.Monochrome).Should().Be(C("#000000"));
    }

    private static void AssertI5(InterfaceTokens t, string why)
    {
        foreach (var (n, bg) in new[] { ("Bg", t.Bg), ("Surface", t.Surface), ("SurfaceAlt", t.SurfaceAlt), ("Field", t.Field) })
        {
            Contrast.Ratio(t.Text, bg).Should().BeGreaterOrEqualTo(4.5, $"{why} Text/{n}");
            Contrast.Ratio(t.TextMuted, bg).Should().BeGreaterOrEqualTo(4.5, $"{why} TextMuted/{n}");
            Contrast.Ratio(t.BorderStrong, bg).Should().BeGreaterOrEqualTo(3, $"{why} BorderStrong/{n}");
            Contrast.Ratio(t.Focus, bg).Should().BeGreaterOrEqualTo(3, $"{why} Focus/{n}");
            Contrast.Ratio(t.Success, bg).Should().BeGreaterOrEqualTo(3, $"{why} Success/{n}");
            Contrast.Ratio(t.Warning, bg).Should().BeGreaterOrEqualTo(3, $"{why} Warning/{n}");
            Contrast.Ratio(t.Error, bg).Should().BeGreaterOrEqualTo(3, $"{why} Error/{n}");
            Contrast.Ratio(t.ErrorInk, bg).Should().BeGreaterOrEqualTo(4.5, $"{why} ErrorInk/{n}");
        }
        Contrast.Ratio(t.OnAccent, t.Accent).Should().BeGreaterOrEqualTo(4.5, why + " texte sur accent");
        Contrast.Ratio(t.HighlightText, t.Highlight).Should().BeGreaterOrEqualTo(4.5, why + " texte de surbrillance");
    }

    public static readonly string[] AccentPresets = { "#0063B1", "#0E7C3A", "#C04000", "#6B2FA0", "#B00020", "#007C89", "#8A6D00", "#D6336C" };
    public static IEnumerable<object[]> Cases() => Modes.SelectMany(m => new[] { (string?)null }.Concat(AccentPresets).Select(a => new object[] { m, a! }));

    [Theory, MemberData(nameof(Cases))]
    public void I5_every_mode_and_accent_meets_the_contrast_floors(ThemeMode m, string? accent) =>
        AssertI5(Tokens(m, accent == null ? null : C(accent)), $"{m}/{accent}");

    [Property(MaxTest = 2000)]
    public void I5_random_accent_keeps_the_floors(byte r, byte g, byte b, int modeIndex) =>
        AssertI5(Tokens(Modes[Math.Abs(modeIndex % Modes.Length)], new RgbColor(r, g, b)), "accent aléatoire");

    [Fact]
    public void All_colors_cover_the_new_tokens()
    {
        var t = Tokens(ThemeMode.Dark);
        t.AllColors().Should().Contain(new[] { t.Field, t.BorderStrong, t.Success, t.Warning, t.Error, t.ErrorInk });
    }

    [Theory]
    [InlineData(13, 1.0, 15, 14, 13, 13, 12)]
    [InlineData(12, 1.0, 14, 13, 12, 12, 11)]
    [InlineData(10, 1.0, 12, 11, 10, 10, 11)]
    [InlineData(13, 1.5, 22.5, 21, 19.5, 19.5, 18)]
    public void Typography_scale_follows_the_base_size_and_never_drops_below_eleven_for_secondary(double size, double scale, double title, double section, double label, double value, double secondary)
    {
        var t = Tokens(ThemeMode.Light, size: size, scale: scale);
        (t.FontTitle, t.FontSection, t.FontSize, t.FontValue, t.FontSecondary).Should().Be((title, section, label, value, secondary));
    }

    [Fact]
    public void Model_defaults_are_13_and_4_and_explicit_settings_are_kept()
    {
        var d = new InterfaceAppearance();
        d.FontSize.Should().Be(13); d.CornerRadius.Should().Be(4);
        var explicitSettings = new InterfaceAppearance(FontSize: 12, CornerRadius: 0).Validated();
        explicitSettings.FontSize.Should().Be(12); explicitSettings.CornerRadius.Should().Be(0);
        new InterfaceAppearance(FontSize: 99, CornerRadius: -1).Validated().Should().Match<InterfaceAppearance>(i => i.FontSize == 13 && i.CornerRadius == 4);
    }

    [Fact]
    public void A_stored_file_without_size_or_radius_reads_the_new_defaults_and_an_explicit_one_is_read_back_identically()
    {
        using var absent = System.Text.Json.JsonDocument.Parse("{\"Interface\":{\"Mode\":\"Dark\"},\"Folio\":{}}");
        AppearanceJson.TryRead(absent.RootElement, out var a).Should().BeTrue();
        a.Interface.FontSize.Should().Be(13); a.Interface.CornerRadius.Should().Be(4);
        using var explicitDoc = System.Text.Json.JsonDocument.Parse("{\"Interface\":{\"Mode\":\"Dark\",\"FontSize\":12,\"CornerRadius\":0,\"Accent\":\"#C04000\",\"WindowFrame\":\"Custom\"},\"Folio\":{}}");
        AppearanceJson.TryRead(explicitDoc.RootElement, out var e).Should().BeTrue();
        e.Interface.FontSize.Should().Be(12); e.Interface.CornerRadius.Should().Be(0); e.Interface.Accent.Should().Be(C("#C04000")); e.Interface.WindowFrame.Should().Be(WindowFrameMode.Custom);
    }
}
