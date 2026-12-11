using SkiaSharp;
using LammeCAD.Application.Printing;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Rendering;

/// <summary>Placement du cartouche dans la vue : <see cref="Scale"/> pixels par mm, (<see cref="OffsetX"/>, <see cref="OffsetY"/>) = pixels du coin haut-gauche du cartouche.</summary>
public readonly record struct DesignerView(double Scale, double OffsetX, double OffsetY)
{
    public Point2 ToMm(double px, double py) => new((px - OffsetX) / Scale, (py - OffsetY) / Scale);

    /// <summary>Vue qui centre un cartouche <paramref name="w"/> × <paramref name="h"/> mm dans <paramref name="pxW"/> × <paramref name="pxH"/> pixels, marge <paramref name="margin"/>.</summary>
    public static DesignerView Fit(double w, double h, double pxW, double pxH, double margin = 24)
    {
        double s = Math.Max(0.1, Math.Min((pxW - (2 * margin)) / Math.Max(1, w), (pxH - (2 * margin)) / Math.Max(1, h)));
        return new DesignerView(s, (pxW - (w * s)) / 2, (pxH - (h * s)) / 2);
    }
}

/// <summary>
/// Rendu Skia de l'éditeur de cartouche : papier, grille d'accrochage, dessin du cartouche (<see cref="DrawingPainter"/> : le même que l'écran, le PDF et le DXF),
/// emplacements des cellules image vides, sélection et poignées. Testable sans écran (<see cref="RenderPng"/>).
/// </summary>
public static class TitleBlockDesignerRenderer
{
    private static readonly SKColor SelectionColor = new(0x1E, 0x6F, 0xE6);

    /// <summary>Peint l'éditeur ; <paramref name="items"/> = <see cref="TitleBlockDesignService.Preview"/> du gabarit courant (à l'origine, sans décalage).</summary>
    public static void Render(SKCanvas c, TitleBlockDesigner d, ValueList<DrawItem> items, DesignerView view, Theme? theme = null, bool showGrid = true)
    {
        var th = theme ?? Theme.Light;
        var t = d.Template;
        c.Clear(th.Background);
        c.Save();
        c.Translate((float)view.OffsetX, (float)view.OffsetY);
        c.Scale((float)view.Scale);
        float w = (float)t.Width, h = (float)t.Height;
        using (var paper = new SKPaint { Color = th.Paper, Style = SKPaintStyle.Fill }) c.DrawRect(0, 0, w, h, paper);
        if (showGrid) DrawGrid(c, d, view, th);
        using (var painter = new DrawingPainter(false, th))
            painter.PaintItems(c, items, 1 / view.Scale);
        DrawImagePlaceholders(c, d, view, th);
        DrawSelection(c, d, view);
        c.Restore();
    }

    private static void DrawGrid(SKCanvas c, TitleBlockDesigner d, DesignerView view, Theme th)
    {
        double step = d.Grid > 0 ? d.Grid : 1;
        while (step * view.Scale < 6) step *= 5;   // grille trop serrée : pas multiplié (jamais de nuage de points illisible)
        var pts = new List<SKPoint>();
        for (double x = 0; x <= d.Template.Width + 1e-9; x += step)
            for (double y = 0; y <= d.Template.Height + 1e-9; y += step)
            {
                pts.Add(new SKPoint((float)x, (float)y));
                if (pts.Count > 100_000) break;
            }
        using var p = new SKPaint { Color = th.Grid, StrokeWidth = (float)(1.5 / view.Scale), StrokeCap = SKStrokeCap.Round, IsAntialias = true };
        c.DrawPoints(SKPointMode.Points, pts.ToArray(), p);
    }

    private static void DrawImagePlaceholders(SKCanvas c, TitleBlockDesigner d, DesignerView view, Theme th)
    {
        using var p = new SKPaint { Color = th.Muted, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(1 / view.Scale), IsAntialias = true, PathEffect = SKPathEffect.CreateDash(new[] { (float)(4 / view.Scale), (float)(3 / view.Scale) }, 0) };
        using var tp = new SKPaint { Color = th.Muted, IsAntialias = true };
        using var font = new SKFont(SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default, (float)(Math.Min(2.2, 11 / view.Scale)));
        // zone interdite au dessin réduite (page de garde) : contour pointillé
        if (d.Template.KeepOut.Width > 0 && d.Template.KeepOut.Height > 0)
        {
            var k = d.Template.KeepOut;
            c.DrawRect((float)k.X, (float)k.Y, (float)k.Width, (float)k.Height, p);
        }
        foreach (var cell in d.Template.Cells)
        {
            if (!TitleBlocks.IsImageField(cell.Field)) continue;
            var b = cell.Box;
            c.DrawRect((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height, p);
            c.DrawText(cell.Field, (float)(b.X + 0.8), (float)(b.Y + font.Size + 0.5), font, tp);
        }
    }

    private static void DrawSelection(SKCanvas c, TitleBlockDesigner d, DesignerView view)
    {
        if (d.Selected is not { } sel) return;
        using var p = new SKPaint { Color = SelectionColor, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(1.5 / view.Scale), IsAntialias = true };
        if (sel.Kind == DesignKind.Cell && sel.Index < d.Template.Cells.Count)
        {
            var b = d.CellBounds(d.Template.Cells[sel.Index]);
            c.DrawRect((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height, p);
        }
        else if (sel.Kind == DesignKind.Line && sel.Index < d.Template.Lines.Count)
        {
            var l = d.Template.Lines[sel.Index];
            p.StrokeWidth = (float)(2.5 / view.Scale);
            c.DrawLine((float)l.X, (float)l.Y, (float)(l.X + l.Width), (float)(l.Y + l.Height), p);
        }
        else if (sel.Kind == DesignKind.Fill && sel.Index < d.Template.Fills.Count)
        {
            var b = d.Template.Fills[sel.Index].Box;
            c.DrawRect((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height, p);
        }
        using var fill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
        float r = (float)(4 / view.Scale);
        foreach (var (_, at) in d.Handles())
        {
            c.DrawRect((float)at.X - r, (float)at.Y - r, 2 * r, 2 * r, fill);
            c.DrawRect((float)at.X - r, (float)at.Y - r, 2 * r, 2 * r, p);
        }
    }

    /// <summary>Rend l'éditeur en PNG (tests, vignettes) à la taille donnée ; la vue est ajustée au cartouche sauf si <paramref name="view"/> est fournie.</summary>
    public static byte[] RenderPng(TitleBlockDesigner d, ValueList<DrawItem> items, int pxW, int pxH, DesignerView? view = null, bool showGrid = true)
    {
        using var bmp = new SKBitmap(pxW, pxH);
        using (var canvas = new SKCanvas(bmp))
            Render(canvas, d, items, view ?? DesignerView.Fit(d.Template.Width, d.Template.Height, pxW, pxH), null, showGrid);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
