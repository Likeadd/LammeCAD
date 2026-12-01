using LammeCAD.Application.Documents;
using LammeCAD.Application.Layout;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Layers;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Scene;

/// <summary>
/// Index spatial par folio (quadtree), maintenu de façon incrémentale à partir des <see cref="ProjectDocument.Changed"/>.
/// Sert au hit-testing, à la sélection par fenêtre et à l'accrochage. Les zones de sélection des vues d'implantation
/// (<see cref="LayoutHit"/>) sont indexées sous l'Id de leur source (élément, cote ou vue) quand un <see cref="LayoutService"/> est fourni.
/// </summary>
public sealed class SceneIndex : IDisposable
{
    private const double Margin = 100;
    private readonly ProjectDocument _doc;
    private ISymbolCatalog _catalog;
    private readonly Dictionary<EntityId, QuadTree<EntityId>> _trees = new();
    private readonly Dictionary<EntityId, EntityId> _folioOf = new();
    // zones d'implantation : (folio, source) → vue qui la porte. Une même source vue deux fois sur un folio n'y compte qu'une fois (vue de plus petit Id).
    private readonly Dictionary<(EntityId Folio, EntityId Source), EntityId> _layoutKeys = new();
    private LayoutService? _layout;
    private LayerTable? _layers;   // calques (P14 L4-e) : recalculé paresseusement quand une définition change

    /// <summary>Vrai si l'entité peut être pointée ou sélectionnée (calque visible et déverrouillé). Les zones d'implantation (non-entités de folio) le sont toujours.</summary>
    public bool IsPickable(EntityId id)
    {
        if (_doc.Get(id) is not FolioEntity fe) return true;
        _layers ??= LayerTable.Build(_doc.Entities);
        return !_layers.HasEffect || _layers.IsPickable(fe);
    }

    public SceneIndex(ProjectDocument doc, ISymbolCatalog catalog)
    {
        _doc = doc;
        _catalog = catalog;
        Rebuild();
        doc.Changed += OnChanged;
    }

    public ISymbolCatalog Catalog => _catalog;

    /// <summary>Service d'implantation : fournit le contexte des projections. Un changement de catalogue d'articles reconstruit les zones.</summary>
    public LayoutService? Layout
    {
        get => _layout;
        set
        {
            if (_layout != null) _layout.Invalidated -= OnLayoutInvalidated;
            _layout = value;
            if (_layout != null) _layout.Invalidated += OnLayoutInvalidated;
            RebuildLayout();
        }
    }

    private void OnLayoutInvalidated(object? sender, EventArgs e) => RebuildLayout();

    /// <summary>Change la bibliothèque (les boîtes des symboles sont recalculées).</summary>
    public void SetCatalog(ISymbolCatalog catalog) { _catalog = catalog; Rebuild(); }

    public void Dispose()
    {
        _doc.Changed -= OnChanged;
        if (_layout != null) _layout.Invalidated -= OnLayoutInvalidated;
    }

    private static Rect2 TreeBounds(Folio f) => new(-Margin, -Margin, f.Width + (2 * Margin), f.Height + (2 * Margin));

    private void Rebuild()
    {
        _trees.Clear();
        _folioOf.Clear();
        _layoutKeys.Clear();
        foreach (var f in _doc.Folios) _trees[f.Id] = new QuadTree<EntityId>(TreeBounds(f));
        foreach (var f in _doc.Folios)
            foreach (var e in _doc.EntitiesOf(f.Id)) Put(e);
        RebuildLayout();
    }

    private void Put(FolioEntity e)
    {
        if (!_trees.TryGetValue(e.FolioId, out var t)) return;
        _folioOf[e.Id] = e.FolioId;
        var b = EntityGeometry.Bounds(e, _catalog);
        if (!b.IsEmpty) t.Insert(e.Id, b); else t.Remove(e.Id);
    }

    private static bool IsLayoutEntity(Entity? e) => e is Enclosure or LayoutItem or LayoutView or LayoutDimension;

