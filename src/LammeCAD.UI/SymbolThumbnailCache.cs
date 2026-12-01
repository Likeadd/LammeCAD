using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;
using LammeCAD.Domain.Symbols;
using LammeCAD.Rendering;

namespace LammeCAD.UI;

/// <summary>
/// Vignettes de la bibliothèque (spec 18 § 6) : cache LRU borné, clé = symbole, palette (papier, encre) et DPI. Le tracé est fourni par
/// l'appelant (<see cref="Render"/> en production) ; une vignette n'est calculée que lorsqu'un élément réalisé la demande.
/// </summary>
public sealed class SymbolThumbnailCache
{
    public const int Capacity = 256;

    /// <summary>Côté d'une vignette en pixels à 100 % (affichée à environ la moitié : traits nets).</summary>
    public const int BaseSize = 80;

    private readonly record struct Key(string Symbol, SKColor Paper, SKColor Ink, double Dpi);

    private readonly Func<SymbolDefinition, Theme, int, ImageSource> _render;
    private readonly Dictionary<Key, LinkedListNode<(Key Key, ImageSource Image)>> _map = new();
    private readonly LinkedList<(Key Key, ImageSource Image)> _order = new();

    public SymbolThumbnailCache(Func<SymbolDefinition, Theme, int, ImageSource> render) => _render = render;

    public int Count => _map.Count;

    /// <summary>Nombre de tracés effectués depuis la création (mesure de la virtualisation).</summary>
    public int RenderCount { get; private set; }

    public ImageSource Get(SymbolDefinition def, Theme theme, double dpi)
    {
        var key = new Key(def.Key, theme.Paper, theme.Ink, dpi);
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            return node.Value.Image;
        }
        var image = _render(def, theme, (int)Math.Clamp(Math.Round(BaseSize * dpi), 16, 512));
        RenderCount++;
        _map[key] = _order.AddFirst((key, image));
        if (_map.Count > Capacity)
        {
            _map.Remove(_order.Last!.Value.Key);
            _order.RemoveLast();
        }
        return image;
    }

    public void Clear()
    {
        _map.Clear();
        _order.Clear();
    }

    /// <summary>Tracé Skia du folio (<see cref="SceneRenderer.RenderSymbolPreview"/>) dans une image figée.</summary>
    public static ImageSource Render(SceneRenderer renderer, SymbolDefinition def, Theme theme, int size)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap)) renderer.RenderSymbolPreview(canvas, size, size, def, theme);
        var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
        image.Freeze();
        return image;
    }
}
