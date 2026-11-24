using FluentAssertions;
using VoltCAD.Application.Appearance;
using Xunit;

namespace VoltCAD.Application.Tests.Appearance;

public class AppearanceComposerTests
{
    private static AppearanceSettings With(ThemeMode m) => AppearanceSettings.Default with { Interface = AppearanceSettings.Default.Interface with { Mode = m } };

    [Theory]
    [InlineData(ThemeMode.Light, "light")] [InlineData(ThemeMode.Dark, "dark")]
    [InlineData(ThemeMode.HighContrast, "high-contrast")] [InlineData(ThemeMode.Monochrome, "mono-black-on-white")]
    public void Follow_interface_gives_the_matching_preset(ThemeMode m, string preset)
    {
        AppearanceComposer.Folio(With(m), m).Should().Be(FolioPresets.Find(preset));
    }

    [Fact]
    public void Default_is_light_with_no_override_and_square_corners()
    {
        var d = AppearanceSettings.Default;
        d.Interface.Mode.Should().Be(ThemeMode.Light);
        d.Interface.CornerRadius.Should().Be(0);
        d.Folio.Should().Be(new FolioAppearance());
        d.Validated().Should().Be(d);
    }

    [Fact]
    public void Preset_is_independent_of_the_interface_mode_and_overrides_apply_per_role()
    {
        var s = With(ThemeMode.Light) with { Folio = new FolioAppearance(FolioSource.Preset, "mono-white-on-black", new FolioOverrides(Wire: new RgbColor(1, 2, 3))) };
        var p = AppearanceComposer.Folio(s, ThemeMode.Light);
        p.Wire.Should().Be(new RgbColor(1, 2, 3));
        p.Paper.Should().Be(FolioPresets.Find("mono-white-on-black")!.Paper);
        p.Ink.Should().Be(new RgbColor(255, 255, 255));
    }

    [Fact]
    public void A6_high_contrast_follow_ignores_overrides_but_an_explicit_preset_keeps_them()
    {
        var o = new FolioOverrides(Ink: new RgbColor(9, 9, 9));
        AppearanceComposer.Folio(With(ThemeMode.HighContrast) with { Folio = new FolioAppearance(FolioSource.FollowInterface, null, o) }, ThemeMode.HighContrast)
            .Should().Be(FolioPresets.HighContrast);
        AppearanceComposer.Folio(With(ThemeMode.HighContrast) with { Folio = new FolioAppearance(FolioSource.Preset, "light", o) }, ThemeMode.HighContrast)
            .Ink.Should().Be(new RgbColor(9, 9, 9));
    }

    [Fact]
    public void System_mode_must_be_resolved_first()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AppearanceComposer.Folio(With(ThemeMode.System), ThemeMode.System));
    }

    [Fact]
    public void A9_composer_is_deterministic_for_random_settings()
    {
        var rnd = new Random(9);
        for (int i = 0; i < 1000; i++)
        {
            var s = AppearanceValidationTests.Random(rnd);
            var m = (ThemeMode)rnd.Next(0, 3);
            AppearanceComposer.Folio(s, m).Should().Be(AppearanceComposer.Folio(s, m));
            AppearanceComposer.Folio(s.Validated(), m).Should().Be(AppearanceComposer.Folio(s.Validated(), m));
        }
    }

    [Fact]
    public void Roles_get_and_with_cover_the_eight_roles()
    {
        var p = FolioPresets.Light;
        foreach (var r in Enum.GetValues<FolioRole>())
        {
            var c = new RgbColor(7, 8, 9);
            var o = new FolioOverrides().With(r, c);
            AppearanceComposer.ApplyOverrides(p, o).Get(r).Should().Be(c, r.ToString());
            o.With(r, null).Should().Be(new FolioOverrides());
        }
        Enum.GetValues<FolioRole>().Should().HaveCount(8);
    }
}
