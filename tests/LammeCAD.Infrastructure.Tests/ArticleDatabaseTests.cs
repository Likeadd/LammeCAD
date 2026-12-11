using System.Text;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Articles;
using LammeCAD.Infrastructure.Exchange;
using LammeCAD.Infrastructure.Import;
using LammeCAD.Infrastructure.Persistence;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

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
        cat.Count.Should().Be(41 + 149, "nomenclature utilisateur + références relevées sur les sites des fabricants");
        cat.All.Select(a => a.Key).Should().OnlyHaveUniqueItems();
        var user = cat.All.Where(a => a.Characteristics[ArticleKeys.Source] == "nomenclature utilisateur").ToList();
        user.Should().HaveCount(41);
        cat.All.Should().OnlyContain(a => a.Characteristics[ArticleKeys.Status] == ArticleKeys.ToValidate);
        // références fabricants : chacune porte l'adresse de la page officielle lue (se.com ou legrand.fr), jamais de prix
        var official = cat.All.Except(user).ToList();
        official.Should().OnlyContain(a => a.DatasheetUrl.StartsWith("https://", StringComparison.Ordinal)
            && (new[] { "se.com/", "legrand.fr/", "siemens.com/", "new.abb.com/" }.Any(d => a.DatasheetUrl.Contains(d, StringComparison.Ordinal)))
            && a.Characteristics[ArticleKeys.Source].Contains(a.DatasheetUrl, StringComparison.Ordinal));
        cat.Find("GV2ME10")!.Characteristics["Plage de réglage"].Should().Be("4..6,3A");
        cat.Find("LC1D18P7")!.Characteristics["Tension bobine"].Should().Be("230Vca");
        cat.All.Should().OnlyContain(a => a.Price == null && a.Supplier == "");
        cat.Find("lc1d09bl")!.Manufacturer.Should().Be("SCHNEIDER ELECTRIC");
        cat.Find("lc1d09bl")!.Family.Should().Be("Contacteur");
        cat.Find("GV2L07")!.Manufacturer.Should().BeEmpty("le fabricant n'est pas dans le texte d'origine : il reste vide");
        cat.Find("2476450000")!.Designation.Should().BeEmpty();
        var text = File.ReadAllText(Path.Combine(StartFolder(), "materiel-utilisateur.json"));
        text.ToUpperInvariant().Should().NotContain("FOLIO");
        // nom du client et codes / intitulés du projet d'origine : jamais en clair dans le dépôt, comparés par condensat SHA-256 de chaque mot normalisé
        var tokens = Tokens(text).Select(Sha256).ToHashSet(StringComparer.Ordinal);
        tokens.Intersect(ForbiddenDigests).Should().BeEmpty("aucune donnée du projet d'origine dans la base de départ");
        Tokens("Société X — projet ÀBC-12").Should().Equal("SOCIETE", "X", "PROJET", "ABC", "12");
        SqliteArticleCatalog.Open(dir.File("articles.vlib")).Count.Should().Be(41 + 149, "écrit puis relu après integrity_check");
        var officialTokens = Tokens(File.ReadAllText(Path.Combine(StartFolder(), "fabricants-sites-officiels.json"))).Select(Sha256).ToHashSet(StringComparer.Ordinal);
        officialTokens.Intersect(ForbiddenDigests).Should().BeEmpty();
    }

    /// <summary>SHA-256 (hexadécimal minuscule) des mots interdits, en majuscules sans accents.</summary>
    private static readonly string[] ForbiddenDigests =
    {
        "63fc783ff7bd28bbe177296b43015627bb3da6b75b2982880f1d6e080ed204b2",
        "9a781c1d8770727f0dd65c8de87fdc29b245fae22db25b3ca726613d9345b9cc",
        "65bbcb0820c7502dceca4c66fcf71f80d26831c4c80676759c9798212ab5fce6",
        "f5ef97b724affc985a7a383c9bdfe17ac9a9170d139df4e32d5459e27fea6095",
    };

    /// <summary>Mots du texte : majuscules, accents retirés, coupés sur tout caractère non alphanumérique.</summary>
    private static IEnumerable<string> Tokens(string text)
    {
        var plain = new string(text.Normalize(NormalizationForm.FormD).Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
        return plain.ToUpperInvariant().Split(plain.Where(ch => !char.IsLetterOrDigit(ch)).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries);
    }

    private static string Sha256(string token) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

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

    private static void SetSchema(string path, string sqlValue)
    {
        using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite);
        SqliteFile.Exec(c, "INSERT OR REPLACE INTO meta(key, value) VALUES('schema', " + sqlValue + ")");
    }

    private static object? Schema(string path)
    {
        using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
        return SqliteFile.Scalar(c, "SELECT value FROM meta WHERE key='schema'");
    }

    private static string[] Refs(string path)
    {
        using var c = SqliteFile.Connect(path, SqliteOpenMode.ReadOnly);
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key FROM articles ORDER BY key";
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list.ToArray();
    }

    /// <summary>Revue P19 I1 : une instance ouverte sur un fichier historique ne rétrograde jamais un schéma monté entre-temps par une version plus récente.</summary>
    [Fact]
    public void A_write_after_a_newer_version_raised_the_schema_is_refused_and_never_downgrades_it()
    {
        using var dir = new TempDir();
        var path = dir.File("legacy.vlib");
        SqliteArticleCatalog.Create(path, "", [new Article { Reference = "A-1" }]);
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite)) SqliteFile.Exec(c, "DELETE FROM meta WHERE key='schema'");
        var a = SqliteArticleCatalog.Open(path);
        a.FileSchema.Should().Be(1);

        SetSchema(path, "'3'");   // version future, depuis une autre connexion
        FluentActions.Invoking(() => a.Upsert(new Article { Reference = "B-1" })).Should().Throw<ProjectCorruptedException>().WithMessage("*plus récente*");
        Schema(path).Should().Be("3", "jamais de rétrogradation");
        Refs(path).Should().Equal("A-1");
        a.Find("B-1").Should().BeNull("la mémoire n'est pas modifiée");
        a.IsReadOnly.Should().BeTrue();
        a.ReadOnlyReason.Should().Contain("plus récente");
        FluentActions.Invoking(() => a.Remove("A-1")).Should().Throw<Exception>();
        Refs(path).Should().Equal("A-1");

        // variante : ouverte au schéma courant, le fichier passe ensuite au schéma 3
        var p2 = dir.File("current.vlib");
        SqliteArticleCatalog.Create(p2, "", [new Article { Reference = "A-1" }]);
        var b = SqliteArticleCatalog.Open(p2);
        SetSchema(p2, "'3'");
        FluentActions.Invoking(() => b.Upsert(new Article { Reference = "B-1" })).Should().Throw<ProjectCorruptedException>();
        Schema(p2).Should().Be("3");
        Refs(p2).Should().Equal("A-1");
    }

    /// <summary>Revue P19 I1 : deux instances sur le même fichier : la montée de schéma de l'une n'est jamais défaite par l'autre, les deux écritures sont gardées.</summary>
    [Fact]
    public void Two_instances_on_a_legacy_file_both_write_and_the_schema_only_goes_up()
    {
        using var dir = new TempDir();
        var path = dir.File("shared.vlib");
        SqliteArticleCatalog.Create(path, "", [new Article { Reference = "A-1" }]);
        using (var c = SqliteFile.Connect(path, SqliteOpenMode.ReadWrite)) SqliteFile.Exec(c, "DELETE FROM meta WHERE key='schema'");
        var first = SqliteArticleCatalog.Open(path);
        var second = SqliteArticleCatalog.Open(path);
        first.Upsert(new Article { Reference = "B-1" });
        Schema(path).Should().Be(SqliteArticleCatalog.CurrentSchema.ToString(System.Globalization.CultureInfo.InvariantCulture));
        second.FileSchema.Should().Be(1, "ouverte avant la migration");
        second.Upsert(new Article { Reference = "C-1" });
        Schema(path).Should().Be(SqliteArticleCatalog.CurrentSchema.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Refs(path).Should().Equal("A-1", "B-1", "C-1");
        SqliteArticleCatalog.Open(path).Count.Should().Be(3);
    }

    /// <summary>Revue P19 I2 : une méta « schema » présente mais illisible n'est jamais prise pour un fichier historique ni écrasée.</summary>
    [Theory]
    [InlineData("'3.0'")]
    [InlineData("' 3'")]
    [InlineData("'99999999999'")]
    [InlineData("'-5'")]
    [InlineData("'abc'")]
    [InlineData("x'33'")]
    [InlineData("''")]
    [InlineData("'0'")]
    [InlineData("'+3'")]
    public void An_unreadable_schema_opens_read_only_and_is_never_overwritten(string sqlValue)
    {
        using var dir = new TempDir();
        var path = dir.File("odd.vlib");
        SqliteArticleCatalog.Create(path, "", [new Article { Reference = "A-1" }]);
        SetSchema(path, sqlValue);
        var before = Schema(path);
        var cat = SqliteArticleCatalog.Open(path);
        cat.Count.Should().Be(1, "les articles restent consultables");
        cat.IsReadOnly.Should().BeTrue();
        cat.ReadOnlyReason.Should().Contain("illisible");
        FluentActions.Invoking(() => cat.Upsert(new Article { Reference = "B-1" })).Should().Throw<ProjectCorruptedException>().WithMessage("*lecture seule*");
        Schema(path).Should().BeEquivalentTo(before, "la méta n'est jamais écrasée");
        Refs(path).Should().Equal("A-1");
    }

    /// <summary>Une méta devenue illisible après l'ouverture est aussi refusée dans la transaction.</summary>
    [Fact]
    public void A_schema_made_unreadable_after_opening_is_refused_inside_the_transaction()
    {
        using var dir = new TempDir();
        var path = dir.File("late.vlib");
        SqliteArticleCatalog.Create(path, "", [new Article { Reference = "A-1" }]);
        var cat = SqliteArticleCatalog.Open(path);
        SetSchema(path, "'2.0'");
        FluentActions.Invoking(() => cat.Upsert(new Article { Reference = "B-1" })).Should().Throw<ProjectCorruptedException>().WithMessage("*illisible*");
        Schema(path).Should().Be("2.0");
        Refs(path).Should().Equal("A-1");
        cat.IsReadOnly.Should().BeTrue();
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
        var json = "{\"format\":\"lammecad-articles/1\",\"currency\":\"\",\"articles\":[{\"reference\":\"ref-1\"},{\"reference\":\"REF-1\"}]}";
        var f = dir.File("dup.json");
        File.WriteAllText(f, json);
        FluentActions.Invoking(() => ArticleLibrary.ReadJsonFile(f)).Should().Throw<LammeCAD.Infrastructure.Libraries.LibraryValidationException>();
    }
}
