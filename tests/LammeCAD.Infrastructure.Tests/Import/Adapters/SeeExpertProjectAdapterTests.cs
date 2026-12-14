using LammeCAD.Domain.Exchange.See;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Import.Adapters;
using LammeCAD.TestSupport;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LammeCAD.Infrastructure.Tests.Import.Adapters;

/// <summary>Base inventée : seules les tables et colonnes lues, aucune donnée d'un vrai projet (ADR-0022).</summary>
public class SeeExpertProjectAdapterTests
{
    private const string Schema = """
        PRAGMA journal_mode=WAL;
        CREATE TABLE SEE_PROJECTS(ID_PROJECT INTEGER, PROJECT_NAME TEXT, VERSION INTEGER);
        CREATE TABLE SEE_SHEET(ID_SHEET INTEGER, TYPE INTEGER, FUNCTIONAL_GROUP TEXT, NUMBER TEXT, ORDER_NUMBER INTEGER, STEP REAL);
        CREATE TABLE SEE_SYMBOL(ID_SYMBOL INTEGER, SYMBOL_NAME TEXT, FAMILY_NAME TEXT, ID_TAG INTEGER, ID_OFF_PAGE_REFERENCE INTEGER, ID_SHEET INTEGER, POS_X1 INTEGER, POS_Y1 INTEGER,
            SIZE_X REAL, SIZE_Y REAL, ANGLE INTEGER, FUNCTION INTEGER, ID_SEGMENT INTEGER, ID_LOCATION INTEGER);
        CREATE TABLE SEE_DEF_SYMBOL(ID_DEF_SYMBOL INTEGER, NAME TEXT, ID_FAMILY INTEGER, RECT_LEFT REAL, RECT_TOP REAL, RECT_RIGHT REAL, RECT_BOTTOM REAL);
        CREATE TABLE SEE_FAMILY(ID_FAMILY INTEGER, NAME TEXT);
        CREATE TABLE SEE_TAG(ID_TAG INTEGER, TAG TEXT, LABEL TEXT, TYPE INTEGER);
        CREATE TABLE SEE_LOCATION(ID_LOCATION INTEGER, NAME TEXT);
        CREATE TABLE SEE_REFERENCE(ID_REFERENCE INTEGER, OBJECT_TYPE INTEGER, ID_OBJECT INTEGER, NAME TEXT);
        CREATE TABLE SEE_TEXT_VALUE(ID_TEXT_VALUE INTEGER, OBJECT_TYPE INTEGER, ID_OBJECT INTEGER, ID_LANGUAGE INTEGER, POS_X REAL, POS_Y REAL, VALUE TEXT);
        CREATE TABLE SEE_TEXT(ID_TEXT INTEGER, ID_SHEET INTEGER, FONT_SIZE INTEGER, FONT_ANGLE INTEGER);
        CREATE TABLE SEE_ELECTRICAL_POINT(ID_ELECTRICAL_POINT INTEGER, ID_SYMBOL INTEGER, ID_POINT_XY INTEGER, VALUE TEXT, TYPE INTEGER, ID_EQUIPOTENTIAL INTEGER);
        CREATE TABLE SEE_POINT_XY(ID_POINT_XY INTEGER, POS_X INTEGER, POS_Y INTEGER);
        CREATE TABLE SEE_SEGMENT(ID_SEGMENT INTEGER, ID_SHEET INTEGER, ID_POINT_XY_1 INTEGER, ID_POINT_XY_2 INTEGER, ID_EQUIPOTENTIAL INTEGER);
        CREATE TABLE SEE_EQUIPOTENTIAL(ID_EQUIPOTENTIAL INTEGER, ID_TAG INTEGER, SIGNAL_TYPE INTEGER, GAUGE TEXT);
        CREATE TABLE SEE_OFF_PAGE_REFERENCE(ID_OFF_PAGE_REFERENCE INTEGER, TAG TEXT);
        CREATE TABLE SEE_TERMINAL_STRIP(ID_TERMINAL_STRIP INTEGER, ID_SYMBOL INTEGER);
        CREATE TABLE SEE_TERMINAL(ID_TERMINAL INTEGER, ID_TERMINAL_STRIP INTEGER, NUMBER TEXT, TYPE INTEGER, POSITION INTEGER, ID_SYMBOL INTEGER);
        CREATE TABLE SEE_CABLE(ID_CABLE INTEGER, ID_SYMBOL INTEGER, TYPE TEXT, GAUGE TEXT, LENGTH REAL, ID_LOCATION_1 INTEGER, ID_LOCATION_2 INTEGER);
        CREATE TABLE SEE_WIRE(ID_WIRE INTEGER, ID_CABLE INTEGER, POSITION INTEGER, TAG TEXT, COLOR_CODE TEXT, GAUGE TEXT, ID_EQUIPOTENTIAL INTEGER);
        CREATE TABLE SEE_WIRE_LINK(ID_WIRE_LINK INTEGER, ID_SYMBOL INTEGER, ID_WIRE INTEGER);
        CREATE TABLE SEE_WIRE_EXTREMITY(ID_WIRE_EXTREMITY INTEGER, ID_WIRE INTEGER, ID_TERMINAL INTEGER);
        CREATE TABLE SEE_EQUIPMENT(ID_EQUIPMENT INTEGER, ID_SYMBOL INTEGER, CLASS TEXT, CODE TEXT, QUANTITY INTEGER);
        CREATE TABLE SEE_GRAPHICAL_OBJECT(ID_GRAPHICAL_OBJECT INTEGER, ID_SHEET INTEGER, TYPE INTEGER, BINARY_DATA BLOB);
        CREATE TABLE SEE_REVISION(ID_REVISION INTEGER, OBJECT_TYPE INTEGER, ID_OBJECT INTEGER, IDX TEXT, ORDER_1 INTEGER, PERSON_1 TEXT, DATE INTEGER);
        """;

