using System.Text.Json;
using FluentAssertions;
using FsCheck;
using FsCheck.Xunit;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.Application.Tests.Appearance;

public class AppearanceValidationTests
{
    private static Gen<RgbColor> GenColor() =>
        from r in Gen.Choose(0, 255) from g in Gen.Choose(0, 255) from b in Gen.Choose(0, 255) select new RgbColor((byte)r, (byte)g, (byte)b);

    private static Gen<RgbColor?> GenOptColor(int noneWeight) =>
        Gen.Frequency(new[] { Tuple.Create(noneWeight, Gen.Constant<RgbColor?>(null)), Tuple.Create(1, GenColor().Select(c => (RgbColor?)c)) });

    private static Gen<double> GenDouble(int min, int max) => Gen.Choose(min, max).Select(x => x / 1000.0);

    /// <summary>Réglages aléatoires, y compris hors bornes et énumérations non définies (FsCheck).</summary>
    internal static Gen<AppearanceSettings> GenSettings()
    {
        var ids = FolioPresets.All.Select(p => p.Id).Append("inconnu").ToArray();
        var iface =
            from mode in Gen.Choose(-1, 6) from accent in GenOptColor(1) from font in Gen.Elements("Segoe UI", null, "a/b")
            from size in Gen.Choose(5, 24) from half in Gen.Elements(0.0, 0.5) from density in Gen.Choose(-1, 3)
            from scale in GenDouble(0, 3000) from radius in GenDouble(-2000, 10000) from icons in Gen.Choose(-1, 3)
            select new InterfaceAppearance((ThemeMode)mode, accent, font, size + half, (Density)density, scale, radius, (IconStyle)icons);
        var overrides =
            from a in GenOptColor(2) from b in GenOptColor(2) from c in GenOptColor(2) from d in GenOptColor(2)
            from e in GenOptColor(2) from f in GenOptColor(2) from g in GenOptColor(2) from h in GenOptColor(2)
            select new FolioOverrides(a, b, c, d, e, f, g, h);
        var folio = from src in Gen.Choose(-1, 2) from id in Gen.Elements(ids) from o in overrides select new FolioAppearance((FolioSource)src, id, o);
        return from i in iface from f in folio select new AppearanceSettings(i, f);
    }

    [Property(MaxTest = 2000)]
    public Property Validated_is_idempotent_and_always_in_bounds() => Prop.ForAll(Arb.From(GenSettings()), s =>
    {
        var v = s.Validated();
        v.Validated().Should().Be(v);
        v.Interface.FontSize.Should().BeInRange(10, 18);
        v.Interface.Scale.Should().BeInRange(0.8, 2.0);
        v.Interface.CornerRadius.Should().BeInRange(0, 8);
        Enum.IsDefined(v.Interface.Mode).Should().BeTrue();
        Enum.IsDefined(v.Interface.Density).Should().BeTrue();
        Enum.IsDefined(v.Interface.Icons).Should().BeTrue();
        if (v.Folio.Source == FolioSource.Preset) FolioPresets.Find(v.Folio.PresetId).Should().NotBeNull();
        return true;
    });

    [Theory]
    [InlineData(9.5)] [InlineData(18.5)] [InlineData(12.25)] [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void Out_of_bounds_or_off_step_font_size_returns_to_default(double size)
    {
        new InterfaceAppearance(FontSize: size).Validated().FontSize.Should().Be(13);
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
    public void Bad_corner_radius_returns_to_default(double r) => new InterfaceAppearance(CornerRadius: r).Validated().CornerRadius.Should().Be(4);

    [Theory]
    [InlineData("A/B")] [InlineData("A\\B")] [InlineData("C:")] [InlineData("A\nB")] [InlineData("..\\..\\x")] [InlineData("")]
    [InlineData("x#y")] [InlineData("Segoe UI#")] [InlineData("A,B")] [InlineData("%5C%5Cserver%5Cshare#X")] [InlineData("100%")]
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
        s.Interface.FontSize.Should().Be(13);
        s.Folio.Should().Be(new FolioAppearance());
    }

    [Theory]
    [InlineData("[]")] [InlineData("42")] [InlineData("null")] [InlineData("\"x\"")]
    public void Unreadable_json_is_reported_false_and_never_throws(string json)
    {
        AppearanceJson.TryRead(JsonDocument.Parse(json).RootElement, out var s).Should().BeFalse();
        s.Should().Be(AppearanceSettings.Default);
    }

    private static Gen<string> GenJsonObject(string[] keys, string[] atoms, int depth)
    {
        var value = depth < 3 ? Gen.Frequency(new[] { Tuple.Create(1, GenJsonObject(keys, atoms, depth + 1)), Tuple.Create(1, Gen.Elements(atoms)) }) : Gen.Elements(atoms);
        var prop = from k in Gen.Elements(keys) from v in value select (k, v);
        return from n in Gen.Choose(0, 4) from props in Gen.ListOf(n, prop)
               select "{" + string.Join(",", props.DistinctBy(p => p.k).Select(p => $"\"{p.k}\":{p.v}")) + "}";
    }

    [Property(MaxTest = 1000)]
    public Property Random_json_values_never_throw()
    {
        string[] atoms = { "null", "true", "1", "-3.5", "1e400", "\"#GG0000\"", "\"Dark\"", "{}", "[]", "\"x\"", "\"#00FF00\"", "99999999999" };
        string[] keys = { "Interface", "Folio", "Mode", "Accent", "FontFamily", "FontSize", "Density", "Scale", "CornerRadius", "Icons", "Source", "PresetId", "Overrides", "Ink" };
        return Prop.ForAll(Arb.From(GenJsonObject(keys, atoms, 0)), json =>
        {
            using var doc = JsonDocument.Parse(json);
            if (AppearanceJson.TryRead(doc.RootElement, out var s)) s.Validated();
            return true;
        });
    }
}
