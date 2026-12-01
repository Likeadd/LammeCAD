using System.Text.Json;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.Application.Tests.Appearance;

/// <summary>Correctifs de la revue L6-a : M1 (filet 1,5:1 dans le composeur), m1/m3 (lecture tolérante champ par champ), m6 (muted).</summary>
public class AppearanceReviewFixTests
{
    private static readonly RgbColor Black = new(0, 0, 0);
    private static readonly RgbColor White = new(255, 255, 255);

    private static AppearanceSettings Follow(FolioOverrides o) =>
        AppearanceSettings.Default with { Folio = new FolioAppearance(FolioSource.FollowInterface, null, o) };

    private static AppearanceSettings Read(string json, ThemeMode fallback = ThemeMode.Light)
    {
        using var doc = JsonDocument.Parse(json);
        AppearanceJson.TryRead(doc.RootElement, fallback, out var s).Should().BeTrue();
        return s;
    }

    // ---------- M1 ----------

    [Fact]
    public void M1_black_ink_and_wire_overrides_chosen_in_light_stay_readable_when_the_mode_switches_to_dark()
    {
        var s = Follow(new FolioOverrides(Ink: Black, Wire: Black));
        var light = AppearanceComposer.FolioSafe(s, ThemeMode.Light);
        light.Ink.Should().Be(Black); light.Wire.Should().Be(Black);
        var dark = AppearanceComposer.FolioSafe(s, ThemeMode.Dark);
        dark.Ink.Should().Be(FolioPresets.Dark.Ink, "surcharge illisible ignorée pour ce mode");
        dark.Wire.Should().Be(FolioPresets.Dark.Wire);
        Contrast.Ratio(dark.Ink, dark.Paper).Should().BeGreaterOrEqualTo(1.5);
        FolioContrast.Evaluate(dark).Refusals.Should().BeEmpty();
    }

    [Fact]
    public void M1_a_paper_override_that_hides_the_drawing_is_ignored_and_a_visible_one_is_kept()
    {
        var cream = new RgbColor(0xF5, 0xF5, 0xDC);
        AppearanceComposer.FolioSafe(Follow(new FolioOverrides(Paper: cream)), ThemeMode.Light).Paper.Should().Be(cream);
        var bad = AppearanceComposer.FolioSafe(Follow(new FolioOverrides(Paper: Black)), ThemeMode.Light);
        bad.Paper.Should().Be(FolioPresets.Light.Paper, "papier noir + encre noire : surcharge ignorée");
    }

    [Fact]
    public void M1_unreadable_overrides_of_a_preset_are_ignored_too()
    {
        var s = AppearanceSettings.Default with { Folio = new FolioAppearance(FolioSource.Preset, "mono-black-on-white", new FolioOverrides(Ink: White, Wire: White)) };
        var p = AppearanceComposer.FolioSafe(s, ThemeMode.HighContrast);
        p.Ink.Should().Be(FolioPresets.MonoBlackOnWhite.Ink);
        p.Wire.Should().Be(FolioPresets.MonoBlackOnWhite.Wire);
    }

    [Property(MaxTest = 2000)]
    public Property M1_for_any_settings_and_mode_the_composed_folio_never_hides_ink_or_wire()
    {
        var arb = Arb.From(AppearanceValidationTests.GenSettings());
        var modes = Gen.Elements(ThemeMode.Light, ThemeMode.Dark, ThemeMode.Monochrome, ThemeMode.HighContrast);
        return Prop.ForAll(arb, Arb.From(modes), (s, m) =>
        {
            var p = AppearanceComposer.FolioSafe(s.Validated(), m);
            return Contrast.Ratio(p.Ink, p.Paper) >= FolioContrast.RefusalBelow && Contrast.Ratio(p.Wire, p.Paper) >= FolioContrast.RefusalBelow;
        });
    }

    // ---------- m1 : champ illisible = ce champ seulement ----------

