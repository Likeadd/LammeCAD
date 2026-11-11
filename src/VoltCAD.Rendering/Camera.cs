using SkiaSharp;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Rendering;

/// <summary>Caméra 2D : correspondance monde (mm) ↔ vue (pixels). <see cref="Zoom"/> en pixels par mm.</summary>
public sealed class Camera
{
    public const double MinZoom = 0.05, MaxZoom = 400;

    /// <summary>Point monde situé en haut à gauche de la vue.</summary>
    public Point2 Origin { get; private set; } = new(0, 0);
    public double Zoom { get; private set; } = 3;

    public event EventHandler? Changed;

    public Point2 ViewToWorld(double x, double y) => new(Origin.X + (x / Zoom), Origin.Y + (y / Zoom));
    public (double X, double Y) WorldToView(Point2 p) => ((p.X - Origin.X) * Zoom, (p.Y - Origin.Y) * Zoom);

    public SKMatrix Matrix => SKMatrix.CreateScaleTranslation((float)Zoom, (float)Zoom, (float)(-Origin.X * Zoom), (float)(-Origin.Y * Zoom));

    /// <summary>Zone monde visible pour une vue de <paramref name="w"/> × <paramref name="h"/> pixels.</summary>
    public Rect2 VisibleWorld(double w, double h) => new(Origin.X, Origin.Y, w / Zoom, h / Zoom);

    /// <summary>Zoome autour d'un point de la vue (le point monde sous le curseur reste fixe).</summary>
    public void ZoomAt(double viewX, double viewY, double factor)
    {
        var before = ViewToWorld(viewX, viewY);
        Zoom = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        Origin = new Point2(before.X - (viewX / Zoom), before.Y - (viewY / Zoom));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void PanByPixels(double dx, double dy)
    {
        Origin = new Point2(Origin.X - (dx / Zoom), Origin.Y - (dy / Zoom));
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
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetView(Point2 origin, double zoom)
    {
        Origin = origin;
        Zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
