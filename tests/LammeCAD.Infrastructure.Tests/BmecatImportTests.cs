using System.Text;
using FluentAssertions;
using LammeCAD.Application.Articles;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Infrastructure.Articles;
using Xunit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>
/// P22 : import BMEcat 1.2 / 2005 (ETIM), flux sécurisé, fusion dans le catalogue .vlib, version réversible.
/// Toutes les données sont FICTIVES et écrites à la main (références « TEST-… », classe « EC999991 » inexistante).
/// </summary>
public class BmecatImportTests
{
    // Fichier BMEcat 1.2 fictif : 2 articles, le premier cite le second comme accessoire.
    private const string Bmecat12 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <BMECAT version="1.2">
          <HEADER>
            <CATALOG><LANGUAGE>fra</LANGUAGE><CATALOG_ID>TEST-CAT</CATALOG_ID><CATALOG_VERSION>1.0</CATALOG_VERSION></CATALOG>
            <SUPPLIER><SUPPLIER_NAME>TEST-FOURNISSEUR (fictif)</SUPPLIER_NAME></SUPPLIER>
          </HEADER>
          <T_NEW_CATALOG>
            <ARTICLE mode="new">
              <SUPPLIER_AID>TEST-S-001</SUPPLIER_AID>
              <ARTICLE_DETAILS>
                <DESCRIPTION_SHORT>Contacteur fictif 24 V</DESCRIPTION_SHORT>
                <DESCRIPTION_LONG>Description longue fictive.</DESCRIPTION_LONG>
                <MANUFACTURER_AID>TEST-K-001</MANUFACTURER_AID>
                <MANUFACTURER_NAME>TEST-FABRICANT</MANUFACTURER_NAME>
              </ARTICLE_DETAILS>
              <ARTICLE_FEATURES>
                <REFERENCE_FEATURE_SYSTEM_NAME>ETIM-9.0</REFERENCE_FEATURE_SYSTEM_NAME>
                <REFERENCE_FEATURE_GROUP_ID>EC999991</REFERENCE_FEATURE_GROUP_ID>
                <FEATURE><FNAME>Tension bobine</FNAME><FVALUE>24</FVALUE><FUNIT>V</FUNIT></FEATURE>
                <FEATURE><FNAME>Contacts</FNAME><FVALUE>1F</FVALUE><FVALUE>1O</FVALUE></FEATURE>
                <FEATURE><FNAME>Contacts</FNAME><FVALUE>2F</FVALUE></FEATURE>
              </ARTICLE_FEATURES>
              <ARTICLE_ORDER_DETAILS><ORDER_UNIT>C62</ORDER_UNIT></ARTICLE_ORDER_DETAILS>
              <MIME_INFO>
                <MIME><MIME_TYPE>image/jpeg</MIME_TYPE><MIME_SOURCE>https://example.invalid/img.jpg</MIME_SOURCE><MIME_PURPOSE>normal</MIME_PURPOSE></MIME>
                <MIME><MIME_TYPE>application/pdf</MIME_TYPE><MIME_SOURCE>https://example.invalid/test-k-001.pdf</MIME_SOURCE><MIME_PURPOSE>data_sheet</MIME_PURPOSE></MIME>
              </MIME_INFO>
              <ARTICLE_REFERENCE type="accessories"><ART_ID_TO>TEST-S-002</ART_ID_TO></ARTICLE_REFERENCE>
              <ARTICLE_REFERENCE type="similar"><ART_ID_TO>TEST-S-002</ART_ID_TO></ARTICLE_REFERENCE>
            </ARTICLE>
            <ARTICLE mode="new">
              <SUPPLIER_AID>TEST-S-002</SUPPLIER_AID>
              <ARTICLE_DETAILS>
                <DESCRIPTION_SHORT>Bloc auxiliaire fictif</DESCRIPTION_SHORT>
                <MANUFACTURER_AID>TEST-K-002</MANUFACTURER_AID>
                <MANUFACTURER_NAME>TEST-FABRICANT</MANUFACTURER_NAME>
              </ARTICLE_DETAILS>
            </ARTICLE>
          </T_NEW_CATALOG>
        </BMECAT>
        """;

    // Fichier BMEcat 2005 fictif (espace de noms par défaut, PRODUCT / SUPPLIER_PID / MANUFACTURER_PID).
    private const string Bmecat2005 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <BMECAT version="2005" xmlns="http://www.bmecat.org/bmecat/2005">
          <HEADER><SUPPLIER><SUPPLIER_NAME>TEST-FOURNISSEUR 2005 (fictif)</SUPPLIER_NAME></SUPPLIER></HEADER>
          <T_NEW_CATALOG>
            <PRODUCT>
              <SUPPLIER_PID>TEST-P-001</SUPPLIER_PID>
              <PRODUCT_DETAILS>
                <DESCRIPTION_SHORT>Disjoncteur fictif</DESCRIPTION_SHORT>
                <MANUFACTURER_PID>TEST-D-001</MANUFACTURER_PID>
                <MANUFACTURER_NAME>TEST-FABRICANT</MANUFACTURER_NAME>
              </PRODUCT_DETAILS>
              <PRODUCT_FEATURES>
                <REFERENCE_FEATURE_SYSTEM_NAME>ETIM-8.0</REFERENCE_FEATURE_SYSTEM_NAME>
                <REFERENCE_FEATURE_GROUP_ID>EC999992</REFERENCE_FEATURE_GROUP_ID>
                <FEATURE><FNAME>EF999001</FNAME><FVALUE>16</FVALUE><FUNIT>A</FUNIT></FEATURE>
              </PRODUCT_FEATURES>
              <PRODUCT_ORDER_DETAILS><ORDER_UNIT>MTR</ORDER_UNIT></PRODUCT_ORDER_DETAILS>
              <PRODUCT_REFERENCE type="accessories"><PROD_ID_TO>TEST-P-404</PROD_ID_TO><QUANTITY>2</QUANTITY></PRODUCT_REFERENCE>
            </PRODUCT>
          </T_NEW_CATALOG>
        </BMECAT>
        """;

