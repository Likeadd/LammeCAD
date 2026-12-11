using FluentAssertions;
using SkiaSharp;
using LammeCAD.Domain.Geometry;
using LammeCAD.UI.Panels;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Ergonomie du canevas : historique de vue, zoom en pourcentage, menu du clic droit selon l'objet, saisie du zoom de la barre de vue.</summary>
public class ErgonomicsTests
{
    private const int W = 400, H = 300;

    private static (Rig Rig, MainViewModel Vm, FolioViewModel F) Setup()
    {
        var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        var f = vm.ActiveFolio!;
        using var bmp = new SKBitmap(W, H);
        using (var c = new SKCanvas(bmp)) f.Render(c, W, H);
        return (rig, vm, f);
    }

    [Fact]
    public void View_back_and_forward_restore_the_previous_framings()
    {
        var (rig, vm, f) = Setup();
        using var _ = rig;
        var fit = (f.Camera.Origin, f.Camera.Zoom);
        f.CanViewBack.Should().BeFalse("le cadrage automatique initial n'entre pas dans l'historique");

        f.ZoomToBounds(new Rect2(50, 50, 40, 30));
        var focused = (f.Camera.Origin, f.Camera.Zoom);
        focused.Zoom.Should().BeGreaterThan(fit.Zoom);
        vm.Registry.CanExecute("view.back").Should().BeTrue();

        vm.Registry.Execute("view.back");
        f.Camera.Zoom.Should().BeApproximately(fit.Zoom, 1e-9);
        f.Camera.Origin.X.Should().BeApproximately(fit.Origin.X, 1e-9);
        f.CanViewForward.Should().BeTrue();

        vm.Registry.Execute("view.forward");
        f.Camera.Zoom.Should().BeApproximately(focused.Zoom, 1e-9);
        f.CanViewForward.Should().BeFalse();
    }

    [Fact]
    public void A_new_view_change_clears_the_forward_history()
    {
        var (rig, _, f) = Setup();
        using var _r = rig;
        f.ZoomToBounds(new Rect2(50, 50, 40, 30));
        f.ViewBack().Should().BeTrue();
        f.PushView();
        f.CanViewForward.Should().BeFalse();
    }

    [Fact]
    public void Zoom_percent_is_relative_to_actual_size()
    {
        var (rig, _, f) = Setup();
        using var _r = rig;
        f.Camera.SetView(new Point2(0, 0), 96 / 25.4);
        f.ZoomPercent.Should().BeApproximately(100, 1e-9);
        f.ZoomToPercent(200);
        f.FinishZoomAnimation();
        f.ZoomPercent.Should().BeApproximately(200, 1e-6);
    }

    [Fact]
    public void Context_menu_depends_on_the_object_under_the_pointer()
    {
        var (rig, vm, f) = Setup();
        using var _r = rig;
        var symbol = vm.AddSymbol(f.FolioId, 100, 80);
        var wire = vm.AddWire(f.FolioId, (20, 20), (200, 20));

        var onSymbol = vm.ContextCommands(f, symbol.Id);
        onSymbol.Should().Contain(new[] { "component.edit.properties", "edit.rotate", "edit.delete" });
        onSymbol.Should().NotContain("wire.number.manual");

        var onWire = vm.ContextCommands(f, wire.Id);
        onWire.Should().Contain(new[] { "wire.number.manual", "wire.break" });
        onWire.Should().NotContain("edit.rotate");

        var empty = vm.ContextCommands(f, null);
        empty.Should().Contain(new[] { "edit.paste", "view.zoom.fit", MainViewModel.RecentSymbolsMarker, "window.folio.explorer" });
        foreach (var list in new[] { onSymbol, onWire, empty })
        {
            list[0].Should().NotBe("-");
            list[^1].Should().NotBe("-");
            list.Zip(list.Skip(1)).Should().NotContain(p => p.First == "-" && p.Second == "-");
            list.Where(i => i != "-" && i != MainViewModel.RecentSymbolsMarker).Should().OnlyContain(i => vm.Registry.Find(i) != null);
        }
    }

    [Theory]
    [InlineData("150", 150.0)]
    [InlineData("150 %", 150.0)]
    [InlineData(" 75,5 ", 75.5)]
    [InlineData("1", 5.0)]
    [InlineData("99999", 2000.0)]
    public void Zoom_field_accepts_percentages(string text, double expected) =>
        ViewBar.ParsePercent(text).Should().Be(expected);

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-20")]
    public void Zoom_field_rejects_invalid_input(string text) => ViewBar.ParsePercent(text).Should().BeNull();
}
