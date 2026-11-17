using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Application.Layout;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Application.Tools;

/// <summary>
/// Sélection : clic (Maj = ajout/retrait), rectangle (gauche→droite = fenêtre, droite→gauche = capture),
/// glisser pour déplacer en une seule étape d'annulation.
/// </summary>
public sealed class SelectTool : Tool
{
    private enum State { Idle, Pending, Moving, Marquee }

    private State _state;
    private Point2 _origin, _cur;
    private Vector2 _delta;
    private List<Wire> _rubber = new();

    public SelectTool(ToolContext c) : base(c) { }
    public override string Id => "select";
    public override string Name => "Sélection";

    public override void PointerDown(PointerInfo p)
    {
        var hit = C.Index.HitTest(C.FolioId, p.World, C.PickToleranceMm);
        _origin = _cur = p.World;
        _delta = default;
        if (hit is { } id)
        {
            if (p.Shift) C.Selection.Toggle(id);
            else if (!C.Selection.Contains(id)) C.Selection.Set(new[] { id });
            _state = C.Selection.Contains(id) ? State.Pending : State.Idle;
        }
        else
        {
            if (!p.Shift) C.Selection.Clear();
            _state = State.Marquee;
        }
        C.Invalidate();
    }

    public override void PointerMove(PointerInfo p)
    {
        _cur = p.World;
        switch (_state)
        {
            case State.Pending when _origin.DistanceTo(_cur) > 3 / Math.Max(C.Zoom, 1e-6):
                _state = State.Moving;
                goto case State.Moving;
            case State.Moving:
                var ex = C.Selection.Ids;
                var a = C.Snapper.Snap(_origin, C.FolioId, ex).Point;
                var b = C.Snapper.Snap(_cur, C.FolioId, ex).Point;
                _delta = Ortho(default, new Point2(b.X - a.X, b.Y - a.Y), p.Shift) is var d ? new Vector2(d.X, d.Y) : default;
                _rubber = RubberBand(_delta);
                C.Invalidate();
                break;
            case State.Marquee:
                C.Invalidate();
                break;
        }
    }

    public override void PointerUp(PointerInfo p)
    {
        var st = _state;
        _state = State.Idle;
        if (st == State.Moving && (_delta.X != 0 || _delta.Y != 0))
        {
            var rubber = RubberBand(_delta);      // avant toute écriture : les broches sont lues à leur position d'origine
            using var tx = C.Doc.Begin("Déplacer");
            foreach (var id in C.Selection.Ids.ToList())
                if (C.Doc.Get(id) is FolioEntity e && e.FolioId == C.FolioId) tx.Update(e.Translate(_delta));
            MoveLayout(_delta);
            foreach (var w in rubber) tx.Update(w);
            tx.Commit();
        }
        else if (st == State.Marquee)
        {
            var r = Rect2.FromPoints(_origin, p.World);
            if (r.Width > 1 / Math.Max(C.Zoom, 1e-6) || r.Height > 1 / Math.Max(C.Zoom, 1e-6))
            {
                bool crossing = p.World.X < _origin.X;
                var ids = C.Index.InRect(C.FolioId, r, crossing);
                if (p.Shift) C.Selection.Add(ids); else C.Selection.Set(ids);
            }
        }
        _delta = default;
        _rubber = new();
        C.Invalidate();
    }

    public override void Cancel()
    {
        if (_state == State.Idle) C.Selection.Clear();
        _state = State.Idle;
        _delta = default;
        _rubber = new();
        C.Invalidate();
    }

    // ---------- implantation d'armoire ----------

    /// <summary>
    /// Éléments et cotes d'implantation sélectionnés : le déplacement papier est converti en mm de face (× n, échelle de la vue qui
    /// porte la zone) ; chaque échelle donne un déplacement de <see cref="LayoutCommands"/> (fusionné dans la transaction courante).
    /// Éléments et cotes dont la vue est aussi sélectionnée : ignorés (la translation de la vue les déplace déjà à l'écran ; un geste = un déplacement).
    /// </summary>
    private void MoveLayout(Vector2 paper)
    {
        if (C.Layout == null) return;
        var byScale = new SortedDictionary<int, List<EntityId>>();
        foreach (var id in C.Selection.Ids)
        {
            if (C.Doc.Get(id) is not (LayoutItem or LayoutDimension) || C.Index.LayoutViewOf(C.FolioId, id) is not { } view) continue;
            if (C.Selection.Contains(view.Id)) continue;   // la vue sélectionnée se translate (papier) : son contenu suit, les mm de face ne changent pas
            if (!byScale.TryGetValue(view.ScaleDenominator, out var list)) byScale[view.ScaleDenominator] = list = new List<EntityId>();
            list.Add(id);
        }
        foreach (var (n, ids) in byScale) C.Layout.Move(ids, new Vector2(paper.X * n, paper.Y * n), reattach: true);
    }

    // ---------- retenue de câblage ----------

