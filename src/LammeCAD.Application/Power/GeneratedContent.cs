using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.Power;

/// <summary>
/// Contenu généré (calques <c>gen.*</c>, folios d'unifilaire entièrement générés) : exclu des anomalies et vérifications
/// (pas de double comptage avec la table de circuits), et jamais pris pour du contenu utilisateur.
/// </summary>
public static class GeneratedContent
{
    public const string LayerPrefix = "gen.";

    public static bool IsGeneratedLayer(string? layer) => layer != null && layer.StartsWith(LayerPrefix, StringComparison.Ordinal);

    public static bool IsGenerated(Entity? e) => e is FolioEntity f && IsGeneratedLayer(f.Layer);

    /// <summary>Folio d'unifilaire dont tout le contenu est généré (au moins une entité) : un folio utilisateur n'est jamais « généré ».</summary>
    public static bool IsGeneratedFolio(ProjectDocument doc, EntityId folioId)
    {
        if (doc.Get<Folio>(folioId) is not { Kind: FolioKind.SingleLine }) return false;
        bool any = false;
        foreach (var e in doc.EntitiesOf(folioId))
        {
            if (!IsGeneratedLayer(e.Layer)) return false;
            any = true;
        }
        return any;
    }

    /// <summary>Vrai si une anomalie portant sur <paramref name="subject"/> dans <paramref name="folioId"/> doit être ignorée.</summary>
    public static bool IsExcluded(ProjectDocument doc, EntityId subject, EntityId folioId) =>
        IsGenerated(doc.Get(subject)) || IsGeneratedFolio(doc, folioId);

    /// <summary>
    /// À appeler au collage d'une copie d'entité issue d'un folio généré : la repose hors calque <c>gen.*</c>
    /// (sinon la régénération suivante la supprimerait, revue P7 m9). Les autres entités sont rendues inchangées.
    /// </summary>
    public static T Detach<T>(T e, string userLayer = "0") where T : Entity =>
        e is FolioEntity f && IsGeneratedLayer(f.Layer) ? (T)(Entity)(f with { Layer = userLayer }) : e;
}
