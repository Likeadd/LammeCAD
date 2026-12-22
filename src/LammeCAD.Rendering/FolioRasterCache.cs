using SkiaSharp;
using LammeCAD.Application;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Tools;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layout;

namespace LammeCAD.Rendering;

/// <summary>Nature de la dernière mise à jour d'une image du cache.</summary>
public enum RasterUpdate
{
    /// <summary>Image réutilisée telle quelle (même clé, même caméra).</summary>
    Reused,
    /// <summary>Image décalée d'un nombre entier de pixels ; seules les bandes découvertes ont été rendues.</summary>
    Shifted,
    /// <summary>Rendu complet du contenu.</summary>
    Full,
}

/// <summary>Décision de mise à jour (pure) : nature et décalage entier en pixels du contenu (+x vers la droite, +y vers le bas).</summary>
public readonly record struct RasterPlan(RasterUpdate Kind, int Dx, int Dy);

/// <summary>
/// Cache raster du contenu d'un folio (ADR-0015) : une image par folio ouvert, hors calque d'interaction (sélection, aperçu d'outil).
/// <para>Clé : folio, <see cref="ProjectDocument.Revision"/>, zoom exact, thème, taille, options d'affichage (drapeaux et références des
/// résultats calculés : potentiels, renvois, implantation) et catalogue de symboles (par référence). Pan d'un nombre <b>entier</b> de pixels
/// au même zoom (translation de la matrice caméra, en float comme <see cref="Camera.Matrix"/>, différant d'un entier) : copie décalée en place
/// puis rendu des seules bandes découvertes, sous découpe, avec la caméra complète (même ensemble d'entités, mêmes lots de segments que le
/// rendu direct). Tout autre changement : rendu complet.</para>
/// <para>Invariant (A1, amendé par ADR-0015) : image du cache ≈ <see cref="SceneRenderer.Render"/> direct sans sélection ni outil :
/// identique après un rendu complet ; après un pan, au plus 0,15 % de pixels différents, 8 pixels d'écart &gt; 32 et 300 pixels différents dans les bandes (Skia n'est pas invariant
/// par translation entière ni par découpe).</para>
/// <para>Limite : un catalogue de symboles modifié en place (même référence) ou un catalogue d'articles changé sans nouvelle révision ne sont
/// pas détectés par la clé : l'appelant appelle <see cref="Invalidate"/>. Usage mono-thread (thread de l'interface).</para>
/// </summary>
public sealed class FolioRasterCache : IDisposable
{
    private sealed class Entry : IDisposable
    {
        public required CachePixels Pixels;
        public required Key Key;
        public float TransX, TransY;
        public double OriginX, OriginY;
        public void Dispose() => Pixels.Dispose();
    }

    private readonly record struct Key(int Revision, double Zoom, Theme Theme, int Width, int Height, Fingerprint Options, Ref Catalog);

    private readonly record struct Fingerprint(bool Grid, bool PinLabels, bool Tags, bool WireNumbers, bool CrossRefs, bool Junctions, bool Unconnected,
        Ref Potentials, Ref XrefResult, Ref Layout, Ref LayoutContext, Ref LayoutReport, double DeviceScale,
        bool GridDots, int GridMajorEvery, double GridIntensity);

