using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Application.Layout;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Tools;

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
    private Point2 _anchor;
    private SnapFor _purpose;
    private bool _shown;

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
