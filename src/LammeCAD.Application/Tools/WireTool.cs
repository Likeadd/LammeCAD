using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Tools;

/// <summary>
/// Fil orthogonal : le curseur produit un coude en L (horizontal d'abord, vertical d'abord avec Ctrl), chaque clic fixe coude + point.
/// Un clic sur une broche, une extrémité ou le corps d'un autre fil termine (jonction : le fil existant n'est pas coupé,
/// le moteur de potentiels calcule la connexion). Entrée termine, Échap annule.
/// </summary>
public class WireTool : Tool
{
    private readonly List<Point2> _pts = new();
    private Point2 _cur;
    private bool _vFirst;

    public WireTool(ToolContext c) : base(c) { }
    public override string Id => "draw.wire";
    public override string Name => "Fil";

    /// <summary>Tracé terminé (points normalisés, ≥ 2) : l'outil de fil simple crée un fil, l'outil multi-fils (P23) un jeu de conducteurs parallèles.</summary>
    protected virtual void CommitPath(IReadOnlyList<Point2> pts)
    {
        var cls = C.CurrentWireClass.Length > 0 ? C.CurrentWireClass : InheritedClass(pts[0], pts[^1]);
        var color = C.DefaultWireColor;
        if (color.Length == 0 && C.WireClassColor?.Invoke(cls) is { Length: > 0 } classColor) color = classColor;
        Commit("Fil", new Wire { Id = EntityId.New(), FolioId = C.FolioId, ZOrder = C.NextZ(), Layer = C.CurrentLayer, Points = new ValueList<Point2>(pts), Color = color, Class = cls });
    }

    /// <summary>Formes d'aperçu du chemin en cours (un trait ici ; plusieurs pour l'outil multi-fils).</summary>
    protected virtual IReadOnlyList<PreviewShape> PreviewOf(IReadOnlyList<Point2> path) =>
        new[] { new PreviewShape(ShapeKind.Polyline, new ValueList<Point2>(path)) };

    /// <summary>Point accroché et indicateur « ce point se connecte à quelque chose » (broche ou fil).</summary>
    private (Point2 Pt, bool Connects) Resolve(PointerInfo p)
    {
        var s = Snap(p);
        if (s.Kind == SnapKind.Pin) return (s.Point, true);
        if (C.Snapper.ObjectSnapEnabled)
        {
            if (WireAt(s.Point, Point2.Tolerance) != null) return (s.Point, true);
            if (s.Kind is SnapKind.Grid or SnapKind.None && WireAt(p.World, C.Snapper.ObjectTolerance) is { } q)
            {
                CurrentSnap = new SnapResult(q, SnapKind.Midpoint);
                return (q, true);
            }
        }
        return (s.Point, false);
    }

