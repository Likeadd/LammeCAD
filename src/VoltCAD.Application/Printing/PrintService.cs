using VoltCAD.Application.Documents;
using VoltCAD.Application.Layout;
using VoltCAD.Domain.CrossRef;
using VoltCAD.Domain.Drawing;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Potentials;
using VoltCAD.Domain.Printing;
using VoltCAD.Domain.Symbols;

namespace VoltCAD.Application.Printing;

/// <summary>Travail d'impression : planification et dessin papier de chaque folio retenu.</summary>
public sealed record PrintPlan(PrintSettings Settings, PrintJob Job, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> Pages, IReadOnlyList<string> Warnings);

/// <summary>
/// Réglages d'impression et de cartouche (une transaction = une étape d'annulation chacun) et planification des travaux (F-14). Aucune dépendance
/// WPF. Les dessins sont mis en cache par révision du document ; potentiels et renvois croisés sont recalculés pour la révision courante
/// (jamais périmés : le dessin papier ne recalcule rien lui-même).
/// </summary>
public sealed class PrintService
{
    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _symbols;
    private readonly Func<LayoutService?> _layout;
    private int _cacheRevision = -1;
    private readonly Dictionary<EntityId, FolioDrawing> _cache = new();
    private (PotentialResult Potentials, CrossReferences CrossRefs)? _computed;
    private ISymbolCatalog? _cacheSymbols;

    public PrintService(ProjectDocument doc, ISymbolCatalog symbols, Func<LayoutService?>? layout = null)
    {
        _doc = doc; _symbols = symbols; _layout = layout ?? (() => null);
    }

    /// <summary>Nombre de dessins construits depuis la création (tests de cache).</summary>
    public int DrawingsBuilt { get; private set; }

    public (PrintSettings Settings, IReadOnlyList<string> Warnings) Settings
    {
        get { var (s, w) = PrintSettings.Read(_doc.Info); return (s, w); }
    }

    /// <summary>Enregistre les réglages en UNE transaction (« Mise en page d'impression ») ; réglages invalides → <see cref="ArgumentException"/> ; inchangés → rien.</summary>
    public void SetSettings(PrintSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.Error() is { } e) throw new ArgumentException(e, nameof(s));
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var next = s.Write(info);
        if (next == info) return;
        using var tx = _doc.Begin("Mise en page d'impression");
        tx.Update(next);
        tx.Commit();
    }

    /// <summary>Modèle de cartouche (<c>standard</c> / <c>extended</c>) et saisies <c>titleblock.*</c> en UNE transaction ; valeur blanche : saisie retirée.</summary>
    public void SetTitleBlock(TitleBlockTemplate template, IReadOnlyDictionary<string, string> fields)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(fields);
        if (template.Id is not ("standard" or "extended")) throw new ArgumentException($"cartouche inconnu : {template.Id}", nameof(template));
        var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
        var m = info.Settings.With(TitleBlocks.SettingTemplate, template.Id);
        foreach (var (k, v) in fields)
        {
            if (!TitleBlocks.UserFields.Contains(k)) throw new ArgumentException($"champ de cartouche inconnu : {k}", nameof(fields));
            var t = (v ?? "").Trim();
            if (t.Length > 200 || t.Any(char.IsControl)) throw new ArgumentException($"« {k} » : 200 caractères au plus, sans caractère de contrôle", nameof(fields));
            m = t.Length == 0 ? m.Without(k) : m.With(k, t);
        }
        var next = info with { Settings = m };
        if (next == info) return;
        using var tx = _doc.Begin("Cartouche");
        tx.Update(next);
        tx.Commit();
    }

    /// <summary>Dessin papier d'un folio, mis en cache pour la révision courante (hors transaction ouverte : rien n'est mémorisé).</summary>
    public FolioDrawing Drawing(Folio folio)
    {
        ArgumentNullException.ThrowIfNull(folio);
        var entities = _doc.Entities.ToList();
        bool cacheable = !_doc.InTransaction;
        if (!cacheable || _cacheRevision != _doc.Revision || !ReferenceEquals(_cacheSymbols, _symbols))
        {
            _cache.Clear(); _computed = null; _cacheRevision = cacheable ? _doc.Revision : -1; _cacheSymbols = _symbols;
        }
        if (cacheable && _cache.TryGetValue(folio.Id, out var hit)) return hit;
        if (_computed == null)
        {
            var pots = new PotentialEngine(_symbols).Compute(entities.OfType<FolioEntity>());
            var computed = (pots, CrossReferenceEngine.Build(entities, _symbols, pots));
            if (!cacheable) return Build(folio, entities, computed);
            _computed = computed;
        }
        var d = Build(folio, entities, _computed.Value);
        if (cacheable) _cache[folio.Id] = d;
        return d;
    }

    private FolioDrawing Build(Folio folio, List<Entity> entities, (PotentialResult Potentials, CrossReferences CrossRefs) c)
    {
        DrawingsBuilt++;
        var info = _doc.Info;
        var inputs = new DrawingInputs(c.Potentials, c.CrossRefs, _layout()?.Context, _doc.Folios.Count(), TitleBlocks.Resolve(info));
        return FolioDrawingBuilder.Build(folio, entities, _symbols, inputs);
    }

    /// <summary>Planifie un travail : folios retenus par <paramref name="selection"/>, réglages <paramref name="settings"/> (défaut : ceux du projet).</summary>
    public PrintPlan Plan(FolioSelection selection, PrintSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var warnings = new List<string>();
        var s = settings;
        if (s == null)
        {
            var (read, w) = PrintSettings.Read(_doc.Info);
            s = read;
            warnings.AddRange(w);
        }
        var (folios, selWarnings, selError) = selection.Check(_doc.Folios);
        warnings.AddRange(selWarnings);
        if (selError != null) throw new InvalidOperationException(selError);
        var job = PrintLayout.Plan(folios.ToList(), s, _doc.Info?.Name ?? "");
        warnings.AddRange(job.Warnings);
        var byId = folios.ToDictionary(f => f.Id);
        var pages = job.Pages.Select(p => (Drawing(byId[p.FolioId]), p)).ToList();
        return new PrintPlan(s, job, pages, warnings);
    }
}
