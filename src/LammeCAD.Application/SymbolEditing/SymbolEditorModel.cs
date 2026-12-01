using LammeCAD.Domain;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.SymbolEditing;

public enum SymbolItemKind { Primitive, Pin }

/// <summary>Élément du symbole en cours d'édition : primitive ou broche, par indice dans sa liste.</summary>
public readonly record struct SymbolItemRef(SymbolItemKind Kind, int Index)
{
    public static SymbolItemRef Primitive(int index) => new(SymbolItemKind.Primitive, index);
    public static SymbolItemRef Pin(int index) => new(SymbolItemKind.Pin, index);
}

/// <summary>
/// Modèle d'édition d'un symbole (spec 21 § 1) : symbole immuable courant, sélection et <b>historique dédié</b> par instantanés
/// (chaque opération empile le symbole et la sélection d'avant : annuler/rétablir exacts). Le projet ouvert n'est jamais modifié ici.
/// Les broches sont toujours sur la grille de raccordement de <see cref="PinGrid"/> mm.
/// </summary>
public sealed class SymbolEditorModel
{
    public const int MaxHistory = 200;
    /// <summary>Grille de raccordement des broches (mm).</summary>
    public const double PinGrid = 5;
    /// <summary>Pas d'affichage de la grille (mm).</summary>
    public const double DisplayGrid = 1;
    /// <summary>Pas d'aimantation proposés (mm).</summary>
    public static readonly IReadOnlyList<double> SnapSteps = new[] { 0.5, 1, 2.5, 5 };

    private readonly List<(SymbolDefinition Symbol, IReadOnlyList<SymbolItemRef> Selection)> _undo = new(), _redo = new();
    private SymbolDefinition _symbol;
    private SymbolDefinition _saved;
    private IReadOnlyList<SymbolItemRef> _selection = Array.Empty<SymbolItemRef>();
    private (ValueList<SymbolPrimitive> Primitives, ValueList<ConnectionPoint> Pins)? _clipboard;

    /// <param name="symbol">Symbole de départ (nouveau, copie ou symbole utilisateur).</param>
    /// <param name="originalKey">Clé du symbole utilisateur modifié (nul : nouveau symbole ou copie).</param>
    /// <param name="inheritedPins">Broches héritées d'un symbole livré (copie) : tolérées sur la grille de 2,5 mm tant qu'elles ne bougent pas.</param>
    public SymbolEditorModel(SymbolDefinition symbol, string? originalKey = null, IReadOnlyList<ConnectionPoint>? inheritedPins = null)
    {
        _symbol = _saved = symbol ?? throw new ArgumentNullException(nameof(symbol));
        OriginalKey = originalKey;
        InheritedPins = inheritedPins ?? Array.Empty<ConnectionPoint>();
    }

    public SymbolDefinition Symbol => _symbol;
    public string? OriginalKey { get; private set; }
    public IReadOnlyList<ConnectionPoint> InheritedPins { get; }
    public IReadOnlyList<SymbolItemRef> Selection => _selection;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool HasClipboard => _clipboard != null;
    public bool IsDirty => _symbol != _saved;

    /// <summary>Symbole, sélection ou historique modifié.</summary>
    public event Action? Changed;

    /// <summary>Après un enregistrement : l'état courant devient la référence (<see cref="IsDirty"/> faux) et la clé enregistrée la clé d'origine.</summary>
    public void MarkSaved()
    {
        _saved = _symbol;
        OriginalKey = _symbol.Key;
        Changed?.Invoke();
    }

    // ---------- historique ----------

    private void Commit(SymbolDefinition next, IReadOnlyList<SymbolItemRef>? selection = null)
    {
        if (next == _symbol && selection == null) return;
        _undo.Add((_symbol, _selection));
        if (_undo.Count > MaxHistory) _undo.RemoveAt(0);
        _redo.Clear();
        _symbol = next;
        _selection = Clamp(next, selection ?? _selection);
        Changed?.Invoke();
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        _redo.Add((_symbol, _selection));
        (_symbol, _selection) = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Changed?.Invoke();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        _undo.Add((_symbol, _selection));
        (_symbol, _selection) = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        Changed?.Invoke();
    }

