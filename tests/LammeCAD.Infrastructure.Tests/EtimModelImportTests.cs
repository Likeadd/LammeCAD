using System.Text;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Articles;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>
/// Import d'un modèle ETIM (CSV) fourni par l'utilisateur. DONNÉES FICTIVES : codes « EC9999xx » et libellés « Classe de test » inventés pour les tests,
/// jamais issus d'ETIM ; les en-têtes utilisés sont ceux que le lecteur sait reconnaître, pas une description du format officiel.
/// </summary>
public class EtimModelImportTests
{
    private static EtimModelRead Read(string csv, EtimCsvOptions? o = null) =>
        EtimModelReader.Read(new MemoryStream(new UTF8Encoding(false).GetBytes(csv)), o ?? new EtimCsvOptions(SourceName: "fictif.csv"));

    private const string Fictional = "ARTCLASSID;ARTCLASSDESC\nEC999901;Classe de test A\nEC999902;Classe de test B\n";

    [Fact]
    public void Reads_semicolon_csv_with_detected_header_and_columns()
    {
        var r = Read(Fictional);
        r.Delimiter.Should().Be(';');
        r.CodeColumn.Should().Be("ARTCLASSID");
        r.Model.Source.Should().Be("fictif.csv");
        r.Model.Classes.Keys.Should().Equal("EC999901", "EC999902");
        r.Model.Classes["EC999901"].Label.Should().Be("Classe de test A");
        r.ErrorCount.Should().Be(0);
    }

    [Theory]
    [InlineData("\t")]
    [InlineData(",")]
    public void Detects_tab_and_comma_delimiters_and_quoted_cells(string d)
    {
        var r = Read($"Code{d}Libelle{d}Autre\n\"EC999901\"{d}\"Classe, \"\"de\"\" test\"{d}x\n");
        r.Model.Classes["EC999901"].Label.Should().Be("Classe, \"de\" test");
    }

    [Fact]
    public void Columns_can_be_designated_by_name_or_rank_and_unknown_columns_are_refused()
    {
        var csv = "X;Y;Z\nEC999901;1;Classe de test\n";
        Read(csv, new EtimCsvOptions(CodeColumn: "x", LabelColumn: "3")).Model.Classes["EC999901"].Label.Should().Be("Classe de test");
        new Action(() => Read(csv)).Should().Throw<InvalidDataException>().WithMessage("*non reconnue*1=X*");
        new Action(() => Read(csv, new EtimCsvOptions(CodeColumn: "inconnue", LabelColumn: "3"))).Should().Throw<InvalidDataException>().WithMessage("*introuvable*");
        new Action(() => Read(csv, new EtimCsvOptions(CodeColumn: "1", LabelColumn: "1"))).Should().Throw<InvalidDataException>().WithMessage("*identiques*");
    }

    [Fact]
    public void Headerless_file_starting_with_a_class_code_is_read_as_code_then_label()
    {
        var r = Read("EC999901;Classe de test A\nEC999902;Classe de test B\n");
        r.Model.Classes.Count.Should().Be(2);
        r.Warnings.Should().ContainSingle(w => w.Contains("aucun en-tête"));
    }

    [Fact]
    public void Bad_lines_are_reported_per_line_and_do_not_stop_the_read()
    {
        var r = Read("ARTCLASSID;ARTCLASSDESC\nEC999901;Classe de test A\nEC12;court\nXX999903;mauvais\nEC999904;\nEC999905\nEC999901;Autre libellé\nEC999901;Classe de test A\n\"EC999906;non fermé\nec999907;minuscules\n");
        r.Model.Classes.Keys.Should().Equal("EC999901", "EC999907");
        r.Errors.Select(e => e.Line).Should().Equal(3, 4, 5, 6, 7, 9);
        r.Errors[0].Reason.Should().Contain("EC12");
        r.Errors.Single(e => e.Line == 7).Reason.Should().Contain("en double");
        r.Errors.Single(e => e.Line == 9).Reason.Should().Contain("guillemets");
        r.ErrorCount.Should().Be(6);
    }

