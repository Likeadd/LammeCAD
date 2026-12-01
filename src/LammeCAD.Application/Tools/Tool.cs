using LammeCAD.Application.Documents;
using LammeCAD.Application.Scene;
using LammeCAD.Application.Tagging;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Tools;

/// <summary>Événement pointeur en coordonnées monde (mm).</summary>
public readonly record struct PointerInfo(Point2 World, bool Shift = false, bool Ctrl = false, bool Alt = false);

public enum ToolKey { Escape, Enter, Rotate, Mirror, RotateBack }

/// <summary>Forme d'aperçu temporaire dessinée par le rendu par-dessus le folio (jamais persistée).</summary>
public sealed record PreviewShape(ShapeKind Kind, ValueList<Point2> Points, double Radius = 0, double Start = 0, double Sweep = 0, bool Dashed = false, uint Color = 0xFF0078D7);

/// <summary>Style appliqué aux nouveaux objets graphiques.</summary>
public sealed record DrawingStyle(Stroke Stroke, double TextHeight = 3.5, uint TextColor = 0xFF000000)
{
    public static DrawingStyle Default => new(new Stroke());
}

/// <summary>Contexte partagé par les outils : document, sélection, index, accrochage, folio courant.</summary>
public sealed class ToolContext
{
    public ToolContext(ProjectDocument doc, Selection selection, SceneIndex index, Snapper snapper, EntityId folioId)
    {
        Doc = doc; Selection = selection; Index = index; Snapper = snapper; FolioId = folioId;
    }

    public ProjectDocument Doc { get; }
    public Selection Selection { get; }
    public SceneIndex Index { get; }
    public Snapper Snapper { get; }
    public EntityId FolioId { get; set; }
    public DrawingStyle Style { get; set; } = DrawingStyle.Default;

    /// <summary>Couleur IEC 60757 donnée aux fils tracés (forme canonique de <c>WireColors</c> ; vide = non renseignée).</summary>
    public string DefaultWireColor { get; set; } = "";

    /// <summary>Classe de conducteur des fils tracés (<c>Wiring.WireClasses</c>) ; vide = automatique (classe du fil sur lequel on se raccorde).</summary>
    public string CurrentWireClass { get; set; } = "";

    /// <summary>Couleur IEC 60757 proposée par une classe (utilisée si aucune couleur de fil par défaut n'est réglée) ; nul = aucune.</summary>
    public Func<string, string?>? WireClassColor { get; set; }

    /// <summary>Vrai : chaque fil tracé est numéroté aussitôt (transaction distincte, annulable séparément) selon les réglages de numérotation du projet.</summary>
    public bool AutoNumberWires { get; set; }

    /// <summary>Zoom courant en pixels par mm (le rendu le met à jour) : sert à convertir les tolérances en pixels.</summary>
    public double Zoom { get; set; } = 3;
    public double PickTolerancePx { get; set; } = 6;
    public double PickToleranceMm => PickTolerancePx / Math.Max(Zoom, 1e-6);

    /// <summary>Saisie de texte fournie par l'interface (outil Texte) ; nul = annulé.</summary>
    public Func<string, string?>? PromptText { get; set; }

    /// <summary>Repérage automatique à l'insertion d'un symbole (même transaction) ; nul = désactivé.</summary>
    public TaggingService? Tagging { get; set; }

    /// <summary>Commandes d'implantation (déplacement des éléments d'armoire par l'outil de sélection) ; nul = désactivé.</summary>
    public LammeCAD.Application.Layout.LayoutCommands? Layout { get; set; }

    /// <summary>Vrai (défaut) : un symbole posé sur un fil le coupe et s'y raccorde (P23) ; Alt à la pose l'évite ponctuellement.</summary>
    public bool InsertOnWire { get; set; } = true;

    private LammeCAD.Application.Editing.WireInsertService? _wireInsert;

    /// <summary>Service de pose sur fil (créé à la demande sur le document et le catalogue de l'index).</summary>
    public LammeCAD.Application.Editing.WireInsertService WireInsert => _wireInsert ??= new LammeCAD.Application.Editing.WireInsertService(Doc, Index.Catalog);

