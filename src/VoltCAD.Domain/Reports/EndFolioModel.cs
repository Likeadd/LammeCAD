using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Domain.Reports;

/// <summary>Types de folios de fin de dossier (P20/b).</summary>
public enum EndFolioKind { Summary, TerminalPlan, Bom, Cables, Wires }

/// <summary>Libellés des folios générés (le domaine n'a pas de ressources : l'application les fournit, ici le français par défaut).</summary>
public sealed record EndFolioLabels
{
    public string Summary { get; init; } = "Liste des folios";
    public string TerminalPlan { get; init; } = "Bornier";
    public string Bom { get; init; } = "Nomenclature";
    public string Cables { get; init; } = "Liste des câbles";
    public string Wires { get; init; } = "Repères de fils";

    public string FolioNumber { get; init; } = "N° folio";
    public string Designation { get; init; } = "Désignation";
    public string Kind { get; init; } = "Type";
    public string Revision { get; init; } = "Révision";
    public string Tag { get; init; } = "Repère";
    public string Folio { get; init; } = "Folio";
    public string Reference { get; init; } = "Référence";
    public string Manufacturer { get; init; } = "Fabricant";
    public string Quantity { get; init; } = "Qté";
    public string TypeSection { get; init; } = "Type / section";
    public string Cores { get; init; } = "Âmes";
    public string Length { get; init; } = "Longueur (m)";
    public string Origin { get; init; } = "Origine";
    public string Destination { get; init; } = "Destination";
    public string WireNumber { get; init; } = "N° de fil";
    public string SectionColor { get; init; } = "Section / couleur";
    public string Cable { get; init; } = "Câble / âme";
    public string Upstream { get; init; } = "Amont";
    public string Downstream { get; init; } = "Aval";
    public string Reserved { get; init; } = "RES.";
    public string Wire { get; init; } = "Fil";
    public string Core { get; init; } = "Âme";
    public string CableBand { get; init; } = "Câble";
    public string Target { get; init; } = "Renvoi";

    /// <summary>Nom lisible d'un type de folio (colonne « Type » du sommaire).</summary>
    public Func<FolioKind, string> KindName { get; init; } = k => k.ToString();
}

/// <summary>Données calculées par l'application sur l'état (virtuel) du projet : tableaux de rapport et listes de raccordement.</summary>
public interface IEndFolioSource
{
    ReportTable Bom(IReadOnlyList<Entity> entities);
    ReportTable Cables(IReadOnlyList<Entity> entities);
    /// <summary>Listes de raccordement ; indépendantes de la numérotation des folios (calculées une seule fois par plan).</summary>
    ConnectionReport Connections(IReadOnlyList<Entity> entities);
}

/// <summary>
/// Demande de génération. <see cref="Kinds"/> : types demandés ; les groupes déjà générés sont toujours régénérés avec (leurs numéros de
/// folios changent). <see cref="After"/> : folio après lequel placer les nouveaux folios (nul = en fin de projet). <see cref="Update"/> :
/// mise à jour seule (types déjà présents, nouveaux folios à la suite du bloc existant). <see cref="Detach"/> : détache (au lieu de refuser)
/// les groupes modifiés à la main.
/// </summary>
public sealed record EndFolioOptions
{
    public IReadOnlySet<EndFolioKind> Kinds { get; init; } = new HashSet<EndFolioKind>();
    public EntityId? After { get; init; }
    public bool Update { get; init; }
    public bool Detach { get; init; }
    /// <summary>Format des folios ; nul = celui des folios déjà générés (mise à jour), sinon A3 paysage.</summary>
    public GeneratedFolioOptions? Format { get; init; }
    public EndFolioLabels Labels { get; init; } = new();
}

/// <summary>Folio généré modifié à la main : son groupe, son numéro et la raison.</summary>
public sealed record ModifiedGeneratedFolio(EntityId Folio, int Number, string Group, string Reason);

/// <summary>Résultat : plan à appliquer (vide si refus), folios modifiés bloquants, groupes détachés, folios générés au final.</summary>
public sealed record EndFolioResult(GeneratedFolioPlan Plan, IReadOnlyList<ModifiedGeneratedFolio> Blocked, IReadOnlyList<ModifiedGeneratedFolio> Detached,
    IReadOnlyList<EntityId> Folios, IReadOnlyList<string> Skipped, bool PlacedAtEnd = false)
{
    public bool IsRefused => Blocked.Count > 0;
}

/// <summary>Marques d'un folio généré de fin de dossier (propriétés du folio).</summary>
public static class EndFolioMarks
{
    /// <summary>Groupe générateur : <c>summary</c>, <c>bom</c>, <c>cables</c>, <c>wires</c>, <c>terminal:{id du bornier}</c>.</summary>
    public const string GroupKey = "gen.end";
    /// <summary>Empreinte du contenu généré du folio : sert à détecter une modification manuelle.</summary>
    public const string HashKey = "gen.hash";
    /// <summary>Rang (1-based) du folio dans son groupe.</summary>
    public const string PageKey = "gen.page";
    /// <summary>Titre produit par le générateur : un titre différent a été saisi par l'utilisateur et n'est jamais réécrit.</summary>
    public const string TitleKey = "gen.title";

    /// <summary>Clé de base d'un groupe : une clé détachée puis régénérée porte un suffixe <c>~n</c> (nouvel espace d'identifiants).</summary>
    public static string BaseOf(string group) => group.Contains('~') ? group[..group.IndexOf('~')] : group;

    public static string? GroupOf(Folio f) => f.Properties.TryGetValue(GroupKey, out var g) && g.Length > 0 ? g : null;
    public static bool IsEndGenerated(Folio f) => GroupOf(f) != null;

    public static EndFolioKind KindOf(string group) => BaseOf(group) switch
    {
        "summary" => EndFolioKind.Summary,
        "bom" => EndFolioKind.Bom,
        "cables" => EndFolioKind.Cables,
        "wires" => EndFolioKind.Wires,
        _ => EndFolioKind.TerminalPlan,
    };
}