    [Fact]
    public void Hostile_input_is_refused()
    {
        new Action(() => Read("")).Should().Throw<InvalidDataException>().WithMessage("*vide*");
        new Action(() => Read(Fictional, new EtimCsvOptions(MaxBytes: 10))).Should().Throw<InvalidDataException>().WithMessage("*volumineux*");
        new Action(() => Read("ARTCLASSID;ARTCLASSDESC\nEC999901;" + new string('x', EtimModelReader.MaxLineChars + 1))).Should().Throw<InvalidDataException>().WithMessage("*trop longue*");
        new Action(() => EtimModelReader.Read(new MemoryStream([0x41, 0xFF, 0xFE, 0x42, 0x0A, 0xC3, 0x28]), new EtimCsvOptions(Encoding: new UTF8Encoding(false, true)))).Should().Throw<InvalidDataException>();
        // DTD / XML : ce n'est pas un CSV, jamais interprété
        new Action(() => Read("<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><a>&x;</a>")).Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Too_large_file_is_refused_before_reading()
    {
        using var dir = new TempDir();
        var path = dir.File("m.csv");
        File.WriteAllText(path, Fictional);
        new Action(() => EtimModelReader.Read(path, new EtimCsvOptions(MaxBytes: 10))).Should().Throw<InvalidDataException>().WithMessage("*volumineux*");
        EtimModelReader.Read(path).Model.Source.Should().Be("m.csv");
    }

    // ------------------------------------------------------------------ stockage dans le .vlib

    private static EtimModel Model(params (string Code, string Label)[] c) =>
        new("fictif.csv", c.ToDictionary(x => x.Code, x => new EtimClassInfo(x.Code, x.Label)));

    private static Article Art(string reference) => new() { Reference = reference, Designation = "Article fictif" };

    [Fact]
    public void Model_is_stored_in_the_vlib_without_touching_schema_articles_or_history()
    {
        using var dir = new TempDir();
        var path = dir.File("a.vlib");
        var cat = SqliteArticleCatalog.Create(path, "EUR", [Art("T-1")]);
        cat.Etim.IsEmpty.Should().BeTrue();
        var versions = cat.Versions.Count;

        cat.SetEtimModel(Model(("EC999901", "Classe de test A"), ("EC999902", "Classe de test B")));
        cat.Etim.Classes.Count.Should().Be(2);
        cat.Versions.Count.Should().Be(versions, "le modèle n'est pas un article : aucune version journalisée");
        cat.FileSchema.Should().Be(SqliteArticleCatalog.CurrentSchema);

        var again = SqliteArticleCatalog.Open(path);
        again.Etim.Source.Should().Be("fictif.csv");
        again.Etim.Describe("ec999902").Should().Be("EC999902 — Classe de test B");
        again.Etim.Describe("EC999999").Should().Be("EC999999", "classe inconnue du modèle : code seul");
        again.EtimWarning.Should().BeEmpty();
        again.Count.Should().Be(1);

        // remplacement complet, puis écriture d'article sans effet sur le modèle
        again.SetEtimModel(Model(("EC999903", "Classe de test C")));
        again.Upsert(Art("T-2"));
        SqliteArticleCatalog.Open(path).Etim.Classes.Keys.Should().Equal("EC999903");
    }

    [Fact]
    public void A_vlib_without_model_opens_empty_and_invalid_rows_are_ignored_with_a_warning()
    {
        using var dir = new TempDir();
        var path = dir.File("b.vlib");
        var cat = SqliteArticleCatalog.Create(path, "", [Art("T-1")]);
        SqliteArticleCatalog.Open(path).Etim.IsEmpty.Should().BeTrue();
        cat.SetEtimModel(Model(("EC999901", "Classe de test A")));
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO etim_classes(code,label) VALUES('pas-un-code','x'),('EC999902','')";
            cmd.ExecuteNonQuery();
        }
        var reopened = SqliteArticleCatalog.Open(path);
        reopened.Etim.Classes.Keys.Should().Equal("EC999901");
        reopened.EtimWarning.Should().Contain("2 ligne(s)");
    }

    [Fact]
    public void Invalid_model_and_read_only_catalog_are_refused()
    {
        using var dir = new TempDir();
        var path = dir.File("c.vlib");
        var cat = SqliteArticleCatalog.Create(path, "", [Art("T-1")]);
        new Action(() => cat.SetEtimModel(Model(("EC12", "x")))).Should().Throw<ArgumentException>();
        new Action(() => cat.SetEtimModel(Model(("EC999901", "")))).Should().Throw<ArgumentException>();
        cat.Etim.IsEmpty.Should().BeTrue();
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try { new Action(() => cat.SetEtimModel(Model(("EC999901", "Classe de test A")))).Should().Throw<InvalidOperationException>(); }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }

    // ------------------------------------------------------------------ champs ETIM déjà lus dans BMEcat

    [Fact]
    public void Bmecat_etim_fields_are_read_into_characteristics_fictional_data()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <BMECAT version="2005"><HEADER><SUPPLIER><SUPPLIER_NAME>TEST (fictif)</SUPPLIER_NAME></SUPPLIER></HEADER>
            <T_NEW_CATALOG><PRODUCT><SUPPLIER_PID>S1</SUPPLIER_PID>
              <PRODUCT_DETAILS><DESCRIPTION_SHORT>Article fictif</DESCRIPTION_SHORT><MANUFACTURER_PID>TEST-E-1</MANUFACTURER_PID></PRODUCT_DETAILS>
              <PRODUCT_FEATURES><REFERENCE_FEATURE_SYSTEM_NAME>ETIM-test</REFERENCE_FEATURE_SYSTEM_NAME><REFERENCE_FEATURE_GROUP_ID>EC999901</REFERENCE_FEATURE_GROUP_ID>
                <FEATURE><FNAME>EF999901</FNAME><FVALUE>12</FVALUE><FUNIT>A</FUNIT></FEATURE></PRODUCT_FEATURES>
            </PRODUCT></T_NEW_CATALOG></BMECAT>
            """;
        var a = BmecatReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)), new BmecatOptions(SourceName: "t.xml")).Articles.Single();
        a.Characteristics[BmecatReader.EtimClassKey].Should().Be("EC999901");
        a.Characteristics[BmecatReader.EtimSystemKey].Should().Be("ETIM-test");
        a.Characteristics["EF999901"].Should().Be("12 A");
    }
}
