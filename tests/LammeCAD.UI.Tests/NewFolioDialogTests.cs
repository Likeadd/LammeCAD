using FluentAssertions;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

public class NewFolioDialogTests
{
    [Fact]
    public void Form_validates_type_and_name_and_keeps_the_default_name_unset()
    {
        new NewFolioForm { Type = "Inconnu", Name = "x" }.Validate().Should().Contain("Inconnu");
        new NewFolioForm { Type = "Layout", Name = "  " }.Validate().Should().Be(Text.Get("newfolio.err.name"));
        new NewFolioForm { Type = "Bom", Name = "" }.Validate().Should().BeNull("un folio généré prend son propre titre");
        new NewFolioForm { Type = "Layout", Name = "Folio 3", DefaultName = "Folio 3", AfterActive = true }.ToArgs()
            .Should().Be(new NewFolioArgs("Layout", null, false), "nom proposé laissé tel quel ; sans folio actif, insertion en fin");
        NewFolioForm.Types.Select(t => t.Id).Should().OnlyHaveUniqueItems();
        NewFolioForm.Types.Should().OnlyContain(t => (t.Kind == null) != (t.EndKind == null));
    }

    [Fact]
    public void Dialog_creates_the_chosen_kind_after_the_active_folio_and_cancel_creates_nothing()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        StaHost.Run(() =>
        {
            var vm = rig.Vm(ui);
            vm.Registry.Execute("folio.add");
            vm.Registry.Execute("folio.add");
            ui.NewFolio = f => { f.Type = "Layout"; f.Name = "Armoire"; f.AfterActive = true; return true; };
            var active = vm.Doc.Get<Folio>(vm.ActiveFolio!.FolioId)!;
            int before = vm.Doc.Folios.Count();

            vm.Registry.Execute("folio.add").Should().BeTrue();
            var created = vm.Doc.Folios.Single(f => f.Name == "Armoire");
            created.Kind.Should().Be(FolioKind.Layout);
            created.Number.Should().Be(active.Number + 1);
            vm.Doc.Folios.Count().Should().Be(before + 1);

            ui.NewFolio = _ => false;
            vm.Registry.Execute("folio.add");
            vm.Doc.Folios.Count().Should().Be(before + 1, "annuler ne crée rien");

            ui.NewFolio = null;
            vm.Registry.Execute("folio.add");
            vm.Doc.Folios.OrderBy(f => f.Number).Last().Kind.Should().Be(FolioKind.Multiwire, "sans dialogue : schéma en fin de projet");
            return 0;
        });
    }

    [Fact]
    public void Generated_types_produce_end_folios_and_an_unknown_type_is_reported()
    {
        using var rig = new Rig();
        var ui = new FakeUi();
        StaHost.Run(() =>
        {
            var vm = rig.Vm(ui);
            vm.Registry.Execute("folio.add", new NewFolioArgs("Summary"));
            vm.Doc.Folios.Should().Contain(f => EndFolioGenerator.IsGeneratedFolio(f) && EndFolioMarks.GroupOf(f) != null
                && EndFolioMarks.KindOf(EndFolioMarks.GroupOf(f)!) == EndFolioKind.Summary);
            int count = vm.Doc.Folios.Count();
            vm.Registry.Execute("folio.add", "Inconnu");
            vm.Doc.Folios.Count().Should().Be(count);
            vm.Registry.Execute("folio.add", "Fluid");
            vm.Doc.Folios.Should().Contain(f => f.Kind == FolioKind.Fluid);
            return 0;
        });
    }

    [Fact]
    public void Window_hides_the_name_for_generated_types_and_refuses_an_empty_name()
    {
        StaHost.Run(() =>
        {
            var form = new NewFolioForm { Name = "Folio 2", DefaultName = "Folio 2", CanInsertAfter = true };
            var window = new NewFolioWindow(form);
            window.TypeTiles.Should().HaveCount(NewFolioForm.Types.Count);
            window.PositionBox.Items.Count.Should().Be(2);
            window.Select("Bom");
            window.NameVisible.Should().BeFalse();
            window.Select("Plc");
            window.NameVisible.Should().BeTrue();
            window.NameBox.Text = "";
            window.Create();
            window.ErrorText.Should().Be(Text.Get("newfolio.err.name"));
            window.Created.Should().BeFalse();
            window.NameBox.Text = "E/S";
            window.PositionBox.SelectedIndex = 1;
            window.Create();
            window.Created.Should().BeTrue();
            form.ToArgs().Should().Be(new NewFolioArgs("Plc", "E/S", true));
            window.Close();
            return 0;
        });
    }
}
