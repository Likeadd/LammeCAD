using FluentAssertions;
using LammeCAD.Domain.Entities;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

public class ElectricalExchangeTests
{
    private static MainViewModel Vm(Rig rig, FakeUi ui)
    {
        var vm = rig.Vm(ui);
        vm.UseCatalog(ElectricalScene.Catalog());
        return vm;
    }

    [Fact]
    public void Exports_write_files_and_imports_are_one_undo_step_with_errors_listed()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        var vm = Vm(rig, ui);
        vm.Registry.Execute("terminal.strip.new", "X1");
        vm.Registry.Execute("plc.new", "A1");
        var plc = vm.Doc.All<PlcDevice>().Single();
        vm.PlcSvc.AddModule(plc.Id, vm.PlcTemplates.Files[0].Find("gen.di16")!);
        vm.PlcSvc.AutoAddress();

        var csv = rig.Project("es.csv");
        vm.Registry.Execute("plc.io.export", csv).Should().BeTrue();
        File.ReadAllText(csv).Should().Contain("%IX0.0");
        var xlsx = rig.Project("rac.xlsx");
        vm.Registry.Execute("report.connections.export", xlsx).Should().BeTrue();
        File.Exists(xlsx).Should().BeTrue();

        // commentaires d'E/S : 1 ligne valide, 1 adresse inconnue
        var comments = rig.Project("com.csv");
        File.WriteAllText(comments, "Adresse;Signal;Commentaire\n%IX0.0;S1;Bouton marche\n%IX9.9;S2;inconnue\n");
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("plc.io.import", comments);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.All<IoPoint>().Single(p => p.Address == "%IX0.0").Comment.Should().Be("Bouton marche");
        vm.Results.Should().Contain(l => l.Contains("adresse inconnue"));
        vm.Doc.Undo();
        vm.Doc.All<IoPoint>().Single(p => p.Address == "%IX0.0").Comment.Should().BeEmpty();

        // bornes en masse : créées et numérotées dans la même étape
        var terms = rig.Project("bornes.csv");
        File.WriteAllText(terms, "Numéro;Type\n;Feedthrough\n;Feedthrough\n");
        steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("terminal.import", terms);
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.All<Terminal>().Select(t => t.Number).Order().Should().Equal("1", "2");

        // fichier illisible : message, rien d'écrit
        steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("cable.import", rig.Project("absent.csv"));
        vm.Doc.UndoHistory.Count.Should().Be(steps);
        ui.Messages.Should().NotBeEmpty();
    }
}