    // ---------- sélection ----------

    private static IReadOnlyList<SymbolItemRef> Clamp(SymbolDefinition s, IEnumerable<SymbolItemRef> items) =>
        items.Where(r => r.Index >= 0 && r.Index < (r.Kind == SymbolItemKind.Primitive ? s.Primitives.Count : s.ConnectionPoints.Count)).Distinct().ToList();

    public void Select(IEnumerable<SymbolItemRef> items, bool add = false)
    {
        var list = add ? _selection.Concat(items) : items;
        _selection = Clamp(_symbol, list);
        Changed?.Invoke();
    }

    /// <summary>Bascule l'élément dans la sélection (Maj+clic).</summary>
    public void Toggle(SymbolItemRef item)
    {
        _selection = _selection.Contains(item) ? _selection.Where(r => r != item).ToList() : Clamp(_symbol, _selection.Append(item));
        Changed?.Invoke();
    }

    public void SelectAll() => Select(AllItems(_symbol));

    public void ClearSelection() => Select(Array.Empty<SymbolItemRef>());

    private static IEnumerable<SymbolItemRef> AllItems(SymbolDefinition s) =>
        Enumerable.Range(0, s.Primitives.Count).Select(SymbolItemRef.Primitive).Concat(Enumerable.Range(0, s.ConnectionPoints.Count).Select(SymbolItemRef.Pin));

    // ---------- ajout, remplacement, suppression ----------

    public void AddPrimitive(SymbolPrimitive p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var next = _symbol with { Primitives = _symbol.Primitives.Add(p) };
        Commit(next, new[] { SymbolItemRef.Primitive(next.Primitives.Count - 1) });
    }

    /// <summary>Ajoute une broche accrochée à la grille de 5 mm (identifiant vide = prochain numéro libre).</summary>
    public void AddPin(ConnectionPoint pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        var id = string.IsNullOrWhiteSpace(pin.Id) ? NextPinId() : pin.Id;
        var placed = pin with { Id = id, Position = SnapPin(pin.Position), Label = pin.Label.Length == 0 && string.IsNullOrWhiteSpace(pin.Id) ? id : pin.Label };
        var next = _symbol with { ConnectionPoints = _symbol.ConnectionPoints.Add(placed) };
        Commit(next, new[] { SymbolItemRef.Pin(next.ConnectionPoints.Count - 1) });
    }

    /// <summary>Plus petit entier positif non utilisé comme identifiant de broche.</summary>
    public string NextPinId() => NextFreeId(_symbol.ConnectionPoints.Select(c => c.Id), 1);

