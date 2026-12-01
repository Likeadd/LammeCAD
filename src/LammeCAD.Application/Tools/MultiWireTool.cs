using LammeCAD.Application.Editing;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Application.Tools;

/// <summary>
/// Tracé multi-fils (P23) : même geste que l'outil Fil (coudes en L, Ctrl = vertical d'abord, clic sur broche ou fil termine, Entrée termine,
/// Échap annule) mais produit un jeu de conducteurs parallèles (<see cref="MultiWirePreset"/>) au pas réglable.
/// Le premier conducteur suit le curseur, les autres sont décalés à gauche du sens de tracé.
/// </summary>
public sealed class MultiWireTool : WireTool
{
    public MultiWireTool(ToolContext c, MultiWirePreset preset, double pitch = MultiWireService.DefaultPitch) : base(c) { Preset = preset; Pitch = pitch; }

    public override string Id => "draw.wire.multi";
    public override string Name => "Fils multiples";

    public MultiWirePreset Preset { get; }
    public double Pitch { get; }

    /// <summary>Identifiants des conducteurs du dernier tracé (vide si refusé).</summary>
    public IReadOnlyList<EntityId> LastCreated { get; private set; } = Array.Empty<EntityId>();

    /// <summary>Motif du dernier refus (pas ou tracé invalide), sinon nul.</summary>
    public string? LastRefusal { get; private set; }

    protected override void CommitPath(IReadOnlyList<Point2> pts)
    {
        var (created, refusal) = MultiWireService.Create(C.Doc, C.FolioId, pts, Preset, Pitch, C.CurrentLayer, C.NextZ());
        LastCreated = created;
        LastRefusal = refusal;
        if (created.Count > 0) C.Selection.Set(created);
    }

    protected override IReadOnlyList<PreviewShape> PreviewOf(IReadOnlyList<Point2> path) =>
        MultiWireService.Conductors(path, Preset, Pitch).Select(p => new PreviewShape(ShapeKind.Polyline, new ValueList<Point2>(p))).ToList();
}
