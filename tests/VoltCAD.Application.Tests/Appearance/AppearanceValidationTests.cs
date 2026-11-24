using System.Text.Json;
using FluentAssertions;
using VoltCAD.Application.Appearance;
using Xunit;

namespace VoltCAD.Application.Tests.Appearance;

public class AppearanceValidationTests
{
    internal static AppearanceSettings Random(Random r)
    {
        RgbColor C() => new((byte)r.Next(256), (byte)r.Next(256), (byte)r.Next(256));
        RgbColor? O() => r.Next(3) == 0 ? C() : null;
        var ids = FolioPresets.All.Select(p => p.Id).Append("inconnu").ToArray();
        return new AppearanceSettings(
            new InterfaceAppearance((ThemeMode)r.Next(-1, 7), r.Next(2) == 0 ? C() : null, r.Next(3) == 0 ? "Segoe UI" : null,
                r.Next(5, 25) + (r.Next(2) * 0.5), (Density)r.Next(-1, 4), r.NextDouble() * 3, (r.NextDouble() * 12) - 2, (IconStyle)r.Next(-1, 4)),
            new FolioAppearance((FolioSource)r.Next(-1, 3), ids[r.Next(ids.Length)], new FolioOverrides(O(), O(), O(), O(), O(), O(), O(), O())));
    }

    [Fact]
    public void Validated_is_idempotent_and_always_in_bounds()
    {
        var rnd = new Random(77);
        for (int i = 0; i < 2000; i++)
        {
            var v = Random(rnd).Validated();
            v.Validated().Should().Be(v);
            v.Interface.FontSize.Should().BeInRange(10, 18);
            v.Interface.Scale.Should().BeInRange(0.8, 2.0);
            v.Interface.CornerRadius.Should().BeInRange(0, 8);
            Enum.IsDefined(v.Interface.Mode).Should().BeTrue();
            Enum.IsDefined(v.Interface.Density).Should().BeTrue();
            Enum.IsDefined(v.Interface.Icons).Should().BeTrue();
            if (v.Folio.Source == FolioSource.Preset) FolioPresets.Find(v.Folio.PresetId).Should().NotBeNull();
        }
    }

