using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Domain;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Tools;

public enum SnapKind { None, Grid, Endpoint, Midpoint, Center, Pin }

public readonly record struct SnapResult(Point2 Point, SnapKind Kind);

/// <summary>Usage du point accroché : l'accrochage à la grille se règle séparément pour le matériel (symboles) et les textes (P23).</summary>
public enum SnapFor { Wire, Symbol, Text }

/// <summary>Accrochage : points d'objets (extrémités, milieux, centres, broches de symboles) puis grille.</summary>
public sealed class Snapper
{
    private readonly ProjectDocument _doc;
    private readonly SceneIndex _index;

    public Snapper(ProjectDocument doc, SceneIndex index) { _doc = doc; _index = index; }

    public bool GridEnabled { get; set; } = true;
    public bool ObjectSnapEnabled { get; set; } = true;

    /// <summary>Accrochage à la grille du matériel (pose et déplacement de symboles) ; sans effet si <see cref="GridEnabled"/> est faux. Les broches restent accrochées.</summary>
    public bool SymbolGridEnabled { get; set; } = true;

    /// <summary>Accrochage à la grille des textes ; sans effet si <see cref="GridEnabled"/> est faux.</summary>
    public bool TextGridEnabled { get; set; } = true;

    /// <summary>Pose de symboles : accrochage au milieu des colonnes et des rangées du cadre du folio, à moins d'un pas de grille (faux par défaut).</summary>
    public bool FrameSnapEnabled { get; set; }

    /// <summary>Pas de grille proposés par <c>Maj+G</c>, en mm.</summary>
    public static readonly IReadOnlyList<double> GridSteps = new[] { 1, 2.5, 5, 10 };

    /// <summary>Pas suivant de <see cref="GridSteps"/> (cycle) ; un pas hors liste passe au premier pas supérieur.</summary>
    public static double NextGridStep(double current) =>
        GridSteps.FirstOrDefault(s => s > current + 1e-9) is var n && n > 0 ? n : GridSteps[0];

    /// <summary>Milieux de colonnes et de rangées du cadre les plus proches, s'ils sont à moins de <paramref name="reach"/> mm (sinon la coordonnée reçue).</summary>
    public static Point2 ToFrameMiddles(Point2 p, Point2 raw, FolioFrame fr, double reach)
    {
        double x = p.X, y = p.Y;
        int col = (int)Math.Floor((raw.X - FolioFrame.InnerMargin) / fr.ColumnWidth) + 1;
        if (col >= 1 && col <= fr.Columns && Math.Abs(raw.X - (fr.ColumnX(col) + (fr.ColumnWidth / 2))) <= reach) x = fr.ColumnX(col) + (fr.ColumnWidth / 2);
        int row = (int)Math.Floor((raw.Y - FolioFrame.InnerMargin) / fr.RowHeight) + 1;
        if (row >= 1 && row <= fr.Rows && Math.Abs(raw.Y - (fr.RowY(row) + (fr.RowHeight / 2))) <= reach) y = fr.RowY(row) + (fr.RowHeight / 2);
        return new Point2(x, y);
    }

    private bool GridFor(SnapFor purpose) => GridEnabled && purpose switch { SnapFor.Symbol => SymbolGridEnabled, SnapFor.Text => TextGridEnabled, _ => true };

    /// <summary>Distance d'accrochage aux objets, en mm (le rendu la dérive du zoom : ~8 px).</summary>
    public double ObjectTolerance { get; set; } = 2;

    public static Point2 ToGrid(Point2 p, double spacing) =>
        spacing <= 0 ? p : new Point2(Math.Round(p.X / spacing) * spacing, Math.Round(p.Y / spacing) * spacing);

    /// <summary>Le cartouche n'est pas une zone de dessin : les points accrochés en sont repoussés (vrai par défaut).</summary>
    public bool KeepOutEnabled { get; set; } = true;

    /// <summary>Cadre intérieur et cartouche du folio (nul : folio inconnu ou exclusion désactivée).</summary>
    public (Rect2 Inner, Rect2 TitleBlock)? Zone(EntityId folio)
    {
        if (!KeepOutEnabled || _doc.Get<Folio>(folio) is not { } f) return null;
        return DrawingZone.Of(f, TitleBlocks.Resolve(_doc.Info, f, _doc.All<TitleBlockDefinition>().ToList()));
    }

    /// <summary>Déplacement qui sort <paramref name="box"/> du cartouche (multiple de la grille).</summary>
    public Vector2 PushOut(EntityId folio, Rect2 box)
    {
        if (Zone(folio) is not { } z) return default;
        return DrawingZone.Push(box, z.Inner, z.TitleBlock, _doc.Get<Folio>(folio)?.GridSpacing ?? 0, clampToInner: false);
    }

    public SnapResult Snap(Point2 raw, EntityId folio, IEnumerable<EntityId>? exclude = null, SnapFor purpose = SnapFor.Wire)
    {
        var r = SnapCore(raw, folio, exclude, purpose);
        if (Zone(folio) is not { } z) return r;
        var p = DrawingZone.Constrain(r.Point, z.Inner, z.TitleBlock, _doc.Get<Folio>(folio)?.GridSpacing ?? 0, clampToInner: false);
        return p == r.Point ? r : new SnapResult(p, r.Kind == SnapKind.None ? SnapKind.None : SnapKind.Grid);
    }

    private SnapResult SnapCore(Point2 raw, EntityId folio, IEnumerable<EntityId>? exclude, SnapFor purpose)
    {
        var f = _doc.Get<Folio>(folio);
        double grid = f?.GridSpacing ?? 0;
        if (ObjectSnapEnabled)
        {
            var skip = exclude?.ToHashSet();
            double tol = ObjectTolerance, best = tol, bestPin = tol;
            SnapResult? found = null, foundPin = null;
            foreach (var id in _index.Query(folio, new Rect2(raw.X - tol, raw.Y - tol, 2 * tol, 2 * tol)))
            {
                if (skip != null && skip.Contains(id)) continue;
                if (_doc.Get(id) is not FolioEntity e) continue;
                foreach (var (pt, kind) in Candidates(e))
                {
                    double d = pt.DistanceTo(raw);
                    if (d < best) { best = d; found = new SnapResult(pt, kind); }
                    if (kind == SnapKind.Pin && d < bestPin) { bestPin = d; foundPin = new SnapResult(pt, kind); }
                }
            }
            // une broche à portée l'emporte sur tout autre point d'objet, même plus proche (P23)
            if (foundPin != null) return foundPin.Value;
            if (found != null) return found.Value;
        }
        if (purpose == SnapFor.Symbol && FrameSnapEnabled && f != null)
        {
            var basePoint = GridFor(purpose) && grid > 0 ? ToGrid(raw, grid) : raw;
            var framed = ToFrameMiddles(basePoint, raw, FolioFrame.Of(f), Math.Max(grid, ObjectTolerance));
            if (framed != basePoint || GridFor(purpose) && grid > 0) return new SnapResult(framed, SnapKind.Grid);
        }
        return GridFor(purpose) && grid > 0 ? new SnapResult(ToGrid(raw, grid), SnapKind.Grid) : new SnapResult(raw, SnapKind.None);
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