    private const string Rows = """
        INSERT INTO SEE_PROJECTS VALUES(1,'"Essai"',5250000);
        INSERT INTO SEE_SHEET VALUES(1,9,'"SCHEMA\"','"3"',1,5.0);
        INSERT INTO SEE_REFERENCE VALUES(1,2,1,'"$FOLTITRE"'),(2,12,1,'"LIBELLE"');
        INSERT INTO SEE_TEXT_VALUE VALUES(1,21,1,0,0,0,'"Puissance"'),(2,21,2,0,0,0,'"Création"'),(3,1,7,0,4.0,5.0,'"Note libre"');
        INSERT INTO SEE_TEXT VALUES(7,1,80,0);
        INSERT INTO SEE_TAG VALUES(1,'"M1"','"M1"',0),(2,'"L1_P"','"L1"',0);
        INSERT INTO SEE_FAMILY VALUES(1,'"F"');
        INSERT INTO SEE_DEF_SYMBOL VALUES(1,'"S"',1,-2,2,2,-2);
        INSERT INTO SEE_SYMBOL VALUES(1,'"S"','"F"',1,NULL,1,10,20,1,1,0,0,NULL,NULL),(2,'"S"','"F"',NULL,NULL,1,10,40,1,1,0,0,NULL,NULL);
        INSERT INTO SEE_POINT_XY VALUES(1,10,22),(2,10,38),(3,10,20);
        INSERT INTO SEE_ELECTRICAL_POINT VALUES(1,1,1,'"1"',1,NULL),(2,2,2,'"2"',1,NULL),(3,1,3,'""',NULL,NULL);
        INSERT INTO SEE_EQUIPOTENTIAL VALUES(1,2,1,'"2,5"');
        INSERT INTO SEE_SEGMENT VALUES(1,1,1,2,1);
        INSERT INTO SEE_EQUIPMENT VALUES(1,1,'"MOTEUR"','"REF-M"',1);
        INSERT INTO SEE_GRAPHICAL_OBJECT VALUES(1,1,1,x'0000803F000000400000404000000040');
        INSERT INTO SEE_REVISION VALUES(1,2,1,'"A"',1,'"Dessinateur"',119275);
        """;