    public event Action? Invalidated;
    public void Invalidate() => Invalidated?.Invoke();

    /// <summary>Calque courant (<c>ProjectInfo.Settings["layers.current"]</c>, défaut « 0 ») : les outils de dessin y créent leurs entités (P14 L4-e).</summary>
    public string CurrentLayer => Doc.Info is { } i && i.Settings.TryGetValue(LammeCAD.Domain.Layers.LayerTable.CurrentKey, out var l) && !string.IsNullOrEmpty(l) && !LammeCAD.Domain.Layers.LayerTable.IsReserved(l) ? l : LammeCAD.Domain.Layers.LayerTable.Default;

    public int NextZ() => Doc.EntitiesOf(FolioId).Select(e => e.ZOrder).DefaultIfEmpty(0).Max() + 1;
}

/// <summary>Base des outils interactifs. Un outil n'écrit dans le document qu'au moyen d'une transaction.</summary>
public abstract class Tool
{
    protected Tool(ToolContext context) { C = context; }
    protected ToolContext C { get; }

    public abstract string Id { get; }
    public abstract string Name { get; }

    public virtual void PointerDown(PointerInfo p) { }
    public virtual void PointerMove(PointerInfo p) { }
    public virtual void PointerUp(PointerInfo p) { }
    public virtual void KeyDown(ToolKey key) { if (key == ToolKey.Escape) Cancel(); }
    public virtual void Cancel() { }

    /// <summary>Formes d'aperçu à dessiner (trait fantôme, déplacement en cours…).</summary>
    public virtual IReadOnlyList<PreviewShape> Preview => Array.Empty<PreviewShape>();

    /// <summary>Rectangle de sélection en cours (monde) ; <see cref="MarqueeCrossing"/> = capture (trait pointillé) plutôt que fenêtre.</summary>
    public virtual Rect2? Marquee => null;
    public virtual bool MarqueeCrossing => false;

    /// <summary>Vrai quand l'outil demande à l'interface de le quitter (Échap dans un outil persistant).</summary>
    public bool Completed { get; protected set; }

    /// <summary>Dernier point d'accrochage (pour afficher le marqueur).</summary>
    public SnapResult? CurrentSnap { get; protected set; }

    /// <summary>Symbole fantôme à dessiner sous le curseur (outil d'insertion).</summary>
    public virtual SymbolInstance? GhostSymbol => null;

    /// <summary>Libellé court dessiné près du curseur pendant la pose (ex. « +2 folios ») ; nul = aucun. <see cref="PreviewLabelAt"/> en donne la position (monde).</summary>
    public virtual string? PreviewLabel => null;
    public virtual Point2? PreviewLabelAt => null;

    protected SnapResult Snap(PointerInfo p, IEnumerable<EntityId>? exclude = null, SnapFor purpose = SnapFor.Wire)
    {
        var s = C.Snapper.Snap(p.World, C.FolioId, exclude, purpose);
        CurrentSnap = s;
        return s;
    }

    /// <summary>Contrainte orthogonale (Maj) par rapport à un point d'ancrage.</summary>
    protected static Point2 Ortho(Point2 anchor, Point2 p, bool on) =>
        !on ? p : Math.Abs(p.X - anchor.X) >= Math.Abs(p.Y - anchor.Y) ? new Point2(p.X, anchor.Y) : new Point2(anchor.X, p.Y);

    protected void Commit(string name, params Entity[] entities)
    {
        using var tx = C.Doc.Begin(name);
        foreach (var e in entities) tx.Add(e);
        tx.Commit();
    }

    protected GraphicShape NewShape(ShapeKind kind, IEnumerable<Point2> pts, double radius = 0, double start = 0, double sweep = 0) => new()
    {
        Id = EntityId.New(), FolioId = C.FolioId, ZOrder = C.NextZ(), Layer = C.CurrentLayer, Kind = kind,
        Points = new ValueList<Point2>(pts), Radius = radius, StartAngle = start, SweepAngle = sweep, Stroke = C.Style.Stroke,
    };
}
