using FluentAssertions;
using VoltCAD.Domain.Drawing;
using Xunit;

namespace VoltCAD.UI.Tests;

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
