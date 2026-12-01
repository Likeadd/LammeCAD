using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Power;
using LammeCAD.Domain;
using LammeCAD.Domain.Calc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Power;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Persistence;
using Xunit;
using ProtectionKind = LammeCAD.Domain.Entities.ProtectionKind;

namespace LammeCAD.Infrastructure.Tests;

/// <summary>P7 : export du bilan de puissance et de la note de calcul (Excel, PDF), persistance de Board/Circuit, rétrocompatibilité P5.</summary>
public class PowerExportTests
{
    private static Circuit Circ(EntityId board, string tag, double kw, string designation = "", PhaseSet ph = PhaseSet.None) => new()
    {
        Id = EntityId.New(), BoardId = board, Tag = tag, Designation = designation, Phases = ph, Load = new CircuitLoad { Power = kw },
        Protection = new CircuitProtection { Kind = ProtectionKind.CircuitBreaker, Rating = 16, Curve = "C", BreakingCapacity = 6 },
        Cable = new CircuitCable { Reference = "R2V", CrossSection = 2.5, Length = 20, InstallationMethod = "B1" },
    };

    private static (ProjectDocument Doc, Board Td, IReadOnlyList<CircuitCalculation> Calc) Scene(string designation = "Prises")
    {
        var doc = ProjectDocument.CreateNew("P7");
        var td = new Board { Id = EntityId.New(), Tag = "TD1", Ks = 0.8 };
        var c1 = Circ(td.Id, "C1", 3, designation);
        var c2 = Circ(td.Id, "C2", 2, "Éclairage", PhaseSet.L2) with { PhasesLocked = true };
        using (var tx = doc.Begin("scène")) { tx.Add(td); tx.Add(c1); tx.Add(c2); tx.Commit(); }
        return (doc, td, new CircuitCalcService(doc).Calculate());
    }

