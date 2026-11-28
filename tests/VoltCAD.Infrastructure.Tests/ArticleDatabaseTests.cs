using System.Text;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Exchange;
using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Exchange;
using VoltCAD.Domain.Symbols;
using VoltCAD.Infrastructure.Articles;
using VoltCAD.Infrastructure.Exchange;
using VoltCAD.Infrastructure.Import;
using VoltCAD.Infrastructure.Persistence;
using Xunit;

namespace VoltCAD.Infrastructure.Tests;

/// <summary>Base d'articles (P19/b) : données de départ, migration du schéma, import CSV hostile, dédoublonnage.</summary>
public class ArticleDatabaseTests
{
    private static string StartFolder()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "assets", "articles-start"))) d = d.Parent;
        return d == null ? throw new DirectoryNotFoundException("assets/articles-start") : Path.Combine(d.FullName, "assets", "articles-start");
    }

    [Fact]
    public void Starter_library_holds_the_deduplicated_user_articles_without_project_data()
    {
        using var dir = new TempDir();
        var cat = ArticleLibrary.BuildFromFolder(StartFolder(), dir.File("articles.vlib"));
        cat.Count.Should().Be(41);
        cat.All.Select(a => a.Key).Should().OnlyHaveUniqueItems();
        cat.All.Should().OnlyContain(a => a.Characteristics[ArticleKeys.Source] == "nomenclature utilisateur" && a.Characteristics[ArticleKeys.Status] == ArticleKeys.ToValidate);
        cat.All.Should().OnlyContain(a => a.Price == null && a.Supplier == "");
        cat.Find("lc1d09bl")!.Manufacturer.Should().Be("SCHNEIDER ELECTRIC");
        cat.Find("lc1d09bl")!.Family.Should().Be("Contacteur");
        cat.Find("GV2L07")!.Manufacturer.Should().BeEmpty("le fabricant n'est pas dans le texte d'origine : il reste vide");
        cat.Find("2476450000")!.Designation.Should().BeEmpty();
        var text = File.ReadAllText(Path.Combine(StartFolder(), "materiel-utilisateur.json"));
        foreach (var forbidden in new[] { "GENDREAU", "A1088", "FRITTAGE", "SECHAGE", "FOLIO" }) text.ToUpperInvariant().Should().NotContain(forbidden);
        SqliteArticleCatalog.Open(dir.File("articles.vlib")).Count.Should().Be(41, "écrit puis relu après integrity_check");
    }

    [Fact]
    public void Legacy_file_without_schema_opens_then_migrates_on_first_write_keeping_every_article()
    {
        using var dir = new TempDir();
        var path = dir.File("old.vlib");
        SqliteArticleCatalog.Create(path, "EUR", [new Article { Reference = "A-1", Designation = "un" }, new Article { Reference = "B-1" }]);
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite)) SqliteFile.Exec(c, "DELETE FROM meta WHERE key='schema'");

        var cat = SqliteArticleCatalog.Open(path);
        cat.FileSchema.Should().Be(1);
        cat.Count.Should().Be(2);
        cat.Upsert(new Article { Reference = "C-1" });
        cat.FileSchema.Should().Be(SqliteArticleCatalog.CurrentSchema);

        var again = SqliteArticleCatalog.Open(path);
        again.FileSchema.Should().Be(SqliteArticleCatalog.CurrentSchema);
        again.All.Select(a => a.Reference).Should().Equal("A-1", "B-1", "C-1");
        again.Find("A-1")!.Designation.Should().Be("un");
        again.Versions.Count.Should().BeGreaterThan(1);
    }

    [Fact]
    public void File_from_a_newer_version_is_refused_and_corrupted_file_is_detected()
    {
        using var dir = new TempDir();
        var path = dir.File("n.vlib");
        SqliteArticleCatalog.Create(path, "", [new Article { Reference = "A-1" }]);
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite)) SqliteFile.Exec(c, "UPDATE meta SET value='99' WHERE key='schema'");
        FluentActions.Invoking(() => SqliteArticleCatalog.Open(path)).Should().Throw<ProjectCorruptedException>().WithMessage("*plus récente*");

        var bad = dir.File("bad.vlib");
        File.WriteAllBytes(bad, Encoding.UTF8.GetBytes("pas une base SQLite, juste du texte ".PadRight(4096, 'x')));
        FluentActions.Invoking(() => SqliteArticleCatalog.Open(bad)).Should().Throw<ProjectCorruptedException>();
    }

    private static (SqliteArticleCatalog Cat, ImportService Svc) Rig(TempDir dir, params Article[] seed)
    {
        var cat = SqliteArticleCatalog.Create(dir.File("c.vlib"), "", seed);
        return (cat, new ImportService(new ProjectDocument(), new TabularFileReader(), new InMemorySymbolCatalog(), () => cat, () => cat));
    }

    [Fact]
    public void Hostile_csv_is_refused_whole_and_formulas_are_stored_as_inert_text()
    {
        using var dir = new TempDir();
        var (cat, svc) = Rig(dir);
        var csv = new StringBuilder("Référence;Fabricant;Désignation\r\n");
        csv.Append("OK-1;ACME;Disjoncteur 16A\r\n");
        csv.Append("=cmd|' /C calc'!A0;ACME;formule\r\n");                    // formule : texte inerte
        csv.Append("BAD\u0007CTRL;ACME;caractère de contrôle\r\n");
        csv.Append(new string('X', 300) + ";ACME;référence géante\r\n");
        csv.Append(";ACME;référence vide\r\n");
        var file = dir.File("hostile.csv");
        File.WriteAllText(file, csv.ToString(), new UTF8Encoding(false));

        var preview = svc.Preview(file, new ImportOptions(ExchangeKind.Articles));
        preview.Plan.Messages.Should().NotBeEmpty();
        preview.Plan.CanApply.Should().BeFalse("un fichier contenant des lignes invalides n'est jamais appliqué à moitié");
        FluentActions.Invoking(() => svc.Apply(preview)).Should().Throw<InvalidOperationException>();
        cat.Count.Should().Be(0);

        // sans les lignes invalides, une formule en désignation est stockée telle quelle (jamais évaluée)
        var clean = dir.File("clean.csv");
        File.WriteAllText(clean, "Référence;Fabricant;Désignation\r\nOK-1;ACME;=1+1\r\n", new UTF8Encoding(false));
        svc.Apply(svc.Preview(clean, new ImportOptions(ExchangeKind.Articles)));
        cat.Find("OK-1")!.Designation.Should().Be("=1+1");
        foreach (var a in cat.All) ArticleValidator.Error(a).Should().BeNull();
        SqliteArticleCatalog.Open(dir.File("c.vlib")).Count.Should().Be(1, "le fichier reste valide après l'import");
    }

    [Fact]
    public void Csv_with_a_giant_cell_or_an_unclosed_quote_is_refused_before_any_write()
    {
        using var dir = new TempDir();
        var (cat, svc) = Rig(dir);
        var file = dir.File("giant.csv");
        File.WriteAllText(file, "Référence;Désignation\r\nOK-1;" + new string('d', 5000) + "\r\n", new UTF8Encoding(false));
        FluentActions.Invoking(() => svc.Preview(file, new ImportOptions(ExchangeKind.Articles))).Should().Throw<ImportException>();
        cat.Count.Should().Be(0);

        var open = dir.File("open.csv");
        File.WriteAllText(open, "Référence;Désignation\r\nOK-2;\"guillemet jamais refermé\r\n", new UTF8Encoding(false));
        FluentActions.Invoking(() => svc.Preview(open, new ImportOptions(ExchangeKind.Articles))).Should().Throw<ImportException>();
        cat.Count.Should().Be(0);
    }

    [Fact]
    public void Import_deduplicates_by_folded_reference_and_updates_instead_of_duplicating()
    {
        using var dir = new TempDir();
        var (cat, svc) = Rig(dir, new Article { Reference = "LC1D09BL", Designation = "ancienne" });
        var file = dir.File("d.csv");
        File.WriteAllText(file, "Référence;Désignation\r\nlc1d09bl;nouvelle\r\nGV2L16;a\r\n", new UTF8Encoding(false));

        var preview = svc.Preview(file, new ImportOptions(ExchangeKind.Articles));
        preview.Plan.CanApply.Should().BeTrue(string.Join(";", preview.Plan.Messages.Select(m => m.Text)));
        svc.Apply(preview);

        cat.Count.Should().Be(2);
        cat.Find("LC1D09BL")!.Designation.Should().Be("nouvelle");
    }

    [Fact]
    public void Json_with_folded_duplicate_references_is_refused_whole()
    {
        using var dir = new TempDir();
        var json = "{\"format\":\"voltcad-articles/1\",\"currency\":\"\",\"articles\":[{\"reference\":\"ref-1\"},{\"reference\":\"REF-1\"}]}";
        var f = dir.File("dup.json");
        File.WriteAllText(f, json);
        FluentActions.Invoking(() => ArticleLibrary.ReadJsonFile(f)).Should().Throw<VoltCAD.Infrastructure.Libraries.LibraryValidationException>();
    }
}