    /// <summary>Objets dont dépend une projection (cible d'un élément : repère, article, dimensions) ou le folio qui porte la vue.</summary>
    private static bool IsLayoutTarget(Entity? e) => e is Component or SymbolInstance or TerminalStrip or Terminal or PlcDevice or IoModule or Folio;

    private void OnChanged(object? sender, DocumentChangedEventArgs ev)
    {
        if (ev.Kind == ChangeKind.Load) { _layers = null; Rebuild(); return; }
        bool layoutChanged = false, targetChanged = false;
        foreach (var c in ev.Effective.Changes)
        {
            if (c.Before is LayerDefinition || c.After is LayerDefinition) _layers = null;
            layoutChanged |= IsLayoutEntity(c.Before) || IsLayoutEntity(c.After);
            targetChanged |= IsLayoutTarget(c.Before) || IsLayoutTarget(c.After);
            switch (c.After)
            {
                case null:
                    if (c.Before is Folio) _trees.Remove(c.Id);
                    else if (_folioOf.Remove(c.Id, out var fid) && _trees.TryGetValue(fid, out var t)) t.Remove(c.Id);
                    break;
                case Folio f:
                    if (!_trees.TryGetValue(f.Id, out var ft) || c.Before is Folio b && (b.Width != f.Width || b.Height != f.Height))
                    {
                        _trees[f.Id] = new QuadTree<EntityId>(TreeBounds(f));
                        foreach (var e in _doc.EntitiesOf(f.Id)) Put(e);
                    }
                    break;
                case FolioEntity fe:
                    Put(fe);
                    break;
            }
        }
        if (_layout != null && (layoutChanged || (targetChanged && _layoutKeys.Count > 0))) RebuildLayout();
    }

    // ---------- implantation ----------

    /// <summary>Retire les zones d'implantation indexées puis les reconstruit à partir des vues du document (projection pure, aucune écriture).</summary>
    private void RebuildLayout()
    {
        foreach (var (folio, source) in _layoutKeys.Keys)
        {
            if (_trees.TryGetValue(folio, out var t)) t.Remove(source);
            if (_folioOf.TryGetValue(source, out var f) && f == folio) _folioOf.Remove(source);
        }
        _layoutKeys.Clear();
        if (_layout == null || !_doc.All<LayoutView>().Any()) return;
        var ctx = _layout.Context;
        foreach (var view in ctx.Views)
        {
            if (!_trees.TryGetValue(view.FolioId, out var tree)) continue;
            foreach (var hit in LayoutProjector.Project(view, ctx).Hits)
            {
                if (_layoutKeys.ContainsKey((view.FolioId, hit.Source))) continue;
                tree.Insert(hit.Source, hit.PaperBounds);
                _layoutKeys[(view.FolioId, hit.Source)] = view.Id;
                _folioOf.TryAdd(hit.Source, view.FolioId);
            }
        }
    }

    /// <summary>Vue d'implantation qui porte la zone de <paramref name="source"/> sur le folio (nul si la source n'y est pas projetée).</summary>
    public LayoutView? LayoutViewOf(EntityId folio, EntityId source) =>
        _layoutKeys.TryGetValue((folio, source), out var v) ? _doc.Get<LayoutView>(v) : null;

    /// <summary>Vrai si <paramref name="source"/> est une zone d'implantation (élément, cote ou vue) du folio.</summary>
    public bool IsLayoutSource(EntityId folio, EntityId source) => _layoutKeys.ContainsKey((folio, source));

    /// <summary>Zone papier de <paramref name="id"/> sur ce folio.</summary>
    public Rect2 BoundsIn(EntityId folio, EntityId id) =>
        _trees.TryGetValue(folio, out var t) ? t.RectOf(id) ?? Rect2.Empty : Rect2.Empty;

    // ---------- requêtes ----------

