using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Power;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Verification;

/// <summary>Règle de vérification (intégrée ou d'extension). Évaluation pure : lit le contexte, rend des constats.</summary>
public interface IVerificationRule
{
    RuleDescriptor Descriptor { get; }
    IEnumerable<Finding> Evaluate(VerificationContext ctx);
}

/// <summary>
/// Instantané indexé d'une vérification : réutilise l'instantané des rapports (équipements, renvois, potentiels fournis) et ne
/// calcule chaque moteur qu'une fois, à la demande. Le potentiel n'est jamais calculé ici : l'appelant le fournit (ou non).
/// Contenu généré exclu comme dans les rapports.
/// </summary>
public sealed class VerificationContext
{
    private readonly PowerReport? _power;
    private readonly LayoutContext? _layoutCtx;
    private PowerReport? _powerComputed;
    private LayoutContext? _layoutBuilt;
    private LayoutReport? _layout;
    private readonly Dictionary<ReportSource, List<ReportRecord>> _records = new();

    // entities : tout le document (Id en double ou entité nulle : ArgumentException) ; articles nul : règles article.* non évaluées ;
    // potentials nul : règles dépendantes non évaluées ; power / layout : résultats déjà calculés (sinon calculés une fois, à la demande).
    public VerificationContext(IEnumerable<Entity> entities, ISymbolCatalog symbols, IArticleCatalog? articles, PotentialResult? potentials,
        VerificationSettings? settings = null, PowerReport? power = null, LayoutContext? layout = null, IReadOnlyList<IVerificationRule>? extraRules = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        Report = new ReportContext(entities, symbols, articles, potentials, null);
        Settings = settings ?? VerificationSettings.Read(Report.Info);
        _power = power;
        _layoutCtx = layout;
        ExtraRules = extraRules ?? Array.Empty<IVerificationRule>();
    }

    /// <summary>Sur un instantané de rapport existant (équipements et renvois partagés, aucun recalcul).</summary>
    internal VerificationContext(ReportContext report, VerificationSettings? settings = null)
    {
        Report = report;
        Settings = settings ?? VerificationSettings.Read(report.Info);
        ExtraRules = Array.Empty<IVerificationRule>();
    }

    internal ReportContext Report { get; }
    public VerificationSettings Settings { get; }
    public IReadOnlyList<IVerificationRule> ExtraRules { get; }
    public ISymbolCatalog Symbols => Report.Symbols;
    public IReadOnlyDictionary<EntityId, Entity> All => Report.All;
    public ProjectInfo? Info => Report.Info;
    public bool HasArticleCatalog => Report.HasArticles;
    public bool HasPotentials => Report.Potentials != null;
    public PotentialResult? Potentials => Report.Potentials;

    /// <summary>Bilan de puissance fourni, sinon calculé une seule fois.</summary>
    public PowerReport Power => _power ?? (_powerComputed ??= PowerBalance.Compute(Report.All.Values));

    /// <summary>Contrôle d'implantation, calculé une seule fois.</summary>
    public LayoutReport Layout => _layout ??= LayoutChecker.Check(_layoutCtx ?? (_layoutBuilt ??= LayoutContext.FromReport(Report)));

    /// <summary>Désignation lisible d'une entité (repère, n° de fil, désignation de borne…), sinon son Id.</summary>
    public string Describe(EntityId id) => ReportSources.Describe(Report, id);

    /// <summary>Numéro du folio, nul s'il est absent de l'instantané.</summary>
    public int? FolioNumber(EntityId folio) => Report.Folios.TryGetValue(folio, out var f) ? f.Number : null;

    /// <summary>Enregistrements d'une source de rapport, collectés une seule fois par contexte (partagés entre règles).</summary>
    internal List<ReportRecord> Records(ReportSource source)
    {
        if (!_records.TryGetValue(source, out var list)) _records[source] = list = ReportSources.Collect(Report, source);
        return list;
    }

    /// <summary>Folio de l'entité (le folio lui-même, ou celui d'une entité dessinée) s'il existe dans l'instantané.</summary>
    internal EntityId? FolioOf(EntityId? entity)
    {
        if (entity is not { } id) return null;
        var f = Report.All.GetValueOrDefault(id) switch
        {
            FolioEntity fe => fe.FolioId,
            Folio fo => fo.Id,
            // équipement : folio de sa représentation de référence (bobine, sinon premier membre)
            Component c => Report.Devices.Devices.FirstOrDefault(d => d.Component?.Id == c.Id)?.Anchor.Symbol.FolioId,
            _ => (EntityId?)null,
        };
        return f is { } x && Report.Folios.ContainsKey(x) ? x : null;
    }
}
