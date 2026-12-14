using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Exchange;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using Xunit;

namespace LammeCAD.Application.Tests;

public class ExportServiceTests
{
    private sealed class FakeFiles : IAtomicFileWriter
    {
        public readonly Dictionary<string, byte[]> Written = new();
        public readonly HashSet<string> Existing = new();
        public bool Exists(string path) => Existing.Contains(path) || Written.ContainsKey(path);
        public void Write(string path, Action<Stream> write, bool overwrite)
        {
            if (!overwrite && Exists(path)) throw new IOException("existe déjà");
            using var ms = new MemoryStream();
            write(ms);                          // une exception ici ne laisse rien dans Written (écriture atomique simulée)
            Written[path] = ms.ToArray();
        }
    }

    private sealed class FakeLists : IListExporter
    {
        public IReadOnlyList<ReportTable> Tables = [];
        public IReadOnlyList<string> Write(string path, IReadOnlyList<ReportTable> tables, ListFormat format, bool overwrite) { Tables = tables; return [path]; }
    }

    private sealed class FakeDxf : IDxfWriter
    {
        public readonly Dictionary<string, FolioDrawing> Files = new();
        public HashSet<string> Fail = new();
        public DxfReport WriteFile(FolioDrawing d, string path, DxfOptions o, bool overwrite)
        {
            if (Fail.Contains(Path.GetFileName(path))) throw new IOException("dossier en lecture seule");
            if (!overwrite && Files.ContainsKey(path)) throw new IOException("existe déjà");
            Files[path] = d;
            return new DxfReport(ValueList.Of("note"));
        }
    }

    private sealed class FakePdf : IFolioPdfWriter
    {
        public IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> Pages = [];
        public PdfMetadata? Meta;
        public bool Mono;
        public void Write(Stream stream, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata metadata, CancellationToken cancel, bool monochrome = false)
        {
            foreach (var _ in pages) cancel.ThrowIfCancellationRequested();
            stream.Write(new byte[] { 1, 2, 3 });
            Pages = pages; Meta = metadata; Mono = monochrome;
        }
    }

    private static readonly InMemorySymbolCatalog Syms = new(new[]
    {
        new SymbolDefinition { Key = "t.k", Role = SymbolRole.Coil, FunctionLetter = "K",
            Primitives = ValueList.Of(new SymbolPrimitive { Kind = PrimitiveKind.Rect, Points = ValueList.Of(new Point2(-5, -5), new Point2(5, 5)) }),
            ConnectionPoints = ValueList.Of(new ConnectionPoint { Id = "A1", Position = new Point2(0, -5) }, new ConnectionPoint { Id = "A2", Position = new Point2(0, 5) }) },
    });

    private sealed class Rig
    {
        public ProjectDocument Doc = ProjectDocument.CreateNew("Projet X");
        public FakeFiles Files = new(); public FakeLists Lists = new(); public FakeDxf Dxf = new(); public FakePdf Pdf = new();
        public PrintService Print; public ExportService Export;
        public Rig()
        {
            using (var tx = Doc.Begin("scène"))
            {
                var f1 = Doc.Folios.First();
                var f2 = new Folio { Id = EntityId.New(), Name = "Puissance", Number = 2 };
                var f3 = new Folio { Id = EntityId.New(), Name = "Puissance", Number = 2 };
                tx.Add(f2); tx.Add(f3);
                tx.Add(new SymbolInstance { Id = EntityId.New(), FolioId = f1.Id, SymbolKey = "t.k", Position = new Point2(100, 100), Tag = "K1" });
                tx.Add(new Wire { Id = EntityId.New(), FolioId = f1.Id, Points = ValueList.Of(new Point2(100, 80), new Point2(100, 50), new Point2(150, 50)), Number = "12" });
                tx.Add(new Wire { Id = EntityId.New(), FolioId = f1.Id, Points = ValueList.Of(new Point2(100, 120), new Point2(100, 160)) });
                tx.Add(new Wire { Id = EntityId.New(), FolioId = f1.Id, Points = ValueList.Of(new Point2(100, 140), new Point2(130, 140)) });
                tx.Commit();
            }
            Print = new PrintService(Doc, Syms);
            Export = new ExportService(Doc, Syms, Print, Lists, Dxf, Pdf, Files, clock: new FixedClock(new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero)));
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }

