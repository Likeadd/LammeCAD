using FluentAssertions;
using SkiaSharp;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using Xunit;

namespace LammeCAD.Rendering.Tests;

/// <summary>Éditeur de cartouche (P26) : rendu raster → PNG de l'aperçu, des images multiples, des emplacements vides et de la sélection.</summary>
public class TitleBlockDesignerRenderTests
{
    private const int W = 800, H = 360;

    private static byte[] SolidPng(SKColor color)
    {
        using var bmp = new SKBitmap(20, 20);
        bmp.Erase(color);
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static (TitleBlockDesigner D, ValueList<DrawItem> Items, DesignerView View) Rig(Action<TitleBlockDesigner>? more = null)
    {
        var doc = ProjectDocument.CreateNew("Affaire 42");
        var mgr = new ProjectImageManager(doc);
        mgr.Add(SolidPng(SKColors.Red), "a.png", "societe");
        mgr.Add(SolidPng(SKColors.Blue), "b.png", "certif");
        var svc = new TitleBlockDesignService(doc);
        var d = svc.Open("");
        d.SetSize(100, 40);
        d.AddCell(NewCellKind.Image, new Point2(2, 2), "image.societe");
        d.SetImageBox(0, 2, 2, 20, 20);
        d.AddCell(NewCellKind.Image, new Point2(30, 2), "image.certif");
        d.SetImageBox(1, 30, 2, 20, 20);
        d.AddCell(NewCellKind.Image, new Point2(60, 2), "image.absente");
        d.SetImageBox(2, 60, 2, 20, 20);
        d.AddCell(NewCellKind.Field, new Point2(2, 36), "project.name", "Projet : ");
        d.AddFrame(new Point2(1, 1), new Point2(99, 39));
        more?.Invoke(d);
        return (d, svc.Preview(d.Template, d.PreviewFields), DesignerView.Fit(100, 40, W, H));
    }

    private static SKBitmap Render(TitleBlockDesigner d, ValueList<DrawItem> items, DesignerView view, string name, bool grid = false)
    {
        var png = TitleBlockDesignerRenderer.RenderPng(d, items, W, H, view, grid);
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LammeCAD.slnx"))) dir = dir.Parent;
        var outDir = Path.Combine(dir!.FullName, "artifacts", "render-tests");
        Directory.CreateDirectory(outDir);
        File.WriteAllBytes(Path.Combine(outDir, name + ".png"), png);
        return SKBitmap.Decode(png);
    }

    private static SKColor At(SKBitmap b, DesignerView v, double mmX, double mmY) => b.GetPixel((int)(v.OffsetX + (mmX * v.Scale)), (int)(v.OffsetY + (mmY * v.Scale)));
    private static bool Near(SKColor c, SKColor e) => Math.Abs(c.Red - e.Red) < 40 && Math.Abs(c.Green - e.Green) < 40 && Math.Abs(c.Blue - e.Blue) < 40;

    [Fact]
    public void Each_image_cell_shows_its_own_image()
    {
        var (d, items, view) = Rig();
        d.Select(null);
        using var bmp = Render(d, items, view, "p26-designer-images");
        Near(At(bmp, view, 12, 12), SKColors.Red).Should().BeTrue("image.societe : rouge");
        Near(At(bmp, view, 40, 12), SKColors.Blue).Should().BeTrue("image.certif : bleu");
        Near(At(bmp, view, 70, 12), SKColors.Red).Should().BeFalse("image.absente : emplacement vide, jamais l'image d'une autre cellule");
        Near(At(bmp, view, 70, 12), SKColors.Blue).Should().BeFalse();
    }

    [Fact]
    public void An_empty_image_cell_is_outlined_so_it_stays_visible_and_selectable()
    {
        var (d, items, view) = Rig();
        d.Select(null);
        using var bmp = Render(d, items, view, "p26-designer-placeholder");
        // le cadre pointillé passe sur le bord haut (y = 2 mm) : au moins un pixel non blanc sur la ligne
        int y = (int)(view.OffsetY + (2 * view.Scale));
        int dark = 0;
        for (int x = (int)(view.OffsetX + (60 * view.Scale)); x < (int)(view.OffsetX + (80 * view.Scale)); x++)
            for (int dy = -1; dy <= 1; dy++)
                if (!Near(bmp.GetPixel(x, y + dy), SKColors.White)) { dark++; break; }
        dark.Should().BeGreaterThan(10);
    }

    [Fact]
    public void Selection_draws_corner_handles_and_leaves_the_rest_unchanged()
    {
        var (d, items, view) = Rig(x => x.Select(new DesignRef(DesignKind.Cell, 0)));
        using var selected = Render(d, items, view, "p26-designer-selection");
        d.Select(null);
        using var plain = Render(d, items, view, "p26-designer-plain");
        // poignée blanche au coin haut-gauche (2, 2) : pixel intérieur blanc cerné de bleu
        var corner = At(selected, view, 2, 2);
        Near(corner, SKColors.White).Should().BeTrue();
        At(plain, view, 2, 2).Should().NotBe(corner, "sans sélection, le coin de l'image est peint par l'image rouge");
        // loin de la sélection : mêmes pixels
        for (double mm = 62; mm < 78; mm += 2) At(selected, view, mm, 30).Should().Be(At(plain, view, mm, 30));
    }

    [Fact]
    public void Preview_text_and_frame_are_those_of_the_shared_drawing()
    {
        var (d, items, view) = Rig(x => x.Select(null));
        var texts = items.OfType<DrawText>().Select(t => t.Text).ToList();
        texts.Should().Contain("Projet : Affaire 42");
        using var bmp = Render(d, items, view, "p26-designer-text", grid: true);
        Near(At(bmp, view, 50, 1), SKColors.White).Should().BeFalse("trait du cadre dessiné à y = 1 mm");
    }

    [Fact]
    public void Grid_adapts_its_step_when_zoomed_out_and_never_exceeds_the_point_budget()
    {
        var (d, items, _) = Rig(x => x.Select(null));
        d.SetSize(1000, 1000);
        var tiny = new DesignerView(0.5, 0, 0);
        var act = () => TitleBlockDesignerRenderer.RenderPng(d, items, 600, 600, tiny, true);
        act.Should().NotThrow();
    }

    [Fact]
    public void Fit_centres_the_template_with_a_margin()
    {
        var v = DesignerView.Fit(100, 40, 800, 360);
        v.OffsetX.Should().BeGreaterThan(0);
        v.OffsetY.Should().BeGreaterThan(0);
        (v.OffsetX + (100 * v.Scale)).Should().BeLessThan(800);
        (v.OffsetY + (40 * v.Scale)).Should().BeLessThan(360);
        var mid = v.ToMm(v.OffsetX + (50 * v.Scale), v.OffsetY + (20 * v.Scale));
        mid.X.Should().BeApproximately(50, 1e-9); mid.Y.Should().BeApproximately(20, 1e-9);
    }
}
