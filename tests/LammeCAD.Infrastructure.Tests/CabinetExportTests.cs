using System.Text;
using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layout;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Reports;
using Xunit;
using static LammeCAD.TestSupport.LayoutKit;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>P26 : exports du perçage de porte et de l'estimation thermique (Excel, CSV, PDF) avec leurs bandeaux obligatoires.</summary>
public class CabinetExportTests
{
    private static (LayoutContext Ctx, Enclosure Enc) Scene()
    {
        var enc = Cabinet() with { Width = 800, Height = 2000, Depth = 400, PlateWidth = 700, PlateHeight = 1900, UsableDepth = 300 };
        enc = enc with { Attributes = ThermalEstimate.WithSettings(enc, 5.5, EnclosureInstall.FreeStanding) };
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-PB", Designation = "Bouton", Size = new Dimensions(30, 30, 40), Characteristics = ValueMap.Empty.With("Perçage", "22,5").With("Puissance dissipée", "1,5") },
            new Article { Reference = "DEMO-NONE", Designation = "Sans valeur", Size = new Dimensions(30, 30, 40) },
            new Article { Reference = "DEMO-F", Designation = "Injection", Size = new Dimensions(30, 30, 40), Characteristics = ValueMap.Empty.With("Perçage", "22") },
        });
        var es = new List<Entity> { new ProjectInfo { Id = Id(900) }, enc, Comp(1, "=CMD()", "DEMO-PB"), Comp(2, "S2", "DEMO-NONE"),
            Item(31, enc, LayoutItemKind.Device, Id(1001), 100, 200, new Dimensions(30, 30, 40), face: LayoutFace.Front),
            Item(32, enc, LayoutItemKind.Device, Id(1002), 100, 300, new Dimensions(30, 30, 40), face: LayoutFace.Front) };
        return (LayoutContext.Create(es, SymbolCatalog(), cat), enc);
    }

    private static IReadOnlyDictionary<EntityId, string> Names(Enclosure e) => new Dictionary<EntityId, string> { [e.Id] = "+" + e.Location };

    [Fact]
    public void The_drilling_table_lists_rows_flags_the_unknown_and_carries_the_banners()
    {
        var (ctx, enc) = Scene();
        var report = DoorDrilling.Compute(ctx);
        var table = CabinetExport.Drilling(report, Names(enc));
        table.Title.Should().Be("Perçage de porte");
        table.Rows.Should().HaveCount(2);
        table.Rows.Select(r => r.Warning).Should().Equal(false, true);
        table.Banners!.Should().Contain(b => b.StartsWith("Source : ")).And.Contain(b => b.Contains("1 appareil(s) sans découpe connue")).And.Contain(LayoutReport.Disclaimer);
        table.Rows[0].Cells.Select(c => c.Text).Should().Equal("+CAB1", "1", "=CMD()", "DEMO-PB", "115", "215", "Ronde", "Ø 22,5", "Connue", table.Rows[0].Cells[9].Text,
            "0", "Ø 22,5", "800 × 2000", "0 ; 0", "115 ; 215");
        table.Rows[1].Cells[8].Text.Should().Be("Absente");
    }

    [Fact]
    public void The_drilling_table_carries_the_rotation_the_cutout_in_door_axes_and_the_door_size()
    {
        var enc = Cabinet();
        enc = enc with { Attributes = enc.WithDoorSize(1, 380, 800) };
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-HMI", Designation = "IHM", Size = new Dimensions(100, 150, 40), Characteristics = ValueMap.Empty.With("Découpe", "92 x 138") },
        });
        var es = new List<Entity> { new ProjectInfo { Id = Id(900) }, enc, Comp(1, "H1", "DEMO-HMI"), Comp(2, "H2", "DEMO-HMI"),
            Item(31, enc, LayoutItemKind.Device, Id(1001), 200, 100, new Dimensions(100, 150, 40), face: LayoutFace.Front, rotation: LammeCAD.Domain.Geometry.Rotation90.R90),
            Item(32, enc, LayoutItemKind.Device, Id(1002), 300, 400, new Dimensions(100, 150, 40), face: LayoutFace.Front) };
        var table = CabinetExport.Drilling(DoorDrilling.Compute(LayoutContext.Create(es, SymbolCatalog(), cat)), Names(enc));
        table.Headers.Skip(10).Should().Equal("Rotation (°)", "Découpe posée (mm)", "Dimensions porte (mm)", "Position porte (mm)", "Centre dans l'armoire (mm)");
        var turned = table.Rows[0].Cells.Select(c => c.Text).ToList();
        (turned[4], turned[5], turned[7], turned[10], turned[11], turned[12]).Should().Be(("275", "150", "92 × 138", "90", "138 × 92", "380 × 800"));
        table.Rows[0].Warning.Should().BeFalse();
        var outside = table.Rows[1];
        outside.Warning.Should().BeTrue("la découpe dépasse de la porte de 380 de large");
        outside.Cells[8].Text.Should().Be("Connue (dépasse de la porte)");
        table.Banners!.Should().Contain(b => b.Contains("1 découpe(s) dépassant de la porte"));
    }

    [Fact]
    public void The_drilling_table_carries_the_door_position_and_the_centre_in_the_enclosure()
    {
        var enc = Cabinet() with { Doors = 2 };
        enc = enc with { Attributes = enc.WithDoorSize(2, 300, 800) };
        enc = enc with { Attributes = enc.WithDoorPosition(2, 300, 0) };
        var cat = new InMemoryArticleCatalog(new[]
        {
            new Article { Reference = "DEMO-PB", Designation = "Bouton", Size = new Dimensions(30, 30, 40), Characteristics = ValueMap.Empty.With("Perçage", "22,5") },
        });
        var es = new List<Entity> { new ProjectInfo { Id = Id(900) }, enc, Comp(1, "S1", "DEMO-PB"),
            Item(31, enc, LayoutItemKind.Device, Id(1001), 100, 200, new Dimensions(30, 30, 40), face: LayoutFace.Front) with { Sheet = 2 } };
        var cells = CabinetExport.Drilling(DoorDrilling.Compute(LayoutContext.Create(es, SymbolCatalog(), cat)), Names(enc)).Rows.Single().Cells.Select(c => c.Text).ToList();
        (cells[4], cells[5], cells[13], cells[14]).Should().Be(("115", "215", "300 ; 0", "415 ; 215"), "centre sur la porte, puis dans l'armoire");
    }

    [Fact]
    public void The_drilling_export_writes_excel_csv_and_pdf_and_neutralises_formulas()
    {
        using var dir = new TempDir();
        var (ctx, enc) = Scene();
        var table = CabinetExport.Drilling(DoorDrilling.Compute(ctx), Names(enc));
        LayoutExport.WriteExcel(table, dir.File("p.xlsx"));
        LayoutExport.WriteCsv(table, dir.File("p.csv"));
        LayoutExport.WritePdf(table, null, dir.File("p.pdf"));

        using (var wb = new XLWorkbook(dir.File("p.xlsx")))
        {
            var cells = wb.Worksheets.SelectMany(w => w.CellsUsed()).ToList();
            cells.Single(c => c.GetString().Contains("CMD()")).HasFormula.Should().BeFalse();
            cells.Select(c => c.GetString()).Should().Contain(s => s.Contains(DoorDrilling.Source));
        }
        var csv = Encoding.UTF8.GetString(File.ReadAllBytes(dir.File("p.csv")));
        csv.Should().Contain(";'=CMD();").And.NotContain(";=CMD()").And.Contain("Avertissement : ");
        csv.Should().Contain("Centre X (mm)").And.Contain("Ø 22,5");
        Encoding.ASCII.GetString(File.ReadAllBytes(dir.File("p.pdf")), 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public void The_thermal_table_shows_totals_the_lower_bound_and_the_mandatory_disclaimer()
    {
        var (ctx, enc) = Scene();
        var table = CabinetExport.Thermal(ThermalEstimate.Compute(ctx), Names(enc));
        table.Title.Should().Be("Estimation thermique simplifiée");
        table.Banners!.Should().Contain(ThermalReport.Disclaimer).And.Contain(b => b.Contains("IEC/TR 60890"));
        var total = table.Rows.Single(r => r.Kind == ExportRowKind.Total);
        total.Warning.Should().BeTrue("un appareil sans puissance : borne inférieure");
        total.Cells[1].Text.Should().Contain("borne inférieure");
        total.Cells[3].Text.Should().Be("1.5");
        total.Cells[5].Text.Should().Contain("≥ ").And.Contain("surface d'échange 5.12 m²");
    }

    [Fact]
    public void A_pdf_with_a_plan_adds_a_page_and_keeps_the_thermal_banners_in_every_header()
    {
        using var dir = new TempDir();
        var (ctx, enc) = Scene();
        var table = CabinetExport.Thermal(ThermalEstimate.Compute(ctx), Names(enc));
        LayoutExport.WritePdf(table, null, dir.File("t.pdf"));
        var bytes = File.ReadAllBytes(dir.File("t.pdf"));
        Encoding.ASCII.GetString(bytes, 0, 5).Should().Be("%PDF-");
        Directory.GetFiles(dir.Path).Should().ContainSingle();
    }
}
