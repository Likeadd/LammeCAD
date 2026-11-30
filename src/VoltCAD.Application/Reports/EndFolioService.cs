using VoltCAD.Application.Documents;
using VoltCAD.Application.Localization;
using VoltCAD.Application.Potentials;
using VoltCAD.Application.Terminals;
using VoltCAD.Domain;
using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Potentials;
using VoltCAD.Domain.Reports;
using VoltCAD.Domain.Symbols;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Application.Reports;

/// <summary>Demande de génération des folios de fin de dossier (types, emplacement, format, mise à jour, détachement).</summary>
public sealed record EndFolioRequest(IReadOnlySet<EndFolioKind> Kinds, EntityId? After = null, bool Update = false, bool Detach = false, GeneratedFolioOptions? Format = null,
    bool Renumber = false, string? Today = null, string? TransactionKey = null, bool SortSections = false)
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
            TypeSection = T("p20b.col.typesection"), Cores = T("p20b.col.cores"), Length = T("p20b.col.length"), Origin = T("p20b.col.origin"),
            Destination = T("p20b.col.destination"), WireNumber = T("p20b.col.wirenumber"), SectionColor = T("p20b.col.sectioncolor"), Cable = T("p20b.col.cable"),
            Upstream = T("p20b.col.upstream"), Downstream = T("p20b.col.downstream"), Reserved = T("p20b.col.reserved"),
            Wire = T("p20b.band.wire"), Core = T("p20b.band.core"), CableBand = T("p20b.band.cable"), Target = T("p20b.band.target"), Stage = T("p24.tp.stage"),
            KindName = k => T("explorer.kind." + k),
        };
    }

    /// <summary>Nom lisible d'une section : clé intégrée localisée, sinon le nom libre tel quel.</summary>
    public static string SectionName(string key, System.Globalization.CultureInfo? culture = null) =>
        VoltCAD.Domain.Dossier.FolioSections.IsBuiltIn(key) ? Text.Get("dossier.section." + key, culture ?? Text.Current) : key;

    private static readonly ReportDefinition BomDefinition = ReportTemplates.Bom with
    {
        Key = "endfolio.bom", Totals = false,
        Columns = new[] { "tags", "folio", "designation", "reference", "manufacturer", "quantity", "unit", "status" }.Select(f => new ReportColumn(f, "", ReportAggregate.None)).ToValueList(),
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

    /// <summary>Plan sans écriture (aperçu, refus éventuel).</summary>
    public EndFolioResult Preview(EndFolioRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var snapshot = ElectricalSnapshot.Take(_doc, _symbols, _potentials);
        return EndFolioGenerator.Plan(snapshot.Entities, Options(request), new Source(this, snapshot));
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
        var result = Preview(request);
        if (result.IsRefused) return new EndFolioOutcome(0, result);
        var name = Text.Get(request.TransactionKey ?? (request.Update ? "p20b.tx.update" : "p20b.tx.generate"));
        return new EndFolioOutcome(FolioPlanApplier.Apply(_doc, result.Plan, name), result);
    }
}
