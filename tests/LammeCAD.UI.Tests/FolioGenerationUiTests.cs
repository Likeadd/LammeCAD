using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Application.Macros;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Commande <c>folio.generate.table</c> (CSV et Excel, aperçu, une étape d'annulation) et import d'E/S avec type et conflits.</summary>
public class FolioGenerationUiTests
{
    private static readonly Lazy<InMemorySymbolCatalog> Iec = new(RealSymbols.FullIec);

    private static MainViewModel Vm(Rig rig, FakeUi ui)
    {
        var vm = rig.Vm(ui);
        vm.Catalog.Set(Iec.Value);
        vm.MacroWindowOpener = null;
        return vm;
    }

    [Fact]
    public void Csv_generation_asks_confirmation_and_is_one_undo_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var csv = rig.Project("departs.csv");
        File.WriteAllText(csv, $"Macro;DEPART;PUISSANCE;SECTION\n{StarterMacros.DirectStarter};Pompe P1;2,2;2,5\n{StarterMacros.DirectStarter};Pompe P2;4;4\n");
        int steps = vm.Doc.UndoHistory.Count, folios = vm.Doc.Folios.Count();
        int asked = ui.Questions;

        vm.Registry.Execute("folio.generate.table", new FolioGenerationArgs(csv)).Should().BeTrue();

        ui.Questions.Should().Be(asked + 1);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Folios.Count().Should().Be(folios + 1);
        vm.Doc.All<TextItem>().Select(t => t.Text).Should().Contain(new[] { "Pompe P1", "Pompe P2" });
        vm.Doc.Undo();
        vm.Doc.Folios.Count().Should().Be(folios);
    }

    [Fact]
    public void Declined_confirmation_writes_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi { YesNo = false };
        var vm = Vm(rig, ui);
        var csv = rig.Project("departs.csv");
        File.WriteAllText(csv, $"Macro;DEPART\n{StarterMacros.DirectStarter};Pompe P1\n");
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("folio.generate.table", new FolioGenerationArgs(csv));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        vm.Doc.Folios.Count().Should().Be(1);
    }

    [Fact]
    public void Excel_file_with_formula_cell_refuses_that_row_and_default_macro_applies()
    {
        using var rig = new Rig();
        var vm = Vm(rig, new FakeUi());
        var xlsx = rig.Project("departs.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Départs");
            ws.Cell(1, 1).Value = "{DEPART}"; ws.Cell(1, 2).Value = "Puissance";
            ws.Cell(2, 1).Value = "Ventilateur V1"; ws.Cell(2, 2).Value = 1.5;
            ws.Cell(3, 1).Value = "Ventilateur V2"; ws.Cell(3, 2).FormulaA1 = "=1+1";
            wb.SaveAs(xlsx);
        }
        vm.Registry.Execute("folio.generate.table", new FolioGenerationArgs(xlsx, StarterMacros.DirectStarter, Confirmed: true)).Should().BeTrue();
        var texts = vm.Doc.All<TextItem>().Select(t => t.Text).ToList();
        texts.Should().Contain("Ventilateur V1").And.NotContain("Ventilateur V2");
    }

    [Fact]
    public void Unreadable_table_gives_a_message_and_no_change()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        var bad = rig.Project("mauvais.xlsx");
        File.WriteAllText(bad, "ce n'est pas un classeur");
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("folio.generate.table", new FolioGenerationArgs(bad));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        ui.Messages.Should().Contain(m => m.StartsWith("warn"));
    }

    [Fact]
    public void Io_import_checks_the_type_reports_conflicts_and_stays_one_undo_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        vm.Registry.Execute("plc.new", "A1");
        var plc = vm.Doc.All<PlcDevice>().Single();
        vm.PlcSvc.AddModule(plc.Id, vm.PlcTemplates.Files[0].Find("gen.di16")!);
        vm.PlcSvc.AutoAddress();
        var first = vm.Doc.All<IoPoint>().Single(p => p.Address == "%IX0.0");
        using (var tx = vm.Doc.Begin("seed")) { tx.Update(first with { Signal = "OLD", Comment = "ancien" }); tx.Commit(); }

        var file = rig.Project("es.csv");
        File.WriteAllText(file, string.Join("\n",
            "Adresse;Type;Signal;Commentaire",
            "%IX0.0;DI;S1;Marche",            // remplace OLD / ancien : conflit signalé, appliqué
            "%IX0.1;DO;S2;Mauvais type",      // type différent : refusée
            "%IX0.2;DI;S1;Doublon du signal", // S1 déjà pris : conflit signalé, appliqué
            "%IX0.0;DI;S9;Adresse en double", // adresse en double : refusée
            "%IX0.3;XX;S4;Type inconnu",      // type illisible : refusée
            ""));
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("plc.io.import", file);

        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        var points = vm.Doc.All<IoPoint>().ToDictionary(p => p.Address);
        points["%IX0.0"].Signal.Should().Be("S1");
        points["%IX0.1"].Signal.Should().BeEmpty();
        points["%IX0.2"].Signal.Should().Be("S1");
        points["%IX0.3"].Signal.Should().BeEmpty();
        vm.Results.Should().Contain(l => l.Contains("OLD")).And.Contain(l => l.Contains("déjà porté")).And.Contain(l => l.Contains("type DO"));
        vm.Doc.Undo();
        vm.Doc.All<IoPoint>().Single(p => p.Address == "%IX0.0").Signal.Should().Be("OLD");
    }
}
