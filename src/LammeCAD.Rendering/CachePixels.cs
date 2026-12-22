using System.Runtime.InteropServices;
using SkiaSharp;

namespace LammeCAD.Rendering;

/// <summary>
/// Origine des surfaces d'un cache tenu par la carte graphique (ADR-0024). Création et libération passent par ici : l'hôte rend d'abord
/// son contexte graphique courant, sans quoi Skia libérerait les textures d'un autre contexte.
/// </summary>
public interface ISurfaceProvider
{
    SKSurface CreateSurface(int widthPx, int heightPx);
    void ReleaseSurface(SKSurface surface);
}

/// <summary>Pixels d'une image du cache : dessin, décalage entier, copie vers l'écran. En mémoire (<see cref="BitmapPixels"/>) ou sur la carte graphique (<see cref="SurfacePixels"/>).</summary>
internal abstract class CachePixels : IDisposable
{
    public abstract int Width { get; }
    public abstract int Height { get; }
    public abstract void Paint(Action<SKCanvas> paint);
    /// <summary>nouveau(x, y) = ancien(x − dx, y − dy) ; les bandes découvertes sont à redessiner.</summary>
    public abstract void Shift(int dx, int dy);
    public abstract void DrawTo(SKCanvas target);
    public abstract void Dispose();
}

internal sealed class BitmapPixels(int width, int height) : CachePixels
{
    public SKBitmap Bitmap { get; } = new(width, height);
    public override int Width => Bitmap.Width;
    public override int Height => Bitmap.Height;
    public override void Paint(Action<SKCanvas> paint) { using var c = new SKCanvas(Bitmap); paint(c); }
    public override void DrawTo(SKCanvas target) => target.DrawBitmap(Bitmap, 0, 0);
    public override void Dispose() => Bitmap.Dispose();

    /// <summary>Décalage en place ; recouvrements gérés par <see cref="Span{T}.CopyTo"/>.</summary>
    public override void Shift(int dx, int dy)
    {
        int w = Bitmap.Width, h = Bitmap.Height, bpp = Bitmap.BytesPerPixel, stride = Bitmap.RowBytes;
        var ro = Bitmap.GetPixelSpan();
        var px = MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(ro), ro.Length);
        int x0 = Math.Max(0, dx), x1 = Math.Min(w, w + dx), len = (x1 - x0) * bpp;
        if (len <= 0) return;
        int y0 = Math.Max(0, dy), y1 = Math.Min(h, h + dy);
        if (dy > 0)
            for (int y = y1 - 1; y >= y0; y--) Row(px, y, dy, x0, dx, len, stride, bpp);
        else
            for (int y = y0; y < y1; y++) Row(px, y, dy, x0, dx, len, stride, bpp);
    }

    private static void Row(Span<byte> px, int y, int dy, int x0, int dx, int len, int stride, int bpp) =>
        px.Slice(((y - dy) * stride) + ((x0 - dx) * bpp), len).CopyTo(px.Slice((y * stride) + (x0 * bpp), len));
}

/// <summary>Une surface affichée et une de rechange, créée au premier décalage : une texture ne se copie pas sur elle-même.</summary>
internal sealed class SurfacePixels(ISurfaceProvider provider, int width, int height) : CachePixels
{
    private SKSurface _front = provider.CreateSurface(width, height);
    private SKSurface? _back;

    public override int Width => width;
    public override int Height => height;

    public override void Paint(Action<SKCanvas> paint)
    {
        var c = _front.Canvas;
        int saved = c.Save();
        try { paint(c); }
        finally { c.RestoreToCount(saved); }
    }

    public override void Shift(int dx, int dy)
    {
        _back ??= provider.CreateSurface(width, height);
        _back.Canvas.Clear();
        _back.Canvas.DrawSurface(_front, dx, dy);
        (_front, _back) = (_back, _front);
    }

    public override void DrawTo(SKCanvas target) => target.DrawSurface(_front, 0, 0);

    public override void Dispose()
    {
        provider.ReleaseSurface(_front);
        if (_back != null) provider.ReleaseSurface(_back);
    }
}
