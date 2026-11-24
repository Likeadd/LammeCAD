using System.Text;
using System.Text.Json;
using FluentAssertions;
using VoltCAD.Application.Appearance;
using Xunit;

namespace VoltCAD.UI.Tests;

/// <summary>P16/L6-a : persistance et migration de ui.json (A2), version future conservee, entrees non fiables.</summary>
public class AppearancePersistenceTests
{
    private static string Write(Rig rig, string content)
    {
        Directory.CreateDirectory(rig.UiDir);
        var p = UiSettings.FilePath(rig.UiDir);
        File.WriteAllText(p, content);
        return p;
    }

    private static AppearanceSettings Light => AppearanceSettings.Default;

    [Fact]
    public void A2_missing_empty_or_legacy_files_read_as_the_current_behaviour()
    {
        using var rig = new Rig();
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(Light, "aucun fichier");
        Write(rig, "{}");
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(Light);
        Write(rig, "{\"DarkTheme\":true}");
        UiSettings.Load(rig.UiDir).Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
        UiSettings.Load(rig.UiDir).Appearance.Folio.Should().Be(new FolioAppearance());
        Write(rig, "{\"Theme\":\"HighContrast\"}");
        UiSettings.Load(rig.UiDir).Appearance.Interface.Mode.Should().Be(ThemeMode.HighContrast);
        Write(rig, "{\"Theme\":\"System\",\"DarkTheme\":true}");
        UiSettings.Load(rig.UiDir).Appearance.Interface.Mode.Should().Be(ThemeMode.System);
        Write(rig, "{\"DarkTheme\":false}");
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(Light);
    }

    [Fact]
    public void A2_rewrite_keeps_the_Theme_mirror_for_older_versions_and_other_settings()
    {
        using var rig = new Rig();
        Write(rig, "{\"DarkTheme\":true,\"Language\":\"en\",\"ShowGrid\":false,\"Workspace\":\"w1\"}");
        var s = UiSettings.Load(rig.UiDir);
        s.Appearance = s.Appearance with { Interface = s.Appearance.Interface with { Mode = ThemeMode.HighContrast } };
        s.Save(rig.UiDir);
        var text = File.ReadAllText(UiSettings.FilePath(rig.UiDir));
        text.Should().Contain("\"Theme\": \"HighContrast\"").And.Contain("\"AppearanceVersion\": 1").And.NotContain("DarkTheme");
        var back = UiSettings.Load(rig.UiDir);
        back.Appearance.Interface.Mode.Should().Be(ThemeMode.HighContrast);
        (back.Language, back.ShowGrid, back.Workspace).Should().Be(("en", false, "w1"));
        back.Theme.Should().Be(ThemeMode.HighContrast);
    }

    [Fact]
    public void Monochrome_is_mirrored_as_Light_so_that_older_builds_still_read_the_file()
    {
        using var rig = new Rig();
        var s = new UiSettings { Language = "fr" };
        s.Appearance = Light with { Interface = new InterfaceAppearance(ThemeMode.Monochrome) };
        s.Save(rig.UiDir);
        var text = File.ReadAllText(UiSettings.FilePath(rig.UiDir));
        text.Should().Contain("\"Theme\": \"Light\"").And.Contain("\"Monochrome\"");
        UiSettings.Load(rig.UiDir).Appearance.Interface.Mode.Should().Be(ThemeMode.Monochrome, "l'objet Appearance prime sur le miroir");
    }

    [Fact]
    public void Version_1_complete_roundtrip()
    {
        using var rig = new Rig();
        var a = new AppearanceSettings(
            new InterfaceAppearance(ThemeMode.Dark, new RgbColor(1, 2, 3), "Segoe UI", 14, Density.Comfortable, 1.5, 4, IconStyle.Thin),
            new FolioAppearance(FolioSource.Preset, "mono-white-on-black", new FolioOverrides(Grid: new RgbColor(9, 9, 9))));
        new UiSettings { Appearance = a }.Save(rig.UiDir);
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(a);
    }

    [Fact]
    public void Out_of_bounds_values_are_brought_back_without_exception()
    {
        using var rig = new Rig();
        Write(rig, "{\"Theme\":\"Dark\",\"AppearanceVersion\":1,\"Appearance\":{\"Interface\":{\"Mode\":\"Dark\",\"FontSize\":99,\"Scale\":9,\"CornerRadius\":-4,\"FontFamily\":\"a/b\"},\"Folio\":{\"Source\":\"Preset\",\"PresetId\":\"zzz\"}}}");
        var a = UiSettings.Load(rig.UiDir).Appearance;
        a.Interface.Should().Be(new InterfaceAppearance(ThemeMode.Dark));
        a.Folio.Should().Be(new FolioAppearance());
    }

