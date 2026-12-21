using LammeCAD.Application.Simulation;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Tools;

/// <summary>
/// Outil du mode Simulation : un clic sur un bouton, un interrupteur ou un capteur l'actionne (bouton poussoir : tant que le bouton de la
/// souris reste enfoncé). N'écrit jamais dans le document : la séance garde son propre état.
/// </summary>
public sealed class SimulateTool : Tool
{
    private readonly SimulationSession _session;
    private EntityId? _pressed;

    public SimulateTool(ToolContext context, SimulationSession session) : base(context) { _session = session; }

    public override string Id => "sim";
    public override string Name => "Simulation";

    /// <summary>Symbole actionnable sous le pointeur, nul sinon.</summary>
    public EntityId? DeviceAt(LammeCAD.Domain.Geometry.Point2 p) =>
        C.Index.HitTest(C.FolioId, p, C.PickToleranceMm) is { } id && C.Doc.Get(id) is SymbolInstance && _session.ManualDeviceOf(id) != null ? id : null;

    public override void PointerDown(PointerInfo p)
    {
        if (DeviceAt(p.World) is not { } id) return;
        _pressed = id;
        _session.Press(id);
        C.Invalidate();
    }

    public override void PointerUp(PointerInfo p) => Cancel();

    public override void Cancel()
    {
        if (_pressed is not { } id) return;
        _pressed = null;
        _session.Release(id);
        C.Invalidate();
    }
}
