using FluentAssertions;
using SkiaSharp;
using LammeCAD.Rendering;
using LammeCAD.UI.ViewModels;
using Xunit;

namespace LammeCAD.UI.Tests;

/// <summary>Câblage du cache raster de pan dans l'onglet de folio (ADR-0015, spec 11 § 3.4 et A5). L'affichage WPF lui-même n'est pas vérifiable ici.</summary>
public class FolioRasterUiTests
{
    private const int W = 400, H = 300;

    private static void Paint(FolioViewModel f, SKBitmap bmp)
    {
        using var c = new SKCanvas(bmp);
        f.Render(c, W, H);
    }

    private static (Rig Rig, MainViewModel Vm, FolioViewModel F) Setup()
    {
        var rig = new Rig();
        var vm = rig.Vm();
        vm.UseCatalog(Helpers.Catalog());
        var f = vm.ActiveFolio!;
        vm.AddSymbol(f.FolioId, 100, 80);
        vm.AddWire(f.FolioId, (20, 20), (200, 20));
        return (rig, vm, f);
    }

    [Fact]
    public void Integer_pixel_pan_shifts_the_cached_image_and_fractional_moves_are_carried_over()
    {
        var (rig, _, f) = Setup();
        using var _r = rig;
        using var bmp = new SKBitmap(W, H);
        Paint(f, bmp);
        f.RasterCache.LastUpdate.Should().Be(RasterUpdate.Full);
        Paint(f, bmp);
        f.RasterCache.LastUpdate.Should().Be(RasterUpdate.Reused);

        f.PanByPixels(12.6, -7.3);
        Paint(f, bmp);
        f.RasterCache.LastUpdate.Should().Be(RasterUpdate.Shifted);
        f.RasterCache.LastPlan.Should().Be(new RasterPlan(RasterUpdate.Shifted, 12, -7));

        f.PanByPixels(0.5, -0.8);                       // reste cumulé : 1,1 ; -1,1 → 1 px sur chaque axe
        Paint(f, bmp);
        f.RasterCache.LastPlan.Should().Be(new RasterPlan(RasterUpdate.Shifted, 1, -1));
        f.RasterCache.Count.Should().Be(1, "une image par folio ouvert au plus");
    }

    [Fact]
    public void Wheel_zoom_shows_the_scaled_cached_image_then_renders_fully_at_rest()
    {
        var (rig, vm, f) = Setup();
        using var _r = rig;
        using var bmp = new SKBitmap(W, H);
        Paint(f, bmp);

        f.ZoomPreviewAt(200, 150, 1.15);
        f.IsZoomPreview.Should().BeTrue();
        Paint(f, bmp);
        f.LastFrameWasPreview.Should().BeTrue("image en cache mise à l'échelle, sans rendu");
        f.RasterCache.LastUpdate.Should().Be(RasterUpdate.Full, "inchangé depuis le premier rendu");
        f.RasterCache.IsCurrent(f.FolioId, W, H, f.Camera, vm.Options).Should().BeFalse();

        int redraws = 0;
        f.Redraw += () => redraws++;
        f.EndZoomPreview();
        redraws.Should().Be(1);
        Paint(f, bmp);
        f.LastFrameWasPreview.Should().BeFalse();
        f.RasterCache.LastUpdate.Should().Be(RasterUpdate.Full);
        f.EndZoomPreview();
        redraws.Should().Be(1, "pas de rendu supplémentaire hors aperçu");
    }

    [Fact]
    public void Wheel_zoom_after_a_document_change_renders_fully_instead_of_a_stale_preview()
    {
        var (rig, vm, f) = Setup();
        using var _r = rig;
        using var bmp = new SKBitmap(W, H);
        Paint(f, bmp);
        vm.AddSymbol(f.FolioId, 150, 120);
        f.ZoomPreviewAt(200, 150, 1.15);
        Paint(f, bmp);
        f.LastFrameWasPreview.Should().BeFalse("la révision a changé : l'image ne représente plus le contenu");
    }

    [Fact]
    public void Pan_ends_the_zoom_preview()
    {
        var (rig, _, f) = Setup();
        using var _r = rig;
        using var bmp = new SKBitmap(W, H);
        Paint(f, bmp);
        f.ZoomPreviewAt(200, 150, 1.15);
        f.PanByPixels(3, 0);
        f.IsZoomPreview.Should().BeFalse();
    }

    [Fact]
    public void External_redraw_request_drops_the_cached_image()
    {
        var (rig, vm, f) = Setup();
        using var _r = rig;
        using var bmp = new SKBitmap(W, H);
        Paint(f, bmp);
        vm.UseCatalog(Helpers.Catalog());                 // catalogue remplacé : changement hors clé du cache
        f.RasterCache.Count.Should().Be(0);
        Paint(f, bmp);
        f.RasterCache.LastUpdate.Should().Be(RasterUpdate.Full);
    }

    [Fact]
    public void Closing_the_folio_tab_releases_its_image()
    {
        var (rig, vm, f) = Setup();
        using var _r = rig;
        using var bmp = new SKBitmap(W, H);
        Paint(f, bmp);
        vm.Registry.Execute("folio.add");
        var f2 = vm.ActiveFolio!;
        Paint(f, bmp);                                   // l'ajout du folio (demande de rendu externe) a libéré l'image de f
        Paint(f2, bmp);
        f.RasterCache.Count.Should().Be(1);
        f2.RasterCache.Count.Should().Be(1);

        f.Dispose();                                     // fermeture de l'onglet (MainViewModel.SyncFolios)
        f.RasterCache.Count.Should().Be(0, "A5 : image libérée à la fermeture de l'onglet");
        f2.RasterCache.Count.Should().Be(1);
    }

    [Fact]
    public void Cached_render_matches_the_direct_render_after_a_full_render()
    {
        var (rig, vm, f) = Setup();
        using var _r = rig;
        using var cached = new SKBitmap(W, H);
        Paint(f, cached);
        using var direct = new SKBitmap(W, H);
        using (var c = new SKCanvas(direct))
            new SceneRenderer(vm.Doc, vm.Index).Render(c, W, H, f.FolioId, f.Camera, vm.Options, f.Selection, f.Tool);
        cached.Bytes.Should().Equal(direct.Bytes);
    }
}
