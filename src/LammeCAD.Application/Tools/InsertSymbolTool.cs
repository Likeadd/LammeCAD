using LammeCAD.Application.Tagging;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Tools;

/// <summary>
/// Insertion de symbole : fantôme sous le curseur, broches accrochées aux objets puis à la grille du matériel, Rotation/Miroir transforment le
/// fantôme, un clic insère (l'outil reste actif), Échap termine. Sur un fil (P23) le symbole prend l'orientation du fil et le coupe en s'y
/// raccordant (même transaction) ; Alt à la pose l'évite. <c>contactOf</c> : repère de l'équipement dont le symbole posé est un
/// contact (il rejoint ce composant au lieu d'être repéré automatiquement).
/// </summary>
public sealed class InsertSymbolTool : Tool
{
    private readonly string _key;
    private readonly string? _contactOf;
    private readonly Action<EntityId>? _onPlaced;
    private Rotation90 _rot;
    private bool _mirror, _hasPos, _onWire, _noWire;
    private Point2 _raw, _pos;

    /// <summary><c>onPlaced</c> : appelé dans la transaction de pose à la place du repérage automatique (pose d'une borne du bornier) ; une seule pose.</summary>
    public InsertSymbolTool(ToolContext c, string symbolKey, string? contactOf = null, Action<EntityId>? onPlaced = null) : base(c)
    {
        _key = symbolKey; _contactOf = contactOf; _onPlaced = onPlaced;
    }
    /// <summary>Appelé une fois la pose unique validée (enchaîner la pose suivante).</summary>
    public Action? Done { get; init; }

    public override string Id => "insert.symbol";
    public override string Name => "Insérer symbole";

    public string SymbolKey => _key;

    /// <summary>Vrai quand le fantôme survole un fil qu'il coupera à la pose.</summary>
    public bool OnWire => _onWire;

    public override SymbolInstance? GhostSymbol => _hasPos
        ? new SymbolInstance { Id = default, FolioId = C.FolioId, SymbolKey = _key, Position = _pos, Rotation = _rot, Mirror = _mirror }
        : null;

    /// <summary>Guides d'alignement entre les broches du fantôme et celles des symboles du folio.</summary>
    public override IReadOnlyList<PreviewShape> Preview
    {
        get
        {
            if (!_hasPos) return Array.Empty<PreviewShape>();
            var ghost = PinOffsets().Select(o => new Point2(_pos.X + o.X, _pos.Y + o.Y)).ToList();
            var others = new List<Point2>();
            foreach (var s in C.Doc.EntitiesOf(C.FolioId).OfType<SymbolInstance>())
                if (C.Index.Catalog.Find(s.SymbolKey) is { } def)
                    foreach (var cp in def.ConnectionPoints) others.Add(s.Transform.Apply(cp.Position));
            return AlignmentGuides.Between(ghost, others);
        }
    }

    /// <summary>Décalages des broches par rapport à la position du symbole, pour la rotation/le miroir courants.</summary>
    private List<Point2> PinOffsets()
    {
        var def = C.Index.Catalog.Find(_key);
        var t = new Transform2(Point2.Origin, _rot, _mirror);
        return def == null ? new() : def.ConnectionPoints.Select(p => t.Apply(p.Position)).ToList();
    }

    /// <summary>Position accrochée puis repoussée hors du cartouche (le corps du symbole, pas seulement ses broches).</summary>
    private void Place()
    {
        PlaceCore();
        var ghost = GhostSymbol;
        if (ghost == null) return;
        var d = C.Snapper.PushOut(C.FolioId, EntityGeometry.SymbolBounds(ghost, C.Index.Catalog));
        if (d.X != 0 || d.Y != 0) { _pos = new Point2(_pos.X + d.X, _pos.Y + d.Y); _onWire = false; }
    }