    private static string Make(TempDir dir, string rows = Rows, string schema = Schema, string name = "essai.seexpprj")
    {
        var path = dir.File(name);
        using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = schema + rows;
            cmd.ExecuteNonQuery();
        }
        return path;
    }

    private static ImportAssistantService Service(TempDir copies) => new(new IProjectAdapter[] { new SeePrjAdapter(), new SeeExpertProjectAdapter() }, new SourceSnapshotFactory(copies.Path));

    private static AdapterOptions Options() => new(ImportTarget.NewProject, ProjectDocument.CreateNew("courant"), new InMemorySymbolCatalog(), new Guid("22222222-2222-4222-8222-222222222222"));

    [Fact]
    public void Project_is_read_converted_and_created_without_touching_the_source()
    {
        using var dir = new TempDir();
        using var copies = new TempDir();
        var path = Make(dir);
        var before = File.ReadAllBytes(path);
        using (var svc = Service(copies))
        {
            svc.Select(path);
            svc.Probe().Status.Should().Be(ProbeStatus.Supported);
            var p = svc.Preview(Options(), default);
            p.IsOk.Should().BeTrue(p.IsOk ? "" : p.Error!.Items[0].Message);
            p.Value!.Report.Version.Should().Be(SeeExpertProjectAdapter.VerifiedVersion);
            p.Value.Report.Items.Should().NotContain(i => i.Kind == "version");
            p.Value.Report.Lost.Should().BeEmpty();
            svc.Validate().IsOk.Should().BeTrue();
            svc.Acknowledged = true;
            var doc = svc.Create(default).Value!.Document;
            doc.Info!.Name.Should().Be("Essai");
            doc.Info.Revisions.Should().ContainSingle(r => r.Index == "A" && r.Date == "2020-08-19" && r.Description == "Création");
            doc.Entities.OfType<Folio>().Should().ContainSingle(f => f.Number == 3 && f.Title == "Puissance" && f.Revision == "A");
            doc.Entities.OfType<Component>().Should().ContainSingle(c => c.Tag == "M1" && c.ArticleRef == "REF-M");
            doc.Entities.OfType<Wire>().Should().ContainSingle(w => w.Number == "L1" && w.Class == "power" && w.WireType == "2.5 mm²");
            doc.Entities.OfType<SymbolInstance>().Should().HaveCount(2);
            doc.Entities.OfType<TextItem>().Should().ContainSingle(t => t.Text == "Note libre");
            doc.Entities.OfType<GraphicShape>().Should().ContainSingle();
        }
        File.ReadAllBytes(path).Should().Equal(before);
        Directory.GetFileSystemEntries(copies.Path).Should().BeEmpty("la copie privée et ses fichiers annexes sont supprimés");
    }

    [Fact]
    public void Another_format_version_is_read_with_a_warning()
    {
        using var dir = new TempDir();
        using var copies = new TempDir();
        using var svc = Service(copies);
        svc.Select(Make(dir, Rows.Replace("5250000", "5990000", StringComparison.Ordinal)));
        svc.Probe();
        svc.Preview(Options(), default).Value!.Report.Items.Should().ContainSingle(i => i.Kind == "version" && i.Outcome == ItemOutcome.Converted && i.Message.Contains("5990000"));
    }

    [Fact]
    public void A_picture_on_a_layout_folio_is_placed_through_the_plan_and_kept_once_per_content()
    {
        using var dir = new TempDir();
        using var copies = new TempDir();
        var png = ImageKit.PngHeader(60, 90);
        string Hex(byte[] b) => Convert.ToHexString(b);
        var blob = Hex(ImageKit.SeeImage(png, "photo.png", 10, 20, 50, 80));
        var schema = Schema + "CREATE TABLE SEE_PLAN(ID_PLAN INTEGER, ID_SHEET INTEGER, PLAN_MIN_X REAL, PLAN_MIN_Y REAL, PLAN_MAX_X REAL, PLAN_MAX_Y REAL, "
            + "SHEET_MIN_X REAL, SHEET_MIN_Y REAL, SHEET_MAX_X REAL, SHEET_MAX_Y REAL); CREATE TABLE SEE_RAIL(ID_RAIL INTEGER);";
        var rows = Rows + "INSERT INTO SEE_SHEET VALUES(2,3,'\"SCHEMA\\\"','\"4\"',2,1.0);"
            + "INSERT INTO SEE_PLAN VALUES(1,2,0,0,100,100,100,50,200,150);"
            + $"INSERT INTO SEE_GRAPHICAL_OBJECT VALUES(5,2,16,x'{blob}'),(6,2,16,x'{blob}'),(7,2,16,x'0102');";
        using var svc = Service(copies);
        svc.Select(Make(dir, rows, schema));
        svc.Probe();
        var p = svc.Preview(Options(), default);
        p.IsOk.Should().BeTrue(p.IsOk ? "" : p.Error!.Items[0].Message);
        var items = p.Value!.Report.Items;
        items.Should().ContainSingle(i => i.Kind == "layout" && i.Outcome == ItemOutcome.Converted && i.Message.Contains("aucun appareil ni rail"));
        items.Where(i => i.Kind == "image" && i.Outcome == ItemOutcome.Converted).Should().HaveCount(2);
        items.Should().ContainSingle(i => i.Kind == "image" && i.Outcome == ItemOutcome.Unrecognized && i.Message.Contains("illisible"));
        svc.Validate().IsOk.Should().BeTrue();
        svc.Acknowledged = true;
        var doc = svc.Create(default).Value!.Document;
        var folio = doc.Entities.OfType<Folio>().Single(f => f.Number == 4);
        doc.Entities.OfType<ImageAsset>().Should().ContainSingle("deux poses du même contenu partagent une image").Which.Data.Should().Equal(png);
        var placed = doc.Entities.OfType<FolioImage>().ToList();
        placed.Should().HaveCount(2).And.OnlyContain(i => i.FolioId == folio.Id);
        // plan 0..100 dessiné dans le folio de (100 ; 50) à (200 ; 150) : cadre (10 ; 20)-(50 ; 80) du plan = 40 × 60 mm à partir de x = 110
        placed[0].Box.X.Should().BeApproximately(110, 1e-6);
        placed[0].Box.Width.Should().BeApproximately(40, 1e-6);
        placed[0].Box.Height.Should().BeApproximately(60, 1e-6);
    }

    [Theory]
    [InlineData("table")]
    [InlineData("view")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("garbage")]
    public void Unreadable_files_are_refused_with_one_error(string kind)
    {
        using var dir = new TempDir();
        using var copies = new TempDir();
        string path;
        if (kind == "garbage") File.WriteAllBytes(path = dir.File("x.seexpprj"), new byte[] { 1, 2, 3 });
        else path = kind switch
        {
            "table" => Make(dir, "", "CREATE TABLE AUTRE(X);"),
            "view" => Make(dir, "DROP TABLE SEE_CABLE; CREATE VIEW SEE_CABLE AS SELECT 1 AS ID_CABLE;"),
            "duplicate" => Make(dir, Rows + "INSERT INTO SEE_SYMBOL SELECT * FROM SEE_SYMBOL;"),
            _ => Make(dir, ""),
        };
        using var svc = Service(copies);
        svc.Select(path);
        svc.Probe();
        var r = svc.Preview(Options(), default);
        r.IsOk.Should().BeFalse();
        r.Error!.Items.Should().ContainSingle(i => i.Outcome == ItemOutcome.Error);
        r.Error.Items[0].Message.Should().NotContain(copies.Path, "le chemin de la copie privée n'est jamais montré");
    }

    [Fact]
    public void Values_of_unexpected_types_never_throw()
    {
        using var dir = new TempDir();
        using var copies = new TempDir();
        using var svc = Service(copies);
        svc.Select(Make(dir, Rows + "UPDATE SEE_SYMBOL SET ANGLE='abc', SIZE_X=x'00', FUNCTION=1e300; UPDATE SEE_SHEET SET STEP='x', ORDER_NUMBER=x'01'; UPDATE SEE_REVISION SET DATE=-5;"));
        svc.Probe();
        var act = () => svc.Preview(Options(), default);
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(119275, "2020-08-19")]
    [InlineData(119354, "2020-11-05")]
    [InlineData(0, "")]
    [InlineData(-3, "")]
    [InlineData(long.MaxValue, "")]
    public void Dates_are_decoded_or_left_empty(long value, string expected) => SeeExpertProjectAdapter.DateOf(value).Should().Be(expected);

    [Fact]
    public void Texts_keep_the_main_language_and_carry_the_others_as_translations()
    {
        SeeExpertProjectAdapter.LanguageOf(1036).Should().Be("fr");
        SeeExpertProjectAdapter.LanguageOf(2057).Should().Be("en");
        SeeExpertProjectAdapter.LanguageOf(3082).Should().Be("es");
        SeeExpertProjectAdapter.LanguageOf(1040).Should().BeEmpty();
        static (SeeText, long) T(long id, string v, long lang) => (new SeeText(id, 1, v, 0, 0, 80, 0), lang);
        var texts = SeeExpertProjectAdapter.Texts(new[] { T(1, "Schrank", 1031), T(1, "Armoire", 1036), T(1, "Armadio", 1040), T(2, "Pompe", 1036), T(3, "Motor", 1033) });
        texts.Select(t => t.Value).Should().Equal("Armoire", "Pompe", "Motor");
        texts[0].Translations.Should().BeEquivalentTo(new Dictionary<string, string> { ["de"] = "Schrank" }, "italien inconnu ignoré");
        texts[2].Translations.Count.Should().Be(0);
    }
}