    [Theory]
    [InlineData(9.5)] [InlineData(18.5)] [InlineData(12.25)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void Out_of_bounds_or_off_step_font_size_returns_to_default(double size)
    {
        new InterfaceAppearance(FontSize: size).Validated().FontSize.Should().Be(12);
    }

    [Theory]
    [InlineData(10)] [InlineData(13.5)] [InlineData(18)]
    public void Valid_font_sizes_are_kept(double size)
    {
        new InterfaceAppearance(FontSize: size).Validated().FontSize.Should().Be(size);
    }

    [Theory]
    [InlineData(0.75)] [InlineData(2.05)] [InlineData(1.02)] [InlineData(double.NaN)]
    public void Bad_scale_returns_to_default(double s) => new InterfaceAppearance(Scale: s).Validated().Scale.Should().Be(1.0);

    [Theory]
    [InlineData(0.8)] [InlineData(1.15)] [InlineData(1.5)] [InlineData(2.0)]
    public void Good_scale_is_kept(double s) => new InterfaceAppearance(Scale: s).Validated().Scale.Should().BeApproximately(s, 1e-12);

    [Theory]
    [InlineData(-1)] [InlineData(8.5)] [InlineData(double.NaN)]
    public void Bad_corner_radius_returns_to_default(double r) => new InterfaceAppearance(CornerRadius: r).Validated().CornerRadius.Should().Be(0);

    [Theory]
    [InlineData("A/B")] [InlineData("A\\B")] [InlineData("C:")] [InlineData("A\nB")] [InlineData("..\\..\\x")] [InlineData("")]
    public void Bad_font_family_becomes_system_font(string f) => new InterfaceAppearance(FontFamily: f).Validated().FontFamily.Should().BeNull();

    [Fact]
    public void Font_family_longer_than_64_chars_is_refused_and_64_is_kept()
    {
        new InterfaceAppearance(FontFamily: new string('a', 65)).Validated().FontFamily.Should().BeNull();
        new InterfaceAppearance(FontFamily: new string('a', 64)).Validated().FontFamily.Should().HaveLength(64);
        new InterfaceAppearance(FontFamily: "Segoe UI").Validated().FontFamily.Should().Be("Segoe UI");
    }

    [Fact]
    public void Unknown_preset_or_enum_returns_to_follow_interface_and_empty_overrides_are_normalized()
    {
        new FolioAppearance(FolioSource.Preset, "nope").Validated().Should().Be(new FolioAppearance());
        new FolioAppearance(FolioSource.Preset, null).Validated().Should().Be(new FolioAppearance());
        new FolioAppearance((FolioSource)42, "dark").Validated().Should().Be(new FolioAppearance());
        new FolioAppearance(FolioSource.FollowInterface, "dark", new FolioOverrides()).Validated().Should().Be(new FolioAppearance());
        new FolioAppearance(FolioSource.Preset, "dark").Validated().Should().Be(new FolioAppearance(FolioSource.Preset, "dark"));
    }

    [Fact]
    public void Json_roundtrip_keeps_everything_and_writes_colors_as_hex_and_enums_as_names()
    {
        var s = new AppearanceSettings(
            new InterfaceAppearance(ThemeMode.Monochrome, new RgbColor(0x2D, 0x7F, 0xF9), "Segoe UI", 13.5, Density.Compact, 1.25, 4, IconStyle.Bold),
            new FolioAppearance(FolioSource.Preset, "dark", new FolioOverrides(Wire: new RgbColor(0x5A, 0x86, 0xFF))));
        var json = AppearanceJson.Serialize(s);
        json.Should().Contain("\"#2D7FF9\"").And.Contain("\"Monochrome\"").And.Contain("\"Compact\"").And.NotContain("null");
        AppearanceJson.TryRead(JsonDocument.Parse(json).RootElement, out var back).Should().BeTrue();
        back.Should().Be(s);
    }

    [Fact]
    public void Json_with_missing_fields_uses_defaults_and_unknown_fields_are_ignored()
    {
        AppearanceJson.TryRead(JsonDocument.Parse("{\"Interface\":{\"Mode\":\"Dark\",\"Zorg\":1}}").RootElement, out var s).Should().BeTrue();
        s.Interface.Mode.Should().Be(ThemeMode.Dark);
        s.Interface.FontSize.Should().Be(12);
        s.Folio.Should().Be(new FolioAppearance());
    }

    [Theory]
    [InlineData("{\"Interface\":{\"Accent\":\"red\"}}")] [InlineData("{\"Interface\":{\"FontSize\":\"x\"}}")] [InlineData("[]")] [InlineData("42")] [InlineData("null")]
    [InlineData("{\"Interface\":{\"Mode\":\"Nope\"}}")] [InlineData("{\"Folio\":{\"Overrides\":{\"Ink\":\"#12\"}}}")]
    public void Unreadable_json_is_reported_false_and_never_throws(string json)
    {
        AppearanceJson.TryRead(JsonDocument.Parse(json).RootElement, out var s).Should().BeFalse();
        s.Should().Be(AppearanceSettings.Default);
    }

    [Fact]
    public void Random_json_values_never_throw()
    {
        var rnd = new Random(5);
        string[] atoms = { "null", "true", "1", "-3.5", "1e400", "\"#GG0000\"", "\"Dark\"", "{}", "[]", "\"x\"", "\"#00FF00\"", "99999999999" };
        string[] keys = { "Interface", "Folio", "Mode", "Accent", "FontFamily", "FontSize", "Density", "Scale", "CornerRadius", "Icons", "Source", "PresetId", "Overrides", "Ink" };
        for (int i = 0; i < 1000; i++)
        {
            string Obj(int depth) => "{" + string.Join(",", Enumerable.Range(0, rnd.Next(0, 5)).Select(_ =>
                $"\"{keys[rnd.Next(keys.Length)]}\":" + (depth < 3 && rnd.Next(2) == 0 ? Obj(depth + 1) : atoms[rnd.Next(atoms.Length)])).DistinctBy(x => x[..x.IndexOf(':')])) + "}";
            using var doc = JsonDocument.Parse(Obj(0));
            var act = () => { if (AppearanceJson.TryRead(doc.RootElement, out var s)) s.Validated(); };
            act.Should().NotThrow();
        }
    }
}
