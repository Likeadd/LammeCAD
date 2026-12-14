using LammeCAD.Application.Variants;
using LammeCAD.Application.Documents;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Layout;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Layout;

/// <summary>
/// Implantation d'armoire en lecture (F-12) : contexte, contrôles, liste d'implantation et liste « À placer » du document courant.
/// Les résultats sont mis en cache par révision du document et du catalogue d'articles ; pendant une transaction ouverte, rien n'est
/// mis en cache (l'état courant n'est pas validé). Les contrôles sont géométriques sur des seuils saisis : ni IEC 61439 ni distance d'isolement.
/// </summary>
public sealed class LayoutService
{
    private readonly ProjectDocument _doc;
    private readonly Func<ISymbolCatalog> _symbols;
    private readonly Func<IArticleCatalog?> _articles;
    private int _catalogRevision;
    private (int Doc, int Catalog, IArticleCatalog? Articles, ISymbolCatalog Symbols)? _key;
    private LayoutContext? _context;
    private LayoutReport? _report;
    private LayoutTable? _table;
    private IReadOnlyList<LayoutPlaceable>? _toPlace;

    public LayoutService(ProjectDocument doc, ISymbolCatalog symbols, Func<IArticleCatalog?>? articles = null)
        : this(doc, () => symbols, articles) { }

    public LayoutService(ProjectDocument doc, Func<ISymbolCatalog> symbols, Func<IArticleCatalog?>? articles = null)
    {
        _doc = doc;
        _symbols = symbols;
        _articles = articles ?? (() => null);
    }

    /// <summary>Levé quand le catalogue d'articles a changé (les emprises sont recalculées sans transaction : rien n'est persisté).</summary>
    public event EventHandler? Invalidated;

    public const string Disclaimer = LayoutReport.Disclaimer;

    /// <summary>À appeler quand le contenu du catalogue d'articles a changé (changement de référence détecté automatiquement).</summary>
    public void InvalidateCatalog()
    {
        _catalogRevision++;
        Invalidated?.Invoke(this, EventArgs.Empty);
    }

    private void Ensure()
    {
        var articles = _articles();
        var symbols = _symbols();
        var key = (_doc.Revision, _catalogRevision, articles, symbols);
        if (!_doc.InTransaction && _key.HasValue && _key.Value.Equals(key) && _context != null) return;
        _context = LayoutContext.Create(_doc.Entities.ToList(), symbols, articles ?? new InMemoryArticleCatalog());
        _outputContext = null; _outputFill = null;
        _report = null; _table = null; _toPlace = null; _fill = null; _fillDone = false; _routes = null; _routesDone = false;
        _key = _doc.InTransaction ? null : key;
    }

    private DuctFillReport? _fill;
    private bool _fillDone;

    /// <summary>
    /// Source du taux de remplissage des goulottes (listes de raccordement et réglages du projet, fournis par l'application) : nulle = non calculé.
    /// Un réglage illisible (<see cref="FormatException"/>) donne « non calculé » plutôt qu'un contrôle en échec.
    /// </summary>
    public Func<LayoutContext, DuctFillReport?>? DuctFillSource { get; set; }

    /// <summary>
    /// Taux de remplissage des goulottes de l'état courant (mis en cache comme le contexte) ; nul sans source ou sans goulotte dans le projet
    /// (le calcul passe par les potentiels et n'est lancé que s'il y a quelque chose à contrôler).
    /// </summary>
    public DuctFillReport? DuctFill
    {
        get
        {
            Ensure();
            if (_fillDone) return _fill;
            _fillDone = true;
            if (DuctFillSource == null || !_context!.Items.Any(i => i.Kind == LayoutItemKind.Duct)) return _fill = null;
            try { return _fill = DuctFillSource(_context!); }
            catch (FormatException) { return _fill = null; }
        }
    }

    /// <summary>Instantané indexé de l'état courant.</summary>
    public LayoutContext Context { get { Ensure(); return _context!; } }

    private LayoutContext? _outputContext;
    private DuctFillReport? _outputFill;

    /// <summary>Armoires de la variante active (impression, exports, contrôles, nomenclatures) ; sans variante active : <see cref="Context"/>.</summary>
    public LayoutContext OutputContext
    {
        get
        {
            Ensure();
            var view = Variants.VariantProjection.Current(_doc);
            if (ReferenceEquals(view, _doc)) return _context!;
            return _outputContext ??= LayoutContext.Create(view.Entities.ToList(), _symbols(), _articles() ?? new InMemoryArticleCatalog());
        }
    }

    /// <summary>Contexte d'implantation d'un état hypothétique du document (avant écriture), avec les catalogues du service.</summary>
    public LayoutContext ContextOf(IEnumerable<Entity> entities) => LayoutContext.Create(entities.ToList(), _symbols(), _articles() ?? new InMemoryArticleCatalog());

    public DuctFillReport? OutputDuctFill
    {
        get
        {
            var ctx = OutputContext;
            if (ReferenceEquals(ctx, _context)) return DuctFill;
            if (_outputFill != null || DuctFillSource == null || ctx.Items.All(i => i.Kind != LayoutItemKind.Duct)) return _outputFill;
            try { return _outputFill = DuctFillSource(ctx); }
            catch (FormatException) { return null; }
        }
    }

    private Domain.Cables.WireRouteReport? _routes;
    private bool _routesDone, _showRoutes;

