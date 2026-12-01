using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Reports;

/// <summary>
/// Contenu produit par un générateur de folios (unifilaire <c>gen.sld.*</c>, borniers <c>gen.terminal.*</c>, automates
/// <c>gen.plc.*</c>, rapports insérés <c>gen.report.*</c>) : vue dérivée d'objets déjà comptés ailleurs (circuits, bornes…).
/// Prédicat unique des rapports, de la nomenclature, des compteurs, de l'explorateur, de « Aller à » et des plans d'articles :
/// ce contenu n'y est jamais compté ni modifié.
/// </summary>
public static class GeneratedContent
{
    /// <summary>Préfixe de calque réservé aux générateurs.</summary>
    public const string LayerPrefix = "gen.";

    /// <summary>Entité dessinée sur un calque <c>gen.*</c>.</summary>
    public static bool IsGenerated(Entity e) => e is FolioEntity { Layer: { } l } && l.StartsWith(LayerPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Folios générés de l'instantané : folios portant au moins une entité <see cref="IsGenerated"/>. Un tel folio n'est pas listé
    /// par le rapport Folios ; le contenu utilisateur qu'il porterait reste compté (seule l'entité générée est exclue).
    /// </summary>
    public static HashSet<EntityId> Folios(IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        return entities.Where(IsGenerated).Select(e => ((FolioEntity)e).FolioId).ToHashSet();
    }
}
