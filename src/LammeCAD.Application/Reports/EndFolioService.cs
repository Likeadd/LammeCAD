using LammeCAD.Application.Variants;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Potentials;
using LammeCAD.Application.Terminals;
using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Application.Reports;

/// <summary>Demande de génération des folios de fin de dossier (types, emplacement, format, mise à jour, détachement).</summary>
public sealed record EndFolioRequest(IReadOnlySet<EndFolioKind> Kinds, EntityId? After = null, bool Update = false, bool Detach = false, GeneratedFolioOptions? Format = null,
    bool Renumber = false, string? Today = null, string? TransactionKey = null, bool SortSections = false,
    IReadOnlyList<EntityId>? RemoveFolios = null, bool? StoreSortSections = null)
{
    public static readonly IReadOnlySet<EndFolioKind> AllKinds = new HashSet<EndFolioKind>
        { EndFolioKind.Summary, EndFolioKind.TerminalPlan, EndFolioKind.Bom, EndFolioKind.Cables, EndFolioKind.Wires };
}

/// <summary>Résultat : nombre d'entités écrites (0 = refus ou déjà à jour) et détail (folios modifiés à la main, pages produites).</summary>
public sealed record EndFolioOutcome(int Changes, EndFolioResult Result);

/// <summary>
/// Folios de fin de dossier (P20/b) : liste des folios, plans de borniers, nomenclature, liste des câbles, repères de fils. Le plan est calculé
/// sur un état virtuel du projet (numérotation finale), puis appliqué en UNE transaction (une étape d'annulation). Les folios générés
/// modifiés à la main sont refusés (ou détachés sur demande) ; rien n'est écrit en cas de refus.
/// </summary>
public sealed class EndFolioService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _symbols;
    private readonly PotentialService? _potentials;
    private readonly Func<IArticleCatalog?> _articles;
    private readonly TimeProvider _clock;

    public EndFolioService(ProjectDocument doc, ISymbolCatalog symbols, PotentialService? potentials, Func<IArticleCatalog?>? articles = null, TimeProvider? clock = null)
    {
        _doc = doc; _symbols = symbols; _potentials = potentials; _articles = articles ?? (() => null); _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Libellés de la langue courante.</summary>
    public static EndFolioLabels Labels(System.Globalization.CultureInfo? culture = null)
    {
        var c = culture ?? Text.Current;
        string T(string key) => Text.Get(key, c);
        return new EndFolioLabels
        {
            Cover = T("dossier.label.cover"), Section = T("dossier.col.section"), Client = T("dossier.cover.client"), Job = T("dossier.cover.job"),
            Address = T("dossier.cover.address"), Author = T("dossier.cover.author"), Date = T("dossier.cover.date"), Description = T("dossier.cover.description"),
            Unknown = T("dossier.bom.unknown"), SectionName = k => SectionName(k, c),
            Summary = T("p20b.label.summary"), TerminalPlan = T("p20b.label.terminal"), Bom = T("p20b.label.bom"), Cables = T("p20b.label.cables"), Wires = T("p20b.label.wires"),
            FolioNumber = T("p20b.col.folionumber"), Designation = T("p20b.col.designation"), Kind = T("p20b.col.kind"), Revision = T("p20b.col.revision"), Tag = T("p20b.col.tag"),
            Folio = T("p20b.col.folio"), Reference = T("p20b.col.reference"), Manufacturer = T("p20b.col.manufacturer"), Quantity = T("p20b.col.quantity"),
            Name = T("endlist.col.name"), Family = T("endlist.col.family"), Supplier = T("endlist.col.supplier"), SupplierReference = T("endlist.col.supplierReference"),
            Location = T("endlist.col.location"),
            TypeSection = T("p20b.col.typesection"), Cores = T("p20b.col.cores"), Length = T("p20b.col.length"), Origin = T("p20b.col.origin"),
            Destination = T("p20b.col.destination"), WireNumber = T("p20b.col.wirenumber"), SectionColor = T("p20b.col.sectioncolor"), Cable = T("p20b.col.cable"),
            Upstream = T("p20b.col.upstream"), Downstream = T("p20b.col.downstream"), Reserved = T("p20b.col.reserved"),
            Wire = T("p20b.band.wire"), Core = T("p20b.band.core"), CableBand = T("p20b.band.cable"), Target = T("p20b.band.target"), Stage = T("p24.tp.stage"),
            KindName = k => T("explorer.kind." + k),
        };
    }

    /// <summary>Nom lisible d'une section : clé intégrée localisée, sinon le nom libre tel quel.</summary>
    public static string SectionName(string key, System.Globalization.CultureInfo? culture = null) =>
        LammeCAD.Domain.Dossier.FolioSections.IsBuiltIn(key) ? Text.Get("dossier.section." + key, culture ?? Text.Current) : key;

    private static readonly ReportDefinition BomDefinition = ReportTemplates.Bom with
    {
        Key = "endfolio.bom", Totals = false,
        Columns = new[] { "tags", "folio", "designation", "reference", "manufacturer", "quantity", "unit", "status", "family", "supplier", "supplierReference", "location" }
            .Select(f => new ReportColumn(f, "", ReportAggregate.None)).ToValueList(),
    };

    private static readonly ReportDefinition CablesDefinition = ReportTemplates.Cables with
    {
        Key = "endfolio.cables", Totals = false,
        Columns = new[] { "tag", "type", "designation", "cores", "length", "from", "to" }.Select(f => new ReportColumn(f, "", ReportAggregate.None)).ToValueList(),
    };

    private sealed class Source(EndFolioService s, ElectricalSnapshot snapshot) : IEndFolioSource
    {
        public ReportTable Bom(IReadOnlyList<Entity> entities) => ReportEngine.Run(entities, s._symbols, s._articles(), snapshot.Potentials, null, BomDefinition);
        public ReportTable Cables(IReadOnlyList<Entity> entities) => ReportEngine.Run(entities, s._symbols, s._articles(), snapshot.Potentials, null, CablesDefinition);
        public ConnectionReport Connections(IReadOnlyList<Entity> entities) => ConnectionLists.Build(entities, s._symbols, snapshot.Potentials);
    }

    private EndFolioOptions Options(EndFolioRequest r) => new()
    {
        Kinds = r.Kinds, After = r.After, Update = r.Update, Detach = r.Detach, Format = r.Format, Labels = Labels(), Renumber = r.Renumber, SortSections = r.SortSections,
        Today = r.Today ?? _clock.GetLocalNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>Réglage projet : classer les folios de chaque section par numéro affiché (<see cref="EndFolioRequest.SortSections"/>). Faux si absent.</summary>
    public const string SortSectionsKey = "dossier.sort.sections";

    public bool SortSectionsSetting => _doc.Info?.Settings.TryGetValue(SortSectionsKey, out var v) == true && v == "1";

    /// <summary>
    /// Folios de type page de garde qui ne sont plus des folios générés (détachés ou dessinés à la main) ; avec <paramref name="includeModified"/>,
    /// aussi la garde générée modifiée à la main (qui serait détachée par cette génération). Une nouvelle garde les doublerait.
    /// </summary>
    public IReadOnlyList<Folio> DetachedCovers(bool includeModified)
    {
        var list = _doc.Folios.Where(f => f.Kind == FolioKind.Cover && !EndFolioGenerator.IsGeneratedFolio(f)).ToList();
        if (includeModified)
        {
            var modified = Modified().Where(m => EndFolioMarks.KindOf(m.Group) == EndFolioKind.Cover).Select(m => m.Folio).ToHashSet();
            list.AddRange(_doc.Folios.Where(f => modified.Contains(f.Id)));
        }
        return list;
    }

    /// <summary>Plan sans écriture (aperçu, refus éventuel). Avec des folios à retirer, le plan est calculé après leur retrait (annulé ensuite).</summary>
    public EndFolioResult Preview(EndFolioRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RemoveFolios is { Count: > 0 } && !_doc.InTransaction)
        {
            using var tx = _doc.Begin("aperçu");
            RemoveAll(tx, request.RemoveFolios);
            return PlanNow(request);   // tx non validée : retrait annulé
        }
        return PlanNow(request);
    }

    private EndFolioResult PlanNow(EndFolioRequest request)
    {
        var snapshot = ElectricalSnapshot.TakeOutput(_doc, _symbols, _potentials);
        // folios absents de la variante active : leurs numéros restent pris, et la renumérotation générale (qui ne les verrait pas) est écartée
        var view = VariantProjection.Current(_doc);
        var hidden = _doc.Folios.Where(f => !view.Contains(f.Id)).Select(f => f.Number).ToValueList();
        return EndFolioGenerator.Plan(snapshot.Entities, Options(request) with { ReservedNumbers = hidden, Renumber = request.Renumber && hidden.Count == 0 }, new Source(this, snapshot));
    }

    private int RemoveAll(Transaction tx, IReadOnlyList<EntityId> ids)
    {
        int n = 0;
        foreach (var id in ids.Distinct())
            if (_doc.Get<Folio>(id) != null) { tx.RemoveCascade(id); n++; }
        return n;
    }

    /// <summary>Folios générés modifiés à la main (empreinte ou contenu ajouté).</summary>
    public IReadOnlyList<ModifiedGeneratedFolio> Modified() => EndFolioGenerator.FindModified(_doc.Entities.ToList());

    /// <summary>Folios de fin de dossier présents (marque et identifiant dérivé).</summary>
    public IReadOnlyList<Folio> GeneratedFolios() => _doc.Folios.Where(EndFolioGenerator.IsGeneratedFolio).ToList();

    /// <summary>
    /// Génère ou met à jour en UNE transaction. Refus (<see cref="EndFolioResult.IsRefused"/>) : rien n'est écrit, le résultat liste les folios
    /// modifiés ; relancer avec <see cref="EndFolioRequest.Detach"/> les détache (ils deviennent des folios dessinés ordinaires).
    /// </summary>
    public EndFolioOutcome Generate(EndFolioRequest request)
    {
        var name = Text.Get(request.TransactionKey ?? (request.Update ? "p20b.tx.update" : "p20b.tx.generate"));
        bool store = request.StoreSortSections is { } want && want != SortSectionsSetting && _doc.Info != null;
        if (request.RemoveFolios is not { Count: > 0 } && !store)
        {
            var plain = PlanNow(request);
            if (plain.IsRefused) return new EndFolioOutcome(0, plain);
            return new EndFolioOutcome(FolioPlanApplier.Apply(_doc, plain.Plan, name), plain);
        }
        // retrait de folios et/ou réglage projet : même étape d'annulation que la génération ; refus = rien d'écrit (la transaction est annulée)
        using var tx = _doc.Begin(name);
        int changes = request.RemoveFolios is { Count: > 0 } r ? RemoveAll(tx, r) : 0;
        var result = PlanNow(request);
        if (result.IsRefused) return new EndFolioOutcome(0, result);
        if (store)
        {
            var info = _doc.Info!;
            tx.Update(info with { Settings = info.Settings.With(SortSectionsKey, request.StoreSortSections == true ? "1" : "0") });
            changes++;
        }
        changes += FolioPlanApplier.Apply(_doc, result.Plan, name);
        tx.Commit();
        return new EndFolioOutcome(changes, result);
    }
}
