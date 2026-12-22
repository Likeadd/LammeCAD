using System.Security.Cryptography;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange.Adapters;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Neutral;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Exchange;
using LammeCAD.Infrastructure.Import;
using LammeCAD.Infrastructure.Import.Adapters;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.TestSupport;
using Xunit;

namespace LammeCAD.Infrastructure.Tests.Import.Adapters;

/// <summary>Spec 18 § 8 : cinq adaptateurs, sources jamais modifiées, document courant intact.</summary>
public class ProjectAdaptersTests
{
    private sealed class Env : IDisposable
    {
        public readonly TempDir Dir = new();
        public readonly TempDir Copies = new();
        public readonly ProjectDocument Doc = ProjectDocument.CreateNew("courant");
        public readonly ImportAssistantService Svc;

        public Env() => Svc = new ImportAssistantService(new IProjectAdapter[]
        {
            new SeePrjAdapter(), new DxfDwgAdapter(new DxfFileSource()), new SpreadsheetAdapter(new TabularFileReader()), new LammeCadNativeAdapter(), new XmlDataAdapter(),
        }, new SourceSnapshotFactory(Copies.Path));

        public AdapterOptions Options(ImportTarget t = ImportTarget.NewProject) => new(t, Doc, new InMemorySymbolCatalog(), Guid.Empty);

        public string Write(string name, byte[] content)
        {
            var p = Dir.File(name);
            File.WriteAllBytes(p, content);
            File.SetLastWriteTimeUtc(p, new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc));
            return p;
        }

        public string Write(string name, string content) => Write(name, System.Text.Encoding.UTF8.GetBytes(content));

        public Result<AdapterPreview, ConversionReport> Preview(string path, AdapterOptions? o = null)
        {
            Svc.Select(path);
            Svc.Probe();
            return Svc.Preview(o ?? Options(), default);
        }

        public Result<ImportOutcome, string> Create(string path, AdapterOptions? o = null)
        {
            var p = Preview(path, o);
            p.IsOk.Should().BeTrue(p.IsOk ? "" : p.Error!.Items[0].Message);
            p.Value!.Report.SourceCount.Should().Be(p.Value.Report.Items.Count);
            var v = Svc.Validate();
            v.IsOk.Should().BeTrue(v.Error);
            Svc.Acknowledged = true;
            return Svc.Create(default);
        }

        public string State()
        {
            var files = Directory.GetFileSystemEntries(Dir.Path).Order(StringComparer.Ordinal);
            return string.Join("\n", files.Select(f => $"{Path.GetFileName(f)} {new FileInfo(f).Length} {File.GetLastWriteTimeUtc(f):O} {File.GetCreationTimeUtc(f):O} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}"));
        }