    private static readonly EtimMapping Mapping = EtimMapping.Parse("""{"format":"lammecad-etim-mapping/1","status":"À VALIDER","classes":{"EC999991":"Contacteur test"}}""");

    private static BmecatRead Read(string xml, BmecatOptions? o = null) => BmecatReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)), o ?? new BmecatOptions(Mapping: Mapping, SourceName: "test.xml"));

    [Fact]
    public void Reads_bmecat_12_fields_features_datasheet_and_resolves_associates_in_the_file()
    {
        var r = Read(Bmecat12);
        r.Version.Should().Be("1.2");
        r.Supplier.Should().Be("TEST-FOURNISSEUR (fictif)");
        r.Products.Should().Be(2);
        r.Rejected.Should().BeEmpty();
        var k = r.Articles.Single(a => a.Reference == "TEST-K-001");
        k.Manufacturer.Should().Be("TEST-FABRICANT");
        k.Designation.Should().Be("Contacteur fictif 24 V");
        k.Supplier.Should().Be("TEST-FOURNISSEUR (fictif)");
        k.SupplierReference.Should().Be("TEST-S-001");
        k.Family.Should().Be("Contacteur test");
        k.DatasheetUrl.Should().Be("https://example.invalid/test-k-001.pdf");
        k.Unit.Should().Be(ArticleUnit.Piece);
        k.Characteristics["Tension bobine"].Should().Be("24 V");
        k.Characteristics["Contacts"].Should().Be("1F ; 1O | 2F");
        k.Characteristics[BmecatReader.EtimClassKey].Should().Be("EC999991");
        k.Characteristics[BmecatReader.EtimSystemKey].Should().Be("ETIM-9.0");
        k.Characteristics[ArticleKeys.Status].Should().Be(ArticleKeys.ToValidate);
        k.Characteristics[ArticleKeys.Source].Should().Contain("test.xml");
        k.Associated.Should().Equal(new ArticleAccessory("TEST-K-002", 1));
        k.Accessories.Count.Should().Be(0, "un import ne crée jamais d'accessoire compté d'office");
        r.Articles.Should().OnlyContain(a => ArticleValidator.Error(a) == null);
    }

    [Fact]
    public void Reads_bmecat_2005_with_namespace_unit_and_unresolved_associate_dropped_with_a_warning()
    {
        var r = Read(Bmecat2005);
        r.Version.Should().Be("2005");
        var d = r.Articles.Single();
        d.Reference.Should().Be("TEST-D-001");
        d.Unit.Should().Be(ArticleUnit.Meter);
        d.Family.Should().BeEmpty("classe EC999992 absente de la table : famille non déterminée, jamais devinée");
        d.Characteristics["EF999001"].Should().Be("16 A");
        d.Associated.Count.Should().Be(0);
        r.Warnings.Should().Contain(w => w.Contains("associé") && w.Contains("ignoré"));
        r.Warnings.Should().Contain(w => w.Contains("EC999992"));
    }

    [Fact]
    public void Associate_target_absent_from_the_file_is_resolved_through_the_catalog_callback()
    {
        var r = Read(Bmecat2005, new BmecatOptions(SourceName: "t.xml", ResolveExternal: id => id == "TEST-P-404" ? "TEST-EXISTANT" : null));
        r.Articles.Single().Associated.Should().Equal(new ArticleAccessory("TEST-EXISTANT", 2));
    }

    [Fact]
    public void Products_without_reference_or_invalid_are_rejected_with_line_and_reason_others_are_kept()
    {
        var xml = """
            <BMECAT version="1.2"><T_NEW_CATALOG>
              <ARTICLE><ARTICLE_DETAILS><DESCRIPTION_SHORT>sans référence</DESCRIPTION_SHORT></ARTICLE_DETAILS></ARTICLE>
              <ARTICLE><SUPPLIER_AID>TEST;MAUVAISE</SUPPLIER_AID></ARTICLE>
              <ARTICLE><SUPPLIER_AID>TEST-OK</SUPPLIER_AID></ARTICLE>
            </T_NEW_CATALOG></BMECAT>
            """;
        var r = Read(xml);
        r.Articles.Select(a => a.Reference).Should().Equal("TEST-OK");
        r.Rejected.Should().HaveCount(2);
        r.Rejected.Should().OnlyContain(l => l.Outcome == MergeOutcome.Ignored && l.Reason.StartsWith("ligne "));
        r.Rejected[0].Reason.Should().Contain("référence absente");
    }

    [Fact]
    public void Long_designation_is_truncated_with_a_warning_and_controls_are_cleaned()
    {
        var xml = $"<BMECAT version=\"1.2\"><T_NEW_CATALOG><ARTICLE><SUPPLIER_AID>TEST-L</SUPPLIER_AID><ARTICLE_DETAILS><DESCRIPTION_SHORT>{new string('x', 900)}</DESCRIPTION_SHORT>"
                 + "<MANUFACTURER_NAME>TEST&#x9;\nFAB</MANUFACTURER_NAME></ARTICLE_DETAILS></ARTICLE></T_NEW_CATALOG></BMECAT>";
        var r = Read(xml);
        r.Articles.Single().Designation.Length.Should().Be(ArticleValidator.MaxDesignation);
        r.Articles.Single().Manufacturer.Should().Be("TEST FAB");
        r.Warnings.Should().Contain(w => w.Contains("tronquée"));
    }

    [Fact]
    public void Non_http_datasheet_is_ignored_with_a_warning()
    {
        var xml = "<BMECAT version=\"1.2\"><T_NEW_CATALOG><ARTICLE><SUPPLIER_AID>TEST-U</SUPPLIER_AID><MIME_INFO><MIME><MIME_SOURCE>file:///c:/secret.pdf</MIME_SOURCE><MIME_PURPOSE>data_sheet</MIME_PURPOSE></MIME></MIME_INFO></ARTICLE></T_NEW_CATALOG></BMECAT>";
        var r = Read(xml);
        r.Articles.Single().DatasheetUrl.Should().BeEmpty();
        r.Warnings.Should().Contain(w => w.Contains("fiche"));
    }

    // ------------------------------------------------------------------ entrée non fiable

    [Fact]
    public void Dtd_and_external_entities_are_refused()
    {
        var xml = """
            <?xml version="1.0"?>
            <!DOCTYPE BMECAT [ <!ENTITY xxe SYSTEM "file:///c:/windows/win.ini"> ]>
            <BMECAT version="1.2"><T_NEW_CATALOG><ARTICLE><SUPPLIER_AID>&xxe;</SUPPLIER_AID></ARTICLE></T_NEW_CATALOG></BMECAT>
            """;
        new Action(() => Read(xml)).Should().Throw<InvalidDataException>().WithMessage("*XML invalide*");
    }

    [Theory]
    [InlineData("<AUTRE version=\"1.2\"/>", "pas un catalogue BMEcat")]
    [InlineData("<BMECAT version=\"3.0\"/>", "version BMEcat non prise en charge")]
    [InlineData("<BMECAT version=\"1.2\"><T_NEW_CATALOG><ARTICLE>", "XML invalide")]
    [InlineData("", "XML invalide")]
    public void Malformed_or_foreign_files_are_refused(string xml, string message) =>
        new Action(() => Read(xml)).Should().Throw<InvalidDataException>().WithMessage($"*{message}*");

    [Fact]
    public void A_giant_product_is_refused_without_being_loaded_in_memory()
    {
        var filler = new string('x', (int)BmecatReader.MaxProductBytes * 2);
        var xml = "<?xml version=\"1.0\"?><BMECAT version=\"1.2\"><T_NEW_CATALOG><ARTICLE><SUPPLIER_AID>TEST-G</SUPPLIER_AID><ARTICLE_DETAILS><DESCRIPTION_LONG>"
            + filler + "</DESCRIPTION_LONG></ARTICLE_DETAILS></ARTICLE></T_NEW_CATALOG></BMECAT>";
        new Action(() => Read(xml)).Should().Throw<InvalidDataException>().WithMessage("*produit trop volumineux*");
    }

    [Fact]
    public void File_larger_than_the_limit_is_refused_before_and_while_reading()
    {
        using var dir = new TempDir();
        var path = dir.File("big.xml");
        System.IO.File.WriteAllText(path, Bmecat12);
        new Action(() => BmecatReader.Read(path, new BmecatOptions(MaxBytes: 100))).Should().Throw<InvalidDataException>().WithMessage("*trop volumineux*");
        new Action(() => Read(Bmecat12, new BmecatOptions(MaxBytes: 300))).Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void Reading_stops_at_the_article_limit_with_a_warning()
    {
        var sb = new StringBuilder("<BMECAT version=\"1.2\"><T_NEW_CATALOG>");
        for (int i = 0; i < 10; i++) sb.Append($"<ARTICLE><SUPPLIER_AID>TEST-{i}</SUPPLIER_AID></ARTICLE>");
        var r = Read(sb.Append("</T_NEW_CATALOG></BMECAT>").ToString(), new BmecatOptions(MaxArticles: 4));
        r.Articles.Should().HaveCount(4);
        r.Truncated.Should().BeTrue();
        r.Warnings.Should().Contain(w => w.Contains("lecture arrêtée"));
    }

    [Fact]
    public void Large_file_is_read_as_a_stream_without_loading_it_whole()
    {
        using var dir = new TempDir();
        var path = dir.File("many.xml");
        const int n = 30_000;
        using (var w = new StreamWriter(path, false, new UTF8Encoding(false)))
        {
            w.Write("<BMECAT version=\"1.2\"><HEADER><SUPPLIER><SUPPLIER_NAME>TEST-F</SUPPLIER_NAME></SUPPLIER></HEADER><T_NEW_CATALOG>");
            for (int i = 0; i < n; i++)
                w.Write($"<ARTICLE><SUPPLIER_AID>TEST-{i:D6}</SUPPLIER_AID><ARTICLE_DETAILS><DESCRIPTION_SHORT>Article fictif {i}</DESCRIPTION_SHORT></ARTICLE_DETAILS>"
                        + "<ARTICLE_FEATURES><REFERENCE_FEATURE_GROUP_ID>EC999991</REFERENCE_FEATURE_GROUP_ID><FEATURE><FNAME>Tension</FNAME><FVALUE>24</FVALUE><FUNIT>V</FUNIT></FEATURE></ARTICLE_FEATURES></ARTICLE>");
            w.Write("</T_NEW_CATALOG></BMECAT>");
        }
        var r = BmecatReader.Read(path, new BmecatOptions(Mapping: Mapping));
        r.Articles.Should().HaveCount(n);
        r.Articles[^1].Family.Should().Be("Contacteur test");
        r.Articles[0].Characteristics[ArticleKeys.Source].Should().Contain("many.xml");
    }

    // ------------------------------------------------------------------ fusion, version, annulation

    private static (SqliteArticleCatalog Cat, CatalogImportService Svc) Setup(TempDir dir, params Article[] existing)
    {
        var cat = SqliteArticleCatalog.Create(dir.File("c.vlib"), "", existing);
        return (cat, new CatalogImportService(() => cat));
    }

    [Fact]
    public void Import_writes_one_version_with_backup_and_is_reversible_through_the_catalog_versions()
    {
        using var dir = new TempDir();
        var local = new Article { Reference = "TEST-K-001", Designation = "locale", Price = 5m, SymbolKeys = ValueList.Of("iec.k") };
        var (cat, svc) = Setup(dir, local);
        var read = Read(Bmecat12);
        var pv = svc.Preview("C:\\x\\test.xml", read.Articles, read.Rejected, read.Warnings, CatalogMergeMode.Update);
        pv.Plan.Added.Should().Be(1);
        pv.Plan.Updated.Should().Be(1);
        pv.Source.Should().Be("test.xml");
        var versionsBefore = cat.Versions.Count;

        svc.Apply(pv).Should().Be(2);

        cat.Versions.Count.Should().Be(versionsBefore + 1);
        cat.Versions[^1].Source.Should().Be("test.xml");
        cat.Versions[^1].Kind.Should().Be(CatalogChangeKind.ImportTable);
        var merged = cat.Find("TEST-K-001")!;
        merged.Price.Should().Be(5m);
        merged.SymbolKeys.Should().Equal("iec.k");
        merged.Designation.Should().Be("Contacteur fictif 24 V");
        cat.Find("TEST-K-002").Should().NotBeNull();
        System.IO.File.Exists(dir.File("c.vlib.bak")).Should().BeTrue();

        var versions = new CatalogVersionService(() => cat);
        var rollback = versions.PreviewRollback(cat.Versions[^1].Id - 1);
        rollback.Plan.IsRefused.Should().BeFalse();
        versions.ApplyRollback(rollback).Should().BeTrue();
        cat.Find("TEST-K-002").Should().BeNull();
        cat.Find("TEST-K-001").Should().Be(local with { Updated = cat.Find("TEST-K-001")!.Updated });
    }

    [Fact]
    public void Replace_mode_overwrites_and_report_counts_match_the_plan()
    {
        using var dir = new TempDir();
        var (cat, svc) = Setup(dir, new Article { Reference = "TEST-K-001", Price = 5m });
        var read = Read(Bmecat12);
        var pv = svc.Preview("t.xml", read.Articles, read.Rejected, read.Warnings, CatalogMergeMode.Replace);
        pv.Plan.Lines.Should().Contain(l => l.Reference == "TEST-K-001" && l.Outcome == MergeOutcome.Replaced);
        svc.Apply(pv);
        cat.Find("TEST-K-001")!.Price.Should().BeNull();
        var again = svc.Replan(pv, CatalogMergeMode.AddOnly);
        again.Plan.Ignored.Should().Be(2, "les deux existent maintenant");
        again.CanApply.Should().BeFalse();
        svc.Apply(again).Should().Be(0);
    }

    [Fact]
    public void Stale_preview_is_refused_and_nothing_is_written()
    {
        using var dir = new TempDir();
        var (cat, svc) = Setup(dir, new Article { Reference = "TEST-K-001", Designation = "v1" });
        var read = Read(Bmecat12);
        var pv = svc.Preview("t.xml", read.Articles, read.Rejected, read.Warnings, CatalogMergeMode.Update);
        cat.Upsert(cat.Find("TEST-K-001")! with { Designation = "modifié ailleurs" });
        new Action(() => svc.Apply(pv)).Should().Throw<StaleCatalogException>();
        cat.Find("TEST-K-002").Should().BeNull();
        cat.Find("TEST-K-001")!.Designation.Should().Be("modifié ailleurs");
    }

    [Fact]
    public void Shipped_etim_table_is_valid_and_marked_to_validate()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "assets", "etim", EtimMappingFile.DefaultFileName))) d = d.Parent;
        d.Should().NotBeNull();
        var m = EtimMappingFile.Read(Path.Combine(d!.FullName, "assets", "etim", EtimMappingFile.DefaultFileName));
        m.Status.Should().Be("À VALIDER");
    }

    [Fact]
    public void Etim_file_reader_names_the_file_on_failure()
    {
        using var dir = new TempDir();
        System.IO.File.WriteAllText(dir.File("m.json"), "{ nope");
        new Action(() => EtimMappingFile.Read(dir.File("m.json"))).Should().Throw<InvalidDataException>().WithMessage("*m.json*");
        new Action(() => EtimMappingFile.Read(dir.File("absent.json"))).Should().Throw<InvalidDataException>();
    }
}
