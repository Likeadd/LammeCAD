using System.Globalization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Reports;

/// <summary>
/// Instantané indexé partagé par les collecteurs de rapports (calculs paresseux, un seul passage par moteur). <see cref="All"/>
/// exclut le contenu généré (<see cref="GeneratedContent"/>) : aucun collecteur ne le voit ; <see cref="GeneratedFolios"/> les liste.
/// </summary>
internal sealed class ReportContext
{
    private DeviceModel? _devices;
    private CrossReferences? _crossRefs;
    private List<(TerminalStrip Strip, List<Terminal> Terminals)>? _strips;

    public ReportContext(IEnumerable<Entity> entities, ISymbolCatalog symbols, IArticleCatalog? articles, PotentialResult? potentials, CrossReferences? crossRefs)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        var index = Snapshot.Index(entities);
        GeneratedFolios = GeneratedContent.Folios(index.Values);
        GeneratedIds = index.Values.Where(GeneratedContent.IsGenerated).Select(e => e.Id).ToHashSet();
        All = index.Values.Where(e => !GeneratedContent.IsGenerated(e)).ToDictionary(e => e.Id);
        Symbols = symbols;
        HasArticles = articles != null;
        Articles = articles ?? new InMemoryArticleCatalog();
        Potentials = potentials;
        _crossRefs = crossRefs;
        Folios = All.Values.OfType<Folio>().ToDictionary(f => f.Id);
        Info = All.Values.OfType<ProjectInfo>().MinBy(p => p.Id.Value);
        Tags = new TagSettings { Raw = Info?.Settings ?? ValueMap.Empty };
    }

    public Dictionary<EntityId, Entity> All { get; }
    /// <summary>Entités du contenu généré, exclues de <see cref="All"/>.</summary>
    public HashSet<EntityId> GeneratedIds { get; }
    public ISymbolCatalog Symbols { get; }
    public IArticleCatalog Articles { get; }
    /// <summary>Faux si le contexte a été construit sans catalogue d'articles (catalogue vide implicite).</summary>
    public bool HasArticles { get; }
    /// <summary><see cref="ProjectInfo"/> de plus petit Id (sélection existante), nul si absent.</summary>
    public ProjectInfo? Info { get; }
    public PotentialResult? Potentials { get; }
    public Dictionary<EntityId, Folio> Folios { get; }
    /// <summary>Folios portant du contenu généré (non listés par le rapport Folios).</summary>
    public HashSet<EntityId> GeneratedFolios { get; }
    public TagSettings Tags { get; }
    /// <summary>Format des emplacements de renvoi du projet.</summary>
    public CrossRefFormat XrefFormat => CrossRefFormats.From(Info?.Settings);
    public DeviceModel Devices => _devices ??= DeviceModel.Build(All.Values, Symbols);
    public CrossReferences CrossRefs => _crossRefs ??= CrossReferenceEngine.Build(All.Values, Symbols, Potentials, Devices);
    public List<(TerminalStrip Strip, List<Terminal> Terminals)> Strips => _strips ??= TerminalNumbering.Strips(All);

    public GridLocation Locate(EntityId folio, Point2 p) => FolioGrid.Locate(Folios.GetValueOrDefault(folio), folio, p);

    private LammeCAD.Domain.Dossier.FolioLabels? _labels;
    /// <summary>Numéros affichés des folios (préfixe, indice, libre).</summary>
    public LammeCAD.Domain.Dossier.FolioLabels FolioLabels => _labels ??= LammeCAD.Domain.Dossier.FolioNumbering.LabelsOf(All.Values);

    /// <summary>Numéro affiché du folio (« » si absent de l'instantané).</summary>
    public string FolioNumber(EntityId folio) => Folios.ContainsKey(folio) ? FolioLabels.Of(folio) : "";

    public string Position(SymbolInstance s) => Folios.ContainsKey(s.FolioId) ? CrossRefText.Location(Locate(s.FolioId, s.Position), XrefFormat, FolioLabels) : "";

    /// <summary>
    /// Aspects IEC 81346 (sans préfixe) : attribut <c>function</c>/<c>location</c> du composant puis du symbole, sinon segment
    /// « = » / « + » du repère, sinon réglages du folio puis du projet (ADR-0005 § 5).
    /// </summary>
    public (string Section, string Location) Aspects(ValueMap? component, ValueMap? symbol, string tag, EntityId? folio)
    {
        var (ff, fl) = folio is { } f ? Tags.FolioAspects(f) : ("", "");
        return (Attr(component, symbol, TagEngine.FunctionAttribute) ?? Segment(tag, '=') ?? ff,
                Attr(component, symbol, TagEngine.LocationAttribute) ?? Segment(tag, '+') ?? fl);
    }

    private static string? Attr(ValueMap? a, ValueMap? b, string key) =>
        a is { } x && x.TryGetValue(key, out var v) && v.Trim().Length > 0 ? v.Trim()
        : b is { } y && y.TryGetValue(key, out var w) && w.Trim().Length > 0 ? w.Trim()
        : null;

    /// <summary>
    /// Segment d'un repère IEC 81346 : « =A1+L2-K1 », '+' → « L2 » ; nul si absent ou vide. Un repère n'a de segments que s'il commence
    /// par un préfixe (« = », « + », « - ») ; chaque préfixe ouvre un segment (« DC+1 » n'a pas de localisation).
    /// </summary>
    internal static string? Segment(string? tag, char prefix)
    {
        var t = tag?.Trim();
        if (string.IsNullOrEmpty(t) || t[0] is not ('=' or '+' or '-')) return null;
        for (int i = 0; i < t.Length;)
        {
            int end = t.IndexOfAny(new[] { '=', '+', '-' }, i + 1);
            if (end < 0) end = t.Length;
            if (t[i] == prefix && t[(i + 1)..end].Trim() is { Length: > 0 } s) return s;
            i = end;
        }
        return null;
    }

    /// <summary>Premier article connu des entrées d'un texte de référence (pour les colonnes fabricant/fournisseur/famille).</summary>
    public Article? FirstArticle(string? refText) =>
        ArticleRefText.Parse(refText).Entries.Select(e => Articles.Find(e.Reference)).FirstOrDefault(a => a != null);

    /// <summary>Localisation d'un objet logique (origine/destination de câble) ; vide si inconnue.</summary>
    public string LocationOf(EntityId? id) => id is { } x ? All.GetValueOrDefault(x) switch
    {
        TerminalStrip s => s.Location.Trim(),
        Component c => Aspects(c.Attributes, null, c.Tag, null).Location,
        PlcDevice p => Aspects(p.Attributes, null, p.Tag, null).Location,
        _ => "",
    } : "";

    /// <summary>Repère d'un objet logique (origine/destination de câble).</summary>
    public string TagOf(EntityId? id) => id is { } x ? All.GetValueOrDefault(x) switch
    {
        TerminalStrip s => s.Tag,
        Component c => c.Tag,
        PlcDevice p => p.Tag,
        SymbolInstance s => Devices.DeviceOf(s.Id)?.Tag ?? s.Tag,
        _ => "",
    } : "";
}