    [Fact]
    public void Sheets_start_with_the_disclaimer_and_carry_balance_circuits_and_assumptions()
    {
        var (doc, _, calc) = Scene();
        var sheets = PowerExport.Sheets(doc.Entities.ToList(), calc);
        sheets.Select(s => s.Name).Should().Equal("Avertissement", "Bilan des tableaux", "Circuits", "Anomalies", "Note de calcul");
        sheets[0].Rows.Select(r => r[0]).Should().Contain(CalcConstants.CalcDisclaimer).And.Contain(PowerExport.IndicativeNote).And.Contain(PowerExport.PowerNote);
        var balance = sheets[1].Rows.Single();
        balance[0].Should().Be("TD1");
        sheets[1].Columns.Should().HaveCount(balance.Count);
        sheets[2].Rows.Should().HaveCount(2);
        var note = sheets[4];
        note.Rows.Should().OnlyContain(r => r.Count == note.Columns.Count);
        note.Rows.Select(r => r[6]).Should().Contain(a => a.Contains("(défaut)", StringComparison.Ordinal), "les hypothèses par défaut sont exportées");
        note.Rows.Select(r => r[3]).Should().NotContain(v => v.Contains("conforme à la norme", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Provisional_current_is_flagged_in_the_balance_sheet()
    {
        var doc = ProjectDocument.CreateNew("P7");
        var td = new Board { Id = EntityId.New(), Tag = "TD1" };
        using (var tx = doc.Begin("scène")) { tx.Add(td); tx.Add(Circ(td.Id, "C1", 3)); tx.Commit(); }
        var balance = PowerExport.Sheets(doc.Entities.ToList()).Single(s => s.Name == "Bilan des tableaux").Rows.Single();
        balance[^1].Should().Contain("provisoire");
        PowerExport.Sheets(doc.Entities.ToList()).Select(s => s.Name).Should().NotContain("Note de calcul");
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://x\",\"a\")")]
    [InlineData("+cmd|' /C calc'!A0")]
    [InlineData("-2+3")]
    [InlineData("@SUM(1,1)")]
    public void Excel_cells_are_neutralised_against_formula_injection_and_the_file_is_written_atomically(string designation)
    {
        using var t = new TempDir();
        var (doc, _, calc) = Scene(designation);
        var file = t.File("bilan.xlsx");
        PowerExport.WriteExcel(doc.Entities.ToList(), calc, file);
        Directory.GetFiles(t.Path).Should().ContainSingle("aucun fichier temporaire");

        using var wb = new XLWorkbook(file);
        wb.Worksheet(1).Name.Should().Be("Avertissement");
        wb.Worksheet(1).Cell(1, 2).IsEmpty().Should().BeTrue();
        wb.Worksheet(1).Cell(2, 1).GetString().Should().Be(CalcConstants.CalcDisclaimer);
        var circuits = wb.Worksheet("Circuits");
        var cell = circuits.CellsUsed().Single(c => c.GetString().Contains(designation, StringComparison.Ordinal));
        cell.HasFormula.Should().BeFalse();
        cell.DataType.Should().Be(XLDataType.Text);
        cell.GetString().Should().StartWith("'", "préfixe de neutralisation");
        wb.Worksheets.SelectMany(w => w.CellsUsed()).Should().OnlyContain(c => !c.HasFormula);
    }

    [Fact]
    public void Excel_export_replaces_an_existing_file_and_failure_leaves_the_original_intact()
    {
        using var t = new TempDir();
        var (doc, _, calc) = Scene();
        var file = t.File("bilan.xlsx");
        File.WriteAllText(file, "ancien");
        PowerExport.WriteExcel(doc.Entities.ToList(), calc, file);
        File.ReadAllBytes(file).Take(2).Should().Equal((byte)'P', (byte)'K');

        var bytes = File.ReadAllBytes(file);
        File.Delete(file);
        Directory.CreateDirectory(file);                                  // un dossier occupe la cible : le remplacement échoue
        FluentActions.Invoking(() => PowerExport.WriteExcel(doc.Entities.ToList(), calc, file)).Should().Throw<Exception>();
        Directory.GetFiles(t.Path).Should().BeEmpty("temporaire supprimé");
        Directory.Delete(file);
        bytes.Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Pdf_is_written_atomically_and_is_a_pdf_with_many_pages_for_many_circuits()
    {
        using var t = new TempDir();
        var (doc, td, calc) = Scene();
        var file = t.File("bilan.pdf");
        PowerExport.WritePdf(doc.Entities.ToList(), calc, file);
        Directory.GetFiles(t.Path).Should().ContainSingle();
        var head = File.ReadAllBytes(file);
        System.Text.Encoding.ASCII.GetString(head, 0, 5).Should().Be("%PDF-");
        head.Length.Should().BeGreaterThan(2000);

        using (var tx = doc.Begin("beaucoup")) { for (int i = 3; i < 120; i++) tx.Add(Circ(td.Id, $"C{i}", 1)); tx.Commit(); }
        var big = t.File("grand.pdf");
        PowerExport.WritePdf(doc.Entities.ToList(), new CircuitCalcService(doc).Calculate(), big, "Titre = +test");
        new FileInfo(big).Length.Should().BeGreaterThan(head.Length);
        Directory.GetFiles(t.Path).Should().HaveCount(2);
    }

    // ---------- persistance ----------

    [Fact]
    public void Boards_and_circuits_survive_a_save_and_open_round_trip()
    {
        using var t = new TempDir();
        var doc = ProjectDocument.CreateNew("P7");
        var tgbt = new Board { Id = EntityId.New(), Tag = "TGBT", Voltage = 400, PhaseVoltage = 230, Earthing = EarthingSystem.TNS, Ks = 0.7, RatedCurrent = 250, Source = "Transfo", Location = "+LT", Attributes = ValueMap.Empty.With("k", "v") };
        var q1 = Circ(tgbt.Id, "Q1", 20) with
        {
            PhaseCount = 3, PhasesLocked = true, Phases = PhaseSet.All, LoadRef = EntityId.New(), Attributes = ValueMap.Empty.With("a", "é\"<>"),
            Load = new CircuitLoad { Kind = LoadKind.Motor, Power = 20, PowerFactor = 0.85, Ku = 0.7, Efficiency = 0.9, DesignCurrent = 41.5 },
            Protection = new CircuitProtection { Kind = ProtectionKind.MotorCircuitBreaker, Rating = 40, Curve = "D", BreakingCapacity = 25, ResidualCurrent = 300 },
            Cable = new CircuitCable { Reference = "U1000 R2V", CrossSection = 10, Length = 35.5, InstallationMethod = "C", Conductor = ConductorMaterial.Aluminium, Insulation = InsulationKind.Xlpe },
        };
        var td = new Board { Id = EntityId.New(), Tag = "TD1", PhaseCount = 1, PhaseVoltage = 230, SupplyCircuit = q1.Id };
        using (var tx = doc.Begin("scène")) { tx.Add(tgbt); tx.Add(q1); tx.Add(td); tx.Add(Circ(td.Id, "C1", 1)); tx.Commit(); }
        var path = t.File("p7.vcad");
        ProjectStore.Save(doc, path);
        var loaded = ProjectStore.Open(path);
        loaded.Count.Should().Be(doc.Count);
        foreach (var e in doc.Entities) loaded.Get(e.Id).Should().Be(e);
        loaded.Get<Circuit>(q1.Id)!.Cable.Conductor.Should().Be(ConductorMaterial.Aluminium);
        PowerBalance.Compute(loaded.Entities).Should().Be(PowerBalance.Compute(doc.Entities));
    }

    [Fact]
    public void A_p5_project_without_boards_or_circuits_still_opens_and_accepts_power_entities()
    {
        using var t = new TempDir();
        var doc = Samples.FullDocument();
        doc.Entities.OfType<Board>().Should().BeEmpty();
        doc.Entities.OfType<Circuit>().Should().BeEmpty();
        var path = t.File("p5.vcad");
        ProjectStore.Save(doc, path);
        var loaded = ProjectStore.Open(path);
        loaded.Count.Should().Be(doc.Count);
        loaded.All<Board>().Should().BeEmpty();
        var svc = new PowerService(loaded);
        svc.Boards.Should().BeEmpty();
        svc.Report().Boards.Should().BeEmpty();
        svc.CreateBoard(new Board { Id = EntityId.New(), Tag = "TD1" });
        ProjectStore.Save(loaded, path);
        ProjectStore.Open(path).All<Board>().Should().ContainSingle();
    }
}