    public Rect2 BoundsOf(EntityId id) =>
        _folioOf.TryGetValue(id, out var f) && _trees.TryGetValue(f, out var t) ? t.RectOf(id) ?? Rect2.Empty : Rect2.Empty;

    /// <summary>Entités du folio dont la boîte rencontre la zone.</summary>
    public IEnumerable<EntityId> Query(EntityId folio, Rect2 area) =>
        _trees.TryGetValue(folio, out var t) ? t.Query(area) : Enumerable.Empty<EntityId>();

    /// <summary>Entités du folio dont la boîte rencontre au moins une des zones (ordre relatif identique à celui de <see cref="Query(EntityId, Rect2)"/>).</summary>
    public IEnumerable<EntityId> Query(EntityId folio, IReadOnlyList<Rect2> areas) =>
        _trees.TryGetValue(folio, out var t) ? t.Query(areas) : Enumerable.Empty<EntityId>();

    /// <summary>Entité la plus proche du point dans la tolérance (mm) ; à distance égale, la plus haute en Z (éléments et cotes d'implantation au-dessus des vues).</summary>
    public EntityId? HitTest(EntityId folio, Point2 p, double tolerance)
    {
        EntityId? best = null;
        double bestD = double.MaxValue;
        int bestZ = int.MinValue;
        double bestArea = 0;
        foreach (var id in Query(folio, new Rect2(p.X - tolerance, p.Y - tolerance, 2 * tolerance, 2 * tolerance)))
        {
            if (!IsPickable(id)) continue;   // calque masqué ou verrouillé : non pointable (Query reste complet : rendu et accrochage)
            double d;
            int z;
            double area = 0;
            if (_layoutKeys.ContainsKey((folio, id)))
            {
                var r = BoundsIn(folio, id);
                bool isView = _doc.Get(id) is LayoutView;
                d = isView ? OutlineDistance(r, p) : RectDistance(r, p);
                z = isView ? (_doc.Get<LayoutView>(id)?.ZOrder ?? 0) : int.MaxValue;
                area = r.IsEmpty ? 0 : r.Width * r.Height;   // à égalité, la plus petite zone (un appareil l'emporte sur son rail)
            }
            else
            {
                if (_doc.Get(id) is not FolioEntity e) continue;
                d = EntityGeometry.Distance(e, p, _catalog);
                z = e.ZOrder;
            }
            if (d > tolerance) continue;
            if (d < bestD - 1e-9 || (Math.Abs(d - bestD) <= 1e-9 && (z > bestZ || (z == bestZ && area < bestArea))))
            {
                best = id; bestD = d; bestZ = z; bestArea = area;
            }
        }
        return best;
    }

    private static double RectDistance(Rect2 r, Point2 p)
    {
        if (r.IsEmpty) return double.PositiveInfinity;
        double dx = Math.Max(Math.Max(r.X - p.X, 0), p.X - r.Right), dy = Math.Max(Math.Max(r.Y - p.Y, 0), p.Y - r.Bottom);
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>Distance au contour d'un rectangle (la face d'une vue ne capture pas ce qu'elle contient).</summary>
    private static double OutlineDistance(Rect2 r, Point2 p)
    {
        if (r.IsEmpty) return double.PositiveInfinity;
        if (!r.Contains(p)) return RectDistance(r, p);
        return Math.Min(Math.Min(p.X - r.X, r.Right - p.X), Math.Min(p.Y - r.Y, r.Bottom - p.Y));
    }

    /// <summary>Sélection par fenêtre (<paramref name="crossing"/> = faux : entités entièrement contenues) ou par capture (vrai : entités touchées).</summary>
    public IReadOnlyList<EntityId> InRect(EntityId folio, Rect2 rect, bool crossing)
    {
        var res = new List<EntityId>();
        foreach (var id in Query(folio, rect))
        {
            if (!IsPickable(id)) continue;
            var b = BoundsIn(folio, id);
            if (crossing ? b.Intersects(rect) : rect.Contains(b)) res.Add(id);
        }
        return res;
    }
}
