using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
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
            using var tx = C.Doc.Begin("Déplacer");
            foreach (var id in C.Selection.Ids.ToList())
                if (C.Doc.Get(id) is FolioEntity e && e.FolioId == C.FolioId) tx.Update(e.Translate(_delta));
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
        C.Invalidate();
    }

    public override void Cancel()
    {
        if (_state == State.Idle) C.Selection.Clear();
        _state = State.Idle;
        _delta = default;
        C.Invalidate();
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
            return list;
        }
    }
}
