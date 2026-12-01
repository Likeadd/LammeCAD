using System.Text.RegularExpressions;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.Infrastructure.Exchange;
using LammeCAD.Infrastructure.Import;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>P15 / L5-b : jeu d'exemple fictif (I18), profil de correspondance, import tableur versionné (B1, B12).</summary>
public class ExampleCatalogTests
{
    private static string Assets()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "assets", "articles"))) d = d.Parent;
        return d == null ? throw new DirectoryNotFoundException("assets/articles") : Path.Combine(d.FullName, "assets", "articles");
    }

    private static string Csv => Path.Combine(Assets(), "exemple-catalogue-fictif.csv");
    private static string Mapping => Path.Combine(Assets(), "exemple-catalogue-fictif.mapping.json");

    private static ImportMapping LoadMapping()
    {
        var r = ImportMappingStore.Read(Mapping);
        r.IsOk.Should().BeTrue(r.Error);
        return r.Value!;
    }

    [Fact]
    public void B1_import_with_the_profile_gives_20_articles_one_version_and_two_probable_duplicate_warnings()
    {
        using var dir = new TempDir();
        var cat = SqliteArticleCatalog.Create(dir.File("c.vlib"), "", []);
        var reader = new TabularFileReader();
        var doc = new ProjectDocument();
        var svc = new ImportService(doc, reader, new InMemorySymbolCatalog(), () => cat, () => cat);

        var raw = svc.Preview(Csv, new ImportOptions(ExchangeKind.Articles));
        var mapping = LoadMapping();
        var applied = mapping.Apply(raw.Table);
        applied.MissingHeaders.Should().BeEmpty();
        var preview = svc.Replan(raw, raw.Options with { ColumnOverrides = applied.Overrides }) with { Profile = mapping.Name };

        preview.Plan.Messages.Where(m => m.Severity == ImportSeverity.Error).Should().BeEmpty(string.Join(";", preview.Plan.Messages.Select(m => m.Text)));
        preview.Plan.ArticleUpserts.Should().HaveCount(20);
        preview.Plan.Messages.Count(m => m.Code == "article.probable-duplicate").Should().Be(2);
        preview.Plan.CanApply.Should().BeTrue();

        var rev = doc.Revision;
        svc.Apply(preview).Articles.Should().Be(20);
        doc.Revision.Should().Be(rev);
        cat.Count.Should().Be(20);
        cat.Versions.Should().HaveCount(2);
        var v = cat.Versions[^1];
        v.Kind.Should().Be(CatalogChangeKind.ImportTable);
        v.Source.Should().Be("exemple-catalogue-fictif.csv").And.NotContain(Path.DirectorySeparatorChar.ToString());
        v.Profile.Should().Be("Exemple catalogue fictif");
        v.Added.Should().Be(20);
        cat.All.Should().OnlyContain(a => a.Manufacturer == "EXEMPLE FICTIF" && a.Reference.StartsWith("FICTIF-") && a.Designation.Contains("(donnée fictive)"));
        cat.All.Should().OnlyContain(a => a.Price != null);

        // la cellule « = » est stockée telle quelle et ré-exportée neutralisée
        var formula = cat.All.Single(a => a.Designation.StartsWith("="));
        formula.Designation.Should().StartWith("=1+1");
        SpreadsheetText.Neutralize(formula.Designation).Should().StartWith("'=");
        SpreadsheetText.Restore(SpreadsheetText.Neutralize(formula.Designation)).Should().Be(formula.Designation);

        // second import identique : rien à écrire
        var again = svc.Replan(raw, raw.Options with { ColumnOverrides = applied.Overrides });
        again.Plan.CanApply.Should().BeFalse();
        cat.Versions.Should().HaveCount(2);

        // retour à la version 1 (catalogue vide) puis retour à l'import : réversible
        var back = CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(1), 1);
        cat.Rollback(back);
        cat.Count.Should().Be(0);
        var fwd = CatalogRollback.Plan(cat, cat.Versions, cat.ChangesAfter(2), 2);
        cat.Rollback(fwd);
        cat.Count.Should().Be(20);
    }

    [Fact]
    public void Without_the_profile_the_foreign_headers_are_not_all_recognised()
    {
        var svc = new ImportService(new ProjectDocument(), new TabularFileReader(), new InMemorySymbolCatalog(), () => new InMemoryArticleCatalog(), () => null);
        var raw = svc.Preview(Csv, new ImportOptions(ExchangeKind.Articles));
        raw.Plan.CanApply.Should().BeFalse("« Code article » n'est pas l'en-tête de référence : correspondance à saisir ou profil à charger");
    }

    [Fact]
    public void Profile_file_is_valid_and_headers_match_the_csv()
    {
        var m = LoadMapping();
        m.Kind.Should().Be(ExchangeKind.Articles);
        var table = new TabularFileReader().Read(Csv);
        m.Apply(table).MissingHeaders.Should().BeEmpty();
        table.Rows.Should().HaveCount(20);
    }

    [Fact]
    public void B12_added_files_contain_no_real_manufacturer_data_or_forbidden_names()
    {
        var forbidden = new[] { "EPLAN", "AutoCAD", "SEE Electrical", "Zuken", "E3.series", "SolidWorks", "Elcad", "WSCAD", "DWG", ".dwg", "Caneco", "Ecodial" };
        foreach (var f in new[] { Csv, Mapping, Path.Combine(Assets(), "README.md") })
        {
            var text = File.ReadAllText(f);
            foreach (var w in forbidden) text.Should().NotContainEquivalentOf(w, $"{Path.GetFileName(f)} : nom interdit");
        }
        var lines = File.ReadAllLines(Csv).Skip(1).Where(l => l.Length > 0).ToList();
        lines.Should().HaveCount(20);
        foreach (var l in lines)
        {
            var c = l.Split(';');
            c[0].Should().StartWith("FICTIF-");
            c[1].Should().Contain("(donnée fictive)");
            c[2].Should().Be("EXEMPLE FICTIF");
            Regex.IsMatch(c[5], "^FOURN-\\d{4}$").Should().BeTrue("référence fournisseur inventée : " + c[5]);
        }
        File.ReadAllText(Path.Combine(Assets(), "README.md")).Should().Contain("EXEMPLE FICTIF").And.Contain("Donnée de démonstration fictive");
    }

    [Fact]
    public void Demo_build_from_folder_ignores_mapping_profiles()
    {
        using var dir = new TempDir();
        var cat = ArticleLibrary.BuildFromFolder(Assets(), dir.File("demo.vlib"));
        cat.Count.Should().BeGreaterThan(50);
        cat.All.Should().NotContain(a => a.Reference.StartsWith("FICTIF-"));
        cat.Versions.Should().ContainSingle().Which.Kind.Should().Be(CatalogChangeKind.Create);
    }
}
