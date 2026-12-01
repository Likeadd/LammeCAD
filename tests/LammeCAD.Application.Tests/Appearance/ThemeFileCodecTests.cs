using System.Diagnostics;
using System.Text;
using FluentAssertions;
using FsCheck;
using LammeCAD.Application.Appearance;
using Xunit;

namespace LammeCAD.Application.Tests.Appearance;

/// <summary>P16/L6-c : codec <c>lammecad-theme/1</c>, entrée non fiable (A8) : refus intégral, jamais d'exception.</summary>
public class ThemeFileCodecTests
{
    private const string Valid = """
        { "format": "lammecad-theme/1", "name": "Atelier", "interface": { "mode": "Dark", "accent": "#2D7FF9", "fontFamily": "Segoe UI",
          "fontSize": 12, "density": "Normal", "scale": 1.0, "cornerRadius": 4, "icons": "Regular" },
          "folio": { "source": "Preset", "presetId": "dark", "overrides": { "wire": "#5A86FF" } } }
        """;

    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    private static ThemeParseResult P(string s) => ThemeFileCodec.TryParse(B(s));

    private static void Refused(string json, string rule)
    {
        var r = P(json);
        r.Ok.Should().BeFalse(json);
        r.Refusal!.Rule.Should().Be(rule, json);
        r.Theme.Should().BeNull();
    }

    private static string With(string from, string to) => Valid.Replace(from, to);

    [Fact]
    public void The_example_of_the_spec_is_read_exactly()
    {
        var r = P(Valid);
        r.Ok.Should().BeTrue(r.Refusal?.Rule);
        r.Theme.Should().Be(new ThemeFile("Atelier",
            new InterfaceAppearance(ThemeMode.Dark, new RgbColor(0x2D, 0x7F, 0xF9), "Segoe UI", 12, Density.Normal, 1.0, 4, IconStyle.Regular),
            new FolioAppearance(FolioSource.Preset, "dark", new FolioOverrides(Wire: new RgbColor(0x5A, 0x86, 0xFF)))));
    }

    [Fact]
    public void Minimal_file_gives_defaults_and_system_mode_is_allowed()
    {
        var r = P("""{"format":"lammecad-theme/1","name":"Mini","interface":{"mode":"System"}}""");
        r.Ok.Should().BeTrue();
        r.Theme!.Interface.Mode.Should().Be(ThemeMode.System);
        r.Theme.Folio.Should().Be(new FolioAppearance());
    }

    [Fact]
    public void A_font_missing_from_the_machine_is_accepted_and_kept()
    {
        var r = P(With("Segoe UI", "Police Inexistante XYZ"));
        r.Ok.Should().BeTrue();
        r.Theme!.Interface.FontFamily.Should().Be("Police Inexistante XYZ");
    }

    // ---------- chaque règle de refus ----------

    [Fact]
    public void Size_over_64_kib_is_refused_before_parsing_and_exactly_64_kib_is_not_a_size_refusal()
    {
        var pad = new string(' ', ThemeFileCodec.MaxBytes - B(Valid).Length);
        ThemeFileCodec.TryParse(B(Valid + pad)).Ok.Should().BeTrue("64 Kio pile");
        var r = ThemeFileCodec.TryParse(B(Valid + pad + " "));
        r.Refusal!.Rule.Should().Be("size");
        ThemeFileCodec.TryParse(new byte[ThemeFileCodec.MaxBytes + 1]).Refusal!.Rule.Should().Be("size");
    }

