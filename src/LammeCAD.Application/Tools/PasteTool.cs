using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Localization;
using LammeCAD.Domain;
using LammeCAD.Domain.Clipboard;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Tools;

/// <summary>
/// Collage interactif (spec P12 § 4, <c>edit.paste</c>) : fantôme qui suit le curseur (ancre accrochée), R / Maj+R pivote, M miroir,
/// clic = une transaction « Coller » (sélection = entités collées), Échap = rien. L'outil se termine après le clic ou Échap.
/// </summary>
public sealed class PasteTool : Tool
{
    private readonly Func<Vector2, int, bool, PasteResult> _commit;
    private readonly ClipboardFragment _fragment;
    private readonly Action<PasteResult>? _done;
    private int _quarter;
    private bool _mirror, _hasPos;
    private Point2 _pos;

    private readonly string? _transactionName;

    // transactionName : nom de la transaction (nul : « Coller ») ; l'insertion d'un bloc y met « Insérer le bloc « nom » ».
    public PasteTool(ToolContext c, ClipboardService service, ClipboardFragment fragment, Action<PasteResult>? done = null, string? transactionName = null) : base(c)
    {
        _fragment = fragment; _done = done; _transactionName = transactionName;
        _commit = (offset, quarter, mirror) => service.Paste(_fragment, C.FolioId, offset, quarter, mirror, _transactionName);
    }

    /// <summary>
    /// Pose d'un contenu validé par <paramref name="commit"/> (décalage depuis l'ancre du fragment, quarts de tour, miroir) : insertion d'une
    /// macro (spec 20 § 4). Même fantôme, mêmes touches, une transaction par clic.
    /// </summary>
    public PasteTool(ToolContext c, ClipboardFragment fragment, Func<Vector2, int, bool, PasteResult> commit, Action<PasteResult>? done = null) : base(c)
    {
        _fragment = fragment; _commit = commit; _done = done;
    }

    /// <summary>Libellé affiché près du curseur pendant la pose (ex. « +2 folios » d'une macro multi-folios) ; nul = aucun. Sans effet sur la pose.</summary>
    public string? Hint { get; init; }

    public override string? PreviewLabel => _hasPos && !Completed ? Hint : null;

    /// <summary>Sous et à droite du curseur (décalage constant à l'écran), hors du chemin du pointeur.</summary>
    public override Point2? PreviewLabelAt => _hasPos ? new Point2(_pos.X + (10 / Math.Max(C.Zoom, 1e-6)), _pos.Y + (22 / Math.Max(C.Zoom, 1e-6))) : null;

    public override string Id => "paste";
    public override string Name => Text.Get("tool.paste");

    /// <summary>Dernier résultat (nul tant que rien n'a été collé).</summary>
    public PasteResult? Result { get; private set; }

    public int QuarterTurns => _quarter;
    public bool Mirrored => _mirror;

    private Vector2 Offset => new(_pos.X - _fragment.Anchor.X, _pos.Y - _fragment.Anchor.Y);

    public override void PointerMove(PointerInfo p)
    {
        _pos = Snap(p, Array.Empty<EntityId>()).Point;
        _hasPos = true;
        C.Invalidate();
    }

    public override void PointerDown(PointerInfo p)
    {
        if (Completed) return;
        PointerMove(p);
        var r = _commit(Offset, _quarter, _mirror);
        Result = r;
        if (r.Ok) C.Selection.Set(r.Pasted);
        Completed = true;
        _hasPos = false;
        _done?.Invoke(r);
        C.Invalidate();
    }

    public override void KeyDown(ToolKey key)
    {
        switch (key)
        {
            case ToolKey.Rotate: _quarter = (_quarter + 1) % 4; break;
            case ToolKey.RotateBack: _quarter = (_quarter + 3) % 4; break;
            case ToolKey.Mirror: _mirror = !_mirror; break;
            case ToolKey.Escape: Cancel(); return;
            default: return;
        }
        C.Invalidate();
    }

    public override void Cancel() { _hasPos = false; Completed = true; C.Invalidate(); }

    /// <summary>Fantôme : fils et formes tracés, symboles et textes en rectangle d'encombrement (pointillés).</summary>
    public override IReadOnlyList<PreviewShape> Preview
    {
        get
        {
            if (!_hasPos || Completed) return Array.Empty<PreviewShape>();
            var inst = _fragment.Instantiate(Array.Empty<Entity>(), C.FolioId, Offset, _quarter, _mirror, EntityId.New);
            var list = new List<PreviewShape>(inst.Items.Count);
            foreach (var e in inst.Items)
            {
                switch (e)
                {
                    case Wire w: list.Add(new PreviewShape(ShapeKind.Polyline, w.Points, Dashed: true)); break;
                    case GraphicShape s: list.Add(new PreviewShape(s.Kind, s.Points, s.Radius, s.StartAngle, s.SweepAngle, Dashed: true)); break;
                    default:
                        var b = EntityGeometry.Bounds(e, C.Index.Catalog);
                        if (!b.IsEmpty) list.Add(new PreviewShape(ShapeKind.Rect, ValueList.Of(new Point2(b.X, b.Y), new Point2(b.Right, b.Bottom)), Dashed: true));
                        break;
                }
            }
            return list;
        }
    }
}
