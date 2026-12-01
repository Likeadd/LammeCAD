using SkiaSharp;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Rendering;

/// <summary>Caméra 2D : correspondance monde (mm) ↔ vue (pixels). <see cref="Zoom"/> en pixels par mm.</summary>
public sealed class Camera
{
    public const double MinZoom = 0.05, MaxZoom = 400;

    /// <summary>Point monde situé en haut à gauche de la vue.</summary>
    public Point2 Origin { get; private set; } = new(0, 0);
    public double Zoom { get; private set; } = 3;

    // Translation de la matrice en pixels, tenue à part et arrondie au 1/256 px (ADR-0015) : jusqu'à 2^16 px, elle est alors exacte en float et
    // un pan entier change la translation float de la matrice d'un entier exact (condition du décalage de FolioRasterCache), ce que
    // -(Origin - dx / Zoom) * Zoom ne garantit pas. Écart avec -Origin * Zoom ≤ 1/512 px.
    private double _tx, _ty;
    private const double TranslationQuantum = 256;

    private static double Quantize(double t) => Math.Round(t * TranslationQuantum) / TranslationQuantum;

    public event EventHandler? Changed;

    public Point2 ViewToWorld(double x, double y) => new(Origin.X + (x / Zoom), Origin.Y + (y / Zoom));
    public (double X, double Y) WorldToView(Point2 p) => ((p.X - Origin.X) * Zoom, (p.Y - Origin.Y) * Zoom);

    public SKMatrix Matrix => SKMatrix.CreateScaleTranslation((float)Zoom, (float)Zoom, (float)_tx, (float)_ty);

    private void SyncTranslation() { _tx = Quantize(-Origin.X * Zoom); _ty = Quantize(-Origin.Y * Zoom); }

    /// <summary>Zone monde visible pour une vue de <paramref name="w"/> × <paramref name="h"/> pixels.</summary>
    public Rect2 VisibleWorld(double w, double h) => new(Origin.X, Origin.Y, w / Zoom, h / Zoom);

    /// <summary>Zoome autour d'un point de la vue (le point monde sous le curseur reste fixe).</summary>
    public void ZoomAt(double viewX, double viewY, double factor)
    {
        var before = ViewToWorld(viewX, viewY);
        Zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        Origin = new Point2(before.X - (viewX / Zoom), before.Y - (viewY / Zoom));
        SyncTranslation();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void PanByPixels(double dx, double dy)
    {
        Origin = new Point2(Origin.X - (dx / Zoom), Origin.Y - (dy / Zoom));
        SyncTranslation();   // recalculée depuis Origin : pas d'accumulation de l'erreur d'arrondi
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Cadre la zone monde dans la vue avec une marge en pixels.</summary>
    public void Fit(Rect2 world, double viewW, double viewH, double marginPx = 24)
    {
        if (world.IsEmpty || viewW <= 0 || viewH <= 0) return;
        double zx = Math.Max(viewW - (2 * marginPx), 1) / Math.Max(world.Width, 1e-6);
        double zy = Math.Max(viewH - (2 * marginPx), 1) / Math.Max(world.Height, 1e-6);
        Zoom = Math.Clamp(Math.Min(zx, zy), MinZoom, MaxZoom);
        var c = world.Center;
        Origin = new Point2(c.X - (viewW / 2 / Zoom), c.Y - (viewH / 2 / Zoom));
        SyncTranslation();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetView(Point2 origin, double zoom)
    {
        Origin = origin;
        Zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        SyncTranslation();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
