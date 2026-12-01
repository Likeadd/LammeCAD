using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Printing;
using LammeCAD.UI.Printing;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

public class OutputUiTests
{
    private static readonly string[] Commands =
    {
        "file.import.data", "file.export.data", "file.export.pdf", "file.export.dxf", "file.page.setup", "file.print.preview", "file.print", "titleblock.settings",
    };

    private static MainViewModel Project(Rig rig, FakeUi ui)
    {
        var vm = rig.Vm(ui);
        using var tx = vm.Doc.Begin("scène");
        var f1 = vm.Doc.Folios.First();
        foreach (var n in new[] { 2, 3, 4 }) tx.Add(new Folio { Id = EntityId.New(), Name = "Folio " + n, Number = n });
        tx.Add(new Component { Id = EntityId.New(), Tag = "K1" });
        tx.Add(new Component { Id = EntityId.New(), Tag = "K2" });
        tx.Add(new TextItem { Id = EntityId.New(), FolioId = f1.Id, Position = new Point2(40, 40), Text = "Texte", Height = 3.5 });
        tx.Commit();
        return vm;
    }

    [Fact]
    public void The_nine_commands_are_registered_and_open_their_windows_without_parameters()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Project(rig, ui);
        foreach (var id in Commands) vm.Registry.Find(id).Should().NotBeNull(id);
        vm.Registry.Find("layout.export.dxf").Should().NotBeNull();
        vm.Registry.Find("file.import.data")!.Module.Should().Be("F-14");
        vm.Registry.Find("layout.export.dxf")!.Module.Should().Be("F-22");
        vm.Registry.Execute("file.import.data", ExchangeKind.Cables).Should().BeTrue();
        ui.ImportWindows.Should().Be(1);
        ui.ImportKind.Should().Be(ExchangeKind.Cables);
        vm.Registry.Execute("file.export.data").Should().BeTrue();
        vm.Registry.Execute("file.export.pdf").Should().BeTrue();
        vm.Registry.Execute("file.export.dxf").Should().BeTrue();
        ui.ExportWindows.Should().Equal(ExportMode.Lists, ExportMode.Pdf, ExportMode.Dxf);
        vm.Registry.Execute("file.page.setup");
        vm.Registry.Execute("titleblock.settings");
        ui.PageSetupWindows.Should().Equal(false, true);
        vm.Registry.Execute("file.print.preview");
        ui.PreviewWindows.Should().Be(1);
    }

    [Fact]
    public void Acceptance_export_lists_edit_file_preview_skip_invalid_apply_undo_page_setup_pdf_dxf_and_print_preview()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Project(rig, ui);
        int baseSteps = vm.Doc.UndoHistory.Count;

        // 1. exporter les listes
        var xlsx = rig.Project("listes.xlsx");
        vm.Registry.Execute("file.export.data", new ExportListsArgs(xlsx, new[] { ExchangeKind.Components }, ListFormat.Xlsx)).Should().BeTrue();
        File.Exists(xlsx).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(baseSteps, "un export n'écrit rien dans le document");

        // 2. modifier le fichier : K1 reçoit une description, K2 une description avec un caractère bidi
        using (var wb = new XLWorkbook(xlsx))
        {
            var ws = wb.Worksheet("Équipements");
            int tag = ws.Row(1).CellsUsed().Single(c => c.GetString() == "Repère").Address.ColumnNumber;
            int desc = ws.Row(1).CellsUsed().Single(c => c.GetString() == "Description").Address.ColumnNumber;
            for (int r = 2; r <= ws.LastRowUsed()!.RowNumber(); r++)
            {
                if (ws.Cell(r, tag).GetString() == "K1") ws.Cell(r, desc).Value = "Moteur";
                if (ws.Cell(r, tag).GetString() == "K2") ws.Cell(r, desc).Value = "x‮y";
            }
            wb.Save();
        }

        // 3. aperçu : 1 changement, 1 erreur ; tout ou rien : inapplicable
        var preview = vm.ImportSvc.Preview(xlsx, new ImportOptions(ExchangeKind.Components));
        preview.Plan.Summary.Updated.Should().Be(1);
        preview.Plan.Summary.Errors.Should().Be(1);
        preview.Plan.CanApply.Should().BeFalse();

        // 4. ignorer les lignes en erreur, appliquer en une étape, annuler
        var skip = vm.ImportSvc.Replan(preview, new ImportOptions(ExchangeKind.Components, Policy: ImportPolicy.SkipInvalidRows));
        skip.Plan.CanApply.Should().BeTrue();
        vm.ApplyImport(skip);
        vm.Doc.UndoHistory.Count.Should().Be(baseSteps + 1);
        vm.Doc.All<Component>().Single(c => c.Tag == "K1").Attributes["description"].Should().Be("Moteur");
        vm.Doc.Undo();
        vm.Doc.All<Component>().Single(c => c.Tag == "K1").Attributes.ContainsKey("description").Should().BeFalse();
        FluentActions.Invoking(() => vm.ApplyImport(skip)).Should().Throw<LammeCAD.Application.Reports.StalePlanException>("annuler puis réappliquer le même aperçu est refusé");

        // 5. mise en page A4
        vm.PrintSvc.SetSettings(new PrintSettings { Paper = PaperKind.A4 });
        vm.Doc.UndoName.Should().Be("Mise en page d'impression");

        // 6. PDF des folios 1-3
        var pdf = rig.Project("folios.pdf");
        vm.Registry.Execute("file.export.pdf", new ExportPdfArgs(pdf, "1-3", UsePrintLayout: true)).Should().BeTrue();
        var bytes = File.ReadAllBytes(pdf);
        Encoding.Latin1.GetString(bytes, 0, 5).Should().Be("%PDF-");
        System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(bytes), @"/MediaBox").Count.Should().Be(3);

        // 7. DXF : un fichier par folio
        var dxfDir = rig.Project("dxf");
        vm.Registry.Execute("file.export.dxf", new ExportDxfArgs(dxfDir)).Should().BeTrue();
        Directory.GetFiles(dxfDir, "*.dxf").Select(Path.GetFileName).Should().Equal("001-Folio 1.dxf", "002-Folio 2.dxf", "003-Folio 3.dxf", "004-Folio 4.dxf");

        // 8. aperçu d'impression : nombre de pages = PrintJob.Count
        var plan = vm.PlanPrint();
        plan.Job.Pages.Should().HaveCount(4);
        vm.Registry.Execute("file.print").Should().BeTrue();
        ui.Printed.Should().ContainSingle().Which.Job.Pages.Count.Should().Be(plan.Job.Pages.Count);
    }

    [Fact]
    public void Failures_are_reported_to_the_user_with_nothing_written()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Project(rig, ui);
        vm.Registry.Execute("file.export.pdf", new ExportPdfArgs(rig.Project("x.pdf"), "5-1"));
        ui.Messages.Should().ContainSingle(m => m.StartsWith("warn:") && m.Contains("plage inversée"));
        File.Exists(rig.Project("x.pdf")).Should().BeFalse();
        vm.Registry.Execute("file.export.pdf", new ExportPdfArgs(rig.Project("y.pdf"), "99"));
        File.Exists(rig.Project("y.pdf")).Should().BeFalse();
        vm.Registry.Execute("file.export.data", new ExportListsArgs(rig.Project("z.xlsx"), Array.Empty<ExchangeKind>(), ListFormat.Xlsx));
        File.Exists(rig.Project("z.xlsx")).Should().BeFalse();
    }

    [Fact]
    public void Terminal_and_cable_import_commands_keep_their_ids_and_go_through_the_import_service()
    {
        using var rig = new Rig();
        var vm = Project(rig, new FakeUi());
        var csv = rig.Project("c.csv");
        File.WriteAllText(csv, "Repère;Âmes\nW1;3\nW1;2\n", new UTF8Encoding(false));
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("cable.import", csv);
        vm.Doc.UndoHistory.Count.Should().Be(steps, "clé en double : tout est refusé pour ces lignes, rien d'écrit");
        File.WriteAllText(csv, "Repère;Âmes\nW1;3\nW2;2\n", new UTF8Encoding(false));
        vm.Registry.Execute("cable.import", csv);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.All<Cable>().Select(c => c.Tag).Should().BeEquivalentTo("W1", "W2");
        vm.UndoName().Should().StartWith("Importer 2 câbles");
    }

    // ---------------------------------------------------------------- impression vectorielle sans imprimante

    private static void Sta(Action a)
    {
        Exception? error = null;
        var t = new Thread(() => { try { a(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw new AggregateException(error);
    }

    [Fact]
    public void Paginator_gives_the_right_page_count_sizes_and_a_non_blank_render_without_a_printer()
    {
        var f1 = new Folio { Id = EntityId.New(), Width = 420, Height = 297, Number = 1, Name = "A" };
        var f2 = new Folio { Id = EntityId.New(), Width = 210, Height = 297, Number = 2, Name = "B" };
        var job = PrintLayout.Plan(new[] { f1, f2 }, new PrintSettings { Paper = PaperKind.FolioSize }, "P");
        var pages = job.Pages.Select(p =>
        {
            var f = p.FolioId == f1.Id ? f1 : f2;
            return (FolioDrawingBuilder.Build(f, new Entity[] { f }, new LammeCAD.Domain.Symbols.InMemorySymbolCatalog(), new DrawingInputs(null, null, null, 2, TitleBlocks.Standard)), p);
        }).ToList();
        Sta(() =>
        {
            var pag = new FolioPaginator(pages, monochrome: false);
            pag.PageCount.Should().Be(2);
            pag.IsPageCountValid.Should().BeTrue();
            var p0 = pag.GetPage(0);
            p0.Size.Width.Should().BeApproximately(420 * 96 / 25.4, 0.01);
            p0.Size.Height.Should().BeApproximately(297 * 96 / 25.4, 0.01);
            var p1 = pag.GetPage(1);
            p1.Size.Width.Should().BeApproximately(210 * 96 / 25.4, 0.01);
            pag.GetPage(2).Should().Be(DocumentPageMissing());
            var rtb = new RenderTargetBitmap((int)p1.Size.Width, (int)p1.Size.Height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(p1.Visual);
            var px = new byte[(int)p1.Size.Width * (int)p1.Size.Height * 4];
            rtb.CopyPixels(px, (int)p1.Size.Width * 4, 0);
            px.Where((b, i) => i % 4 != 3 && b < 128).Count().Should().BeGreaterThan(200, "le cadre et le cartouche sont dessinés (traits sombres)");
        });
    }

    [Fact]
    public void Paginator_decodes_the_logo_once_per_print_not_once_per_page()
    {
        Sta(() =>
        {
            var src = BitmapSource.Create(4, 2, 96, 96, PixelFormats.Bgra32, null, new byte[4 * 2 * 4], 4 * 4);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            var logo = ImageFormats.Create(ms.ToArray(), "logo.png").Value!;
            var folios = Enumerable.Range(1, 3).Select(n => new Folio { Id = EntityId.New(), Width = 210, Height = 297, Number = n, Name = "F" + n }).ToList();
            var job = PrintLayout.Plan(folios, new PrintSettings { Paper = PaperKind.FolioSize }, "P");
            var item = new LammeCAD.Domain.Drawing.DrawImage("logo", DrawPlacement.InkColor, 0, LammeCAD.Domain.Entities.DashStyle.Solid, new Rect2(10, 10, 40, 20), logo);
            var pages = job.Pages.Select(p => (new FolioDrawing(p.FolioId, 210, 297, ValueList.Of<DrawItem>(item)), p)).ToList();

            var pag = new FolioPaginator(pages, monochrome: false);
            for (int i = 0; i < pag.PageCount; i++) pag.GetPage(i);
            pag.GetPage(0);
            pag.Images.Decoded.Should().Be(1, "trois pages et une page redemandée : un seul décodage");
            pag.Images.Get(logo).Should().NotBeNull().And.BeSameAs(pag.Images.Get(logo));

            // même identifiant, octets remplacés : redécodé ; octets illisibles : nul mémorisé, aucune exception
            var cache = new WpfImageCache();
            cache.Get(logo with { Data = (byte[])logo.Data.Clone() });
            cache.Get(logo);
            cache.Decoded.Should().Be(2);
            var broken = logo with { Id = EntityId.New(), Data = new byte[] { 1, 2, 3 } };
            cache.Get(broken).Should().BeNull();
            cache.Get(broken).Should().BeNull();
            cache.Decoded.Should().Be(3);
        });
    }

    private static System.Windows.Documents.DocumentPage DocumentPageMissing() => System.Windows.Documents.DocumentPage.Missing;
}

internal static class VmExtensions
{
    public static string? UndoName(this MainViewModel vm) => vm.Doc.UndoName;
}
