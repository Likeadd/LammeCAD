using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Verification;

namespace LammeCAD.Application.Verification;

/// <summary>Pastille d'anomalie posée sur un élément de folio.</summary>
public sealed record IssueMarker(EntityId Folio, EntityId Subject, Severity Severity);

/// <summary>
/// Pastilles d'un bilan de vérification, regroupées par folio (une seule par élément : la plus grave). Affichées dans le calque d'interaction
/// du folio pendant la vérification en continu, jamais imprimées ni exportées.
/// </summary>
public sealed class IssueMarkers
{
    private readonly Dictionary<EntityId, List<IssueMarker>> _byFolio = new();

    public IssueMarkers(IEnumerable<IssueMarker> markers)
    {
        foreach (var g in markers.GroupBy(m => (m.Folio, m.Subject)))
        {
            var worst = g.MaxBy(m => m.Severity)!;
            if (!_byFolio.TryGetValue(worst.Folio, out var list)) _byFolio[worst.Folio] = list = new();
            list.Add(worst);
        }
        Count = _byFolio.Values.Sum(l => l.Count);
    }

    public static IssueMarkers Empty { get; } = new(Array.Empty<IssueMarker>());

    /// <summary>Nombre total de pastilles.</summary>
    public int Count { get; }

    /// <summary>Pastilles d'un folio (ordre du bilan).</summary>
    public IReadOnlyList<IssueMarker> On(EntityId folio) => _byFolio.TryGetValue(folio, out var l) ? l : Array.Empty<IssueMarker>();

    /// <summary>
    /// Pastilles d'un bilan : chaque constat (sujet, puis éléments liés) est porté par les éléments de folio qui le représentent :
    /// l'élément lui-même, les symboles d'un composant, les symboles reliés aux niveaux d'une borne ou aux bornes d'un bornier.
    /// Les constats d'information et ceux sans élément dessiné ne donnent aucune pastille.
    /// </summary>
    public static IssueMarkers From(ProjectDocument doc, IEnumerable<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(findings);
        var list = new List<IssueMarker>();
        foreach (var f in findings)
        {
            if (f.Severity == Severity.Info) continue;
            var ids = f.Subject is { } s ? new[] { s } : f.Related.ToArray();
            foreach (var id in ids)
                foreach (var e in Drawn(doc, id))
                    list.Add(new IssueMarker(e.FolioId, e.Id, f.Severity));
        }
        return new IssueMarkers(list);
    }

    private static IEnumerable<FolioEntity> Drawn(ProjectDocument doc, EntityId id)
    {
        switch (doc.Get(id))
        {
            case FolioEntity fe:
                yield return fe;
                break;
            case Component c:
                foreach (var s in doc.SymbolsOf(c.Id)) yield return s;
                break;
            case Terminal t:
                foreach (var e in TerminalSymbols(doc, t)) yield return e;
                break;
            case TerminalStrip strip:
                foreach (var t in doc.All<Terminal>().Where(t => t.StripId == strip.Id))
                    foreach (var e in TerminalSymbols(doc, t)) yield return e;
                break;
        }
    }

    private static IEnumerable<FolioEntity> TerminalSymbols(ProjectDocument doc, Terminal t)
    {
        foreach (var level in t.Levels)
            if (level.Symbol is { } link && doc.Get(link.Symbol) is FolioEntity s) yield return s;
    }
}
