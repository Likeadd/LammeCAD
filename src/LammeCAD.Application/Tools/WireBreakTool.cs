using LammeCAD.Application.Editing;
using LammeCAD.Application.Localization;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Tools;

/// <summary>
/// Outil « Couper un fil » (spec P12 § 7, <c>wire.break</c>) : clic sur un fil = coupure au point accroché (point d'accrochage s'il est sur
/// le fil, sinon projection du clic sur le fil) ; Maj+clic = coupure avec un écart d'un pas de grille. Une transaction par clic ; l'outil
/// reste actif, Échap le quitte.
/// </summary>
public sealed class WireBreakTool : Tool
{
    private readonly WireService _svc;
    private readonly Action<WireOpResult>? _done;

    public WireBreakTool(ToolContext c, WireService service, Action<WireOpResult>? done = null) : base(c)
    {
        _svc = service; _done = done;
    }

    public override string Id => "wire.break";
    public override string Name => Text.Get("tool.wire.break");

    /// <summary>Dernier résultat (nul tant qu'aucun clic n'a eu lieu).</summary>
    public WireOpResult? Result { get; private set; }

    public override void PointerMove(PointerInfo p) => Snap(p);

    public override void PointerDown(PointerInfo p)
    {
        var snapped = Snap(p).Point;
        var hit = C.Index.HitTest(C.FolioId, p.World, C.PickToleranceMm);
        if (hit is not { } id || C.Doc.Get<Wire>(id) is not { } w)
        {
            Report(new WireOpResult(false, Text.Get("p12.l2.break.nowire")));
            return;
        }
        var at = WireBreak.IsOn(w, snapped) ? snapped : WireBreak.NearestPoint(w, p.World);
        var r = _svc.Break(w.Id, at, p.Shift);
        if (r.Ok) C.Selection.Set(new[] { w.Id, r.Created!.Value });
        Report(r);
    }

    private void Report(WireOpResult r)
    {
        Result = r;
        _done?.Invoke(r);
        C.Invalidate();
    }
}