    [Fact]
    public void Export_never_modifies_the_document()
    {
        var r = new Rig();
        int rev = r.Doc.Revision;
        r.Export.ExportLists("l.xlsx", [ExchangeKind.Components], ListFormat.Xlsx);
        r.Export.ExportPdf("a.pdf", FolioSelection.All, false);
        r.Export.ExportDxf(Path.Combine(Path.GetTempPath(), "lammecad-dxf-" + Guid.NewGuid().ToString("N")), FolioSelection.All, new DxfOptions());
        r.Doc.Revision.Should().Be(rev);
        r.Doc.InTransaction.Should().BeFalse();
    }

    [Fact]
    public void Lists_are_built_for_each_requested_kind_in_schema_order()
    {
        var r = new Rig();
        r.Export.ExportLists("l.xlsx", [ExchangeKind.Cables, ExchangeKind.Components], ListFormat.Xlsx).Files.Should().Equal("l.xlsx");
        r.Lists.Tables.Select(t => t.Title).Should().Equal("Équipements", "Câbles");
        FluentActions.Invoking(() => r.Export.ExportLists("l.xlsx", [], ListFormat.Xlsx)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Pdf_defaults_to_folio_size_with_title_creator_and_deterministic_date()
    {
        var r = new Rig();
        r.Export.ExportPdf("a.pdf", FolioSelection.All, usePrintLayout: false);
        r.Pdf.Pages.Should().HaveCount(3);
        r.Pdf.Pages.Should().OnlyContain(p => p.Page.PaperWidth == 420 && p.Page.PaperHeight == 297 && p.Page.Scale == 1);
        r.Pdf.Meta.Should().Be(new PdfMetadata("Projet X", "LammeCAD", new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero)));
        r.Files.Written.Should().ContainKey("a.pdf");
    }

    private sealed class NavPdf : IFolioPdfWriter
    {
        public PdfNavigation? Nav; public bool Plain; public PdfMetadata? Meta;
        public void Write(Stream s, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata m, CancellationToken c, bool mono = false) { Plain = true; s.WriteByte(1); }
        public void Write(Stream s, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata m, CancellationToken c, bool mono, PdfNavigation nav) { Nav = nav; Meta = m; s.WriteByte(1); }
    }

    [Fact]
    public void Pdf_options_pass_folio_labels_columns_and_format_to_the_writer_only_for_exported_folios()
    {
        var r = new Rig();
        var nav = new NavPdf();
        var svc = new ExportService(r.Doc, Syms, r.Print, r.Lists, r.Dxf, nav, r.Files);
        svc.ExportPdf("a.pdf", FolioSelection.Parse("1").Sel, false, options: new PdfExportOptions(true, true, true));
        nav.Plain.Should().BeFalse();
        nav.Nav!.Options.PdfA.Should().BeTrue();
        nav.Nav.Folios.Should().ContainSingle().Which.Should().Match<PdfFolioRef>(f => f.Number == 1 && f.Columns == 20 && f.Label.StartsWith("1 – "));
        svc.ExportPdf("b.pdf", FolioSelection.All, false, options: new PdfExportOptions(false, false, false));
        nav.Plain.Should().BeTrue("options vides : PDF simple d'origine");
    }

    [Fact]
    public void Attached_documents_go_to_the_writer_sorted_by_name_only_when_asked_and_never_in_pdfa()
    {
        var r = new Rig();
        using (var tx = r.Doc.Begin("joints"))
        {
            tx.Add(new ProjectAttachment { Id = EntityId.New(), Name = "b-notice.pdf", Description = "Notice", Data = [1, 2] });
            tx.Add(new ProjectAttachment { Id = EntityId.New(), Name = "A-pv.txt", Data = [3] });
            tx.Commit();
        }
        var nav = new NavPdf();
        var svc = new ExportService(r.Doc, Syms, r.Print, r.Lists, r.Dxf, nav, r.Files);
        svc.ExportPdf("a.pdf", FolioSelection.All, false, options: new PdfExportOptions(false, false, false, true));
        nav.Plain.Should().BeFalse("les documents joints seuls suffisent à passer par la navigation");
        nav.Nav!.Files.Select(f => f.Name).Should().Equal("A-pv.txt", "b-notice.pdf");
        nav.Nav.Files[1].Data.Should().Equal(1, 2);
        nav.Nav.Files[1].Description.Should().Be("Notice");

        svc.ExportPdf("b.pdf", FolioSelection.All, false, options: new PdfExportOptions(true, false, false, false));
        nav.Nav!.Files.Should().BeEmpty("option non cochée");

        var report = svc.ExportPdf("c.pdf", FolioSelection.All, false, options: new PdfExportOptions(false, false, true, true));
        nav.Nav!.Files.Should().BeEmpty("PDF/A-2 : pas de fichier incorporé non PDF/A");
        report.Notes.Should().ContainSingle(n => n.StartsWith("PDF/A") && n.Contains('2'));
    }

    private sealed class WarningPdf : IFolioPdfWriter
    {
        public void Write(Stream s, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata m, CancellationToken c, bool mono = false) => s.WriteByte(1);
        public void Write(Stream s, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata m, CancellationToken c, bool mono, PdfNavigation nav)
        {
            nav.Warn?.Invoke("PDF exporté sans navigation : structure PDF inattendue (xref) : signets et liens non ajoutés");
            s.WriteByte(1);
        }
    }

    [Fact]
    public void Navigation_warning_of_the_writer_is_reported_and_the_file_is_still_written()
    {
        var r = new Rig();
        var svc = new ExportService(r.Doc, Syms, r.Print, r.Lists, r.Dxf, new WarningPdf(), r.Files);
        var report = svc.ExportPdf("a.pdf", FolioSelection.All, false, options: new PdfExportOptions(true, true));
        report.Files.Should().Equal("a.pdf");
        r.Files.Written.Should().ContainKey("a.pdf");
        report.Notes.Should().ContainSingle(n => n.StartsWith("PDF exporté sans navigation"));
    }

    [Fact]
    public void Pdf_bookmarks_are_grouped_by_section_in_dossier_order_with_displayed_numbers_and_metadata()
    {
        var r = new Rig();
        using (var tx = r.Doc.Begin("dossier"))
        {
            tx.Update(r.Doc.Info! with
            {
                Client = "Société Exemple", Job = "AF-2026-014",
                Settings = new ValueMap(new Dictionary<string, string>
                {
                    ["project.author"] = "A. Dupont", [LammeCAD.Domain.Projects.ProjectKeys.FolioNumPrefix] = "E", [LammeCAD.Domain.Projects.ProjectKeys.FolioNumDigits] = "2",
                }),
            });
            var f = r.Doc.Folios.ToList();
            tx.Update(f[1] with { Kind = FolioKind.Layout, Title = "Armoire", Number = 1, Name = "Armoire" });
            tx.Update(f[0] with { Number = 2, Title = "Commande moteur" });
            tx.Update(f[2] with { Number = 3, Title = "Puissance", Properties = ValueMap.Empty.With(LammeCAD.Domain.Dossier.FolioProps.Section, "Puissance") });
            tx.Commit();
        }
        var nav = new NavPdf();
        var svc = new ExportService(r.Doc, Syms, r.Print, r.Lists, r.Dxf, nav, r.Files, clock: new FixedClock(new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero)));

        svc.ExportPdf("a.pdf", FolioSelection.All, false, options: new PdfExportOptions(true, true, false));

        nav.Nav!.Folios.Select(f => (f.Section, f.Label)).Should().Equal(
            ("Schémas", "E02 – Commande moteur"), ("Puissance", "E03 – Puissance"), ("Implantation", "E01 – Armoire"));
        nav.Meta.Should().Be(new PdfMetadata("Projet X", "LammeCAD", new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero), "A. Dupont", "Société Exemple – AF-2026-014"));
    }

    [Fact]
    public void Pdf_uses_the_project_print_layout_and_monochrome_when_asked_and_selection_filters()
    {
        var r = new Rig();
        r.Print.SetSettings(new PrintSettings { Paper = PaperKind.A4, Monochrome = true });
        r.Export.ExportPdf("a.pdf", FolioSelection.Parse("1").Sel, usePrintLayout: true);
        r.Pdf.Pages.Should().ContainSingle().Which.Page.PaperWidth.Should().Be(297);
        r.Pdf.Mono.Should().BeTrue();
        FluentActions.Invoking(() => r.Export.ExportPdf("a.pdf", FolioSelection.Parse("9").Sel, false)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Invariant10_cancelled_pdf_leaves_no_file_and_an_existing_file_is_not_replaced_without_overwrite()
    {
        var r = new Rig();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        FluentActions.Invoking(() => r.Export.ExportPdf("a.pdf", FolioSelection.All, false, cts.Token)).Should().Throw<OperationCanceledException>();
        r.Files.Written.Should().BeEmpty();
        r.Files.Existing.Add("b.pdf");
        FluentActions.Invoking(() => r.Export.ExportPdf("b.pdf", FolioSelection.All, false, default, overwrite: false)).Should().Throw<IOException>();
        r.Files.Written.Should().BeEmpty();
    }

    [Fact]
    public void Review_m11_pdf_and_layout_dxf_never_replace_an_existing_file_by_default()
    {
        var r = new Rig();
        r.Files.Existing.Add("c.pdf");
        FluentActions.Invoking(() => r.Export.ExportPdf("c.pdf", FolioSelection.All, false)).Should().Throw<IOException>();
        r.Files.Written.Should().BeEmpty();
        var p = typeof(ExportService).GetMethod(nameof(ExportService.ExportLayoutDxf))!.GetParameters().Single(x => x.Name == "overwrite");
        p.DefaultValue.Should().Be(false);
    }

    [Fact]
    public void Dxf_batch_writes_one_file_per_folio_with_safe_unique_names_and_reports_failures_without_erasing_others()
    {
        var r = new Rig();
        var folder = Path.Combine(Path.GetTempPath(), "lammecad-dxf-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = r.Export.ExportDxf(folder, FolioSelection.All, new DxfOptions());
            first.Files.Select(Path.GetFileName).Should().Equal("001-Folio 1.dxf", "002-Puissance.dxf", "002-Puissance-2.dxf");
            first.Notes.Should().Contain("note");
            r.Dxf.Fail.Add("002-Puissance.dxf");
            var second = r.Export.ExportDxf(folder, FolioSelection.All, new DxfOptions(), overwrite: true);
            second.Refused.Should().ContainSingle().Which.Should().Match<ExportRefusal>(x => x.File == "002-Puissance.dxf" && x.Reason.Contains("lecture seule"));
            second.Files.Should().HaveCount(2);
            r.Dxf.Files.Should().HaveCount(3, "les fichiers déjà écrits restent");
            r.Dxf.Fail.Clear();
            var third = r.Export.ExportDxf(folder, FolioSelection.All, new DxfOptions(), overwrite: false);
            third.Refused.Should().HaveCount(3).And.OnlyContain(x => x.Reason.Contains("existe déjà"));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void Graphic_exports_contain_junctions_even_when_no_potentials_were_computed_before()
    {
        var r = new Rig();
        var folder = Path.Combine(Path.GetTempPath(), "lammecad-dxf-" + Guid.NewGuid().ToString("N"));
        try
        {
            r.Export.ExportDxf(folder, FolioSelection.Parse("1").Sel, new DxfOptions());
            r.Dxf.Files.Values.Single().Items.OfType<DrawCircle>().Should().Contain(c => c.Layer == "VC_JUNCTION", "T de deux fils : jonction recalculée");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}

public class PrintServiceTests
{
    private static (ProjectDocument Doc, PrintService Svc) Rig()
    {
        var doc = ProjectDocument.CreateNew("P");
        return (doc, new PrintService(doc, new InMemorySymbolCatalog()));
    }

    [Fact]
    public void Each_settings_change_is_one_undo_step_and_an_identical_value_writes_nothing()
    {
        var (doc, svc) = Rig();
        int n = doc.UndoHistory.Count;
        svc.SetSettings(new PrintSettings { Paper = PaperKind.A3 });
        doc.UndoHistory.Count.Should().Be(n + 1);
        doc.UndoName.Should().Be("Mise en page d'impression");
        svc.Settings.Settings.Paper.Should().Be(PaperKind.A3);
        svc.SetSettings(new PrintSettings { Paper = PaperKind.A3 });
        doc.UndoHistory.Count.Should().Be(n + 1);
        svc.SetSettings(new PrintSettings { Paper = PaperKind.A3, Orientation = PaperOrientation.Landscape });
        doc.Undo();
        svc.Settings.Settings.Orientation.Should().Be(PaperOrientation.Auto);
        doc.Undo();
        svc.Settings.Settings.Should().Be(new PrintSettings());
    }

    [Fact]
    public void Invalid_settings_are_refused_and_write_nothing()
    {
        var (doc, svc) = Rig();
        int rev = doc.Revision;
        FluentActions.Invoking(() => svc.SetSettings(new PrintSettings { Overlap = -1 })).Should().Throw<ArgumentException>();
        doc.Revision.Should().Be(rev);
    }

    [Fact]
    public void Title_block_settings_are_one_transaction_validated_and_drive_the_drawing()
    {
        var (doc, svc) = Rig();
        int n = doc.UndoHistory.Count;
        svc.SetTitleBlock(TitleBlocks.Extended, new Dictionary<string, string> { ["titleblock.drawnBy"] = " Dupont " });
        doc.UndoHistory.Count.Should().Be(n + 1);
        var folio = doc.Folios.First();
        svc.Drawing(folio).Items.OfType<DrawText>().Should().Contain(t => t.Text == "Dupont").And.Contain(t => t.Text == "Dessiné");
        FluentActions.Invoking(() => svc.SetTitleBlock(TitleBlocks.Standard, new Dictionary<string, string> { ["x"] = "y" })).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => svc.SetTitleBlock(TitleBlocks.Standard, new Dictionary<string, string> { ["titleblock.date"] = "a\nb" })).Should().Throw<ArgumentException>();
        svc.SetTitleBlock(TitleBlocks.Standard, new Dictionary<string, string> { ["titleblock.drawnBy"] = "" });
        doc.Info!.Settings.ContainsKey("titleblock.drawnBy").Should().BeFalse();
    }

    [Fact]
    public void Drawings_are_cached_by_revision_and_rebuilt_after_a_change()
    {
        var (doc, svc) = Rig();
        var f = doc.Folios.First();
        var a = svc.Drawing(f);
        svc.Drawing(f).Should().BeSameAs(a);
        svc.DrawingsBuilt.Should().Be(1);
        using (var tx = doc.Begin("texte")) { tx.Add(new TextItem { Id = EntityId.New(), FolioId = f.Id, Text = "nouveau", Position = new Point2(20, 20) }); tx.Commit(); }
        var b = svc.Drawing(doc.Folios.First());
        b.Should().NotBeSameAs(a);
        b.Items.OfType<DrawText>().Should().Contain(t => t.Text == "nouveau");
        svc.DrawingsBuilt.Should().Be(2);
    }

    [Fact]
    public void Plan_numbers_pages_and_reports_settings_warnings()
    {
        var (doc, svc) = Rig();
        using (var tx = doc.Begin("réglage illisible")) { tx.Update(doc.Info! with { Settings = ValueMap.Empty.With("print.paper", "A9") }); tx.Commit(); }
        var plan = svc.Plan(FolioSelection.All);
        plan.Warnings.Should().ContainSingle(w => w.Contains("print.paper"));
        plan.Job.Pages.Should().ContainSingle().Which.Should().Match<PrintPage>(p => p.Index == 1 && p.Count == 1);
        plan.Pages.Should().ContainSingle();
    }
}
