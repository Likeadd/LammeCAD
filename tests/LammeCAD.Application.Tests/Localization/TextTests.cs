using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Application.Commands;
using LammeCAD.Application.Localization;
using Xunit;

namespace LammeCAD.Application.Tests.Localization;

/// <summary>Ressources fr (neutre) / en : parité des clés, des paramètres et des raccourcis ; accès à culture explicite.</summary>
public class TextTests
{
    private static readonly ResourceManager Rm = new("LammeCAD.Application.Localization.Strings", typeof(Text).Assembly);

    private static Dictionary<string, string> Load(CultureInfo culture)
    {
        var set = Rm.GetResourceSet(culture, createIfNotExists: true, tryParents: false)!;
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry e in set) d[(string)e.Key] = (string)e.Value!;
        return d;
    }

    private static Dictionary<string, string> Fr => Load(CultureInfo.InvariantCulture);
    private static Dictionary<string, string> En => Load(Text.English);

    private static string Params(string v) => string.Join(",", Regex.Matches(v.Replace("{{", "").Replace("}}", ""), @"\{(\d+)").Select(m => m.Groups[1].Value).OrderBy(x => x));
    private static string Mnemonics(string v) => string.Join("", Regex.Matches(v, @"(?<!_)_([A-Za-z0-9])").Select(m => m.Groups[1].Value.ToUpperInvariant()));

    [Fact]
    public void B1_Key_sets_are_identical()
    {
        Fr.Keys.Except(En.Keys).Should().BeEmpty("clés françaises sans traduction anglaise");
        En.Keys.Except(Fr.Keys).Should().BeEmpty("clés anglaises sans texte neutre");
        Fr.Count.Should().BeGreaterThan(500);
    }

    [Fact]
    public void B1_No_empty_value()
    {
        Fr.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).Should().BeEmpty();
        En.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).Should().BeEmpty();
    }

    [Fact]
    public void B1_Same_placeholders_per_key()
    {
        var bad = Fr.Where(kv => En.TryGetValue(kv.Key, out var e) && Params(kv.Value) != Params(e)).Select(kv => $"{kv.Key}: {Params(kv.Value)} / {Params(En[kv.Key])}");
        bad.Should().BeEmpty();
    }

    [Fact]
    public void B1_Same_keyboard_mnemonics_per_key()
    {
        var bad = Fr.Where(kv => En.TryGetValue(kv.Key, out var e) && Mnemonics(kv.Value) != Mnemonics(e)).Select(kv => kv.Key);
        bad.Should().BeEmpty();
    }

    [Fact]
    public void Format_strings_are_valid_in_both_languages()
    {
        foreach (var (k, v) in Fr.Concat(En))
        {
            var n = Params(v) is { Length: > 0 } p ? p.Split(',').Select(int.Parse).Max() + 1 : 0;
            var act = () => string.Format(CultureInfo.InvariantCulture, v, Enumerable.Repeat((object)"x", n).ToArray());
            act.Should().NotThrow($"clé {k}");
        }
    }

    [Fact]
    public void Get_uses_the_explicit_culture_and_falls_back_to_the_key()
    {
        Text.Get("cmd.file.save", Text.French).Should().Be("Enregistrer");
        Text.Get("cmd.file.save", Text.English).Should().Be("Save");
        Text.Get("cmd.file.save", CultureInfo.GetCultureInfo("de")).Should().Be("Enregistrer", "langue sans ressource : français neutre");
        Text.Get("cle.inexistante", Text.English).Should().Be("cle.inexistante");
        Text.Has("cle.inexistante", Text.English).Should().BeFalse();
    }

    [Fact]
    public void Format_applies_the_culture_to_numbers()
    {
        Text.Format("outputwindows.001", Text.French, 1, 2, 3.5, 4.5, 0.25).Should().Contain("3,5").And.Contain("échelle");
        Text.Format("outputwindows.001", Text.English, 1, 2, 3.5, 4.5, 0.25).Should().Contain("3.5").And.Contain("scale");
    }

    [Fact]
    public void Use_is_scoped_to_the_flow_and_restored()
    {
        var before = Text.Current;
        using (Text.Use(Text.English))
        {
            Text.Current.Should().Be(Text.English);
            Text.Get("cmd.file.save").Should().Be("Save");
        }
        Text.Current.Should().Be(before);
    }

    [Theory]
    [InlineData("fr", "fr")]
    [InlineData("en", "en")]
    [InlineData("EN", "en")]
    [InlineData("de", "fr")]
    [InlineData(null, "fr")]
    public void ForLanguage_defaults_to_french(string? lang, string expected) =>
        Text.ForLanguage(lang).TwoLetterISOLanguageName.Should().Be(expected);

    [Theory]
    [InlineData("en-US", "en")]
    [InlineData("en-GB", "en")]
    [InlineData("fr-FR", "fr")]
    [InlineData("de-DE", "fr")]
    public void DefaultLanguage_follows_the_system_culture_for_fr_and_en(string culture, string expected) =>
        Text.DefaultLanguage(CultureInfo.GetCultureInfo(culture)).Should().Be(expected);

    [Theory]
    [InlineData("Fichier", "menu.fichier")]
    [InlineData("Édition", "menu.edition")]
    [InlineData("Fils/Câbles", "menu.fils-cables")]
    [InlineData("Catalogue d'articles", "menu.catalogue-d-articles")]
    public void MenuKey_is_an_ascii_slug(string menu, string key) => Text.MenuKey(menu).Should().Be(key);

    [Fact]
    public void Registry_titles_and_menus_are_localized_with_french_fallback()
    {
        var reg = new CommandRegistry();
        reg.Register(new CommandDef("file.save", "Enregistrer", "Fichier", "F-01"), _ => { });
        reg.Register(new CommandDef("custom.thing", "Truc perso", "Fichier", "F-99"), _ => { });
        reg.Title("file.save", Text.English).Should().Be("Save");
        reg.Title("file.save", Text.French).Should().Be("Enregistrer");
        reg.Title("custom.thing", Text.English).Should().Be("Truc perso", "pas de clé : titre du registre");
        reg.MenuTitle("Fichier", Text.English).Should().Be("File");
        reg.MenuTitle("Menu inconnu", Text.English).Should().Be("Menu inconnu");
        reg.Title("absent", Text.English).Should().Be("absent");
    }

    [Fact]
    public void Palette_search_matches_the_displayed_language()
    {
        var reg = new CommandRegistry();
        reg.Register(new CommandDef("file.save", "Enregistrer", "Fichier", "F-01"), _ => { });
        reg.Register(new CommandDef("edit.undo", "Annuler", "Édition", "F-02"), _ => { });
        reg.Search("save", 30, Text.English).Select(d => d.Id).Should().Equal("file.save");
        reg.Search("enreg", 30, Text.English).Should().BeEmpty();
        reg.Search("enreg", 30, Text.French).Select(d => d.Id).Should().Equal("file.save");
    }
}
