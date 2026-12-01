using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using Xunit;

namespace LammeCAD.Domain.Tests;

/// <summary>Base d'articles (P19/b) : recherche plein texte, filtres famille/fabricant, duplication.</summary>
public class ArticleDatabaseSearchTests
{
    private static InMemoryArticleCatalog Cat() => new(new[]
    {
        new Article { Reference = "LC1D09BL", Manufacturer = "SCHNEIDER ELECTRIC", Family = "Contacteur", Designation = "CONTACTEUR DE PUISSANCE 9A 1F+1O 24V", Characteristics = ValueMap.Empty.With("Tension bobine", "24V") },
        new Article { Reference = "GV2L16", Manufacturer = "SCHNEIDER ELECTRIC", Family = "Disjoncteur moteur", Designation = "DISJONCTEUR MOTEUR MAGNETIQUE 14A" },
        new Article { Reference = "005818", Manufacturer = "LEGRAND", Family = "Coupe-circuit", Designation = "COUPE-CIRCUIT SECTIONNABLE 1P+N, 500VAC" },
        new Article { Reference = "G1501S", Manufacturer = "IFM", Family = "Sécurité", Designation = "RELAIS SECURITE 24V" },
    });

    [Theory]
    [InlineData("lc1d", "LC1D09BL")]          // préfixe de référence, casse ignorée
    [InlineData("magnetique 14a", "GV2L16")]   // mots de la désignation, dans le désordre
    [InlineData("legrand", "005818")]          // fabricant
    [InlineData("securite", "G1501S")]         // accents ignorés (famille « Sécurité »)
    [InlineData("tension bobine 24v", "LC1D09BL")]   // caractéristique libre
    public void Search_finds_by_reference_designation_manufacturer_and_characteristics(string text, string expected) =>
        Cat().Search(new ArticleQuery(text)).Select(a => a.Reference).Should().Contain(expected);

    [Fact]
    public void Exact_reference_ranks_first_and_filters_combine()
    {
        var cat = Cat();
        cat.Search(new ArticleQuery("g1501s")).First().Reference.Should().Be("G1501S");
        cat.Search(new ArticleQuery("", Manufacturer: "schneider electric")).Should().HaveCount(2);
        cat.Search(new ArticleQuery("24v", Family: "contacteur", Manufacturer: "SCHNEIDER ELECTRIC")).Select(a => a.Reference).Should().Equal("LC1D09BL");
        cat.Search(new ArticleQuery("introuvable")).Should().BeEmpty();
    }

    [Fact]
    public void Duplicate_takes_the_first_free_reference_and_keeps_the_data()
    {
        var cat = Cat();
        var src = cat.Find("LC1D09BL")!;
        var c1 = ArticleCopies.Next(cat, src);
        c1.Reference.Should().Be("LC1D09BL-COPIE");
        c1.Designation.Should().Be(src.Designation);
        c1.Characteristics.Should().Equal(src.Characteristics);
        cat.Upsert(c1);
        ArticleCopies.Next(cat, src).Reference.Should().Be("LC1D09BL-COPIE2");
        ArticleValidator.Error(ArticleCopies.Next(cat, new Article { Reference = new string('A', ArticleValidator.MaxReference) })).Should().BeNull("la référence est tronquée pour rester valide");
    }

    /// <summary>Revue P19 M7 : la troncature ne coupe jamais une paire de substitution et ne laisse pas d'espace avant le suffixe.</summary>
    [Fact]
    public void Truncated_copy_reference_keeps_surrogate_pairs_whole_and_trims_spaces()
    {
        var cat = new InMemoryArticleCatalog();
        var cut = ArticleValidator.MaxReference - ArticleCopies.Suffix.Length;   // index de coupe
        var emoji = new Article { Reference = new string('A', cut - 1) + "\U0001F600" + "BB" };
        ArticleValidator.Error(emoji).Should().BeNull();
        var c1 = ArticleCopies.Next(cat, emoji);
        ArticleValidator.Error(c1).Should().BeNull();
        c1.Reference.Should().Be(new string('A', cut - 1) + ArticleCopies.Suffix);
        var spaced = new Article { Reference = new string('A', cut - 1) + " BBBBB" };
        var c2 = ArticleCopies.Next(cat, spaced);
        ArticleValidator.Error(c2).Should().BeNull();
        c2.Reference.Should().Be(new string('A', cut - 1) + ArticleCopies.Suffix);
    }
}