    [Fact]
    public void Invalid_utf8_and_foreign_boms_are_refused_but_the_utf8_bom_is_accepted()
    {
        var bad = B(Valid).ToList(); bad.Insert(20, 0xFF);
        ThemeFileCodec.TryParse(bad.ToArray()).Refusal!.Rule.Should().Be("encoding");
        ThemeFileCodec.TryParse(new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes(Valid)).ToArray()).Refusal!.Rule.Should().Be("encoding");
        ThemeFileCodec.TryParse(new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes(Valid)).ToArray()).Refusal!.Rule.Should().Be("encoding");
        ThemeFileCodec.TryParse(new byte[] { 0xEF, 0xBB, 0xBF }.Concat(B(Valid)).ToArray()).Ok.Should().BeTrue();
    }

    [Theory]
    [InlineData("")] [InlineData("   ")] [InlineData("not json")] [InlineData("[]")] [InlineData("\"x\"")] [InlineData("{")]
    [InlineData("{\"format\":\"lammecad-theme/1\",\"name\":\"A\"} trailing")] [InlineData("{\"format\":\"lammecad-theme/1\",\"name\":\"A\",}")]
    [InlineData("{/*c*/\"format\":\"lammecad-theme/1\",\"name\":\"A\"}")]
    public void Malformed_json_is_refused_as_syntax(string json) => Refused(json, "syntax");

    [Fact]
    public void Depth_five_is_refused_and_depth_four_nesting_is_the_limit()
    {
        Refused("""{"format":"lammecad-theme/1","name":"A","a":{"b":{"c":{"d":{}}}}}""", "depth");
        Refused("""{"format":"lammecad-theme/1","name":"A","folio":{"overrides":{"wire":{"x":{"y":1}}}}}""", "depth");
        // profondeur 4 (limite) : lue, puis refusée pour une autre raison que la profondeur
        P("""{"format":"lammecad-theme/1","name":"A","a":{"b":{"c":1}}}""").Refusal!.Rule.Should().Be("unknown");
    }

    [Theory]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","name":"B"}""")]
    [InlineData("""{"format":"lammecad-theme/1","na\u006de":"A","name":"B"}""")]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","interface":{"mode":"Dark","mode":"Light"}}""")]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","folio":{"overrides":{"wire":"#000000","wire":"#FFFFFF"}}}""")]
    public void Duplicate_keys_are_refused(string json) => Refused(json, "duplicate");

    [Theory]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","extra":1}""")]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","interface":{"mode":"Dark","blur":3}}""")]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","folio":{"overrides":{"sky":"#000000"}}}""")]
    [InlineData("""{"format":"lammecad-theme/1","name":"A","folio":{"overrides":{"Wire":"#000000"}}}""")]
    public void Unknown_properties_are_refused(string json) => Refused(json, "unknown");

    [Fact]
    public void Format_must_be_exactly_v1_and_a_future_version_says_newer()
    {
        Refused(With("lammecad-theme/1", "other/1"), "format");
        Refused(With("lammecad-theme/1", "LAMMECAD-THEME/1"), "format");
        Refused(With("lammecad-theme/1", "lammecad-theme/2"), "newer");
        Refused(With("lammecad-theme/1", "lammecad-theme/10"), "newer");
        Refused("""{"name":"A"}""", "missing");
        Refused("""{"format":"lammecad-theme/1"}""", "missing");
        Refused("""{"format":1,"name":"A"}""", "type");
    }

    [Theory]
    [InlineData("")] [InlineData("  ")] [InlineData(" lead")] [InlineData("trail ")] [InlineData("a\\u0007b")] [InlineData("a\\nb")]
    [InlineData("..\\\\..\\\\evil")] [InlineData("../evil")] [InlineData("C:evil")] [InlineData("a/b")] [InlineData("a*b")] [InlineData("a?b")]
    [InlineData("a|b")] [InlineData("a<b")] [InlineData("a\\\"b")] [InlineData("CON")] [InlineData("nul")] [InlineData("Com1")] [InlineData("LPT9")]
    [InlineData("con.txt")] [InlineData("a\\u007Fb")] [InlineData("a\\u202Eb")] [InlineData("clair.")]
    public void Bad_names_are_refused(string jsonName) => Refused(With("Atelier", jsonName), "name");

    [Fact]
    public void Name_of_64_chars_is_accepted_and_65_refused()
    {
        P(With("Atelier", new string('x', 64))).Ok.Should().BeTrue();
        Refused(With("Atelier", new string('x', 65)), "name");
        Refused("""{"format":"lammecad-theme/1","name":7}""", "type");
    }

    [Theory]
    [InlineData("#FFF")] [InlineData("2D7FF9")] [InlineData("#2D7FF9FF")] [InlineData("#2D7FF98")] [InlineData("red")] [InlineData("#GGGGGG")]
    [InlineData("url(http://x/y.png)")] [InlineData("rgb(1,2,3)")] [InlineData("#2D7FF9 ")] [InlineData(" #2D7FF9")] [InlineData("")]
    [InlineData("#\uFF12D7FF9")]
    public void Colors_must_be_opaque_hash_rrggbb(string bad)
    {
        Refused(With("#2D7FF9", bad), "color");
        Refused(With("#5A86FF", bad), "color");
    }

    [Fact]
    public void Lowercase_hex_digits_are_accepted()
    {
        P(With("#2D7FF9", "#2d7ff9")).Theme!.Interface.Accent.Should().Be(new RgbColor(0x2D, 0x7F, 0xF9));
    }

    [Theory]
    [InlineData("\"mode\": \"Dark\"", "\"mode\": \"dark\"")] [InlineData("\"mode\": \"Dark\"", "\"mode\": \"Sepia\"")]
    [InlineData("\"mode\": \"Dark\"", "\"mode\": \"1\"")] [InlineData("\"mode\": \"Dark\"", "\"mode\": \"Dark,Light\"")]
    [InlineData("\"density\": \"Normal\"", "\"density\": \"normal\"")] [InlineData("\"density\": \"Normal\"", "\"density\": \"Huge\"")]
    [InlineData("\"icons\": \"Regular\"", "\"icons\": \"REGULAR\"")] [InlineData("\"source\": \"Preset\"", "\"source\": \"preset\"")]
    [InlineData("\"source\": \"Preset\"", "\"source\": \"Elsewhere\"")]
    public void Enumerations_outside_the_list_or_with_wrong_case_are_refused(string from, string to) => Refused(With(from, to), "enum");

    [Theory]
    [InlineData("\"fontSize\": 12", "\"fontSize\": 9.5")] [InlineData("\"fontSize\": 12", "\"fontSize\": 18.5")] [InlineData("\"fontSize\": 12", "\"fontSize\": 12.25")]
    [InlineData("\"fontSize\": 12", "\"fontSize\": 1e999")] [InlineData("\"fontSize\": 12", "\"fontSize\": -1e999")]
    [InlineData("\"scale\": 1.0", "\"scale\": 0.75")] [InlineData("\"scale\": 1.0", "\"scale\": 2.05")] [InlineData("\"scale\": 1.0", "\"scale\": 1.01")]
    [InlineData("\"cornerRadius\": 4", "\"cornerRadius\": -1")] [InlineData("\"cornerRadius\": 4", "\"cornerRadius\": 8.5")]
    [InlineData("\"cornerRadius\": 4", "\"cornerRadius\": 1e400")]
    public void Numbers_that_are_not_finite_or_out_of_bounds_are_refused(string from, string to) => Refused(With(from, to), "number");

    [Theory]
    [InlineData("\"fontSize\": 12", "\"fontSize\": \"12\"")] [InlineData("\"scale\": 1.0", "\"scale\": null")] [InlineData("\"scale\": 1.0", "\"scale\": true")]
    [InlineData("\"fontSize\": 12", "\"fontSize\": [12]")] [InlineData("\"accent\": \"#2D7FF9\"", "\"accent\": null")]
    [InlineData("\"interface\": {", "\"interface\": 5, \"x\": {")] [InlineData("\"mode\": \"Dark\"", "\"mode\": {}")] [InlineData("\"mode\": \"Dark\"", "\"mode\": 1")]
    public void Wrong_json_types_are_refused(string from, string to) => Refused(With(from, to), "type");

    [Theory]
    [InlineData("..\\\\..\\\\x")] [InlineData("../../x")] [InlineData("C:\\\\Windows\\\\Fonts\\\\a.ttf")] [InlineData("file:///x")] [InlineData("pack://application:,,,/a.ttf")]
    [InlineData("")] [InlineData("a\\u0000b")] [InlineData("a:b")]
    public void Font_names_that_look_like_paths_or_uris_are_refused(string font) => Refused(With("Segoe UI", font), "font");

    [Fact]
    public void Font_of_65_chars_is_refused()
    {
        P(With("Segoe UI", new string('F', 64))).Ok.Should().BeTrue();
        Refused(With("Segoe UI", new string('F', 65)), "font");
    }

    [Fact]
    public void Unknown_preset_and_inconsistent_preset_fields_are_refused()
    {
        Refused(With("\"dark\"", "\"neon\""), "preset");
        Refused(With("\"presetId\": \"dark\", ", ""), "preset");
        Refused(With("\"source\": \"Preset\"", "\"source\": \"FollowInterface\""), "preset");
    }

    [Fact]
    public void Folio_colors_that_make_the_drawing_invisible_are_refused_by_a5()
    {
        Refused("""{"format":"lammecad-theme/1","name":"A","interface":{"mode":"Light"},"folio":{"overrides":{"ink":"#FFFFFF"}}}""", "contrast");
        Refused("""{"format":"lammecad-theme/1","name":"A","folio":{"source":"Preset","presetId":"dark","overrides":{"wire":"#0B0B0B"}}}""", "contrast");
        Refused("""{"format":"lammecad-theme/1","name":"A","folio":{"overrides":{"paper":"#000000"}}}""", "contrast");
        // en mode système, les palettes claire et sombre sont toutes deux vérifiées
        Refused("""{"format":"lammecad-theme/1","name":"A","interface":{"mode":"System"},"folio":{"overrides":{"ink":"#FFFFFF"}}}""", "contrast");
    }

    [Fact]
    public void A5_is_multi_mode_whatever_mode_the_theme_selects()
    {
        // revue L6-b/c M1 : contraste élevé + encre/fils blancs invisibles en clair et en noir et blanc
        Refused("""{"format":"lammecad-theme/1","name":"A","interface":{"mode":"HighContrast"},"folio":{"overrides":{"ink":"#FFFFFF","wire":"#FFFFFF"}}}""", "contrast");
        // clair + encre/fils noirs invisibles en sombre
        Refused("""{"format":"lammecad-theme/1","name":"A","interface":{"mode":"Light"},"folio":{"overrides":{"ink":"#000000","wire":"#000000"}}}""", "contrast");
        // palette prédéfinie : une seule palette, pas de refus d'un autre mode
        P("""{"format":"lammecad-theme/1","name":"A","interface":{"mode":"Light"},"folio":{"source":"Preset","presetId":"light","overrides":{"ink":"#000000"}}}""").Ok.Should().BeTrue();
    }

    [Fact]
    public void Contrast_between_1_5_and_the_threshold_is_accepted_with_a_warning()
    {
        var r = P("""{"format":"lammecad-theme/1","name":"A","folio":{"overrides":{"wire":"#B0B0B0"}}}""");
        r.Ok.Should().BeTrue();
        r.Warnings.Should().Contain(w => w.Pair == "wire/paper");
    }

    [Fact]
    public void A_refused_file_never_yields_a_partial_theme()
    {
        var r = P(With("#5A86FF", "#5A86F"));
        r.Theme.Should().BeNull();
        r.Warnings.Should().BeEmpty();
    }

    // ---------- sérialisation canonique ----------

    [Fact]
    public void Canonical_output_is_indented_ordered_without_nulls_and_stable_byte_for_byte()
    {
        var theme = P(Valid).Theme!;
        var text = Encoding.UTF8.GetString(ThemeFileCodec.Serialize(theme));
        const string expected = "{\n  \"format\": \"lammecad-theme/1\",\n  \"name\": \"Atelier\",\n  \"interface\": {\n    \"mode\": \"Dark\",\n    \"accent\": \"#2D7FF9\",\n" +
            "    \"fontFamily\": \"Segoe UI\",\n    \"fontSize\": 12,\n    \"density\": \"Normal\",\n    \"scale\": 1,\n    \"cornerRadius\": 4,\n    \"icons\": \"Regular\"\n  },\n" +
            "  \"folio\": {\n    \"source\": \"Preset\",\n    \"presetId\": \"dark\",\n    \"overrides\": {\n      \"wire\": \"#5A86FF\"\n    }\n  }\n}\n";
        text.Should().Be(expected);
        ThemeFileCodec.Serialize(P(text).Theme!).Should().Equal(ThemeFileCodec.Serialize(theme));
    }

    [Fact]
    public void Canonical_output_omits_null_accent_font_preset_and_empty_overrides()
    {
        var text = Encoding.UTF8.GetString(ThemeFileCodec.Serialize(new ThemeFile("N", new InterfaceAppearance(), new FolioAppearance())));
        text.Should().NotContain("accent").And.NotContain("fontFamily").And.NotContain("presetId").And.NotContain("overrides").And.NotContain("null").And.NotContain("\r");
    }

    // ---------- aller-retour ----------

    private static Gen<RgbColor> GenColor => Gen.Choose(0, 0xFFFFFF).Select(v => new RgbColor((byte)(v >> 16), (byte)(v >> 8), (byte)v));
    private static Gen<RgbColor?> GenOptColor => Gen.OneOf(Gen.Constant<RgbColor?>(null), GenColor.Select(c => (RgbColor?)c));

    private static Gen<ThemeFile> GenTheme =>
        from name in Gen.Elements("Atelier", "Thème sombre", "x", "Bureau d'études 2", new string('n', 64))
        from mode in Gen.Elements(Enum.GetValues<ThemeMode>())
        from accent in GenOptColor
        from font in Gen.Elements<string?>(null, "Segoe UI", "Arial", "Police é 1", "A-B_c.d (x)")
        from size in Gen.Choose(0, 16).Select(i => 10 + (i * 0.5))
        from density in Gen.Elements(Enum.GetValues<Density>())
        from scale in Gen.Choose(0, 24).Select(i => 0.8 + (i * 0.05))
        from radius in Gen.Choose(0, 8).Select(i => (double)i)
        from icons in Gen.Elements(Enum.GetValues<IconStyle>())
        from preset in Gen.Elements<string?>(null, "light", "dark", "high-contrast", "mono-black-on-white", "mono-white-on-black")
        from ov in Gen.Elements(false, true)
        from wire in GenOptColor
        from grid in GenOptColor
        select new ThemeFile(name,
            new InterfaceAppearance(mode, accent, font, size, density, Math.Round(scale, 2), radius, icons).Validated(),
            new FolioAppearance(preset == null ? FolioSource.FollowInterface : FolioSource.Preset, preset,
                ov && (wire != null || grid != null) ? new FolioOverrides(Wire: wire, Grid: grid) : null).Validated());

    [Fact]
    public void Roundtrip_of_any_valid_theme_is_equality_or_a_contrast_refusal_and_never_throws()
    {
        int ok = 0;
        var prop = Prop.ForAll(Arb.From(GenTheme), t =>
        {
            var bytes = ThemeFileCodec.Serialize(t);
            var r = ThemeFileCodec.TryParse(bytes);
            if (!r.Ok) return r.Refusal!.Rule == "contrast";   // seule cause légitime : couleurs aléatoires illisibles
            ok++;
            return r.Theme == t && ThemeFileCodec.Serialize(r.Theme!).SequenceEqual(bytes);
        });
        prop.QuickCheckThrowOnFailure();
        ok.Should().BeGreaterThan(10);
    }

    // ---------- 10 000 mutations ----------

    [Fact]
    public void Ten_thousand_byte_mutations_are_refused_or_valid_never_throw_and_never_take_200_ms()
    {
        var seed = B(Valid);
        var rng = new System.Random(20260517);
        ThemeFileCodec.TryParse(seed);   // échauffement (JIT)
        var worst = TimeSpan.Zero; int accepted = 0, refused = 0;
        for (int i = 0; i < 10_000; i++)
        {
            var data = (byte[])seed.Clone();
            int edits = 1 + rng.Next(4);
            for (int e = 0; e < edits; e++)
            {
                switch (rng.Next(4))
                {
                    case 0: data[rng.Next(data.Length)] = (byte)rng.Next(256); break;
                    case 1: data[rng.Next(data.Length)] ^= (byte)(1 << rng.Next(8)); break;
                    case 2: { var l = data.ToList(); l.RemoveAt(rng.Next(l.Count)); data = l.ToArray(); break; }
                    default: { var l = data.ToList(); l.Insert(rng.Next(l.Count + 1), (byte)rng.Next(256)); data = l.ToArray(); break; }
                }
            }
            var sw = Stopwatch.StartNew();
            ThemeParseResult r;
            try { r = ThemeFileCodec.TryParse(data); }
            catch (Exception ex) { throw new Xunit.Sdk.XunitException($"exception sur la mutation {i} : {ex}"); }
            sw.Stop();
            var elapsed = sw.Elapsed;
            // une pause de la machine (GC, autre suite en parallèle) n'est pas un coût du parseur : la même entrée est rechronométrée, meilleur de 3
            for (int retry = 0; retry < 2 && elapsed > TimeSpan.FromMilliseconds(50); retry++)
            {
                var again = Stopwatch.StartNew();
                ThemeFileCodec.TryParse(data);
                again.Stop();
                if (again.Elapsed < elapsed) elapsed = again.Elapsed;
            }
            if (elapsed > worst) worst = elapsed;
            if (r.Ok)
            {
                accepted++;
                r.Refusal.Should().BeNull();
                // tout thème accepté est un thème valide : se réécrit canoniquement et se relit identique
                ThemeFileCodec.TryParse(ThemeFileCodec.Serialize(r.Theme!)).Theme.Should().Be(r.Theme);
                r.Theme!.Interface.Should().Be(r.Theme.Interface.Validated());
                ThemeFileCodec.ValidateName(r.Theme.Name).Should().BeNull();
            }
            else { refused++; r.Theme.Should().BeNull(); r.Refusal!.Rule.Should().NotBeNullOrEmpty(); }
        }
        worst.Should().BeLessThan(TimeSpan.FromMilliseconds(200));
        refused.Should().BeGreaterThan(1000);
        (accepted + refused).Should().Be(10_000);
    }

    [Fact]
    public void Pathological_inputs_are_fast()
    {
        var deep = string.Concat(Enumerable.Repeat("{\"a\":", 12_000));
        var sw = Stopwatch.StartNew();
        ThemeFileCodec.TryParse(B(deep)).Refusal!.Rule.Should().Be("depth");
        ThemeFileCodec.TryParse(B("{\"format\":\"lammecad-theme/1\",\"name\":\"" + new string('a', 60_000) + "\"}")).Refusal!.Rule.Should().Be("name");
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(500));
    }

    [Theory]
    [InlineData("Atelier", null)] [InlineData("Thème d'été (2)", null)] [InlineData("", "name")] [InlineData(null, "name")] [InlineData("CON", "name")]
    [InlineData("a/b", "name")] [InlineData("a\tb", "name")] [InlineData("Aux", "name")] [InlineData("clair.", "name")]
    public void ValidateName_is_the_single_rule_used_by_the_file_and_the_store(string? name, string? rule) =>
        ThemeFileCodec.ValidateName(name).Should().Be(rule);
}
