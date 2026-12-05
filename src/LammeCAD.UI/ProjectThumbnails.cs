using System.Collections.Concurrent;
using System.Windows.Media.Imaging;
using LammeCAD.Application.Scene;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;
using LammeCAD.Infrastructure.Persistence;
using LammeCAD.Rendering;
using SkiaSharp;

namespace LammeCAD.UI;

/// <summary>
/// Aperçu du premier folio d'un projet récent (écran d'accueil). Le fichier est ouvert en LECTURE SEULE (aucun verrou, aucune migration écrite), rendu hors du fil
/// de l'interface, puis gardé en mémoire tant que sa date de modification ne change pas. Un fichier illisible ne produit pas d'aperçu : la carte garde son icône.
/// </summary>
internal static class ProjectThumbnails
{
    private static readonly ConcurrentDictionary<(string Path, DateTime Stamp), BitmapSource?> Cache = new();

    internal static Task<BitmapSource?> RenderAsync(string path, ISymbolCatalog catalog, int widthPx, int heightPx)
    {
        DateTime stamp;
        try { stamp = File.GetLastWriteTimeUtc(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return Task.FromResult<BitmapSource?>(null); }
        if (Cache.TryGetValue((path, stamp), out var cached)) return Task.FromResult(cached);
        return Task.Run(() =>
        {
            var bmp = Render(path, catalog, widthPx, heightPx);
            Cache[(path, stamp)] = bmp;
            return bmp;
        });
    }

    internal static BitmapSource? Render(string path, ISymbolCatalog catalog, int widthPx, int heightPx)
    {
        try
        {
            var file = ProjectStore.OpenReadOnly(path, withRevisions: false);
            var doc = file.Document;
            var folio = doc.Folios.FirstOrDefault();
            if (folio == null) return null;
            using var index = new SceneIndex(doc, catalog);
            var cam = new Camera();
            cam.Fit(new Rect2(0, 0, folio.Width, folio.Height), widthPx, heightPx, 6);
            var png = new SceneRenderer(doc, index).RenderPng(folio.Id, widthPx, heightPx, cam,
                new RenderOptions { Theme = Theme.Light with { Background = SKColors.White }, ShowGrid = false, ShowUnconnectedPins = false });
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(png);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;   // fichier absent, verrouillé, d'une autre version ou corrompu : pas d'aperçu, jamais d'erreur à l'accueil
        }
    }
}