    [Fact]
    public void M1_one_unreadable_color_only_loses_that_field()
    {
        var s = Read("{\"Interface\":{\"Mode\":\"Dark\",\"FontSize\":14},\"Folio\":{\"Overrides\":{\"Wire\":\"#FF0000\",\"Ink\":\"#12345\"}}}");
        s.Interface.Mode.Should().Be(ThemeMode.Dark);
        s.Interface.FontSize.Should().Be(14);
        s.Folio.Overrides!.Wire.Should().Be(new RgbColor(255, 0, 0));
        s.Folio.Overrides.Ink.Should().BeNull();
    }

    [Theory]
    [InlineData("{\"Interface\":{\"Accent\":\"red\",\"FontSize\":\"x\",\"Scale\":1.5,\"Density\":\"Comfortable\"}}")]
    [InlineData("{\"Interface\":{\"Accent\":{},\"FontSize\":[1],\"Scale\":1.5,\"Density\":\"Comfortable\"}}")]
    public void M1_wrongly_typed_fields_fall_back_individually(string json)
    {
        var s = Read(json);
        s.Interface.Accent.Should().BeNull();
        s.Interface.Validated().FontSize.Should().Be(13);
        s.Interface.Scale.Should().Be(1.5);
        s.Interface.Density.Should().Be(Density.Comfortable);
    }

    [Fact]
    public void M1_a_missing_or_unreadable_mode_uses_the_fallback_mode()
    {
        Read("{\"Interface\":{\"Accent\":\"rouge\"}}", ThemeMode.Dark).Interface.Mode.Should().Be(ThemeMode.Dark);
        Read("{\"Interface\":{\"Mode\":\"Nope\"}}", ThemeMode.Dark).Interface.Mode.Should().Be(ThemeMode.Dark);
        Read("{\"Interface\":{\"Mode\":\"Light\"}}", ThemeMode.Dark).Interface.Mode.Should().Be(ThemeMode.Light);
    }

    [Theory]
    [InlineData("{\"Folio\":\"x\",\"Interface\":3}")] [InlineData("{\"Folio\":{\"Overrides\":\"x\"}}")] [InlineData("{\"Folio\":{\"Source\":4,\"PresetId\":7}}")]
    public void M1_wrongly_typed_objects_give_defaults_for_that_part(string json)
    {
        var s = Read(json);
        s.Folio.Validated().Should().Be(new FolioAppearance());
        s.Interface.Validated().Should().Be(new InterfaceAppearance());
    }

    // ---------- m3 : énumérations strictes ----------

    [Theory]
    [InlineData("4")] [InlineData("\"Dark, HighContrast\"")] [InlineData("\"dark\"")] [InlineData("\"DARK\"")] [InlineData("[\"Dark\"]")] [InlineData("\"1\"")]
    public void M3_enumerations_refuse_integers_flag_lists_and_wrong_case(string mode)
    {
        Read("{\"Interface\":{\"Mode\":" + mode + "}}", ThemeMode.Light).Interface.Mode.Should().Be(ThemeMode.Light);
        Read("{\"Interface\":{\"Mode\":" + mode + "}}", ThemeMode.Dark).Interface.Mode.Should().Be(ThemeMode.Dark, "champ ignoré : repli");
    }

    [Fact]
    public void M3_exact_case_names_are_read()
    {
        Read("{\"Interface\":{\"Mode\":\"Monochrome\",\"Density\":\"Compact\",\"Icons\":\"Bold\"},\"Folio\":{\"Source\":\"Preset\",\"PresetId\":\"dark\"}}")
            .Should().Be(new AppearanceSettings(new InterfaceAppearance(ThemeMode.Monochrome, Density: Density.Compact, Icons: IconStyle.Bold), new FolioAppearance(FolioSource.Preset, "dark")));
    }

    // ---------- m6 ----------

    [Fact]
    public void M6_the_muted_role_is_checked_as_text_with_a_warning_only()
    {
        var p = FolioPresets.Light with { Muted = White };
        var r = FolioContrast.Evaluate(p);
        r.Warnings.Should().Contain(w => w.Pair == "muted/paper");
        r.Refusals.Should().BeEmpty();
        FolioContrast.Evaluate(FolioPresets.Light).Warnings.Should().NotContain(w => w.Pair == "muted/paper");
    }
}
