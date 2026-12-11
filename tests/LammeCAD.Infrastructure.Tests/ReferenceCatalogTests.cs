using System.Diagnostics;
using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.Infrastructure.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>Grande base d'articles de référence (.vref) : construction en flux, recherche plein texte sans chargement en mémoire, rejets, fichier étranger.</summary>
public sealed class ReferenceCatalogTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lammecad-vref-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Combine(_dir, name);

    // Articles fictifs « DEMO- » : aucune donnée de constructeur
    private static Article A(string reference, string family, string designation, string manufacturer = "Démo", params (string K, string V)[] ch) => new()
    {
        Reference = reference, Family = family, Designation = designation, Manufacturer = manufacturer,
        Characteristics = ch.Aggregate(ValueMap.Empty, (m, x) => m.With(x.K, x.V)),
    };

    private static readonly Article[] Sample =
    {
        A("DEMO-KM-24", "Contacteur", "Contacteur 3P 9 A bobine 24 V DC", ch: ("Bobine", "24 V DC")),
        A("DEMO-KM-230", "Contacteur", "Contacteur 3P 9 A bobine 230 V AC", ch: ("Bobine", "230 V AC")),
        A("DEMO-QF-C16", "Disjoncteur", "Disjoncteur modulaire 1P courbe C 16 A", "Électro Démo"),
        A("DEMO-KA-24", "Relais", "Relais d'interface 2 inverseurs 24 V"),
    };

    [Fact]
    public void Full_text_search_matches_word_prefixes_ignoring_case_and_accents_with_exact_reference_first()
    {
        var res = ReferenceCatalog.Build(P("a.vref"), Sample);
        res.Should().Be(new ReferenceBuildResult(4, 0, Array.Empty<string>()) with { Reasons = res.Reasons });
        using var cat = ReferenceCatalog.Open(P("a.vref"));
        cat.Count.Should().Be(4);

        cat.Search(new ArticleQuery("contact 24")).Select(a => a.Reference).Should().Equal("DEMO-KM-24");
        cat.Search(new ArticleQuery("BOBINE")).Select(a => a.Reference).Should().BeEquivalentTo("DEMO-KM-24", "DEMO-KM-230");
        cat.Search(new ArticleQuery("electro")).Select(a => a.Reference).Should().Equal(new[] { "DEMO-QF-C16" }, "accents et casse ignorés (fabricant « Électro Démo »)");
        cat.Search(new ArticleQuery("demo-km-24")).First().Reference.Should().Be("DEMO-KM-24", "référence exacte en tête");
        cat.Search(new ArticleQuery("", Family: "relais")).Select(a => a.Reference).Should().Equal("DEMO-KA-24");
        cat.Search(new ArticleQuery("\"; DROP TABLE articles; --")).Should().BeEmpty("la saisie ne sort jamais du MATCH plein texte");
        cat.Find("demo-qf-c16")!.Designation.Should().Be("Disjoncteur modulaire 1P courbe C 16 A");
        cat.Find("INCONNU").Should().BeNull();
    }

    [Fact]
    public void Invalid_and_duplicate_articles_are_rejected_without_blocking_the_build()
    {
        var res = ReferenceCatalog.Build(P("b.vref"), Sample.Append(Sample[0]).Append(A("", "x", "sans référence")));
        res.Written.Should().Be(4);
        res.Rejected.Should().Be(2);
        res.Reasons.Should().Contain(r => r.Contains("double"));
    }

    [Fact]
    public void A_foreign_or_missing_file_is_refused()
    {
        SqliteArticleCatalog.Create(P("work.vlib"), "", Sample);
        ((Action)(() => ReferenceCatalog.Open(P("work.vlib")))).Should().Throw<ProjectCorruptedException>();
        ((Action)(() => ReferenceCatalog.Open(P("absent.vref")))).Should().Throw<FileNotFoundException>();
        File.WriteAllText(P("junk.vref"), "pas une base");
        ((Action)(() => ReferenceCatalog.Open(P("junk.vref")))).Should().Throw<ProjectCorruptedException>();
    }

    [Fact]
    public void One_hundred_thousand_articles_open_instantly_and_a_search_stays_under_200_ms()
    {
        string[] fam = { "Contacteur", "Disjoncteur", "Relais", "Borne", "Alimentation", "Variateur", "Fusible", "Moteur" };
        IEnumerable<Article> Gen() => Enumerable.Range(0, 100_000).Select(i =>
            A($"DEMO-{i:D6}", fam[i % fam.Length], $"{fam[i % fam.Length]} essai {i % 97} A {(i % 7) + 1} pôles bobine 24 V DC", "Fabricant " + (i % 40)));
        var sw = Stopwatch.StartNew();
        ReferenceCatalog.Build(P("big.vref"), Gen()).Written.Should().Be(100_000);
        output.WriteLine($"construction {sw.ElapsedMilliseconds} ms, fichier {new FileInfo(P("big.vref")).Length / 1024 / 1024} Mo");

        long before = GC.GetTotalMemory(true);
        sw.Restart();
        using var cat = ReferenceCatalog.Open(P("big.vref"));
        long open = sw.ElapsedMilliseconds;
        sw.Restart();
        var hits = cat.Search(new ArticleQuery("variateur 24 v", Limit: 50));
        long search = sw.ElapsedMilliseconds;
        long mem = (GC.GetTotalMemory(true) - before) / 1024 / 1024;
        output.WriteLine($"ouverture {open} ms, recherche {search} ms, mémoire +{mem} Mo");

        hits.Should().HaveCount(50).And.OnlyContain(a => a.Family == "Variateur");
        open.Should().BeLessThan(5000, "vérification structurelle seulement, aucun article chargé");
        search.Should().BeLessThan(200);
        mem.Should().BeLessThan(20, "les articles restent dans le fichier");
    }
}
