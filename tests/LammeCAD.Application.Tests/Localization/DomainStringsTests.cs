using System.Globalization;
using FluentAssertions;
using LammeCAD.Application.Localization;
using Xunit;

namespace LammeCAD.Application.Tests.Localization;

/// <summary>Spec 18 § 2 : dictionnaires de domaine (Strings_*) fr/en à parité, sans clé en double entre dictionnaires, lus par <see cref="Text"/>.</summary>
public class DomainStringsTests
{
    private static HashSet<string> Keys(string dictionary, CultureInfo culture)
    {
        var set = Text.Manager(dictionary).GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        return set == null ? new() : set.Cast<System.Collections.DictionaryEntry>().Select(e => (string)e.Key).ToHashSet(StringComparer.Ordinal);
    }

    [Fact]
    public void The_nine_dictionaries_are_declared_in_order()
    {
        Text.Dictionaries.Should().Equal("Strings", "Strings_Theme", "Strings_Shell", "Strings_Explorer", "Strings_Inspector", "Strings_Canvas", "Strings_Exchange", "Strings_Layouts", "Strings_Chrome", "Strings_Settings", "Strings_Macros", "Strings_SymbolEditor", "Strings_Pdf", "Strings_TitleBlock", "Strings_Generation", "Strings_CatalogImport", "Strings_LayoutPro", "Strings_Dossier", "Strings_Drafting", "Strings_Etim", "Strings_Cabinet", "Strings_Equipment", "Strings_Bases", "Strings_Variants", "Strings_GettingStarted", "Strings_Automation");
    }

    [Fact]
    public void Each_dictionary_has_the_same_keys_in_french_and_english()
    {
        foreach (var d in Text.Dictionaries)
            Keys(d, Text.English).Should().BeEquivalentTo(Keys(d, CultureInfo.InvariantCulture), d);
    }

    [Fact]
    public void No_key_is_defined_in_two_dictionaries()
    {
        var all = Text.Dictionaries.SelectMany(d => Keys(d, CultureInfo.InvariantCulture).Select(k => (d, k))).ToList();
        all.GroupBy(x => x.k).Where(g => g.Count() > 1).Select(g => $"{g.Key} : {string.Join(", ", g.Select(x => x.d))}").Should().BeEmpty();
    }

    [Fact]
    public void Existing_keys_are_still_resolved_and_unknown_keys_fall_back_to_the_key()
    {
        Text.Get("appxaml.001", Text.English).Should().Be("LammeCAD — error");
        Text.Has("appxaml.001", Text.French).Should().BeTrue();
        Text.Get("domaine.inexistant", Text.French).Should().Be("domaine.inexistant");
        Text.Has("domaine.inexistant", Text.French).Should().BeFalse();
    }
}
