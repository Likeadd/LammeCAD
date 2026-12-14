using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Plc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
using LammeCAD.TestSupport;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Commandes du configurateur d'automate et collage de mnémoniques depuis un tableur.</summary>
public class PlcConfiguratorUiTests
{
    [Fact]
    public void Configure_creates_the_plc_and_its_sheets_and_folio_update_is_idempotent()
    {
        using var rig = new Rig();
        var ui = new FakeUi
        {
            PlcConfigure = c =>
            {
                c.AddCard().Channels = "DI8";
                c.RefreshChannels();
                c.Channels[0].Mnemonic = "BP_MARCHE";
                return true;
            },
        };
        var vm = rig.Vm(ui);
        foreach (var id in new[] { "plc.configure", "plc.configure.new", "plc.folios.cards" })
            Text.Get("cmd." + id).Should().NotBeNullOrWhiteSpace(id);
        vm.Registry.CanExecute("plc.folios.cards").Should().BeFalse("aucun automate");

        vm.Registry.Execute("plc.configure").Should().BeTrue();
        var plc = vm.Doc.All<PlcDevice>().Should().ContainSingle().Subject;
        vm.Doc.Folios.Count(f => f.Kind == FolioKind.Plc).Should().Be(2);
        vm.Doc.All<SymbolInstance>().Should().ContainSingle(s => s.SymbolKey == PlcCardFolios.InputSymbol);

        vm.Registry.Execute("plc.folios.cards");
        vm.Results.Last().Should().Contain(Text.Get("plccfg.folios.uptodate"));

        // annulé : rien n'est écrit
        ui.PlcConfigure = _ => false;
        int steps = vm.Doc.UndoHistory.Count;
        vm.Registry.Execute("plc.configure.new");
        vm.Doc.UndoHistory.Count.Should().Be(steps);
    }

    [Fact]
    public void Renaming_reports_updated_sheets_and_refreshes_an_existing_io_list()
    {
        using var rig = new Rig();
        var ui = new FakeUi { PlcConfigure = c => { c.AddCard().Channels = "DI8"; c.RefreshChannels(); c.Channels[0].Mnemonic = "DCY"; return true; } };
        var vm = rig.Vm(ui);
        vm.Registry.Execute("plc.configure");
        vm.Registry.Execute("plc.io.generate");
        ui.PlcConfigure = c => { c.Tag = "A9"; return true; };
        vm.Registry.Execute("plc.configure");
        vm.Results.Should().Contain(r => r.Contains("Automate A9") && r.Contains("0 folio(s) créé(s), 2 mis à jour"));
        vm.Doc.Folios.Where(f => f.Kind == FolioKind.Plc).Select(f => f.Title).Should().OnlyContain(t => t.StartsWith("Automate A9"));
    }

    [Fact]
    public void Pasting_a_spreadsheet_column_fills_names_and_comments_from_the_selected_channel()
    {
        var rows = Enumerable.Range(0, 4).Select(i => new PlcChannelRow { Slot = 1, Type = IoType.DI, Channel = i }).ToList();
        PlcConfiguratorWindow.PasteInto(rows, 1, new[] { "S1\tFin de course haut", "S2", "S3\tbas", "S4" }).Should().Be(3);
        rows.Select(r => r.Mnemonic).Should().Equal("", "S1", "S2", "S3");
        rows[1].Comment.Should().Be("Fin de course haut");
        rows[3].Comment.Should().Be("bas");
    }

    [Fact]
    public void Symbol_link_cross_references_and_program_link_with_name_takeover_in_one_undo_step()
    {
        using var rig = new Rig();
        var ui = new FakeUi { PlcConfigure = c => { c.AddCard().Channels = "DI8"; c.RefreshChannels(); c.Channels[0].Mnemonic = "BP_MARCHE"; return true; } };
        var vm = rig.Vm(ui);
        foreach (var id in new[] { "plc.symbol.link", "plc.io.cross.reference", "plc.program.link" })
            Text.Get("cmd." + id).Should().NotBeNullOrWhiteSpace(id);
        vm.Registry.Execute("plc.configure");
        var points = vm.Doc.All<IoPoint>().OrderBy(p => p.Channel).ToList();

        // symbole du schéma lié à la voie 1
        vm.UseCatalog(ElectricalScene.Catalog());
        var sym = ElectricalScene.DrawPlcInputs(vm.Doc, vm.Doc.Folios.First().Id, 1)[0];
        vm.Registry.Execute("plc.symbol.link", new PlcSymbolLinkArgs(sym.Id, points[1].Id));
        vm.Doc.Get<IoPoint>(points[1].Id)!.Symbol.Should().NotBeNull(string.Join(" | ", vm.Results.TakeLast(4)) + " / " + string.Join(" | ", ui.Messages));
        vm.Doc.Get<IoPoint>(points[1].Id)!.Symbol!.Symbol.Should().Be(sym.Id);

        vm.Registry.Execute("plc.io.cross.reference");
        vm.LastPlcCrossReference.Should().HaveCount(8);
        vm.LastPlcCrossReference![0].Signal.Should().Be("BP_MARCHE");

        var csv = Path.Combine(Path.GetTempPath(), $"lammecad-prog-{Guid.NewGuid():N}.csv");
        File.WriteAllText(csv, "Name;Data type;Logical Address;Comment\nBP_DEPART;Bool;%I0.0;Départ cycle\nM_AUX;Bool;%M10.0;mémento\nCAPT_X;Bool;%I9.0;\n");
        try
        {
            int steps = vm.Doc.UndoHistory.Count;
            vm.Registry.Execute("plc.program.link", new PlcProgramLinkArgs(csv, TakeNames: true));
            var cmp = vm.LastPlcProgramComparison!;
            cmp.ProgramSymbols.Should().Be(2, "le mémento n'est pas une E/S");
            cmp.Diffs.Select(d => d.Kind).Should().BeEquivalentTo(new[] { LammeCAD.Infrastructure.Import.PlcProgramDiffKind.NameDiffers, LammeCAD.Infrastructure.Import.PlcProgramDiffKind.OnlyInProgram });
            vm.Doc.Get<IoPoint>(points[0].Id)!.Signal.Should().Be("BP_DEPART");
            vm.Doc.Get<IoPoint>(points[0].Id)!.Comment.Should().Be("Départ cycle");
            vm.Doc.All<PlcDevice>().Single().Attributes[LammeCAD.Infrastructure.Import.PlcProgramLink.ProgramKey].Should().Be(Path.GetFullPath(csv));
            vm.Doc.UndoHistory.Count.Should().Be(steps + 1);
            vm.Doc.Undo();
            vm.Doc.Get<IoPoint>(points[0].Id)!.Signal.Should().Be("BP_MARCHE");
        }
        finally { File.Delete(csv); }
    }
}
