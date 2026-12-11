using LammeCAD.Application.Variants;
using LammeCAD.Domain;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Layout;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Printing;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Printing;

/// <summary>Travail d'impression : planification et dessin papier de chaque folio retenu.</summary>
public sealed record PrintPlan(PrintSettings Settings, PrintJob Job, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> Pages, IReadOnlyList<string> Warnings);

/// <summary>Plan de modification des cartouches calculé sur la révision <see cref="DocumentRevision"/> du document (pur : rien n'est écrit avant <see cref="PrintService.ApplyTitleBlock"/>).</summary>
public sealed record TitleBlockPlan(string Name, int DocumentRevision, IReadOnlyList<Entity> Added, IReadOnlyList<(Entity Before, Entity After)> Updated,
    IReadOnlyList<EntityId> Removed, IReadOnlyList<string> Refusals, IReadOnlyList<string> Warnings);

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
        if (TitleBlocks.Find(template.Id, Definitions) is not { } known || known != template) throw new ArgumentException($"cartouche inconnu : {template.Id}", nameof(template));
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

    /// <summary>Cartouches personnalisés embarqués dans le projet.</summary>
    public IReadOnlyList<TitleBlockDefinition> Definitions => _doc.Indexed<TitleBlockDefinition>().OrderBy(d => d.Template.Id, StringComparer.Ordinal).ToList();

    /// <summary>Octets de l'export (<c>lammecad.titleblock</c> v1) d'un cartouche intégré ou du projet ; inconnu → <see cref="ArgumentException"/>.</summary>
    public byte[] ExportTitleBlock(string id) =>
        TitleBlocks.Encode(TitleBlocks.Find(id, Definitions) ?? throw new ArgumentException($"cartouche inconnu : {id}", nameof(id)));

    private TitleBlockPlan Refuse(string name, params string[] why) => new(name, _doc.Revision, Array.Empty<Entity>(), Array.Empty<(Entity, Entity)>(), Array.Empty<EntityId>(), why, Array.Empty<string>());

    private static string FolioLabel(Folio f) => $"{f.Number} · {f.Name}";

    /// <summary>Plan d'import d'un cartouche (entrée non fiable : décodage et validation complets, identifiant libre) ; refus = motif, aucune écriture.</summary>
    public TitleBlockPlan PlanImportTitleBlock(byte[] json, string? name = null)
    {
        const string op = "Importer un cartouche";
        ArgumentNullException.ThrowIfNull(json);
        var r = TitleBlocks.TryDecode(json);
        if (!r.IsOk) return Refuse(op, r.Error!);
        var t = r.Value!;
        if (TitleBlocks.Find(t.Id, Definitions) != null) return Refuse(op, $"un cartouche d'identifiant « {t.Id} » existe déjà : exportez puis importez sous un autre identifiant");
        var n = string.IsNullOrWhiteSpace(name) ? t.Id : name.Trim();
        if (n.Length > 128 || n.Any(char.IsControl)) return Refuse(op, "nom de cartouche : 128 caractères au plus, sans caractère de contrôle");
        return new TitleBlockPlan(op, _doc.Revision, new Entity[] { new TitleBlockDefinition { Id = EntityId.New(), Name = n, Template = t } },
            Array.Empty<(Entity, Entity)>(), Array.Empty<EntityId>(), Array.Empty<string>(), Array.Empty<string>());
    }

    /// <summary>
    /// Plan d'affectation d'un cartouche à des folios (<paramref name="templateId"/> vide = suivre le projet). Identifiant inconnu → refus ;
    /// gabarit plus grand que le folio → avertissement.
    /// </summary>
    public TitleBlockPlan PlanFolioTitleBlock(IReadOnlyCollection<EntityId> folioIds, string templateId)
    {
        const string op = "Affecter un cartouche";
        ArgumentNullException.ThrowIfNull(folioIds);
        ArgumentNullException.ThrowIfNull(templateId);
        var id = templateId.Trim();
        TitleBlockTemplate? t = null;
        if (id.Length > 0 && (t = TitleBlocks.Find(id, Definitions)) == null) return Refuse(op, $"cartouche inconnu : {id}");
        var updated = new List<(Entity, Entity)>(); var warnings = new List<string>();
        foreach (var fid in folioIds.Distinct())
        {
            if (_doc.Get<Folio>(fid) is not { } f) return Refuse(op, $"folio inconnu : {fid}");
            var props = t == null ? f.Properties.Without(TitleBlocks.FolioSettingTemplate) : f.Properties.With(TitleBlocks.FolioSettingTemplate, t.Id);
            if (props == f.Properties) continue;
            updated.Add((f, f with { Properties = props }));
            if (t != null && (t.Width + t.RightOffset > f.Width || t.Height + t.BottomOffset > f.Height))
                warnings.Add($"{FolioLabel(f)} : le cartouche « {t.Id} » dépasse le format du folio");
        }
        return new TitleBlockPlan(op, _doc.Revision, Array.Empty<Entity>(), updated, Array.Empty<EntityId>(), Array.Empty<string>(), warnings);
    }

    /// <summary>
    /// Plan de saisie des variables <c>var.X</c> du projet (<paramref name="folioId"/> nul) ou d'un folio ; clé = nom sans préfixe ; valeur blanche : variable retirée.
    /// Nom ou valeur invalide → refus.
    /// </summary>
    public TitleBlockPlan PlanVariables(EntityId? folioId, IReadOnlyDictionary<string, string> values)
    {
        const string op = "Variables du cartouche";
        ArgumentNullException.ThrowIfNull(values);
        var errors = new List<string>();
        foreach (var (k, v) in values)
        {
            if (!TitleBlocks.IsVariableName(k)) errors.Add($"nom de variable « {k} » invalide (1 à 32 caractères parmi A-Z, a-z, 0-9, _)");
            else if (!TitleBlocks.IsVariableValue((v ?? "").Trim())) errors.Add($"« {k} » : 256 caractères au plus, sans caractère de contrôle");
        }
        if (errors.Count > 0) return Refuse(op, errors.ToArray());
        ValueMap Edit(ValueMap m)
        {
            foreach (var (k, v) in values)
            {
                var t = (v ?? "").Trim(); var key = TitleBlocks.VariablePrefix + k;
                m = t.Length == 0 ? m.Without(key) : m.With(key, t);
            }
            return m;
        }
        var updated = new List<(Entity, Entity)>();
        if (folioId is { } id)
        {
            if (_doc.Get<Folio>(id) is not { } f) return Refuse(op, $"folio inconnu : {id}");
            var p = Edit(f.Properties);
            if (p != f.Properties) updated.Add((f, f with { Properties = p }));
        }
        else
        {
            var info = _doc.Info ?? throw new InvalidOperationException("projet sans informations");
            var s = Edit(info.Settings);
            if (s != info.Settings) updated.Add((info, info with { Settings = s }));
        }
        return new TitleBlockPlan(op, _doc.Revision, Array.Empty<Entity>(), updated, Array.Empty<EntityId>(), Array.Empty<string>(), Array.Empty<string>());
    }

    /// <summary>Plan de suppression d'une définition : refus (avec la liste des folios) si le projet ou un folio la référence.</summary>
    public TitleBlockPlan PlanDeleteTitleBlock(EntityId definitionId)
    {
        const string op = "Supprimer un cartouche";
        if (_doc.Get<TitleBlockDefinition>(definitionId) is not { } d) return Refuse(op, $"cartouche inconnu : {definitionId}");
        var id = d.Template.Id;
        bool Is(string? v) => v != null && v.Trim().Equals(id, StringComparison.OrdinalIgnoreCase);
        var why = new List<string>();
        if (_doc.Info is { } info && info.Settings.TryGetValue(TitleBlocks.SettingTemplate, out var pv) && Is(pv)) why.Add("utilisé par le projet");
        var folios = _doc.Folios.Where(f => f.Properties.TryGetValue(TitleBlocks.FolioSettingTemplate, out var fv) && Is(fv)).Select(FolioLabel).ToList();
        if (folios.Count > 0) why.Add("utilisé par les folios : " + string.Join(", ", folios));
        if (why.Count > 0) return Refuse(op, $"le cartouche « {id} » ne peut pas être supprimé ({string.Join(" ; ", why)})");
        return new TitleBlockPlan(op, _doc.Revision, Array.Empty<Entity>(), Array.Empty<(Entity, Entity)>(), new[] { definitionId }, Array.Empty<string>(), Array.Empty<string>());
    }

    /// <summary>
    /// Applique un plan en UNE transaction (une étape d'annulation) ; retourne le nombre d'entités touchées (0 : aucun ChangeSet).
    /// Plan refusé → <see cref="InvalidOperationException"/> (message = refus) ; document modifié depuis le calcul → <see cref="StalePlanException"/> ; rien n'est écrit dans ces cas.
    /// </summary>
    public int ApplyTitleBlock(TitleBlockPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Refusals.Count > 0) throw new InvalidOperationException(string.Join(" ; ", plan.Refusals));
        int n = plan.Added.Count + plan.Updated.Count + plan.Removed.Count;
        if (_doc.Revision != plan.DocumentRevision
            || plan.Updated.Any(u => !Equals(_doc.Get(u.Before.Id), u.Before))
            || plan.Removed.Any(id => !_doc.Contains(id)))
            throw new StalePlanException(n);
        if (n == 0) return 0;
        using var tx = _doc.Begin(plan.Name);
        foreach (var e in plan.Added) tx.Add(e);
        foreach (var (_, after) in plan.Updated) tx.Update(after);
        foreach (var id in plan.Removed) tx.Remove(id);
        tx.Commit();
        return n;
    }

    /// <summary>Dessin papier d'un folio, mis en cache pour la révision courante (hors transaction ouverte : rien n'est mémorisé).</summary>
    public FolioDrawing Drawing(Folio folio)
    {
        ArgumentNullException.ThrowIfNull(folio);
        var entities = VariantProjection.Current(_doc).Entities.ToList();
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
        var view = VariantProjection.Current(_doc);
        var info = view.Info;
        var layout = _layout();
        var inputs = new DrawingInputs(c.Potentials, c.CrossRefs, layout?.OutputContext, view.Folios.Count(), TitleBlocks.Resolve(info, folio, Definitions), layout?.OutputDuctFill);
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
        var (folios, selWarnings, selError) = selection.Check(VariantProjection.Current(_doc).Folios);
        warnings.AddRange(selWarnings);
        if (selError != null) throw new InvalidOperationException(selError);
        var job = PrintLayout.Plan(folios.ToList(), s, _doc.Info?.Name ?? "", LammeCAD.Domain.Dossier.FolioNumbering.Of(_doc.Info));
        warnings.AddRange(job.Warnings);
        var byId = folios.ToDictionary(f => f.Id);
        var pages = job.Pages.Select(p => (Drawing(byId[p.FolioId]), p)).ToList();
        return new PrintPlan(s, job, pages, warnings);
    }
}
