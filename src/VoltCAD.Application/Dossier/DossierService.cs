using VoltCAD.Application.Reports;
using VoltCAD.Domain;
using VoltCAD.Domain.Dossier;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Reports;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Application.Dossier;

/// <summary>
/// Demande de dossier : types de folios de fin choisis (la page de garde et le sommaire sont toujours produits), mise à jour (types déjà
/// présents seulement), détachement des folios modifiés à la main, format des folios générés, date de la garde (nul : aujourd'hui).
/// </summary>
public sealed record DossierRequest(IReadOnlySet<EndFolioKind> Kinds, bool Update = false, bool Detach = false, GeneratedFolioOptions? Format = null, string? Today = null,
    bool SortSections = false)
{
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

    private static EndFolioRequest ToRequest(DossierRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var kinds = r.Update ? r.Kinds : r.Kinds.Concat(new[] { EndFolioKind.Cover, EndFolioKind.Summary }).ToHashSet();
        return new EndFolioRequest(kinds.ToHashSet(), null, r.Update, r.Detach, r.Format, Renumber: true, Today: r.Today, TransactionKey: r.Update ? "dossier.tx.update" : "dossier.tx.generate",
            SortSections: r.SortSections);
    }

    /// <summary>Plan sans écriture.</summary>
    public EndFolioResult Preview(DossierRequest request) => _endFolios.Preview(ToRequest(request));

    /// <summary>Génère ou met à jour le dossier. Refus : rien n'est écrit, le résultat liste les folios modifiés à la main.</summary>
    public EndFolioOutcome Generate(DossierRequest request) => _endFolios.Generate(ToRequest(request));

    /// <summary>Un dossier existe : au moins un folio généré.</summary>
    public bool Exists => _endFolios.GeneratedFolios().Count > 0;
}