    /// <summary>Point du fil le plus proche de <paramref name="raw"/> si un fil du folio passe à moins de <paramref name="tol"/>.</summary>
    private Point2? WireAt(Point2 raw, double tol)
    {
        Point2? best = null;
        double bestD = tol;
        foreach (var id in C.Index.Query(C.FolioId, new Rect2(raw.X - tol, raw.Y - tol, 2 * tol, 2 * tol)))
        {
            if (C.Doc.Get(id) is not Wire w) continue;
            for (int i = 1; i < w.Points.Count; i++)
            {
                Point2 a = w.Points[i - 1], b = w.Points[i];
                double d = EntityGeometry.SegDistance(raw, a, b);
                if (d > bestD) continue;
                bestD = d;
                best = Math.Abs(a.X - b.X) < Point2.Tolerance
                    ? new Point2(a.X, Math.Clamp(raw.Y, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y)))
                    : new Point2(Math.Clamp(raw.X, Math.Min(a.X, b.X), Math.Max(a.X, b.X)), a.Y);
            }
        }
        return best;
    }

    /// <summary>Sommets à ajouter pour aller de <paramref name="a"/> à <paramref name="t"/> en L (vide si identiques).</summary>
    internal static List<Point2> PathTo(Point2 a, Point2 t, bool vFirst)
    {
        bool sameX = Math.Abs(a.X - t.X) < Point2.Tolerance, sameY = Math.Abs(a.Y - t.Y) < Point2.Tolerance;
        if (sameX && sameY) return new();
        if (sameX) return new() { new Point2(a.X, t.Y) };
        if (sameY) return new() { new Point2(t.X, a.Y) };
        return new() { vFirst ? new Point2(a.X, t.Y) : new Point2(t.X, a.Y), t };
    }

    public override void PointerDown(PointerInfo p)
    {
        var (pt, connects) = Resolve(p);
        _vFirst = p.Ctrl;
        if (_pts.Count == 0) { _pts.Add(pt); _cur = pt; C.Invalidate(); return; }
        var path = PathTo(_pts[^1], pt, _vFirst);
        if (path.Count == 0) { Finish(); return; }
        _pts.AddRange(path);
        _cur = pt;
        if (connects) Finish(); else C.Invalidate();
    }

    public override void PointerMove(PointerInfo p)
    {
        _vFirst = p.Ctrl;
        _cur = Resolve(p).Pt;
        if (_pts.Count > 0) C.Invalidate();
    }

    public override void KeyDown(ToolKey key)
    {
        if (key == ToolKey.Enter) Finish();
        else if (key == ToolKey.Escape) { if (_pts.Count == 0) Completed = true; Cancel(); }
    }

    /// <summary>Points sans doublons ni sommets colinéaires ; nul si le fil est de longueur nulle.</summary>
    internal static List<Point2>? Normalize(IEnumerable<Point2> pts)
    {
        var r = new List<Point2>();
        foreach (var p in pts)
        {
            if (r.Count > 0 && r[^1].Near(p)) continue;
            while (r.Count >= 2 && Collinear(r[^2], r[^1], p)) r.RemoveAt(r.Count - 1);
            r.Add(p);
        }
        return r.Count >= 2 ? r : null;
    }

    private static bool Collinear(Point2 a, Point2 b, Point2 c) =>
        (Math.Abs(a.X - b.X) < Point2.Tolerance && Math.Abs(b.X - c.X) < Point2.Tolerance)
        || (Math.Abs(a.Y - b.Y) < Point2.Tolerance && Math.Abs(b.Y - c.Y) < Point2.Tolerance);

    /// <summary>Crée le fil d'un tracé déjà calculé (routage automatique) avec la classe, la couleur et la numérotation habituelles.</summary>
    public void CommitRoute(IEnumerable<Point2> pts)
    {
        _pts.Clear();
        _pts.AddRange(pts);
        Finish();
    }

    public void Finish()
    {
        var pts = Normalize(_pts);
        if (pts != null)
        {
            CommitPath(pts);
            if (C.AutoNumberWires && C.Tagging != null)
            {
                try { C.Tagging.AutoNumberWires(false); }
                catch (FormatException) { /* réglages de numérotation du projet invalides : le fil reste tracé, sans numéro */ }
            }
        }
        Cancel();
    }

    public override void Cancel() { _pts.Clear(); C.Invalidate(); }

    /// <summary>
    /// Classe héritée en mode « automatique » (aucune classe courante) : celle d'un fil classé du folio sur lequel aboutit une extrémité du nouveau
    /// fil (extrémité ou intérieur de segment). Un fil tiré depuis un fil de commande reste un fil de commande, sans rien choisir.
    /// </summary>
    protected string InheritedClass(Point2 a, Point2 b)
    {
        foreach (var w in C.Doc.EntitiesOf(C.FolioId).OfType<Wire>().Where(w => w.Class.Length > 0).OrderBy(w => w.Id.Value))
            for (int k = 1; k < w.Points.Count; k++)
                if (OnSegment(a, w.Points[k - 1], w.Points[k]) || OnSegment(b, w.Points[k - 1], w.Points[k])) return w.Class;
        return "";
    }

    private static bool OnSegment(Point2 p, Point2 s, Point2 e) =>
        p.X >= Math.Min(s.X, e.X) - Point2.Tolerance && p.X <= Math.Max(s.X, e.X) + Point2.Tolerance
        && p.Y >= Math.Min(s.Y, e.Y) - Point2.Tolerance && p.Y <= Math.Max(s.Y, e.Y) + Point2.Tolerance
        && (Math.Abs(s.X - e.X) < Point2.Tolerance || Math.Abs(s.Y - e.Y) < Point2.Tolerance);

    public override IReadOnlyList<PreviewShape> Preview
    {
        get
        {
            if (_pts.Count == 0) return Array.Empty<PreviewShape>();
            var n = Normalize(_pts.Concat(PathTo(_pts[^1], _cur, _vFirst)));
            return n == null ? Array.Empty<PreviewShape>() : PreviewOf(n);
        }
    }
}