    /// <summary>
    /// Fils non sélectionnés dont une extrémité est posée sur une broche d'un symbole sélectionné : l'extrémité suit le symbole
    /// (<paramref name="d"/>), et un coude est inséré là où le segment adjacent cesserait d'être orthogonal.
    /// </summary>
    private List<Wire> RubberBand(Vector2 d)
    {
        var result = new List<Wire>();
        if (d.X == 0 && d.Y == 0) return result;
        var pins = new List<Point2>();
        foreach (var id in C.Selection.Ids)
        {
            if (C.Doc.Get(id) is not SymbolInstance s || s.FolioId != C.FolioId || C.Index.Catalog.Find(s.SymbolKey) is not { } def) continue;
            var tf = s.Transform;
            foreach (var cp in def.ConnectionPoints) pins.Add(tf.Apply(cp.Position));
        }
        const double tol = Point2.Tolerance;
        var seen = new HashSet<EntityId>();
        foreach (var pin in pins)
        {
            foreach (var id in C.Index.Query(C.FolioId, new Rect2(pin.X - tol, pin.Y - tol, 2 * tol, 2 * tol)))
            {
                if (C.Selection.Contains(id) || !seen.Add(id) || C.Doc.Get(id) is not Wire w || w.Points.Count < 2) continue;
                bool first = pins.Any(q => q.Near(w.Points[0], tol)), last = pins.Any(q => q.Near(w.Points[^1], tol));
                if (!first && !last) continue;
                if (Reroute(w, first, last, d) is { } moved) result.Add(moved);
            }
        }
        return result;
    }

    private static Wire? Reroute(Wire w, bool moveFirst, bool moveLast, Vector2 d)
    {
        var old = w.Points;
        int n = old.Count;
        var pts = new List<Point2>(n + 2);
        for (int i = 0; i < n; i++)
        {
            bool moved = (i == 0 && moveFirst) || (i == n - 1 && moveLast);
            var cur = moved ? old[i] + d : old[i];
            if (i > 0)
            {
                var prev = pts[^1];
                bool prevMoved = (i == 1 && moveFirst) || (i - 1 == n - 1 && moveLast);
                bool ortho = Math.Abs(prev.X - cur.X) < Point2.Tolerance || Math.Abs(prev.Y - cur.Y) < Point2.Tolerance;
                if (!ortho && prevMoved != moved)
                {
                    // Le coude garde l'orientation d'origine du segment côté point fixe et rejoint l'extrémité mobile par la perpendiculaire.
                    bool wasHorizontal = Math.Abs(old[i - 1].Y - old[i].Y) < Point2.Tolerance;
                    var fixedPt = moved ? prev : cur;
                    var movedPt = moved ? cur : prev;
                    pts.Add(wasHorizontal ? new Point2(movedPt.X, fixedPt.Y) : new Point2(fixedPt.X, movedPt.Y));
                }
            }
            pts.Add(cur);
        }
        var clean = new List<Point2>(pts.Count);
        foreach (var p in pts)
            if (clean.Count == 0 || !clean[^1].Near(p)) clean.Add(p);
        return clean.Count < 2 ? null : w with { Points = new ValueList<Point2>(clean) };
    }

    public override Rect2? Marquee => _state == State.Marquee ? Rect2.FromPoints(_origin, _cur) : null;
    public override bool MarqueeCrossing => _cur.X < _origin.X;

    public override IReadOnlyList<PreviewShape> Preview
    {
        get
        {
            if (_state != State.Moving) return Array.Empty<PreviewShape>();
            var list = new List<PreviewShape>();
            foreach (var id in C.Selection.Ids)
            {
                if (C.Doc.Get(id) is LayoutItem or LayoutDimension)
                {
                    if (C.Index.LayoutViewOf(C.FolioId, id) is { } owner && C.Selection.Contains(owner.Id)) continue;
                    var lb = C.Index.BoundsIn(C.FolioId, id);
                    if (!lb.IsEmpty) list.Add(new PreviewShape(ShapeKind.Rect, ValueList.Of(new Point2(lb.X + _delta.X, lb.Y + _delta.Y), new Point2(lb.Right + _delta.X, lb.Bottom + _delta.Y)), Dashed: true));
                    continue;
                }
                if (C.Doc.Get(id) is not FolioEntity e) continue;
                switch (e)
                {
                    case GraphicShape s:
                        var m = (GraphicShape)s.Translate(_delta);
                        list.Add(new PreviewShape(m.Kind, m.Points, m.Radius, m.StartAngle, m.SweepAngle, Dashed: true));
                        break;
                    case Wire w:
                        list.Add(new PreviewShape(ShapeKind.Polyline, ((Wire)w.Translate(_delta)).Points, Dashed: true));
                        break;
                    default:
                        var b = C.Index.BoundsOf(id);
                        if (!b.IsEmpty) list.Add(new PreviewShape(ShapeKind.Rect, ValueList.Of(new Point2(b.X + _delta.X, b.Y + _delta.Y), new Point2(b.Right + _delta.X, b.Bottom + _delta.Y)), Dashed: true));
                        break;
                }
            }
            foreach (var w in _rubber) list.Add(new PreviewShape(ShapeKind.Polyline, w.Points, Dashed: true));
            return list;
        }
    }
}