    private static string NextFreeId(IEnumerable<string> used, int from)
    {
        var set = used.ToHashSet(StringComparer.Ordinal);
        for (int i = from; ; i++) if (!set.Contains(i.ToString(System.Globalization.CultureInfo.InvariantCulture))) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public void ReplacePrimitive(int index, SymbolPrimitive p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (index < 0 || index >= _symbol.Primitives.Count) throw new ArgumentOutOfRangeException(nameof(index));
        Commit(_symbol with { Primitives = _symbol.Primitives.SetItem(index, p) });
    }

    /// <summary>Remplace une broche ; sa position est accrochée à la grille de 5 mm.</summary>
    public void ReplacePin(int index, ConnectionPoint pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        if (index < 0 || index >= _symbol.ConnectionPoints.Count) throw new ArgumentOutOfRangeException(nameof(index));
        Commit(_symbol with { ConnectionPoints = _symbol.ConnectionPoints.SetItem(index, pin with { Position = SnapPin(pin.Position) }) });
    }

    public void DeleteSelection()
    {
        if (_selection.Count == 0) return;
        var prims = _selection.Where(r => r.Kind == SymbolItemKind.Primitive).Select(r => r.Index).ToHashSet();
        var pins = _selection.Where(r => r.Kind == SymbolItemKind.Pin).Select(r => r.Index).ToHashSet();
        var removedIds = _symbol.ConnectionPoints.Where((_, i) => pins.Contains(i)).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var links = _symbol.InternalLinks
            .Select(l => l with { Pins = l.Pins.Where(p => !removedIds.Contains(p)).ToValueList() })
            .Where(l => l.Pins.Count >= 2).ToValueList();
        Commit(_symbol with
        {
            Primitives = _symbol.Primitives.Where((_, i) => !prims.Contains(i)).ToValueList(),
            ConnectionPoints = _symbol.ConnectionPoints.Where((_, i) => !pins.Contains(i)).ToValueList(),
            InternalLinks = links,
        }, Array.Empty<SymbolItemRef>());
    }

    /// <summary>Métadonnées (identifiant, noms, catégorie, rôle…) : une étape d'annulation ; dessin et broches inchangés par la fonction attendue.</summary>
    public void SetMetadata(Func<SymbolDefinition, SymbolDefinition> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        Commit(change(_symbol));
    }

    // ---------- transformations ----------

    /// <summary>Pas effectif d'un déplacement de la sélection : 5 mm dès qu'une broche est sélectionnée (elle reste sur la grille de raccordement).</summary>
    public double EffectiveStep(double snap) => _selection.Any(r => r.Kind == SymbolItemKind.Pin) ? Math.Max(PinGrid, RoundUp(snap)) : snap;

    private static double RoundUp(double snap) => Math.Ceiling(snap / PinGrid - 1e-9) * PinGrid;

    /// <summary>Déplace la sélection ; avec une broche sélectionnée, le décalage est accroché à 5 mm.</summary>
    public void MoveSelection(Vector2 delta)
    {
        if (_selection.Count == 0) return;
        if (_selection.Any(r => r.Kind == SymbolItemKind.Pin)) delta = new Vector2(Snap(delta.X, PinGrid), Snap(delta.Y, PinGrid));
        if (delta.X == 0 && delta.Y == 0) return;
        Commit(Transform(p => new Point2(p.X + delta.X, p.Y + delta.Y), a => a, mirror: false));
    }

    /// <summary>Rotation de 90° (sens horaire à l'écran) autour du centre de la sélection accroché à 5 mm.</summary>
    public void RotateSelection()
    {
        if (_selection.Count == 0) return;
        var c = Pivot();
        Commit(Transform(p => new Point2(c.X - (p.Y - c.Y), c.Y + (p.X - c.X)), a => a + 90, mirror: false));
    }

    /// <summary>Miroir horizontal autour de la verticale passant par le centre de la sélection accroché à 5 mm.</summary>
    public void MirrorSelection()
    {
        if (_selection.Count == 0) return;
        var c = Pivot();
        Commit(Transform(p => new Point2(2 * c.X - p.X, p.Y), a => 180 - a, mirror: true));
    }

    private Point2 Pivot()
    {
        var b = SelectionBounds();
        return b.IsEmpty ? Point2.Origin : SnapPin(b.Center);
    }

    private SymbolDefinition Transform(Func<Point2, Point2> f, Func<double, double> angle, bool mirror)
    {
        var prims = _symbol.Primitives;
        var pins = _symbol.ConnectionPoints;
        foreach (var r in _selection)
        {
            if (r.Kind == SymbolItemKind.Primitive)
            {
                var p = prims[r.Index];
                var moved = p with { Points = p.Points.Select(f).ToValueList() };
                if (p.Kind == PrimitiveKind.Arc && angle(0) != 0)
                    moved = moved with { Start = Normalize(angle(p.Start)), Sweep = mirror ? -p.Sweep : p.Sweep };
                prims = prims.SetItem(r.Index, moved);
            }
            else pins = pins.SetItem(r.Index, pins[r.Index] with { Position = SnapPin(f(pins[r.Index].Position)) });
        }
        return _symbol with { Primitives = prims, ConnectionPoints = pins };
    }

    private static double Normalize(double deg) => ((deg % 360) + 360) % 360;

    /// <summary>Le point choisi devient l'origine (point d'insertion) : tout le dessin est translaté ; le point est accroché à 5 mm.</summary>
    public void SetInsertionPoint(Point2 point)
    {
        var p = SnapPin(point);
        if (p == Point2.Origin) return;
        Point2 T(Point2 q) => new(q.X - p.X, q.Y - p.Y);
        Commit(_symbol with
        {
            Primitives = _symbol.Primitives.Select(x => x with { Points = x.Points.Select(T).ToValueList() }).ToValueList(),
            ConnectionPoints = _symbol.ConnectionPoints.Select(c => c with { Position = T(c.Position) }).ToValueList(),
        });
    }

    // ---------- presse-papiers interne ----------

    public void Copy()
    {
        if (_selection.Count == 0) return;
        _clipboard = (
            _selection.Where(r => r.Kind == SymbolItemKind.Primitive).OrderBy(r => r.Index).Select(r => _symbol.Primitives[r.Index]).ToValueList(),
            _selection.Where(r => r.Kind == SymbolItemKind.Pin).OrderBy(r => r.Index).Select(r => _symbol.ConnectionPoints[r.Index]).ToValueList());
        Changed?.Invoke();
    }

    public void Cut()
    {
        Copy();
        DeleteSelection();
    }

    /// <summary>Colle la copie décalée de 5 mm ; une broche dont l'identifiant existe reçoit le prochain numéro libre. Les éléments collés sont sélectionnés.</summary>
    public void Paste()
    {
        if (_clipboard is not { } clip) return;
        var off = new Vector2(PinGrid, PinGrid);
        var prims = _symbol.Primitives;
        var pins = _symbol.ConnectionPoints;
        var selection = new List<SymbolItemRef>();
        foreach (var p in clip.Primitives)
        {
            prims = prims.Add(p with { Points = p.Points.Select(q => q + off).ToValueList() });
            selection.Add(SymbolItemRef.Primitive(prims.Count - 1));
        }
        foreach (var c in clip.Pins)
        {
            var id = pins.Any(x => x.Id == c.Id) ? NextFreeId(pins.Select(x => x.Id), 1) : c.Id;
            pins = pins.Add(c with { Id = id, Label = c.Label == c.Id ? id : c.Label, Position = SnapPin(c.Position + off) });
            selection.Add(SymbolItemRef.Pin(pins.Count - 1));
        }
        Commit(_symbol with { Primitives = prims, ConnectionPoints = pins }, selection);
    }

    // ---------- géométrie ----------

    public static double Snap(double v, double step) => step <= 0 ? v : Math.Round(v / step, MidpointRounding.AwayFromZero) * step + 0.0;

    public static Point2 Snap(Point2 p, double step) => new(Snap(p.X, step), Snap(p.Y, step));

    public static Point2 SnapPin(Point2 p) => Snap(p, PinGrid);

    /// <summary>Boîte d'un élément (mm, repère du symbole).</summary>
    public Rect2 Bounds(SymbolItemRef r)
    {
        if (r.Kind == SymbolItemKind.Pin)
            return r.Index < _symbol.ConnectionPoints.Count ? new Rect2(_symbol.ConnectionPoints[r.Index].Position.X - 1, _symbol.ConnectionPoints[r.Index].Position.Y - 1, 2, 2) : Rect2.Empty;
        if (r.Index >= _symbol.Primitives.Count) return Rect2.Empty;
        var probe = new SymbolDefinition { Key = "x.x", Primitives = ValueList.Of(_symbol.Primitives[r.Index]) };
        return probe.Bounds();
    }

    public Rect2 SelectionBounds()
    {
        var b = Rect2.Empty;
        foreach (var r in _selection)
        {
            var x = Bounds(r);
            if (!x.IsEmpty) b = b.IsEmpty ? x : b.Union(x);
        }
        return b;
    }

    /// <summary>Élément le plus proche de <paramref name="at"/> à moins de <paramref name="tolerance"/> mm (broches prioritaires), ou nul.</summary>
    public SymbolItemRef? HitTest(Point2 at, double tolerance)
    {
        for (int i = _symbol.ConnectionPoints.Count - 1; i >= 0; i--)
            if (_symbol.ConnectionPoints[i].Position.DistanceTo(at) <= tolerance) return SymbolItemRef.Pin(i);
        SymbolItemRef? best = null;
        double bestD = tolerance;
        for (int i = _symbol.Primitives.Count - 1; i >= 0; i--)
        {
            var d = Distance(_symbol.Primitives[i], at);
            if (d <= bestD) { bestD = d; best = SymbolItemRef.Primitive(i); }
        }
        return best;
    }

    /// <summary>Éléments entièrement contenus dans <paramref name="area"/> (sélection par cadre).</summary>
    public IReadOnlyList<SymbolItemRef> ItemsIn(Rect2 area) => AllItems(_symbol).Where(r => !Bounds(r).IsEmpty && area.Contains(Bounds(r))).ToList();

    internal static double Distance(SymbolPrimitive p, Point2 at)
    {
        var pts = p.Points;
        switch (p.Kind)
        {
            case PrimitiveKind.Line or PrimitiveKind.Polyline when pts.Count >= 2:
                double d = double.MaxValue;
                for (int i = 1; i < pts.Count; i++) d = Math.Min(d, Segment(pts[i - 1], pts[i], at));
                return d;
            case PrimitiveKind.Rect when pts.Count == 2:
                var r = Rect2.FromPoints(pts[0], pts[1]);
                if (p.Filled && r.Contains(at)) return 0;
                var c = new[] { new Point2(r.X, r.Y), new Point2(r.Right, r.Y), new Point2(r.Right, r.Bottom), new Point2(r.X, r.Bottom) };
                return Enumerable.Range(0, 4).Min(k => Segment(c[k], c[(k + 1) % 4], at));
            case PrimitiveKind.Circle when pts.Count == 1:
                var dc = pts[0].DistanceTo(at);
                return p.Filled && dc <= p.Radius ? 0 : Math.Abs(dc - p.Radius);
            case PrimitiveKind.Arc when pts.Count == 1:
                double ang = Normalize(Math.Atan2(at.Y - pts[0].Y, at.X - pts[0].X) * 180 / Math.PI);
                double s = p.Sweep >= 0 ? Normalize(p.Start) : Normalize(p.Start + p.Sweep);
                double rel = Normalize(ang - s);
                if (rel <= Math.Abs(p.Sweep) + 1e-9) return Math.Abs(pts[0].DistanceTo(at) - p.Radius);
                return double.MaxValue;
            case PrimitiveKind.Text when pts.Count == 1:
                var b = new SymbolDefinition { Key = "x.x", Primitives = ValueList.Of(p) }.Bounds();
                return b.Contains(at) ? 0 : double.MaxValue;
            default:
                return pts.Count > 0 ? pts.Min(q => q.DistanceTo(at)) : double.MaxValue;
        }
    }

    private static double Segment(Point2 a, Point2 b, Point2 p)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = (dx * dx) + (dy * dy);
        if (l2 <= 0) return a.DistanceTo(p);
        double t = Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / l2, 0, 1);
        return new Point2(a.X + (t * dx), a.Y + (t * dy)).DistanceTo(p);
    }
}
