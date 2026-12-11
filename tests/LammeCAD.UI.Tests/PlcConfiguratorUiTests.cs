using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Plc;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Plc;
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
}
