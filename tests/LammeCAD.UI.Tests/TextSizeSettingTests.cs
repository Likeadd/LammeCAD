using FluentAssertions;
using LammeCAD.Domain.Drawing;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Hauteurs des textes générés réglées dans le projet ouvert : une étape d'annulation, valeur inchangée ou hors plage sans effet.</summary>
public class TextSizeSettingTests
{
    [Fact]
    public void Text_height_is_written_to_the_project_once_and_undone_in_one_step()
    {
        using var rig = new Rig();
        var vm = rig.Vm(new FakeUi());
        try
        {
            int revision = vm.Doc.Revision;
            vm.SetProjectTextSize(TextSizes.TagKey, "3.5");
            vm.Doc.Revision.Should().Be(revision, "valeur par défaut déjà effective : projet non modifié");
            vm.SetProjectTextSize(TextSizes.TagKey, "50");
            vm.Doc.Revision.Should().Be(revision, "hors plage : ignorée");

            vm.SetProjectTextSize(TextSizes.TagKey, "4,5");
            TextSizes.Of(vm.Doc.Info).Tag.Should().Be(4.5);
            vm.Doc.Undo();
            TextSizes.Of(vm.Doc.Info).Tag.Should().Be(TextSizes.Default.Tag);
        }
        finally { vm.Shutdown(); }
    }
}

/// <summary>Nouveau projet : nom et client saisis d'emblée, sans étape d'annulation.</summary>
public class NewProjectPropertiesTests
{
    [Fact]
    public void New_project_asks_for_name_and_client_and_leaves_an_empty_history()
    {
        using var rig = new Rig();
        var ui = new FakeUi { FormEdit = f => { f[0].Text = "Station de pompage"; f[1].Text = "Client A"; } };
        var vm = rig.Vm(ui);
        try
        {
            vm.Registry.Execute("file.new");
            vm.Doc.Info!.Name.Should().Be("Station de pompage");
            vm.Doc.Info.Client.Should().Be("Client A");
            vm.Doc.CanUndo.Should().BeFalse("la saisie initiale n'est pas une étape d'annulation");
        }
        finally { vm.Shutdown(); }
    }
}
