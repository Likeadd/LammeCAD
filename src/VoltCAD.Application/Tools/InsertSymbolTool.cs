using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Application.Tools;

/// <summary>
/// Insertion de symbole : fantôme sous le curseur, broches accrochées aux objets puis à la grille,
/// Rotation/Miroir transforment le fantôme, un clic insère (l'outil reste actif), Échap termine.
/// </summary>
public sealed class InsertSymbolTool : Tool
{
    private readonly string _key;
    private Rotation90 _rot;
    private bool _mirror, _hasPos;
    private Point2 _raw, _pos;

    public InsertSymbolTool(ToolContext c, string symbolKey) : base(c) { _key = symbolKey; }
    public override string Id => "insert.symbol";
    public override string Name => "Insérer symbole";

    public string SymbolKey => _key;

    public override SymbolInstance? GhostSymbol => _hasPos
        ? new SymbolInstance { Id = default, FolioId = C.FolioId, SymbolKey = _key, Position = _pos, Rotation = _rot, Mirror = _mirror }
        : null;

    /// <summary>Décalages des broches par rapport à la position du symbole, pour la rotation/le miroir courants.</summary>
    private List<Point2> PinOffsets()
    {
        var def = C.Index.Catalog.Find(_key);
        var t = new Transform2(Point2.Origin, _rot, _mirror);
        return def == null ? new() : def.ConnectionPoints.Select(p => t.Apply(p.Position)).ToList();
    }

    private void Place()
    {
        var offs = PinOffsets();
        if (offs.Count == 0)
        {
            var s = C.Snapper.Snap(_raw, C.FolioId);
            CurrentSnap = s; _pos = s.Point; return;
        }
        // un accrochage objet sur n'importe quelle broche l'emporte ; sinon la première broche va sur la grille
        SnapResult? best = null;
        Point2 bestPos = default;
        double bestD = double.MaxValue;
        foreach (var o in offs)
        {
            var want = new Point2(_raw.X + o.X, _raw.Y + o.Y);
            var s = C.Snapper.Snap(want, C.FolioId);
            if (s.Kind is SnapKind.Grid or SnapKind.None) continue;
            double d = s.Point.DistanceTo(want);
            if (d < bestD) { bestD = d; best = s; bestPos = new Point2(s.Point.X - o.X, s.Point.Y - o.Y); }
        }
        if (best != null) { CurrentSnap = best; _pos = bestPos; return; }
        var g = C.Snapper.Snap(new Point2(_raw.X + offs[0].X, _raw.Y + offs[0].Y), C.FolioId);
        CurrentSnap = g;
        _pos = new Point2(g.Point.X - offs[0].X, g.Point.Y - offs[0].Y);
    }

    public override void PointerMove(PointerInfo p)
    {
        _raw = p.World; _hasPos = true;
        Place();
        C.Invalidate();
    }

    public override void PointerDown(PointerInfo p)
    {
        PointerMove(p);
        var sym = new SymbolInstance
        {
            Id = EntityId.New(), FolioId = C.FolioId, ZOrder = C.NextZ(), Layer = C.CurrentLayer, SymbolKey = _key, Position = _pos, Rotation = _rot, Mirror = _mirror,
        };
        using var tx = C.Doc.Begin("Insérer symbole");
        tx.Add(sym);
        C.Tagging?.AutoTagInserted(sym.Id);   // même transaction : une seule étape d'annulation
        tx.Commit();
        C.Invalidate();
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