    private void PlaceCore()
    {
        _onWire = false;
        var offs = PinOffsets();
        if (offs.Count == 0)
        {
            var s = C.Snapper.Snap(_raw, C.FolioId, null, SnapFor.Symbol);
            CurrentSnap = s; _pos = s.Point; return;
        }
        // un accrochage objet sur n'importe quelle broche l'emporte ; sinon la première broche va sur la grille
        SnapResult? best = null;
        Point2 bestPos = default;
        double bestD = double.MaxValue;
        foreach (var o in offs)
        {
            var want = new Point2(_raw.X + o.X, _raw.Y + o.Y);
            var s = C.Snapper.Snap(want, C.FolioId, null, SnapFor.Symbol);
            if (s.Kind is SnapKind.Grid or SnapKind.None) continue;
            // broche d'un objet existant prioritaire sur les autres points d'objet
            double d = s.Point.DistanceTo(want) - (s.Kind == SnapKind.Pin ? 1e6 : 0);
            if (d < bestD) { bestD = d; best = s; bestPos = new Point2(s.Point.X - o.X, s.Point.Y - o.Y); }
        }
        if (best != null && best.Value.Kind == SnapKind.Pin) { CurrentSnap = best; _pos = bestPos; return; }
        if (C.InsertOnWire && !_noWire && C.Snapper.ObjectSnapEnabled
            && C.WireInsert.Fit(_key, C.FolioId, _raw, _mirror, _rot, C.Snapper.ObjectTolerance, C.Doc.Get<Folio>(C.FolioId)?.GridSpacing ?? 0) is { } fit)
        {
            _rot = fit.Rotation; _pos = fit.Position; _onWire = true;
            CurrentSnap = new SnapResult(fit.Position, SnapKind.Midpoint);
            return;
        }
        if (best != null) { CurrentSnap = best; _pos = bestPos; return; }
        var g = C.Snapper.Snap(new Point2(_raw.X + offs[0].X, _raw.Y + offs[0].Y), C.FolioId, null, SnapFor.Symbol);
        CurrentSnap = g;
        _pos = new Point2(g.Point.X - offs[0].X, g.Point.Y - offs[0].Y);
    }

    public override void PointerMove(PointerInfo p)
    {
        _raw = p.World; _hasPos = true; _noWire = p.Alt;
        Place();
        C.Invalidate();
    }

    public override void PointerDown(PointerInfo p)
    {
        if (Completed) return;   // pose unique terminée (contact, borne du bornier, article) : plus aucune pose
        PointerMove(p);
        var sym = new SymbolInstance
        {
            Id = EntityId.New(), FolioId = C.FolioId, ZOrder = C.NextZ(), Layer = C.CurrentLayer, SymbolKey = _key, Position = _pos, Rotation = _rot, Mirror = _mirror,
        };
        using var tx = C.Doc.Begin("Insérer symbole");
        tx.Add(sym);
        int cut = C.InsertOnWire && !p.Alt ? C.WireInsert.Split(tx, sym) : 0;   // même transaction : une seule étape d'annulation
        if (_contactOf != null && C.Tagging != null)
        {
            C.Tagging.AssignToComponent(new[] { sym.Id }, _contactOf);
            // contacts successifs d'une bobine : libellés 13-14, 23-24… portés par l'instance (la définition du symbole n'est pas modifiée)
            if (C.Index.Catalog.Find(_key) is { } def
                && new ContactFromCoilService(C.Doc, C.Index.Catalog).NextPinLabels(sym.Id, def) is { Count: > 0 } labels
                && C.Doc.Get<SymbolInstance>(sym.Id) is { } placed)
                tx.Update(PinLabelOverrides.With(placed, labels));
        }
        else if (_onPlaced != null) _onPlaced(sym.Id);
        else C.Tagging?.AutoTagInserted(sym.Id);
        if (cut > 0 && C.AutoNumberWires && C.Tagging != null)
        {
            // le fil coupé forme deux potentiels : renumérotés dans la même étape d'annulation que la pose (revue P23 m6)
            try { C.Tagging.Apply(C.Tagging.PlanWires(false)); }
            catch (FormatException) { /* réglages de numérotation invalides : les fils restent sans numéro */ }
        }
        tx.Commit();
        C.Invalidate();
        if (_contactOf != null || _onPlaced != null) { _hasPos = false; Completed = true; Done?.Invoke(); }   // contact choisi d'après la capacité de la bobine : une seule pose, jamais au-delà
    }

    public override void KeyDown(ToolKey key)
    {
        switch (key)
        {
            case ToolKey.Rotate: _rot = (Rotation90)(((int)_rot + 90) % 360); break;
            case ToolKey.Mirror: _mirror = !_mirror; break;
            case ToolKey.Escape: Cancel(); return;
            default: return;
        }
        if (_hasPos) Place();
        C.Invalidate();
    }

    public override void Cancel() { _hasPos = false; Completed = true; C.Invalidate(); }
}