        public void Dispose()
        {
            Svc.Dispose();
            Directory.GetFileSystemEntries(Copies.Path).Should().BeEmpty("toute copie privée est supprimée");
            Dir.Dispose();
            Copies.Dispose();
        }
    }

    private static string Dxf() => DxfKit.File(DxfKit.Header("AC1015", 4), DxfKit.LayerTable(("Murs", 1, 0)), "", DxfKit.Line("Murs", 0, 0, 10, 0), DxfKit.Circle("Murs", 5, 5, 2),
        DxfKit.Ent("SPLINE", DxfKit.Pair(8, "0")), DxfKit.Ent("SPLINE", DxfKit.Pair(8, "0")));
    private const string Csv = "Repère;Description\r\nK1;Contacteur\r\nK2;Relais\r\n";
    private const string GoodXml = "<lammecad-exchange xmlns=\"urn:lammecad:exchange:1\" version=\"1\"><info name=\"X\"/><folio id=\"f\" name=\"F\"/><component id=\"k\" tag=\"K1\"/></lammecad-exchange>";

    private static byte[] Vcad(bool wal = false)
    {
        using var dir = new TempDir();
        var p = dir.File("a.vcad");
        ProjectStore.Save(Samples.FullDocument(), p);
        var b = File.ReadAllBytes(p);
        if (wal) b[18] = b[19] = 2;
        return b;
    }

    private static readonly Dictionary<string, (byte[] Good, byte[] Bad)> Sources = new()
    {
        ["a.seeprj"] = (DxfKit.Bytes(Dxf()), new byte[] { 1, 2, 3 }),
        ["a.dxf"] = (DxfKit.Bytes(Dxf()), new byte[] { 1, 2, 3 }),
        ["a.csv"] = (System.Text.Encoding.UTF8.GetBytes(Csv), System.Text.Encoding.UTF8.GetBytes("Colonne;Autre\r\n1;2\r\n")),
        ["a.vcad"] = (Vcad(), new byte[] { 1, 2, 3 }),
        ["a.xml"] = (System.Text.Encoding.UTF8.GetBytes(GoodXml), System.Text.Encoding.UTF8.GetBytes(GoodXml[..40])),
    };

    [Theory]
    [InlineData("a.seeprj")]
    [InlineData("a.dxf")]
    [InlineData("a.csv")]
    [InlineData("a.vcad")]
    [InlineData("a.xml")]
    public void Source_and_folder_are_unchanged_after_success_refusal_and_cancellation(string name)
    {
        using var e = new Env();
        var before = e.Doc.Entities.ToList();

        var path = e.Write(name, Sources[name].Good);
        var state = e.State();
        if (name == "a.seeprj") e.Preview(path).IsOk.Should().BeFalse();
        else
        {
            var r = e.Create(path);
            r.IsOk.Should().BeTrue(r.Error);
            r.Value!.Document.Should().NotBeSameAs(e.Doc);
        }
        e.State().Should().Be(state, "succès");

        e.Svc.Select(path);
        e.Svc.Probe();
        Cancels(() => e.Svc.Preview(e.Options(), new CancellationToken(true)), name).Should().BeTrue();
        e.State().Should().Be(state, "annulation");

        path = e.Write(name, Sources[name].Bad);
        state = e.State();
        var bad = e.Preview(path);
        bad.IsOk.Should().BeFalse();
        bad.Error!.HasErrors.Should().BeTrue();
        e.State().Should().Be(state, "refus");

        e.Doc.Entities.Should().Equal(before);
        e.Doc.UndoHistory.Should().BeEmpty();
    }

    private static bool Cancels(Action a, string name)
    {
        try { a(); return name == "a.seeprj"; }   // reconnu seulement : refus avant tout
        catch (OperationCanceledException) { return true; }
    }

    [Theory]
    [InlineData("exclusif.seeprj")]
    [InlineData("exclusif.SEEPRJ")]
    public void A_locked_see_file_gives_the_same_answer_because_it_is_never_opened(string name)
    {
        using var e = new Env();
        var path = e.Write(name, "x");
        var free = e.Preview(path);
        var freeProbe = e.Svc.Probed;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var locked = e.Preview(path);
            e.Svc.Probed.Should().Be(freeProbe);
            locked.IsOk.Should().BeFalse();
            locked.Error.Should().Be(free.Error);
        }
        e.Preview(e.Dir.File("absent.seeprj")).IsOk.Should().BeFalse();
        e.Svc.Probed!.Status.Should().Be(ProbeStatus.RecognizedOnly, "le fichier n'a même pas besoin d'exister");
    }

    [Fact]
    public void A_see_file_containing_a_valid_dxf_xml_or_project_is_not_imported()
    {
        using var e = new Env();
        foreach (var content in new[] { DxfKit.Bytes(Dxf()), System.Text.Encoding.UTF8.GetBytes(GoodXml), Vcad() })
        {
            var r = e.Preview(e.Write("piege.seeprj", content));
            r.IsOk.Should().BeFalse();
            e.Svc.Validate().IsOk.Should().BeFalse();
            e.Svc.Create(default).IsOk.Should().BeFalse();
        }
        Directory.GetFileSystemEntries(e.Copies.Path).Should().BeEmpty();
    }

    [Fact]
    public void Damaged_dwg_and_sep_are_not_imported()
    {
        using var e = new Env();
        e.Preview(e.Write("a.dwg", "AC1032"u8.ToArray())).IsOk.Should().BeFalse();
        e.Svc.Probed!.Status.Should().Be(ProbeStatus.Supported);
        e.Preview(e.Write("a.sep", DxfKit.Bytes(Dxf()))).IsOk.Should().BeFalse();
        e.Svc.Probed!.Status.Should().Be(ProbeStatus.Unknown);
    }

    [Fact]
    public void Dwg_is_imported_like_the_dxf_it_contains()
    {
        using var e = new Env();
        var p = e.Preview(e.Write("a.dwg", DwgConverter.FromDxf(DxfKit.Bytes(Dxf()))));
        p.IsOk.Should().BeTrue();
        p.Value!.Report.Format.Should().Be("DWG");
        p.Value.Report.Items.Count(i => i.Kind == "shape" && i.Outcome == ItemOutcome.Imported).Should().Be(2);
    }

    [Fact]
    public void Dxf_reports_shapes_ignored_entities_and_exactly_one_lost_connectivity()
    {
        using var e = new Env();
        var p = e.Preview(e.Write("a.dxf", Dxf()));
        p.IsOk.Should().BeTrue();
        var r = p.Value!.Report;
        r.Items.Count(i => i.Kind == "shape" && i.Outcome == ItemOutcome.Imported).Should().Be(2);
        r.Items.Should().ContainSingle(i => i.Outcome == ItemOutcome.Unrecognized, "une ligne par nature ignorée")
            .Which.Should().Match<ConversionItem>(i => i.Kind == "SPLINE" && i.SourceId == "× 2");
        r.Lost.Should().ContainSingle();
        r.HasLosses.Should().BeTrue();

        var doc = e.Create(e.Dir.File("a.dxf"), e.Options(ImportTarget.CurrentDocument)).Value!.Document;
        doc.Should().BeSameAs(e.Doc);
        e.Doc.UndoHistory.Should().ContainSingle();
        e.Doc.All<Wire>().Should().BeEmpty();
        e.Doc.Undo();
        e.Doc.All<GraphicShape>().Should().BeEmpty();
    }

    [Fact]
    public void Spreadsheet_rows_give_one_outcome_each_with_the_existing_profile()
    {
        using var e = new Env();
        var path = e.Write("a.csv", "Mon repère;Inconnue\r\nK1;x\r\nK2;y\r\n");
        var mapping = new ImportMapping("profil", ExchangeKind.Components, ValueMap.Empty.With("Mon repère", "tag"));
        e.Preview(path).IsOk.Should().BeFalse("sans profil, la colonne du repère est inconnue");
        var o = e.Options() with { Mapping = mapping };
        var p = e.Preview(path, o);
        p.IsOk.Should().BeTrue(p.IsOk ? "" : p.Error!.Items[0].Message);
        p.Value!.Report.Items.Count(i => i.Kind == "row" && i.Outcome == ItemOutcome.Imported).Should().Be(2);
        p.Value.Report.Items.Count(i => i.Kind == "column" && i.Outcome == ItemOutcome.Unrecognized).Should().Be(1);
        e.Create(path, o).Value!.Document.All<Component>().Select(c => c.Tag).Should().BeEquivalentTo("K1", "K2");
        e.Doc.All<Component>().Should().BeEmpty();

        e.Preview(path, o with { Mapping = mapping with { Kind = ExchangeKind.Cables } }).IsOk.Should().BeFalse();
        e.Preview(path, e.Options() with { Table = new ImportOptions(ExchangeKind.Articles) }).IsOk.Should().BeFalse();
    }

    [Fact]
    public void Native_project_is_a_new_document_without_revisions_and_a_future_version_is_refused()
    {
        using var e = new Env();
        var path = e.Dir.File("a.vcad");
        var source = Samples.FullDocument();
        var log = new RevisionLog();
        new RevisionService(source, log, new SystemClock(), () => "auteur").Create("R1", "");
        ProjectStore.Save(source, log, path);
        var state = e.State();
        var p = e.Preview(path, e.Options(ImportTarget.CurrentDocument));
        p.IsOk.Should().BeTrue();
        p.Value!.Target.Should().Be(ImportTarget.NewProject, "jamais de fusion");
        p.Value.Report.Items.Single(i => i.Outcome == ItemOutcome.Missing).Kind.Should().Be("revision");
        var doc = e.Create(path).Value!.Document;
        doc.Entities.Should().BeEquivalentTo(source.Entities);
        e.State().Should().Be(state, "aucun -wal, -shm ni -journal");

        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 99";
            cmd.ExecuteNonQuery();
        }
        var future = e.Preview(path);
        future.IsOk.Should().BeFalse();
        future.Error!.Items[0].Message.Should().Contain("99").And.NotContain(e.Copies.Path);
    }

    [Fact]
    public void An_unreadable_revision_table_is_a_reported_loss_that_needs_the_acknowledgement()
    {
        using var e = new Env();
        var path = e.Dir.File("a.vcad");
        var source = Samples.FullDocument();
        var log = new RevisionLog();
        new RevisionService(source, log, new SystemClock(), () => "auteur").Create("R1", "");
        ProjectStore.Save(source, log, path);
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DROP TABLE revisions; CREATE TABLE revisions(payload BLOB); INSERT INTO revisions VALUES (x'00');";
            cmd.ExecuteNonQuery();
        }
        var p = e.Preview(path);
        p.IsOk.Should().BeTrue(p.IsOk ? "" : p.Error!.Items[0].Message);
        p.Value!.Report.Items.Should().Contain(i => i.Outcome == ItemOutcome.Missing && i.Message.Contains("révisions illisible"));
        p.Value.Report.HasLosses.Should().BeTrue();
        e.Svc.Validate().IsOk.Should().BeTrue();
        e.Svc.Create(default).IsOk.Should().BeFalse("perte non reconnue");
        e.Svc.Acknowledged = true;
        e.Svc.Create(default).IsOk.Should().BeTrue();
    }

    /// <summary>Source qui annule le jeton à sa première lecture : annulation déterministe pendant le hachage de la copie.</summary>
    private sealed class CancelOnRead(string path, CancellationTokenSource cts) : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
    {
        public override int Read(byte[] buffer, int offset, int count) { cts.Cancel(); return base.Read(buffer, offset, count); }
    }

    [Fact]
    public void A_cancellation_during_the_hashing_stops_it()
    {
        using var dir = new TempDir();
        var path = dir.File("a.bin");
        File.WriteAllBytes(path, new byte[1024 * 1024]);
        using var cts = new CancellationTokenSource();
        using var src = new CancelOnRead(path, cts);
        FluentActions.Invoking(() => SourceSnapshotFactory.Hash(src, null, long.MaxValue, cts.Token)).Should().Throw<OperationCanceledException>();
        src.Position.Should().BeLessThan(src.Length, "le hachage s'arrête au premier bloc");
    }

    [Fact]
    public void A_wal_project_leaves_no_side_file_and_a_project_being_written_is_refused()
    {
        using var e = new Env();
        var path = e.Write("a.vcad", Vcad(wal: true));
        var state = e.State();
        e.Preview(path).IsOk.Should().BeTrue();
        e.State().Should().Be(state);
        File.WriteAllText(path + "-wal", "x");
        e.Svc.Select(path);
        e.Svc.Probe();
        e.Svc.Preview(e.Options(), default).IsOk.Should().BeFalse();
    }

    [Fact]
    public void Xml_never_merges_into_the_current_project()
    {
        using var e = new Env();
        var r = e.Create(e.Write("a.xml", GoodXml), e.Options(ImportTarget.CurrentDocument));
        r.Value!.Target.Should().Be(ImportTarget.NewProject);
        r.Value.Document.Info!.Name.Should().Be("X");
        e.Doc.All<Component>().Should().BeEmpty();
    }

    [Fact]
    public void A_source_modified_between_preview_and_creation_is_refused()
    {
        using var e = new Env();
        var path = e.Write("a.xml", GoodXml);
        e.Preview(path).IsOk.Should().BeTrue();
        e.Svc.Validate().IsOk.Should().BeTrue();
        e.Write("a.xml", GoodXml.Replace("K1", "K2"));   // même taille
        e.Svc.Create(default).IsOk.Should().BeFalse();
        e.Write("a.xml", GoodXml);
        File.Delete(path);
        e.Svc.Create(default).IsOk.Should().BeFalse();
    }

    [Fact]
    public void Snapshot_refuses_size_streams_folders_devices_missing_files_and_links()
    {
        using var dir = new TempDir();
        using var copies = new TempDir();
        var f = new SourceSnapshotFactory(copies.Path);
        var path = dir.File("a.xml");
        File.WriteAllBytes(path, new byte[100]);
        f.Take(path, 99, default).IsOk.Should().BeFalse();
        f.Take(path + ":flux.xml", 1000, default).IsOk.Should().BeFalse();
        f.Take(dir.Path, 1000, default).IsOk.Should().BeFalse();
        f.Take(@"\\.\NUL", 1000, default).IsOk.Should().BeFalse();
        f.Take(@"\??\" + path, 1000, default).IsOk.Should().BeFalse();
        f.Take(dir.File("absent.xml"), 1000, default).IsOk.Should().BeFalse();
        f.Take("", 1000, default).IsOk.Should().BeFalse();
        f.Take("a\0b", 1000, default).IsOk.Should().BeFalse();
        var link = dir.File("lien.xml");
        bool linked = true;
        try { File.CreateSymbolicLink(link, path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { linked = false; }   // privilège absent : lien non créable
        if (linked) f.Take(link, 1000, default).IsOk.Should().BeFalse();
        FluentActions.Invoking(() => f.Take(path, 1000, new CancellationToken(true))).Should().Throw<OperationCanceledException>();
        Directory.GetFileSystemEntries(copies.Path).Should().BeEmpty("aucune copie ne subsiste après un refus");

        var ok = f.Take(path, 100, default);
        ok.IsOk.Should().BeTrue();
        ok.Value!.Sha256.Should().Be(Convert.ToHexString(SHA256.HashData(new byte[100])));
        ok.Value.Path.Should().NotBe(path);
        // la copie privée est verrouillée en lecture partagée seule : ni réécriture ni suppression par un tiers avant l'aperçu
        FluentActions.Invoking(() => new FileStream(ok.Value.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose()).Should().Throw<IOException>();
        FluentActions.Invoking(() => File.Delete(ok.Value.Path)).Should().Throw<IOException>();
        using (var read = new FileStream(ok.Value.Path, FileMode.Open, FileAccess.Read, FileShare.Read)) read.Length.Should().Be(100);
        f.IsUnchanged(ok.Value).Should().BeTrue();
        File.WriteAllBytes(path, new byte[101]);
        f.IsUnchanged(ok.Value).Should().BeFalse();
        ok.Value.Dispose();
        ok.Value.Dispose();
        Directory.GetFileSystemEntries(copies.Path).Should().BeEmpty();
    }
}
