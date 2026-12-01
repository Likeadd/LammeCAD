using LammeCAD.Application.Localization;
using LammeCAD.Application.Reports;
using LammeCAD.Domain;
using LammeCAD.Domain.Dossier;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Dossier;

/// <summary>
/// Que faire d'une page de garde détachée (ou modifiée à la main, donc détachée par la génération) quand le dossier produit une nouvelle garde :
/// <see cref="Ask"/> = ne rien écrire (<see cref="DossierService.Generate"/> refuse), <see cref="Replace"/> = la supprimer avec son contenu,
/// <see cref="Keep"/> = la garder et ne pas produire de nouvelle garde. Jamais de doublon silencieux.
/// </summary>
public enum CoverChoice { Ask, Replace, Keep }

/// <summary>
/// Demande de dossier : types de folios de fin choisis (la page de garde et le sommaire sont toujours produits), mise à jour (types déjà
/// présents seulement), détachement des folios modifiés à la main, format des folios générés, date de la garde (nul : aujourd'hui).
/// </summary>
public sealed record DossierRequest(IReadOnlySet<EndFolioKind> Kinds, bool Update = false, bool Detach = false, GeneratedFolioOptions? Format = null, string? Today = null,
    bool? SortSections = null, CoverChoice Cover = CoverChoice.Ask, IReadOnlySet<EntityId>? CoverIds = null)
{
    // CoverIds : gardes détachées sur lesquelles porte le choix « Remplacer » (nul = toutes). Une garde détachée absente de la liste n'est jamais
    // supprimée : la génération refuse (InvalidOperationException) tant qu'elle n'a pas été présentée à l'utilisateur.
    /// <summary>Tous les types : garde, sommaire, borniers, nomenclature, câbles, fils.</summary>
    public static readonly IReadOnlySet<EndFolioKind> AllKinds = new HashSet<EndFolioKind>
        { EndFolioKind.Cover, EndFolioKind.Summary, EndFolioKind.TerminalPlan, EndFolioKind.Bom, EndFolioKind.Cables, EndFolioKind.Wires };
}

/// <summary>
/// « Générer le dossier » (P23) : page de garde, sommaire, plans de borniers, nomenclature, liste des câbles et des fils, puis classement de
/// TOUS les folios dans l'ordre d'un dossier (garde, sommaire, schémas, borniers, câbles, implantation, nomenclature) et numérotation 1…n,
/// le tout en UNE transaction annulable. Les folios d'implantation et les schémas existants sont listés dans le sommaire. Réutilise
/// <see cref="EndFolioService"/> : mêmes refus et détachement des folios générés modifiés à la main, mêmes marques, mêmes garanties.
/// </summary>
public sealed class DossierService
{
    private readonly EndFolioService _endFolios;

    public DossierService(EndFolioService endFolios) => _endFolios = endFolios ?? throw new ArgumentNullException(nameof(endFolios));

    /// <summary>Gardes détachées que la génération doublerait (vide en mise à jour : elle ne crée jamais de garde).</summary>
    public IReadOnlyList<Folio> PendingCovers(DossierRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Update ? Array.Empty<Folio>() : _endFolios.DetachedCovers(request.Detach);
    }

    /// <summary>Réglage projet « trier les folios de chaque section par numéro affiché » (faux par défaut).</summary>
    public bool SortSectionsSetting => _endFolios.SortSectionsSetting;

    private EndFolioRequest ToRequest(DossierRequest r, bool write)
    {
        ArgumentNullException.ThrowIfNull(r);
        var kinds = (r.Update ? r.Kinds : r.Kinds.Concat(new[] { EndFolioKind.Cover, EndFolioKind.Summary })).ToHashSet();
        IReadOnlyList<EntityId>? remove = null;
        var pending = PendingCovers(r);
        if (pending.Count > 0 && kinds.Contains(EndFolioKind.Cover))
        {
            var answered = r.Cover == CoverChoice.Replace && r.CoverIds != null ? pending.Where(f => r.CoverIds.Contains(f.Id)).ToList() : pending.ToList();
            int unanswered = r.Cover == CoverChoice.Ask ? pending.Count : pending.Count - answered.Count;
            if (unanswered > 0 && write) throw new InvalidOperationException(Text.Format("p26.dossier.cover.ask", unanswered));
            if (r.Cover == CoverChoice.Replace && unanswered == 0) remove = answered.Select(f => f.Id).ToList();
            else kinds.Remove(EndFolioKind.Cover);
        }
        return new EndFolioRequest(kinds.ToHashSet(), null, r.Update, r.Detach, r.Format, Renumber: true, Today: r.Today, TransactionKey: r.Update ? "dossier.tx.update" : "dossier.tx.generate",
            SortSections: r.SortSections ?? SortSectionsSetting, RemoveFolios: remove, StoreSortSections: r.SortSections);
    }

    /// <summary>Plan sans écriture.</summary>
    public EndFolioResult Preview(DossierRequest request) => _endFolios.Preview(ToRequest(request, write: false));

    /// <summary>
    /// Génère ou met à jour le dossier. Refus : rien n'est écrit, le résultat liste les folios modifiés à la main. Un tri demandé explicitement
    /// est enregistré comme réglage du projet (dans la même étape d'annulation) ; sans demande, le réglage du projet s'applique.
    /// Garde détachée existante et <see cref="CoverChoice.Ask"/> : <see cref="InvalidOperationException"/>, rien n'est écrit (voir <see cref="PendingCovers"/>).
    /// </summary>
    public EndFolioOutcome Generate(DossierRequest request) => _endFolios.Generate(ToRequest(request, write: true));

    /// <summary>Un dossier existe : au moins un folio généré.</summary>
    public bool Exists => _endFolios.GeneratedFolios().Count > 0;
}