    [Fact]
    public void Unreadable_v1_appearance_object_falls_back_to_the_Theme_field_and_keeps_the_rest()
    {
        using var rig = new Rig();
        Write(rig, "{\"Theme\":\"Dark\",\"Language\":\"en\",\"AppearanceVersion\":1,\"Appearance\":{\"Interface\":{\"Accent\":\"rouge\"}}}");
        var s = UiSettings.Load(rig.UiDir);
        s.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark);
        s.Language.Should().Be("en");
    }

    [Fact]
    public void Future_version_is_derived_from_Theme_and_kept_byte_for_byte_until_the_user_changes_it()
    {
        using var rig = new Rig();
        var nl = Environment.NewLine;
        var original = string.Join(nl,
            "{",
            "  \"Theme\": \"Dark\",",
            "  \"Language\": \"en\",",
            "  \"ShowGrid\": true,",
            "  \"SnapToGrid\": true,",
            "  \"ShowRulers\": false,",
            "  \"Workspace\": null,",
            "  \"AppearanceVersion\": 2,",
            "  \"Appearance\": {",
            "    \"Zorg\": [",
            "      1,",
            "      2,",
            "      {",
            "        \"a\": 3",
            "      }",
            "    ],",
            "    \"Interface\": {",
            "      \"Theme\": \"Neon\"",
            "    }",
            "  }",
            "}");
        var path = Write(rig, original);
        var s = UiSettings.Load(rig.UiDir);
        s.Appearance.Interface.Mode.Should().Be(ThemeMode.Dark, "apparence par defaut derivee de Theme");
        s.Appearance.Folio.Should().Be(new FolioAppearance());
        s.Save(rig.UiDir);
        File.ReadAllText(path).Should().Be(original);

        s.Appearance = s.Appearance with { Interface = s.Appearance.Interface with { Mode = ThemeMode.Light } };
        s.Save(rig.UiDir);
        var text = File.ReadAllText(path);
        text.Should().Contain("\"AppearanceVersion\": 1").And.NotContain("Zorg");
    }

    [Fact]
    public void Oversized_or_garbage_files_give_defaults_and_never_throw()
    {
        using var rig = new Rig();
        Write(rig, "{\"Theme\":\"Dark\",\"Language\":\"" + new string('x', 1_100_000) + "\"}");
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(Light, "plus de 1 Mio");
        Write(rig, "{ pas du json");
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(Light);
        Write(rig, "[1,2,3]");
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(Light);
        Write(rig, "{\"Theme\":\"Klingon\"}");
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(Light);
        File.WriteAllBytes(UiSettings.FilePath(rig.UiDir), new byte[] { 0xFF, 0xFE, 0x00, 0x80, 0x7B });
        UiSettings.Load(rig.UiDir).Appearance.Should().Be(Light);
    }

    [Fact]
    public void Random_ui_json_files_never_throw()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.UiDir);
        var rnd = new Random(2024);
        string[] atoms = { "null", "true", "false", "0", "2", "1.5", "-1", "\"Dark\"", "\"x\"", "{}", "[]", "\"#12\"", "1e999", "\"Monochrome\"" };
        string[] keys = { "Theme", "DarkTheme", "Language", "ShowGrid", "AppearanceVersion", "Appearance", "Interface", "Folio", "Mode", "Workspace", "Overrides", "Ink" };
        var path = UiSettings.FilePath(rig.UiDir);
        for (int i = 0; i < 1000; i++)
        {
            string Obj(int d) => "{" + string.Join(",", Enumerable.Range(0, rnd.Next(0, 6)).Select(_ => $"\"{keys[rnd.Next(keys.Length)]}\":" + (d < 3 && rnd.Next(3) == 0 ? Obj(d + 1) : atoms[rnd.Next(atoms.Length)]))) + "}";
            var text = Obj(0);
            File.WriteAllText(path, i % 10 == 0 ? text[..Math.Max(1, rnd.Next(text.Length))] : text);
            var act = () =>
            {
                var s = UiSettings.Load(rig.UiDir);
                _ = s.Appearance; _ = s.Theme;
                s.Save(rig.UiDir);
            };
            act.Should().NotThrow();
        }
    }

    [Fact]
    public void Written_json_is_valid_and_stays_small()
    {
        using var rig = new Rig();
        new UiSettings { Appearance = Light with { Interface = new InterfaceAppearance(ThemeMode.Dark) } }.Save(rig.UiDir);
        var bytes = File.ReadAllBytes(UiSettings.FilePath(rig.UiDir));
        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(bytes));
        doc.RootElement.GetProperty("AppearanceVersion").GetInt32().Should().Be(AppearanceSettings.Version);
        bytes.Length.Should().BeLessThan(2000);
    }
}