    /// <summary>Source du routage des fils (listes de raccordement fournies par l'application) : nulle = non calculé.</summary>
    public Func<LayoutContext, Domain.Cables.WireRouteReport?>? RoutesSource { get; set; }

    /// <summary>Tracés des fils superposés aux vues d'implantation (bascule d'affichage, non persistée).</summary>
    public bool ShowRoutes
    {
        get => _showRoutes;
        set
        {
            if (_showRoutes == value) return;
            _showRoutes = value;
            InvalidateCatalog();   // nouveau contexte : les scènes d'implantation en cache sont recalculées
        }
    }

    /// <summary>Routage des fils de l'état courant (mis en cache comme le contexte) ; nul sans source.</summary>
    public Domain.Cables.WireRouteReport? Routes
    {
        get
        {
            Ensure();
            if (_routesDone) return _routes;
            _routesDone = true;
            return _routes = RoutesSource?.Invoke(_context!);
        }
    }

    /// <summary>Tracés à dessiner : <see cref="Routes"/> si <see cref="ShowRoutes"/>, sinon nul.</summary>
    public Domain.Cables.WireRouteReport? ShownRoutes => ShowRoutes ? Routes : null;

    /// <summary>Anomalies de toutes les armoires.</summary>
    public LayoutReport Report { get { Ensure(); return _report ??= LayoutChecker.Check(OutputContext, null, OutputDuctFill); } }

    /// <summary>Anomalies d'une armoire (contrôle à la demande, non mis en cache).</summary>
    public LayoutReport ReportFor(EntityId enclosure) => LayoutChecker.Check(OutputContext, enclosure, OutputDuctFill);

    /// <summary>Liste d'implantation de toutes les armoires.</summary>
    public LayoutTable Table { get { Ensure(); return _table ??= LayoutTable.Build(OutputContext, Report); } }

    public LayoutTable TableFor(EntityId enclosure) => LayoutTable.Build(OutputContext, Report, enclosure);

    public IReadOnlyList<Enclosure> Enclosures => Context.Enclosures;

    /// <summary>
    /// Éléments d'implantation orphelins : leur objet du schéma (composant, bornier, automate) n'existe plus ou n'est plus du bon type. Ils ne sont
    /// jamais supprimés en silence : ils restent dessinés (marqueur « ? », couleur d'anomalie) et signalés « Cible absente » jusqu'à une suppression explicite.
    /// </summary>
    public IReadOnlyList<LayoutItem> Orphans
    {
        get
        {
            var ctx = Context;
            return ctx.Items.Where(i => !i.IsOwn && i.Error() == null && !ctx.Target(i).Valid).ToList().AsReadOnly();
        }
    }

    /// <summary>
    /// Synchronisation avec le schéma (<c>layout.bom.sync</c>) : l'implantation lit toujours le schéma en direct (repère, article, encombrement),
    /// la synchronisation n'écrit donc rien ; elle dresse l'état : tout objet du schéma non placé (avec ou sans article), les encombrements inconnus
    /// (article absent du catalogue ou sans dimension) et les orphelins.
    /// </summary>
    public LayoutSyncReport Sync()
    {
        var ctx = Context;
        var toPlace = ToPlace;
        int withArticle = toPlace.Count(p => p.ArticleText.Length > 0);
        var unknown = new List<(LayoutPlaceable Placeable, string Detail)>();
        foreach (var p in toPlace)
        {
            var size = LayoutSizes.Resolve(new LayoutItem { Id = default, EnclosureId = default, Kind = p.Kind, Target = p.Target }, ctx);
            if (!size.IsKnown) unknown.Add((p, size.Detail));
        }
        return new LayoutSyncReport(toPlace, withArticle, toPlace.Count - withArticle, unknown, Orphans);
    }

    /// <summary>
    /// Liste « À placer » : équipements, borniers et automates non placés dans une armoire ; ceux dont la localisation vaut celle d'une
    /// armoire (anomalie <see cref="LayoutIssueKind.Unplaced"/>) d'abord, puis les autres ; chaque groupe trié par repère naturel.
    /// </summary>
    public IReadOnlyList<LayoutPlaceable> ToPlace
    {
        get
        {
            Ensure();
            if (_toPlace != null) return _toPlace;
            var ctx = _context!;
            var placed = ctx.Items.Where(i => !i.IsOwn && i.Error() == null).Select(i => ctx.Target(i).DeviceId).Where(d => d != null).Select(d => d!.Value).ToHashSet();
            var unplaced = Report.Issues.Where(i => i.Kind == LayoutIssueKind.Unplaced).Select(i => i.Subject).ToHashSet();
            var rest = ctx.Placeables.Where(p => !placed.Contains(p.DeviceId)).ToList();
            return _toPlace = rest.Where(p => unplaced.Contains(p.DeviceId)).Concat(rest.Where(p => !unplaced.Contains(p.DeviceId))).ToList().AsReadOnly();
        }
    }
}

/// <summary>État de la synchronisation implantation / schéma (lecture seule) : objets à placer, avec ou sans article, encombrements inconnus, orphelins.</summary>
public sealed record LayoutSyncReport(IReadOnlyList<LayoutPlaceable> ToPlace, int WithArticle, int WithoutArticle,
    IReadOnlyList<(LayoutPlaceable Placeable, string Detail)> UnknownSize, IReadOnlyList<LayoutItem> Orphans);
