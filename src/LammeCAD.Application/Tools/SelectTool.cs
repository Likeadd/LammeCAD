using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Application.Layout;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Tools;

/// <summary>
/// Sélection : clic (Maj = ajout/retrait), rectangle (gauche→droite = fenêtre, droite→gauche = capture),
/// glisser pour déplacer en une seule étape d'annulation. Un clic sur une broche libre démarre un fil : le clic suivant (broche, fil ou point)
/// le termine par un tracé orthogonal qui contourne les symboles (<see cref="OrthoRouter"/>) ; Échap l'abandonne. Pendant un déplacement,
/// des guides en pointillés montrent les broches alignées sur celles d'autres symboles.
/// </summary>
public sealed class SelectTool : Tool
{
    private enum State { Idle, Pending, Moving, Marquee, PinWire }

    private State _state;
    private Point2 _origin, _cur;
    private Vector2 _delta;
    private List<Wire> _rubber = new();
    private Point2 _anchor;
    private SnapFor _purpose;
    private bool _shown;
    private Point2 _pinStart;
    private IReadOnlyList<Point2> _route = Array.Empty<Point2>();

    public SelectTool(ToolContext c) : base(c) { }
    public override string Id => "select";
    public override string Name => "Sélection";

    public override void PointerDown(PointerInfo p)
    {
        if (_state == State.PinWire) { FinishPinWire(p.World); return; }
        if (!p.Shift && !p.Ctrl && FreePinAt(p.World) is { } pin)
        {
            _state = State.PinWire;
            _pinStart = pin;
            _route = new[] { pin };
            C.Invalidate();
            return;
        }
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
            case State.PinWire:
                _route = RouteTo(C.Snapper.Snap(p.World, C.FolioId).Point);
                C.Invalidate();
                break;
            case State.Pending when _origin.DistanceTo(_cur) > 3 / Math.Max(C.Zoom, 1e-6):
                _state = State.Moving;
                // invariants du geste (document et sélection inchangés jusqu'au relâchement) : calculés une fois
                _purpose = MovePurpose();
                _anchor = C.Snapper.Snap(_origin, C.FolioId, C.Selection.Ids, _purpose).Point;
                _shown = false;
                goto case State.Moving;
            case State.Moving:
                var b = C.Snapper.Snap(_cur, C.FolioId, C.Selection.Ids, _purpose).Point;
                var delta = Ortho(default, new Point2(b.X - _anchor.X, b.Y - _anchor.Y), p.Shift) is var d ? new Vector2(d.X, d.Y) : default;
                delta = KeepOut(delta);
                // déplacement accroché à la grille : la plupart des mouvements de souris ne changent pas le décalage, ni retenue ni repaint
                if (_shown && delta == _delta) break;
                _delta = delta;
                _rubber = RubberBand(_delta);
                _shown = true;
                C.Invalidate();
                break;
            case State.Marquee:
                C.Invalidate();
                break;
        }
    }

    /// <summary>Le déplacement ne fait entrer aucun symbole de la sélection dans le cartouche.</summary>
    private Vector2 KeepOut(Vector2 delta)
    {
        var box = Rect2.Empty;
        foreach (var id in C.Selection.Ids)
            if (C.Doc.Get(id) is SymbolInstance s && s.FolioId == C.FolioId)
            {
                var b = EntityGeometry.SymbolBounds(s, C.Index.Catalog);
                b = new Rect2(b.X + delta.X, b.Y + delta.Y, b.Width, b.Height);
                box = box.IsEmpty ? b : box.Union(b);
            }
        if (box.IsEmpty) return delta;
        var push = C.Snapper.PushOut(C.FolioId, box);
        return new Vector2(delta.X + push.X, delta.Y + push.Y);
    }

    /// <summary>Grille du matériel si la sélection contient un symbole, des textes si elle n'en contient que, sinon celle des fils (P23).</summary>
    private SnapFor MovePurpose()
    {
        var items = C.Selection.Ids.Select(C.Doc.Get).ToList();
        return items.Any(e => e is SymbolInstance) ? SnapFor.Symbol : items.Count > 0 && items.All(e => e is TextItem) ? SnapFor.Text : SnapFor.Wire;
    }

    public override void PointerUp(PointerInfo p)
    {
        if (_state == State.PinWire) return;   // le fil se termine au clic suivant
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
        if (_state == State.PinWire) { _state = State.Idle; _route = Array.Empty<Point2>(); C.Invalidate(); return; }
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
    /// (<paramref name="d"/>) par <see cref="WireRubberBand"/>.
    /// </summary>
    private List<Wire> RubberBand(Vector2 d)
    {
        if (d.X == 0 && d.Y == 0) return new List<Wire>();
        var pins = new List<Point2>();
        foreach (var id in C.Selection.Ids)
        {
            if (C.Doc.Get(id) is not SymbolInstance s || s.FolioId != C.FolioId || C.Index.Catalog.Find(s.SymbolKey) is not { } def) continue;
            var tf = s.Transform;
            foreach (var cp in def.ConnectionPoints) pins.Add(tf.Apply(cp.Position));
        }
        return WireRubberBand.Compute(C.Doc, C.Index, C.FolioId, C.Selection.Ids, pins, p => p + d).Moved.ToList();
    }

    // ---------- fil depuis une broche ----------

    /// <summary>Broche de symbole sous le pointeur (à portée d'accrochage) à laquelle aucun fil n'aboutit, ou nul.</summary>
    internal Point2? FreePinAt(Point2 raw)
    {
        if (!C.Snapper.ObjectSnapEnabled) return null;
        var s = C.Snapper.Snap(raw, C.FolioId);
        if (s.Kind != SnapKind.Pin || s.Point.DistanceTo(raw) > Math.Min(C.PickToleranceMm, C.Snapper.ObjectTolerance)) return null;
        var t = Point2.Tolerance;
        foreach (var id in C.Index.Query(C.FolioId, new Rect2(s.Point.X - t, s.Point.Y - t, 2 * t, 2 * t)))
            if (C.Doc.Get(id) is Wire w)
                for (int i = 1; i < w.Points.Count; i++)
                    if (EntityGeometry.SegDistance(s.Point, w.Points[i - 1], w.Points[i]) <= t) return null;
        return s.Point;
    }

    /// <summary>Tracé orthogonal de la broche de départ à <paramref name="end"/>, en contournant les corps des symboles du folio.</summary>
    private IReadOnlyList<Point2> RouteTo(Point2 end)
    {
        var obstacles = C.Doc.EntitiesOf(C.FolioId).OfType<SymbolInstance>()
            .Select(s => EntityGeometry.SymbolBounds(s, C.Index.Catalog)).Where(b => !b.IsEmpty).ToList();
        return OrthoRouter.Route(_pinStart, end, obstacles, C.Doc.Get<Folio>(C.FolioId)?.GridSpacing ?? 5).Points;
    }

    private void FinishPinWire(Point2 raw)
    {
        var end = C.Snapper.Snap(raw, C.FolioId).Point;
        _state = State.Idle;
        var route = RouteTo(end);
        _route = Array.Empty<Point2>();
        if (route.Count >= 2) new WireTool(C).CommitRoute(route);
        C.Invalidate();
    }

    // ---------- guides d'alignement ----------

    private IEnumerable<PreviewShape> Guides()
    {
        var moved = new List<Point2>();
        var fixedPins = new List<Point2>();
        foreach (var s in C.Doc.EntitiesOf(C.FolioId).OfType<SymbolInstance>())
        {
            if (C.Index.Catalog.Find(s.SymbolKey) is not { } def) continue;
            bool sel = C.Selection.Contains(s.Id);
            foreach (var cp in def.ConnectionPoints)
            {
                var pt = s.Transform.Apply(cp.Position);
                if (sel) moved.Add(pt + _delta); else fixedPins.Add(pt);
            }
        }
        return AlignmentGuides.Between(moved, fixedPins);
    }

    public override Rect2? Marquee => _state == State.Marquee ? Rect2.FromPoints(_origin, _cur) : null;
    public override bool MarqueeCrossing => _cur.X < _origin.X;

    public override IReadOnlyList<PreviewShape> Preview
    {
        get
        {
            if (_state == State.PinWire)
                return _route.Count >= 2 ? new[] { new PreviewShape(ShapeKind.Polyline, new ValueList<Point2>(_route)) } : Array.Empty<PreviewShape>();
            if (_state != State.Moving) return Array.Empty<PreviewShape>();
            var list = new List<PreviewShape>();
            list.AddRange(Guides());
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

/// <summary>Guides d'alignement : lignes en pointillés entre une broche en mouvement et la broche fixe alignée la plus proche (même X ou même Y).</summary>
public static class AlignmentGuides
{
    /// <summary>Couleur des guides (magenta, distinct de l'aperçu bleu).</summary>
    public const uint Color = 0xFFD6338A;

    /// <summary>Au plus 64 broches en mouvement (au-delà, aucun guide : un grand déplacement n'en a pas besoin).</summary>
    public static IReadOnlyList<PreviewShape> Between(IReadOnlyList<Point2> moving, IReadOnlyList<Point2> fixedPins)
    {
        var list = new List<PreviewShape>();
        if (moving.Count == 0 || moving.Count > 64) return list;
        var shown = new HashSet<(double, double, double, double)>();
        foreach (var m in moving)
        {
            Point2? bx = null, by = null;
            foreach (var f in fixedPins)
            {
                if (f.Near(m)) continue;
                if (Math.Abs(f.X - m.X) < 0.01 && (bx is not { } x || Math.Abs(f.Y - m.Y) < Math.Abs(x.Y - m.Y))) bx = f;
                if (Math.Abs(f.Y - m.Y) < 0.01 && (by is not { } y || Math.Abs(f.X - m.X) < Math.Abs(y.X - m.X))) by = f;
            }
            foreach (var g in new[] { bx, by })
                if (g is { } q && shown.Add((q.X, q.Y, m.X, m.Y)))
                    list.Add(new PreviewShape(ShapeKind.Line, ValueList.Of(q, m), Dashed: true, Color: Color));
        }
        return list;
    }
}
