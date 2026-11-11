using VoltCAD.Application.Documents;
using VoltCAD.Application.Scene;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Symbols;

namespace VoltCAD.Application.Tools;

public enum SnapKind { None, Grid, Endpoint, Midpoint, Center, Pin }

public readonly record struct SnapResult(Point2 Point, SnapKind Kind);

/// <summary>Accrochage : points d'objets (extrémités, milieux, centres, broches de symboles) puis grille.</summary>
public sealed class Snapper
{
    private readonly ProjectDocument _doc;
    private readonly SceneIndex _index;

    public Snapper(ProjectDocument doc, SceneIndex index) { _doc = doc; _index = index; }

    public bool GridEnabled { get; set; } = true;
    public bool ObjectSnapEnabled { get; set; } = true;

    /// <summary>Distance d'accrochage aux objets, en mm (le rendu la dérive du zoom : ~8 px).</summary>
    public double ObjectTolerance { get; set; } = 2;

    public static Point2 ToGrid(Point2 p, double spacing) =>
        spacing <= 0 ? p : new Point2(Math.Round(p.X / spacing) * spacing, Math.Round(p.Y / spacing) * spacing);

    public SnapResult Snap(Point2 raw, EntityId folio, IEnumerable<EntityId>? exclude = null)
    {
        var f = _doc.Get<Folio>(folio);
        double grid = f?.GridSpacing ?? 0;
        if (ObjectSnapEnabled)
        {
            var skip = exclude?.ToHashSet();
            double tol = ObjectTolerance, best = tol;
            SnapResult? found = null;
            foreach (var id in _index.Query(folio, new Rect2(raw.X - tol, raw.Y - tol, 2 * tol, 2 * tol)))
            {
                if (skip != null && skip.Contains(id)) continue;
                if (_doc.Get(id) is not FolioEntity e) continue;
                foreach (var (pt, kind) in Candidates(e))
                {
                    double d = pt.DistanceTo(raw);
                    if (d < best) { best = d; found = new SnapResult(pt, kind); }
                }
            }
            if (found != null) return found.Value;
        }
        return GridEnabled && grid > 0 ? new SnapResult(ToGrid(raw, grid), SnapKind.Grid) : new SnapResult(raw, SnapKind.None);
    }

    private IEnumerable<(Point2, SnapKind)> Candidates(FolioEntity e)
    {
        switch (e)
        {
            case GraphicShape { Kind: ShapeKind.Line or ShapeKind.Polyline } s:
                foreach (var p in s.Points) yield return (p, SnapKind.Endpoint);
                for (int i = 1; i < s.Points.Count; i++) yield return (Mid(s.Points[i - 1], s.Points[i]), SnapKind.Midpoint);
                break;
            case GraphicShape { Kind: ShapeKind.Rect } s when s.Points.Count == 2:
                var r = Rect2.FromPoints(s.Points[0], s.Points[1]);
                yield return (new Point2(r.X, r.Y), SnapKind.Endpoint);
                yield return (new Point2(r.Right, r.Y), SnapKind.Endpoint);
                yield return (new Point2(r.Right, r.Bottom), SnapKind.Endpoint);
                yield return (new Point2(r.X, r.Bottom), SnapKind.Endpoint);
                yield return (r.Center, SnapKind.Center);
                break;
            case GraphicShape { Kind: ShapeKind.Circle or ShapeKind.Arc } s when s.Points.Count == 1:
                yield return (s.Points[0], SnapKind.Center);
                break;
            case Wire w:
                yield return (w.Points[0], SnapKind.Endpoint);
                yield return (w.Points[^1], SnapKind.Endpoint);
                break;
            case TextItem t:
                yield return (t.Position, SnapKind.Endpoint);
                break;
            case SymbolInstance i:
                var def = _index.Catalog.Find(i.SymbolKey);
                yield return (i.Position, SnapKind.Center);
                if (def != null)
                    foreach (var pin in def.ConnectionPoints) yield return (i.Transform.Apply(pin.Position), SnapKind.Pin);
                break;
        }
    }

    private static Point2 Mid(Point2 a, Point2 b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
}
