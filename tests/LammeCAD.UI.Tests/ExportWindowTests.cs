using System.Windows;
using System.Windows.Controls.Primitives;
using FluentAssertions;
using LammeCAD.Application.Localization;
using Xunit;

namespace LammeCAD.UI.Tests;

public class ExportWindowTests
{
    [Fact]
    public void Format_can_be_switched_in_the_window_and_the_options_follow_the_format()
    {
        using var rig = new Rig();
        StaHost.Run(() =>
        {
            var vm = rig.Vm();
            var window = new ExportWindow(vm, ExportMode.Pdf);
            window.Mode.Should().Be(ExportMode.Pdf);
            window.Title.Should().Be(Text.Get("outputwindows.035"));
            window.FormatTiles.Should().HaveCount(3);
            window.HasPreview.Should().BeTrue("aperçu du premier folio");
            window.Bookmarks.Parent.Should().NotBeNull();
            window.Mono.Parent.Should().BeNull("option DXF absente en PDF");

            window.FormatTiles.Single(t => Equals(t.Tag, ExportMode.Dxf)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.Mode.Should().Be(ExportMode.Dxf);
            window.Title.Should().Be(Text.Get("outputwindows.046"));
            window.Mono.Parent.Should().NotBeNull();
            window.Bookmarks.Parent.Should().BeNull();

            window.SetMode(ExportMode.Lists);
            window.KindBoxes.Should().HaveCount(4).And.OnlyContain(b => b.Parent != null);
            window.Selection.Parent.Should().BeNull("les listes portent sur tout le projet");
            window.ExportButton.IsDefault.Should().BeTrue();
            window.Close();
            return 0;
        });
    }

    [Fact]
    public void Export_runs_the_pdf_command_with_the_chosen_options()
    {
        using var rig = new Rig();
        var ui = new FakeUi { SaveFile = rig.Project("plan.pdf") };
        StaHost.Run(() =>
        {
            var vm = rig.Vm(ui);
            var window = new ExportWindow(vm, ExportMode.Pdf);
            window.Export();
            File.Exists(rig.Project("plan.pdf")).Should().BeTrue();
            window.Close();
            return 0;
        });
    }
}