    /// <summary>Identité par référence (les résultats calculés sont recréés à chaque calcul ; leur égalité de valeur serait coûteuse).</summary>
    private readonly struct Ref(object? target) : IEquatable<Ref>
    {
        private readonly object? _target = target;
        public bool Equals(Ref other) => ReferenceEquals(_target, other._target);
        public override bool Equals(object? obj) => obj is Ref r && Equals(r);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_target);
    }

    private readonly ProjectDocument _doc;
    private readonly SceneRenderer _renderer;
    private readonly Func<object> _catalog;
    private readonly ISurfaceProvider? _surfaces;
    private readonly Dictionary<EntityId, Entry> _entries = new();

    /// <param name="doc">Document dont la révision invalide les images.</param>
    /// <param name="renderer">Moteur de rendu partagé avec l'export (aucun chemin de dessin propre au cache).</param>
    /// <param name="catalog">Catalogue de symboles courant (en pratique <c>() => index.Catalog</c>) : un changement de référence invalide les images.</param>
    /// <param name="surfaces">Images tenues par la carte graphique ; nul : en mémoire.</param>
    public FolioRasterCache(ProjectDocument doc, SceneRenderer renderer, Func<object> catalog, ISurfaceProvider? surfaces = null)
    {
        _doc = doc; _renderer = renderer; _catalog = catalog; _surfaces = surfaces;
    }

    /// <summary>Nombre d'images détenues (au plus une par folio).</summary>
    public int Count => _entries.Count;

    /// <summary>Nature de la dernière mise à jour effectuée par <see cref="GetContent"/>.</summary>
    public RasterUpdate LastUpdate { get; private set; }

    /// <summary>Plan de la dernière mise à jour (décalage compris).</summary>
    public RasterPlan LastPlan { get; private set; }

    /// <summary>
    /// Décision pure. <paramref name="sameKey"/> : clé identique (révision, zoom, thème, taille, options). Les translations sont celles de
    /// <see cref="Camera.Matrix"/> (float) ; le décalage n'est retenu que s'il est entier et laisse une partie de l'image visible.
    /// </summary>
    public static RasterPlan Decide(bool sameKey, float oldTransX, float oldTransY, float newTransX, float newTransY, int width, int height)
    {
        if (!sameKey) return new RasterPlan(RasterUpdate.Full, 0, 0);
        double dx = (double)newTransX - oldTransX, dy = (double)newTransY - oldTransY;   // exact : différence de deux float en double
        if (dx == 0 && dy == 0) return new RasterPlan(RasterUpdate.Reused, 0, 0);
        if (dx != Math.Round(dx) || dy != Math.Round(dy) || Math.Abs(dx) >= width || Math.Abs(dy) >= height)
            return new RasterPlan(RasterUpdate.Full, 0, 0);
        return new RasterPlan(RasterUpdate.Shifted, (int)dx, (int)dy);
    }

    /// <summary>
    /// Image du contenu du folio pour la caméra donnée (mise à jour si nécessaire). L'image appartient au cache : valide jusqu'au prochain
    /// appel pour ce folio, <see cref="Release"/>, <see cref="Invalidate"/> ou <see cref="Dispose"/>.
    /// </summary>
    public SKBitmap GetContent(EntityId folioId, int widthPx, int heightPx, Camera cam, RenderOptions? options = null) =>
        Update(folioId, widthPx, heightPx, cam, options) is BitmapPixels p ? p.Bitmap : throw new InvalidOperationException("images tenues par la carte graphique : DrawContent");

    /// <summary>Dessine le contenu du folio pour la caméra donnée, image mise à jour si nécessaire (en mémoire ou sur la carte graphique).</summary>
    public void DrawContent(SKCanvas canvas, EntityId folioId, int widthPx, int heightPx, Camera cam, RenderOptions? options = null) =>
        Update(folioId, widthPx, heightPx, cam, options).DrawTo(canvas);

    /// <summary>Dessine l'image détenue telle quelle, sans mise à jour (aperçu de zoom, voir <see cref="PreviewTransform"/>). Faux si le folio n'en a pas.</summary>
    public bool DrawCached(SKCanvas canvas, EntityId folioId)
    {
        if (!_entries.TryGetValue(folioId, out var e)) return false;
        e.Pixels.DrawTo(canvas);
        return true;
    }

    private CachePixels Update(EntityId folioId, int widthPx, int heightPx, Camera cam, RenderOptions? options)
    {
        if (widthPx <= 0 || heightPx <= 0) throw new ArgumentOutOfRangeException(nameof(widthPx), "taille de vue nulle");
        options ??= new RenderOptions();
        var key = MakeKey(folioId, widthPx, heightPx, cam, options);
        var mat = cam.Matrix;
        _entries.TryGetValue(folioId, out var e);
        var plan = e == null ? new RasterPlan(RasterUpdate.Full, 0, 0) : Decide(e.Key == key, e.TransX, e.TransY, mat.TransX, mat.TransY, widthPx, heightPx);
        if (e != null && (e.Pixels.Width != widthPx || e.Pixels.Height != heightPx))
        {
            e.Dispose(); _entries.Remove(folioId); e = null;
        }
        if (e == null)
        {
            e = new Entry { Pixels = _surfaces == null ? new BitmapPixels(widthPx, heightPx) : new SurfacePixels(_surfaces, widthPx, heightPx), Key = key };
            _entries[folioId] = e;
        }
        try
        {
            switch (plan.Kind)
            {
                case RasterUpdate.Full:
                    e.Pixels.Paint(c => _renderer.RenderContent(c, widthPx, heightPx, folioId, cam, options));
                    break;
                case RasterUpdate.Shifted:
                    e.Pixels.Shift(plan.Dx, plan.Dy);
                    e.Pixels.Paint(c => _renderer.RenderRegions(c, widthPx, heightPx, folioId, cam, options, Uncovered(plan, widthPx, heightPx)));
                    break;
            }
        }
        catch
        {
            Release(folioId);                          // image à moitié rendue : jamais réutilisée
            throw;
        }
        e.Key = key; e.TransX = mat.TransX; e.TransY = mat.TransY; e.OriginX = cam.Origin.X; e.OriginY = cam.Origin.Y;
        LastUpdate = plan.Kind; LastPlan = plan;
        return e.Pixels;
    }

    /// <summary>Contenu (depuis le cache) puis calque d'interaction : équivalent (aux bornes A1 près) à <see cref="SceneRenderer.Render"/>.</summary>
    public void Render(SKCanvas canvas, int widthPx, int heightPx, EntityId folioId, Camera cam, RenderOptions? options = null, Selection? selection = null, Tool? tool = null)
    {
        options ??= new RenderOptions();
        DrawContent(canvas, folioId, widthPx, heightPx, cam, options);
        _renderer.RenderOverlay(canvas, folioId, cam, options, selection, tool);
    }

    /// <summary>
    /// Zoom provisoire (molette) : transformation qui amène l'image en cache du folio dans la vue de <paramref name="cam"/> (mise à l'échelle
    /// autour du point fixe), à afficher en attendant le rendu complet au repos. Nul si aucune image n'existe pour ce folio, ou si la révision,
    /// le thème ou la taille ont changé (l'image ne représente plus le contenu).
    /// </summary>
    public SKMatrix? PreviewTransform(EntityId folioId, int widthPx, int heightPx, Camera cam, RenderOptions? options = null)
    {
        options ??= new RenderOptions();
        if (!_entries.TryGetValue(folioId, out var e)) return null;
        var key = MakeKey(folioId, widthPx, heightPx, cam, options);
        if (e.Key with { Zoom = key.Zoom } != key) return null;
        // vue = (monde - origine) * zoom ; ancienne vue → monde → nouvelle vue
        double s = cam.Zoom / e.Key.Zoom;
        return SKMatrix.CreateScaleTranslation((float)s, (float)s, (float)((e.OriginX - cam.Origin.X) * cam.Zoom), (float)((e.OriginY - cam.Origin.Y) * cam.Zoom));
    }

    /// <summary>Vrai si l'image en cache du folio correspond exactement à la caméra et aux options (aucun rendu nécessaire).</summary>
    public bool IsCurrent(EntityId folioId, int widthPx, int heightPx, Camera cam, RenderOptions? options = null)
    {
        if (!_entries.TryGetValue(folioId, out var e)) return false;
        var mat = cam.Matrix;
        return e.Key == MakeKey(folioId, widthPx, heightPx, cam, options ?? new RenderOptions()) && e.TransX == mat.TransX && e.TransY == mat.TransY;
    }

    /// <summary>Libère l'image du folio (fermeture de l'onglet).</summary>
    public void Release(EntityId folioId)
    {
        if (_entries.Remove(folioId, out var e)) e.Dispose();
    }

    /// <summary>Libère toutes les images (changement non couvert par la clé, voir la remarque de la classe).</summary>
    public void Invalidate()
    {
        foreach (var e in _entries.Values) e.Dispose();
        _entries.Clear();
    }

    public void Dispose() => Invalidate();

    private Key MakeKey(EntityId folioId, int w, int h, Camera cam, RenderOptions o)
    {
        object? ctx = null, report = null;
        if (o.Layout is { } svc && _doc.EntitiesOf(folioId).OfType<LayoutView>().Any()) { ctx = svc.Context; report = svc.Report; }
        var fp = new Fingerprint(o.ShowGrid, o.ShowPinLabels, o.ShowTags, o.ShowWireNumbers, o.ShowCrossRefs, o.ShowJunctions, o.ShowUnconnectedPins,
            new Ref(o.Potentials), new Ref(o.CrossRefs), new Ref(o.Layout), new Ref(ctx), new Ref(report), o.DeviceScale,
            o.GridDots, o.GridMajorEvery, o.GridIntensity);
        return new Key(_doc.Revision, cam.Zoom, o.Theme, w, h, fp, new Ref(_catalog()));
    }

    /// <summary>Bandes découvertes par un décalage (disjointes) : verticale sur toute la hauteur, horizontale sur le reste de la largeur.</summary>
    public static IReadOnlyList<SKRectI> Uncovered(RasterPlan plan, int w, int h)
    {
        var list = new List<SKRectI>(2);
        int x0 = 0, x1 = w;
        if (plan.Dx > 0) { list.Add(SKRectI.Create(0, 0, plan.Dx, h)); x0 = plan.Dx; }
        else if (plan.Dx < 0) { list.Add(SKRectI.Create(w + plan.Dx, 0, -plan.Dx, h)); x1 = w + plan.Dx; }
        if (plan.Dy > 0) list.Add(SKRectI.Create(x0, 0, x1 - x0, plan.Dy));
        else if (plan.Dy < 0) list.Add(SKRectI.Create(x0, h + plan.Dy, x1 - x0, -plan.Dy));
        return list;
    }
}
