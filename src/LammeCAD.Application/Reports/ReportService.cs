using LammeCAD.Application.Variants;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Reports;

/// <summary>
/// Rapports, nomenclature et comparaison sur le document courant (F-08, F-09). Lecture seule, sauf <see cref="GenerateFolios"/>
/// (UNE transaction). <c>articles</c> : fournisseur du catalogue courant (nul = catalogue vide, tous les articles « inconnus »).
/// Les potentiels et les renvois croisés sont calculés sur le même instantané que le rapport.
/// </summary>
public sealed class ReportService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _symbols;
    private readonly PotentialService? _potentials;
    private readonly Func<IArticleCatalog?> _articles;

    public ReportService(ProjectDocument doc, ISymbolCatalog symbols, PotentialService? potentials, Func<IArticleCatalog?>? articles = null)
    {
        _doc = doc; _symbols = symbols; _potentials = potentials; _articles = articles ?? (() => null);
    }

    private IArticleCatalog Catalog => _articles() ?? new InMemoryArticleCatalog();

    /// <summary>Exécute une définition (modèle prédéfini ou personnalisée). Définition invalide → <see cref="ArgumentException"/>.</summary>
    public ReportTable Run(ReportDefinition definition)
    {
        var s = ElectricalSnapshot.TakeOutput(_doc, _symbols, _potentials);
        var xref = CrossReferenceEngine.Build(s.Entities, _symbols, s.Potentials);
        return ReportEngine.Run(s.Entities, _symbols, _articles(), s.Potentials, xref, definition);
    }

    /// <summary>Nomenclature courante ; <paramref name="filter"/> porte sur les occurrences (avant regroupement).</summary>
    public Bom BuildBom(Func<BomOccurrence, bool>? filter = null) =>
        BomBuilder.Build(VariantProjection.Current(_doc).Entities.ToList(), _symbols, Catalog, filter);

    /// <summary>Nomenclature d'une variante, active ou non ; nul : tout le projet.</summary>
    public Bom BuildBomOf(string? variant) =>
        BomBuilder.Build((variant == null ? _doc : VariantProjection.Build(_doc, variant)).Entities.ToList(), _symbols, Catalog, null);

    /// <summary>Écarts entre une nomenclature de référence (enregistrée avant) et la nomenclature courante. Devises différentes → <see cref="ArgumentException"/>.</summary>
    public BomDiff CompareTo(Bom reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return BomComparer.Compare(reference, BuildBom());
    }

    /// <summary>Plan de folios du rapport (aperçu, aucune écriture) : diff avec les folios générés existants.</summary>
    public GeneratedFolioPlan PlanFolios(ReportDefinition definition, GeneratedFolioOptions? options = null)
    {
        var table = Run(definition);
        return ReportFolioGenerator.Plan(VariantProjection.PlanningEntities(_doc), ReportFolioGenerator.OwnerOf(table.Key), table, options);
    }

    /// <summary>
    /// Génère ou régénère les folios du rapport en UNE transaction (une étape d'annulation). Le plan est recalculé sur l'état courant
    /// à chaque appel (il ne porte pas d'état attendu : pas de plan périmé possible). Retourne le nombre d'entités ajoutées, mises à jour
    /// ou retirées (0 = déjà à jour, aucune étape d'annulation). Le texte ajouté à la main sur le calque <c>gen.report.*</c> est supprimé.
    /// </summary>
    public int GenerateFolios(ReportDefinition definition, GeneratedFolioOptions? options = null) =>
        FolioPlanApplier.Apply(_doc, PlanFolios(definition, options), $"Folios du rapport « {definition.Title} »");
}
