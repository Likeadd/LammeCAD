using ClosedXML.Excel;
using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Export d'une sélection et configurations d'export nommées (V6).</summary>
public class ExportV6UiTests
{
    private static (MainViewModel Vm, Component K1, Component K2) Scene(Rig rig)
    {
        var vm = rig.Vm(new FakeUi());
        var k1 = new Component { Id = EntityId.New(), Tag = "K1" };
        var k2 = new Component { Id = EntityId.New(), Tag = "K2" };
        using (var tx = vm.Doc.Begin("scène")) { tx.Add(k1); tx.Add(k2); tx.Commit(); }
        return (vm, k1, k2);
    }

    private static List<string> Tags(string xlsx)
    {
        using var wb = new XLWorkbook(xlsx);
        var ws = wb.Worksheet("Équipements");
        int col = ws.Row(1).CellsUsed().Single(c => c.GetString() == "Repère").Address.ColumnNumber;
        return Enumerable.Range(2, Math.Max(0, ws.LastRowUsed()!.RowNumber() - 1)).Select(r => ws.Cell(r, col).GetString()).ToList();
    }

    [Fact]
    public void Commands_are_registered_with_fr_en_titles()
    {
        using var rig = new Rig();
        var reg = rig.Vm().Registry;
        foreach (var id in new[] { "file.export.selection", "file.export.config.save", "file.export.config.run", "file.export.config.delete" })
        {
            reg.Find(id).Should().NotBeNull(id);
            using (Text.Use(Text.English)) Text.Get("cmd." + id).Should().NotBe("cmd." + id);
        }
    }

    [Fact]
    public void Selection_export_keeps_only_the_rows_of_the_chosen_objects()
    {
        using var rig = new Rig();
        var (vm, k1, _) = Scene(rig);
        var path = rig.Project("sel.xlsx");
        vm.Registry.Execute("file.export.selection", new ExportSelectionArgs(path, new[] { ExchangeKind.Components }, Only: new[] { k1.Id })).Should().BeTrue();
        Tags(path).Should().Equal("K1");
    }

    [Fact]
    public void Named_configuration_is_saved_in_one_step_run_and_deleted()
    {
        using var rig = new Rig();
        var (vm, _, _) = Scene(rig);
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("file.export.config.save", new ExportConfig("Équipements", ValueList.Of(ExchangeKind.Components))).Should().BeTrue();
        vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
        vm.Doc.Info!.Settings[ExportConfig.Prefix + "Équipements"].Should().Be("kinds=components;format=xlsx;selection=0");
        var path = rig.Project("cfg.xlsx");
        vm.Registry.Execute("file.export.config.run", new ExportConfigRunArgs("Équipements", path)).Should().BeTrue();
        Tags(path).Should().BeEquivalentTo("K1", "K2");
        vm.Registry.Execute("file.export.config.delete", "Équipements").Should().BeTrue();
        vm.Doc.Info!.Settings.Keys.Should().NotContain(k => k.StartsWith(ExportConfig.Prefix));
    }
}
