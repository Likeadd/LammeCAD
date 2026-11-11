using VoltCAD.Application.Documents;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Symbols;

namespace VoltCAD.Application.Scene;

/// <summary>
/// Index spatial par folio (quadtree), maintenu de façon incrémentale à partir des <see cref="ProjectDocument.Changed"/>.
/// Sert au hit-testing, à la sélection par fenêtre et à l'accrochage.
/// </summary>
public sealed class SceneIndex : IDisposable
{
    private const double Margin = 100;
    private readonly ProjectDocument _doc;
    private ISymbolCatalog _catalog;
    private readonly Dictionary<EntityId, QuadTree<EntityId>> _trees = new();
    private readonly Dictionary<EntityId, EntityId> _folioOf = new();

    public SceneIndex(ProjectDocument doc, ISymbolCatalog catalog)
    {
        _doc = doc;
        _catalog = catalog;
        Rebuild();
        doc.Changed += OnChanged;
    }

    public ISymbolCatalog Catalog => _catalog;

    /// <summary>Change la bibliothèque (les boîtes des symboles sont recalculées).</summary>
    public void SetCatalog(ISymbolCatalog catalog) { _catalog = catalog; Rebuild(); }

    public void Dispose() => _doc.Changed -= OnChanged;

    private static Rect2 TreeBounds(Folio f) => new(-Margin, -Margin, f.Width + (2 * Margin), f.Height + (2 * Margin));

    private void Rebuild()
    {
        _trees.Clear();
        _folioOf.Clear();
        foreach (var f in _doc.Folios) _trees[f.Id] = new QuadTree<EntityId>(TreeBounds(f));
        foreach (var f in _doc.Folios)
            foreach (var e in _doc.EntitiesOf(f.Id)) Put(e);
    }

    private void Put(FolioEntity e)
    {
        if (!_trees.TryGetValue(e.FolioId, out var t)) return;
        _folioOf[e.Id] = e.FolioId;
        var b = EntityGeometry.Bounds(e, _catalog);
        if (!b.IsEmpty) t.Insert(e.Id, b); else t.Remove(e.Id);
    }

    private void OnChanged(object? sender, DocumentChangedEventArgs ev)
    {
        if (ev.Kind == ChangeKind.Load) { Rebuild(); return; }
        foreach (var c in ev.Effective.Changes)
        {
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
    }

    public Rect2 BoundsOf(EntityId id) =>
        _folioOf.TryGetValue(id, out var f) && _trees.TryGetValue(f, out var t) ? t.RectOf(id) ?? Rect2.Empty : Rect2.Empty;

    /// <summary>Entités du folio dont la boîte rencontre la zone.</summary>
    public IEnumerable<EntityId> Query(EntityId folio, Rect2 area) =>
        _trees.TryGetValue(folio, out var t) ? t.Query(area) : Enumerable.Empty<EntityId>();

    /// <summary>Entité la plus proche du point dans la tolérance (mm) ; à distance égale, la plus haute en Z.</summary>
    public EntityId? HitTest(EntityId folio, Point2 p, double tolerance)
    {
        EntityId? best = null;
        double bestD = double.MaxValue;
        int bestZ = int.MinValue;
        foreach (var id in Query(folio, new Rect2(p.X - tolerance, p.Y - tolerance, 2 * tolerance, 2 * tolerance)))
        {
            if (_doc.Get(id) is not FolioEntity e) continue;
            double d = EntityGeometry.Distance(e, p, _catalog);
            if (d > tolerance) continue;
            if (d < bestD - 1e-9 || (Math.Abs(d - bestD) <= 1e-9 && e.ZOrder > bestZ))
            {
                best = id; bestD = d; bestZ = e.ZOrder;
            }
        }
        return best;
    }

    /// <summary>Sélection par fenêtre (<paramref name="crossing"/> = faux : entités entièrement contenues) ou par capture (vrai : entités touchées).</summary>
    public IReadOnlyList<EntityId> InRect(EntityId folio, Rect2 rect, bool crossing)
    {
        var res = new List<EntityId>();
        foreach (var id in Query(folio, rect))
        {
            var b = BoundsOf(id);
            if (crossing ? b.Intersects(rect) : rect.Contains(b)) res.Add(id);
        }
        return res;
    }
}
