using System.Globalization;
using VoltCAD.Application.Clipboard;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Dossier;
using VoltCAD.Application.Localization;
using VoltCAD.Application.Tagging;
using VoltCAD.Domain;
using VoltCAD.Domain.Clipboard;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Macros;
using VoltCAD.Domain.Symbols;
using VoltCAD.Domain.Tagging;
using VoltCAD.Domain.Terminals;

namespace VoltCAD.Application.Macros;

/// <summary>Point d'insertion proposé à la création d'une macro (accroché à la grille du folio source).</summary>
public enum MacroAnchor { BottomLeft, TopLeft, Center }

/// <summary>Contenu d'une page de macro multi-folios : folio source et identifiants des entités sélectionnées sur ce folio.</summary>
public sealed record MacroSource(EntityId Folio, IReadOnlyList<EntityId> Selection);

/// <summary>
/// Options d'une insertion liée (P24). <see cref="Link"/> : enregistre une <see cref="MacroOccurrence"/>. Les autres champs servent à la mise à jour d'une
/// occurrence : folios à réutiliser, repères et numéros de fils à conserver, composants dont reprendre l'article et les attributs.
/// </summary>
public sealed record MacroInsertOptions
{
    public bool Link { get; init; }
    public EntityId? OccurrenceId { get; init; }
    public IReadOnlyList<EntityId>? ReuseFolios { get; init; }
    public IReadOnlyDictionary<string, string>? KeepTags { get; init; }
    public IReadOnlyDictionary<string, Component>? KeepComponents { get; init; }
    public IReadOnlyDictionary<string, (string Number, bool Locked)>? KeepWireNumbers { get; init; }

    /// <summary>Numéros de fils à conserver par identité : identifiant d'élément de la macro → numéro (prioritaire sur <see cref="KeepWireNumbers"/>).</summary>
    public IReadOnlyDictionary<EntityId, (string Number, bool Locked)>? KeepWireNumbersByItem { get; init; }
}

/// <summary>
/// Résultat d'une insertion liée : le résultat habituel, l'occurrence enregistrée (nulle sans <see cref="MacroInsertOptions.Link"/> ou en cas de refus),
/// les clés mémorisées et la correspondance élément de la macro → entité posée (jamais persistée).
/// </summary>
public sealed record MacroInsertOutcome(PasteResult Result, MacroOccurrence? Occurrence, IReadOnlyDictionary<string, EntityId> Keys,
    IReadOnlyDictionary<EntityId, EntityId>? ItemMap = null);

/// <summary>Données de création d'une macro : nom, catégorie, description, point d'insertion, règle de repérage, variables imposées.</summary>
public sealed record MacroDraft(string Name, string Category = "", string Description = "", MacroAnchor Anchor = MacroAnchor.BottomLeft,
    bool RenumberTags = true, IReadOnlyList<MacroVariable>? Variables = null);

/// <summary>
/// Macros (spec 20) : création depuis la sélection d'un folio et insertion en UNE transaction. Le contenu dessiné passe par
/// <see cref="ClipboardService.CreateFragment"/> et <see cref="ClipboardFragment.Instantiate"/> (aucune validation de fragment dupliquée) ;
/// le repérage par <see cref="TaggingService.PlanTags"/> (règles du projet). La création ne modifie jamais le document ; une insertion
/// refusée ne laisse aucun <c>ChangeSet</c>.
/// </summary>
public sealed class MacroService
{
    /// <summary>Préfixe des repères provisoires (U+2060, interdit dans un repère venu d'un fichier) : jamais validé dans le document.</summary>
    private static readonly string Placeholder = ClipboardCodec.ReservedTagChar + "macro" + ClipboardCodec.ReservedTagChar;

    private readonly ProjectDocument _doc;
    private readonly ISymbolCatalog _catalog;
    private readonly ClipboardService _clipboard;
    private readonly TaggingService _tagging;
    private readonly FolioService _folios;

    public MacroService(ProjectDocument doc, ISymbolCatalog catalog, ClipboardService clipboard, TaggingService tagging)
    {
        _doc = doc; _catalog = catalog; _clipboard = clipboard; _tagging = tagging;
        _folios = new FolioService(doc);
    }

    /// <summary>Nom de la transaction d'insertion.</summary>
    public static string InsertionName(Macro macro) => Text.Format("p20.tx.insert", macro.Header.Name);

    // ---------- création ----------

    /// <summary>
    /// Macro de la sélection du folio, ou motif du refus (en-tête invalide, rien de copiable, contenu généré, limites du fichier).
    /// Variables = celles de <paramref name="draft"/> puis les jetons <c>{{NOM}}</c> trouvés dans le contenu (défaut vide).
    /// </summary>
    public Result<Macro, string> Create(EntityId folio, IEnumerable<EntityId> selection, MacroDraft draft, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return Create(new[] { new MacroSource(folio, selection.ToList()) }, draft, now);
    }

    /// <summary>
    /// Macro multi-folios (P24) : un contenu par folio source, dans l'ordre donné (le premier folio est celui où la macro sera posée, les suivants
    /// sont créés à la suite à l'insertion). Un seul élément = macro à un folio. Le point d'insertion se calcule sur le premier folio ; les composants
    /// partagés entre folios restent un seul équipement. Refus : folio en double ou inconnu, contenu généré, rien de copiable, limites du fichier.
    /// </summary>
    public Result<Macro, string> Create(IReadOnlyList<MacroSource> sources, MacroDraft draft, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(draft);
        if (sources.Count == 0) return Fail(Text.Get("p12.copy.nothing"));
        if (sources.Select(s => s.Folio).Distinct().Count() != sources.Count) return Fail(Text.Get("p24.create.duplicate"));
        if (sources.Count > MacroRules.MaxPages) return Fail(Text.Format("p24.create.toomany", MacroRules.MaxPages));
        var frags = new List<ClipboardFragment>();
        foreach (var s in sources)
        {
            if (_doc.Get<Folio>(s.Folio) == null) return Fail(Text.Format("p20.insert.invalid", "folio"));
            var r = _clipboard.CreateFragment(s.Folio, s.Selection);
            if (!r.IsOk) return Fail(sources.Count > 1 ? Text.Format("p24.create.page", FolioLabel(s.Folio), r.Error!) : r.Error!);
            frags.Add(r.Value!);
        }
        return Build(sources.Select(s => s.Folio).ToList(), frags, draft, now);
    }

    /// <summary>
    /// Macro depuis des folios entiers (P24) : tout le contenu copiable (hors contenu généré) de chaque folio, dans l'ordre donné ; un folio sans contenu
    /// copiable est ignoré. Un seul folio donne une macro à un folio.
    /// </summary>
    public Result<Macro, string> CreateFromFolios(IEnumerable<EntityId> folios, MacroDraft draft, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(folios);
        var sources = new List<MacroSource>();
        foreach (var id in folios.Distinct())
        {
            if (_doc.Get<Folio>(id) == null) return Fail(Text.Format("p20.insert.invalid", "folio"));
            var ids = _doc.EntitiesOf(id).OfType<FolioEntity>().Where(ClipboardFragment.IsCopyable).Select(e => e.Id).ToList();
            if (ids.Count > 0) sources.Add(new MacroSource(id, ids));
        }
        return Create(sources, draft, now);
    }

    private string FolioLabel(EntityId id) => _doc.Get<Folio>(id) is { } f ? f.Number.ToString(CultureInfo.InvariantCulture) + (f.Title.Length > 0 ? " – " + f.Title : "") : id.ToString();

    private Result<Macro, string> Build(IReadOnlyList<EntityId> folios, IReadOnlyList<ClipboardFragment> frags, MacroDraft draft, DateTimeOffset? now)
    {
        var first = frags[0];
        var fragment = (frags.Count == 1 ? first : new ClipboardFragment(first.Version, frags.SelectMany(f => f.Items).ToValueList(),
            frags.SelectMany(f => f.Components).DistinctBy(c => c.Id).OrderBy(c => c.Id.Value).ToValueList(), first.Anchor, first.SourceGridSpacing, "")) with { Token = Guid.Empty, SourceProject = "" };
        if (fragment.Items.Count > ClipboardCodec.MaxItems || fragment.Components.Count > ClipboardCodec.MaxComponents)
            return Fail(Text.Format("p12.copy.toolarge", fragment.Items.Count, fragment.Components.Count));
        var pages = frags.Count > 1
            ? folios.Select(id => _doc.Get<Folio>(id)!).Select(f => new MacroPage(f.Id, Cap(f.Name, MacroRules.MaxPageName), Cap(f.Title, MacroRules.MaxPageTitle))).ToValueList()
            : ValueList<MacroPage>.Empty;
        var logic = CollectLogic(fragment);
        if (MacroCodec.ValidateLogic(fragment, logic) is { } badLogic) return Fail(Text.Format("p20.header.invalid", badLogic));

        var vars = new List<MacroVariable>(draft.Variables ?? Array.Empty<MacroVariable>());
        foreach (var token in MacroRules.FindTokens(fragment, logic))
            if (!vars.Any(v => string.Equals(v.Name, token, StringComparison.OrdinalIgnoreCase))) vars.Add(new MacroVariable(token, token, ""));
        var grid = _doc.Get<Folio>(folios[0])?.GridSpacing ?? 0;
        var header = new MacroHeader(draft.Name.Trim(), draft.Description.Trim(), draft.Category.Trim(), now ?? DateTimeOffset.UtcNow,
            InsertionPoint(first, draft.Anchor, grid), draft.RenumberTags, vars.ToValueList());
        if (MacroRules.ValidateHeader(header) is { } bad) return Fail(Text.Format("p20.header.invalid", bad));
        var macro = new Macro(header, fragment, logic) { Pages = pages };
        if (MacroRules.ValidatePages(fragment, pages) is { } badPages) return Fail(Text.Format("p20.header.invalid", badPages));
        var bytes = MacroCodec.Encode(macro);
        if (bytes.Length > MacroCodec.MaxBytes) return Fail(Text.Get("p20.toolarge"));
        var check = MacroCodec.TryDecode(bytes);   // la macro doit être relisible (limites du fragment et de la partie logique)
        return check.IsOk ? Result<Macro, string>.Ok(macro) : Fail(Text.Format("p20.header.invalid", check.Error));
    }

    private static Result<Macro, string> Fail(string message) => Result<Macro, string>.Fail(message);

    /// <summary>Texte sans caractère interdit, borné à <paramref name="max"/> caractères (sans couper une paire de substitution).</summary>
    private static string Cap(string? s, int max)
    {
        var t = new string((s ?? "").Where(c => !MacroRules.IsForbidden(c)).ToArray()).Trim();
        if (t.Length <= max) return t;
        return char.IsHighSurrogate(t[max - 1]) ? t[..(max - 1)] : t[..max];
    }

    private Point2 InsertionPoint(ClipboardFragment f, MacroAnchor anchor, double grid)
    {
        if (anchor == MacroAnchor.BottomLeft) return f.Anchor;
        var box = Rect2.Empty;
        foreach (var e in f.Items) box = box.Union(EntityGeometry.Bounds(e, _catalog));
        if (box.IsEmpty) return f.Anchor;
        return ClipboardFragment.Snap(anchor == MacroAnchor.TopLeft ? new Point2(box.X, box.Y) : box.Center, grid);
    }

    /// <summary>
    /// Objets logiques rattachés au contenu (spec 20 § 1) : bornes dont un niveau vise un symbole du fragment et leurs borniers ; câbles dont
    /// une âme vise un fil ou un symbole du fragment, avec toutes leurs âmes. Toute référence vers l'extérieur est remise à nul.
    /// </summary>
    private MacroLogic CollectLogic(ClipboardFragment f)
    {
        var symbols = f.Items.OfType<SymbolInstance>().Select(s => s.Id).ToHashSet();
        var wires = f.Items.OfType<Wire>().Select(w => w.Id).ToHashSet();
        var comps = f.Components.Select(c => c.Id).ToHashSet();
        bool In(SymbolLink? l) => l != null && symbols.Contains(l.Symbol);
        SymbolLink? Keep(SymbolLink? l) => In(l) ? l : null;

        var terms = _doc.All<Terminal>().Where(t => t.Levels.Any(l => In(l?.Symbol))).OrderBy(t => t.Id.Value).ToList();
        var stripIds = terms.Select(t => t.StripId).ToHashSet();
        var strips = stripIds.Select(_doc.Get<TerminalStrip>).Where(s => s != null).Select(s => s!).OrderBy(s => s.Id.Value).ToList();
        stripIds = strips.Select(s => s.Id).ToHashSet();
        terms = terms.Where(t => stripIds.Contains(t.StripId)).Select(t => t with { Levels = t.Levels.Select(l => l with { Symbol = Keep(l.Symbol) }).ToValueList() }).ToList();
        strips = strips.Select(s => s.MateId is { } m && !stripIds.Contains(m) ? s with { MateId = null } : s).ToList();

        var allCores = _doc.All<CableCore>().ToList();
        var cableIds = allCores.Where(k => (k.Wire is { } w && wires.Contains(w)) || In(k.From) || In(k.To)).Select(k => k.CableId).ToHashSet();
        var cables = cableIds.Select(_doc.Get<Cable>).Where(c => c != null).Select(c => c!).OrderBy(c => c.Id.Value).ToList();
        cableIds = cables.Select(c => c.Id).ToHashSet();
        bool EndOk(EntityId? e) => e is { } id && (stripIds.Contains(id) || comps.Contains(id));
        cables = cables.Select(c => c with { From = EndOk(c.From) ? c.From : null, To = EndOk(c.To) ? c.To : null }).ToList();
        var cores = allCores.Where(k => cableIds.Contains(k.CableId)).OrderBy(k => k.Id.Value)
            .Select(k => k with { Wire = k.Wire is { } w && wires.Contains(w) ? w : null, From = Keep(k.From), To = Keep(k.To) }).ToList();
        return new MacroLogic(strips.ToValueList(), terms.ToValueList(), cables.ToValueList(), cores.ToValueList());
    }

    /// <summary>Liens d'automate (voies d'E/S) du document visant le contenu de la macro : non emportés par la macro.</summary>
    public int LostLinks(Macro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        var ids = macro.Fragment.Items.Select(i => i.Id).ToHashSet();
        return _doc.All<IoPoint>().Count(p => p.Symbol is { } l && ids.Contains(l.Symbol));
    }

    // ---------- insertion ----------

    /// <summary>
    /// Insère la macro sur le folio en UNE transaction « Insérer la macro « nom » » (spec 20 § 4) : variables remplacées, miroir puis quarts de
    /// tour autour du point d'insertion puis translation <paramref name="offset"/> (le point d'insertion arrive en point d'insertion + offset),
    /// repères des équipements attribués selon les règles du projet, borniers et câbles repérés ou fusionnés, fils renumérotés si
    /// <paramref name="autoNumberWires"/>. Refus = message, aucun <c>ChangeSet</c>. <paramref name="allowNested"/> : accepte une transaction déjà ouverte
    /// (génération de folios en une seule étape d'annulation) ; un refus n'y laisse alors aucune trace de cette insertion.
    /// </summary>
    public PasteResult Insert(Macro macro, EntityId folioId, Vector2 offset, int quarterTurns, bool mirror,
        IReadOnlyDictionary<string, string>? values = null, bool autoNumberWires = false, bool allowNested = false, bool link = false) =>
        InsertCore(macro, folioId, offset, quarterTurns, mirror, values, autoNumberWires, allowNested, new MacroInsertOptions { Link = link }).Result;

    /// <summary>
    /// Insertion complète (P24) : macros multi-folios (les pages suivantes vont sur des folios créés à la suite, ou réutilisés), enregistrement de
    /// l'occurrence liée, repères et numéros de fils conservés pour une mise à jour. Tout dans une seule transaction ; un refus n'en laisse aucune trace.
    /// </summary>
    internal MacroInsertOutcome InsertCore(Macro macro, EntityId folioId, Vector2 offset, int quarterTurns, bool mirror,
        IReadOnlyDictionary<string, string>? values, bool autoNumberWires, bool allowNested, MacroInsertOptions options)
    {
        ArgumentNullException.ThrowIfNull(macro);
        MacroInsertOutcome Refuse(string message) => new(PasteResult.Refused(message), null, new Dictionary<string, EntityId>());
        var name = InsertionName(macro);
        if (_doc.Get<Folio>(folioId) == null || (_doc.InTransaction && !allowNested)) return Refuse(Text.Format("p20.insert.invalid", "folio"));
        if (macro.Fragment.Items.Count == 0 && !macro.IsMultiFolio) return Refuse(Text.Get("p20.insert.empty"));
        var applied = MacroRules.ApplyVariables(macro, values);
        if (!applied.IsOk) return Refuse(Text.Format("p20.insert.invalid", applied.Error));
        var m = applied.Value!;
        var frag = m.Fragment with { Anchor = m.Header.InsertionPoint };
        var warnings = new List<string>();
        var keep = options.KeepTags ?? new Dictionary<string, string>();
        var keys = new Dictionary<string, EntityId>(StringComparer.Ordinal);
        TagSettings settings;
        try { settings = TagSettings.FromSettings(_doc.Info?.Settings ?? ValueMap.Empty); }
        catch (FormatException ex) { return Refuse(Text.Format("p20.insert.invalid", ex.Message)); }

        using var tx = _doc.Begin(name);   // ouverte d'emblée : les folios des pages suivantes sont créés dedans ; tout refus la ramène (Dispose)
        // ----- folios des pages : la première sur le folio choisi, les suivantes réutilisées (mise à jour) ou créées à la suite
        var pageFolios = new List<EntityId> { folioId };
        var pages = m.IsMultiFolio ? m.Pages : ValueList<MacroPage>.Empty;
        var reuse = options.ReuseFolios;
        if (reuse != null && (reuse.Count == 0 || reuse[0] != folioId || reuse.Any(f => _doc.Get<Folio>(f) == null))) return Refuse(Text.Format("p20.insert.invalid", "folio"));
        int createdFolios = 0;
        for (int p = 1; p < Math.Max(1, pages.Count); p++)
        {
            if (reuse != null && p < reuse.Count) { pageFolios.Add(reuse[p]); continue; }
            var page = pages[p];
            var template = _doc.Get<Folio>(folioId)!;
            var folio = _folios.Insert(pageFolios[^1], after: true, page.Name.Length > 0 ? page.Name : null);
            var sized = _doc.Get<Folio>(folio.Id)! with { Title = page.Title, Width = template.Width, Height = template.Height, GridSpacing = template.GridSpacing,
                Columns = template.Columns, Rows = template.Rows };
            tx.Update(sized);
            pageFolios.Add(folio.Id);
            createdFolios++;
        }
        if (createdFolios > 0) warnings.Add(Text.Format("p24.insert.folios", createdFolios));
        var current = _doc.Entities.ToList();
        var inst = frag.Instantiate(current, folioId, offset, quarterTurns, mirror, EntityId.New);
        if (pages.Count > 1)   // chaque entité sur le folio de sa page (même ordre que le fragment)
        {
            var pageOf = pages.Select((pg, i) => (pg.Folio, i)).ToDictionary(x => x.Folio, x => x.i);
            inst = inst with { Items = inst.Items.Select((e, i) => (FolioEntity)(e with { FolioId = pageFolios[pageOf[frag.Items[i].FolioId]] })).ToValueList() };
        }
        var map = inst.IdMap;
        var renamed = new List<(string Old, string New)>();

        // ----- équipements : repère provisoire unique par équipement à repérer (sinon il rejoindrait un équipement existant), verrou levé
        var target = DeviceModel.Build(current, _catalog);
        var used = target.Devices.Where(d => d.Tag.Length > 0).Select(d => d.Tag)
            .Concat(target.UnusedComponents.Select(c => c.Tag.Trim()).Where(t => t.Length > 0)).ToHashSet(StringComparer.Ordinal);
        var pastedModel = DeviceModel.Build(inst.Components.Cast<Entity>().Concat(inst.Items), _catalog);
        var rewrite = new Dictionary<EntityId, Entity>();
        var auto = new List<(string Old, string Temp, List<EntityId> Symbols, EntityId Key)>();
        int n = 0;
        // rang d'un équipement parmi ceux de même repère de macro : ordre géométrique (page, Y, X), donc identique d'une pose à l'autre
        var ordinal = new Dictionary<EntityId, int>();
        foreach (var g in pastedModel.Devices.Where(d => d.Tag.Length > 0).GroupBy(d => d.Tag))
        {
            int rank = 0;
            foreach (var dev in g.OrderBy(x => x.Members.Min(mm => pageFolios.IndexOf(mm.Symbol.FolioId)))
                         .ThenBy(x => x.Members.Min(mm => Math.Round(mm.Symbol.Position.Y, 3))).ThenBy(x => x.Members.Min(mm => Math.Round(mm.Symbol.Position.X, 3)))
                         .ThenBy(x => x.Members[0].Symbol.SymbolKey, StringComparer.Ordinal))
                ordinal[dev.Id] = ++rank;
        }
        foreach (var d in pastedModel.Devices)
        {
            var devKey = d.Tag.Length > 0 ? MacroOccurrence.Key('D', d.Tag, ordinal[d.Id]) : null;
            if (devKey != null) keys[devKey] = d.Component?.Id ?? d.Members[0].Symbol.Id;
            // repère conservé d'une occurrence mise à jour : repris tel quel s'il est libre, sinon repérage automatique
            if (devKey != null && keep.TryGetValue(devKey, out var kept) && kept.Length > 0 && used.Add(kept))
            {
                if (d.Component is { } kc)
                {
                    var old = options.KeepComponents != null && options.KeepComponents.TryGetValue(devKey, out var oc) ? oc : null;
                    rewrite[kc.Id] = kc with
                    {
                        Tag = kept, ArticleRef = kc.ArticleRef ?? old?.ArticleRef,
                        Attributes = old == null ? kc.Attributes : new ValueMap(old.Attributes.Concat(kc.Attributes).GroupBy(kv => kv.Key).Select(g => g.Last())),
                    };
                }
                foreach (var mb in d.Members) rewrite[mb.Symbol.Id] = mb.Symbol with { Tag = kept };
                continue;
            }
            bool autoTag = m.Header.RenumberTags || MacroRules.IsPlaceholderTag(d.Tag) || (d.Tag.Length > 0 && !used.Add(d.Tag));
            if (!autoTag) continue;
            var temp = Placeholder + (n++).ToString(CultureInfo.InvariantCulture);
            if (d.Component is { } c)
                rewrite[c.Id] = c with { Tag = temp, Attributes = c.Attributes.Without(TagEngine.LockedAttribute), FunctionCode = KeptLetters(d, settings) ?? c.FunctionCode };
            foreach (var mb in d.Members) rewrite[mb.Symbol.Id] = mb.Symbol with { Tag = temp, Attributes = mb.Symbol.Attributes.Without(TagEngine.LockedAttribute) };
            auto.Add((d.Tag, temp, d.Members.Select(x => x.Symbol.Id).ToList(), d.Component?.Id ?? d.Members[0].Symbol.Id));
        }
        foreach (var c in pastedModel.UnusedComponents)
        {
            var t = c.Tag.Trim();
            if (t.Length == 0 || (!MacroRules.IsPlaceholderTag(t) && used.Add(t))) continue;
            rewrite[c.Id] = c with { Tag = "" };
            warnings.Add(Text.Format("p20.insert.notag", t));
        }

        // ----- borniers (même convention que les équipements, I1) : « -X? » = prochain libre ; « -X1 » = repère du projet pour X n° 1, rejoint par les bornes
        // s'il existe avec le même genre (bornier/connecteur, mâle/femelle, I4), sinon prochain libre + avertissement ; sinon nouveau bornier
        var existingStrips = current.OfType<TerminalStrip>().ToList();
        var stripTags = existingStrips.Select(s => s.Tag.Trim()).Where(t => t.Length > 0).ToHashSet(StringComparer.Ordinal);
        var stripMap = new Dictionary<EntityId, EntityId>();
        var stripTag = new Dictionary<EntityId, string>();
        var mergedInto = new HashSet<EntityId>();   // borniers macro dont les bornes rejoignent un bornier déjà présent
        var createdByTag = new Dictionary<string, TerminalStrip>(StringComparer.Ordinal);
        var newStrips = new List<TerminalStrip>();
        var stripOrdinal = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var s in m.Logic.Strips)
        {
            var old = s.Tag.Trim();
            var parsed = MacroRules.ParseTag(old);
            string Next() => parsed is { } p ? MacroRules.NextLogicalTag(settings, p.Letter, stripTags) : MacroRules.NextFreeTag(old, stripTags);
            var tag = parsed is { Number: { } num } q ? MacroRules.LogicalTag(settings, q.Letter, num)
                : parsed != null || MacroRules.IsPlaceholderTag(old) ? Next() : old;
            var stripKey = MacroOccurrence.Key('S', old, stripOrdinal[old] = stripOrdinal.GetValueOrDefault(old) + 1);
            if (keep.TryGetValue(stripKey, out var keptStrip) && keptStrip.Length > 0) tag = keptStrip;   // repère de bornier conservé (mise à jour)
            TerminalStrip? join = tag.Length == 0 ? null
                : existingStrips.FirstOrDefault(x => x.Tag.Trim() == tag) ?? createdByTag.GetValueOrDefault(tag);
            if (join != null && (join.Kind != s.Kind || join.Gender != s.Gender))
            {
                var alt = Next();
                warnings.Add(Text.Format("p20.insert.stripkind", tag, alt));
                tag = alt;
                join = null;
            }
            if (join != null) { stripMap[s.Id] = join.Id; mergedInto.Add(s.Id); }
            else
            {
                var created = s with { Id = EntityId.New(), Tag = tag };
                stripMap[s.Id] = created.Id;
                if (tag.Length > 0) { stripTags.Add(tag); createdByTag[tag] = created; }
                newStrips.Add(created);
            }
            stripTag[s.Id] = tag;
            keys[stripKey] = stripMap[s.Id];
            if (tag != old) renamed.Add((old, tag));
        }
        newStrips = newStrips.Select(s => s.MateId is { } mt && stripMap.TryGetValue(mt, out var nm) && !mergedInto.Contains(mt) ? s with { MateId = nm } : s with { MateId = null }).ToList();

        SymbolLink? Link(SymbolLink? l) => l != null && map.TryGetValue(l.Symbol, out var ns) ? l with { Symbol = ns } : null;
        var itemById = inst.Items.ToDictionary(i => i.Id);
        var newTerms = new List<Terminal>();
        var renumber = new HashSet<EntityId>();
        foreach (var group in m.Logic.Terminals.GroupBy(t => t.StripId))
        {
            bool merged = mergedInto.Contains(group.Key);
            var finalStrip = stripMap[group.Key];
            int baseOrder = merged
                ? current.OfType<Terminal>().Where(t => t.StripId == finalStrip).Select(t => t.Order).Concat(newTerms.Where(t => t.StripId == finalStrip).Select(t => t.Order)).DefaultIfEmpty(0).Max() + 1
                : 0;
            int minOrder = group.Select(t => t.Order).DefaultIfEmpty(0).Min();
            foreach (var t in group)
            {
                var id = EntityId.New();
                var nt = t with { Id = id, StripId = finalStrip, Levels = t.Levels.Select(l => l with { Symbol = Link(l.Symbol) }).ToValueList() };
                if (merged)
                {
                    nt = nt with { Number = "", NumberLocked = false, Order = (int)Math.Clamp((long)baseOrder + t.Order - minOrder, int.MinValue, int.MaxValue) };
                    renumber.Add(id);
                }
                newTerms.Add(nt);
                foreach (var l in nt.Levels)
                    if (l.Symbol is { } link && itemById.GetValueOrDefault(link.Symbol) is SymbolInstance { Tag.Length: > 0 } sym)
                        rewrite[sym.Id] = (rewrite.GetValueOrDefault(sym.Id, sym) as SymbolInstance ?? sym) with { Tag = stripTag[group.Key] };   // repère affiché seulement s'il l'était
            }
        }

        // ----- câbles : « ? » ou repère pris = prochain libre ; âmes reliées aux nouveaux fils et symboles
        var cableTags = current.OfType<Cable>().Select(c => c.Tag.Trim()).Where(t => t.Length > 0).ToHashSet(StringComparer.Ordinal);
        var cableMap = new Dictionary<EntityId, EntityId>();
        var newCables = new List<Cable>();
        var cableOrdinal = new Dictionary<string, int>(StringComparer.Ordinal);
        EntityId? End(EntityId? e) => e is not { } id ? null
            : stripMap.TryGetValue(id, out var s) ? s : map.TryGetValue(id, out var c) ? c : null;
        foreach (var c in m.Logic.Cables)
        {
            var old = c.Tag.Trim();
            var parsed = MacroRules.ParseTag(old);
            string? tag = parsed is { Number: { } num } q ? MacroRules.LogicalTag(settings, q.Letter, num)
                : parsed != null || MacroRules.IsPlaceholderTag(old) ? null : old;
            var cableKey = MacroOccurrence.Key('C', old, cableOrdinal[old] = cableOrdinal.GetValueOrDefault(old) + 1);
            if (keep.TryGetValue(cableKey, out var keptCable) && keptCable.Length > 0 && !cableTags.Contains(keptCable)) tag = keptCable;   // repère de câble conservé
            if (tag == null || (tag.Length > 0 && cableTags.Contains(tag)))
                tag = parsed is { } p ? MacroRules.NextLogicalTag(settings, p.Letter, cableTags) : MacroRules.NextFreeTag(old, cableTags);
            if (tag.Length > 0) cableTags.Add(tag);
            if (tag != old) renamed.Add((old, tag));
            var cable = c with { Id = EntityId.New(), Tag = tag, From = End(c.From), To = End(c.To) };
            keys[cableKey] = cable.Id;
            if (cable.Attributes.TryGetValue(MacroRules.CrossSectionAttribute, out var section))   // section venue d'une variable (I2)
            {
                if (MacroRules.ParseCrossSection(section) is not { } mm2) return Refuse(Text.Format("p20.insert.section", section));
                cable = cable with { CrossSection = mm2, Attributes = cable.Attributes.Without(MacroRules.CrossSectionAttribute) };
            }
            cableMap[c.Id] = cable.Id;
            newCables.Add(cable);
        }
        // libellés de câble générés depuis l'entité (repère, type, désignation) : jetons {{@CABLE}}, {{@CABLE2}}… des textes (I2)
        if (newCables.Count > 0)
            foreach (var t in inst.Items.OfType<TextItem>())
            {
                var cur = (TextItem)rewrite.GetValueOrDefault(t.Id, t);
                var label = MacroRules.ApplyCableLabels(cur.Text, newCables);
                if (label != cur.Text) rewrite[t.Id] = cur with { Text = label };
            }
        var newCores = m.Logic.Cores.Select(k => k with
        {
            Id = EntityId.New(), CableId = cableMap[k.CableId],
            Wire = k.Wire is { } w && map.TryGetValue(w, out var nw) ? nw : null, From = Link(k.From), To = Link(k.To),
        }).ToList();

        // numéros de fils conservés d'une occurrence mise à jour : même élément de la macro (identité), sinon fil de même tracé (page + points)
        var kw = options.KeepWireNumbers;
        var kwItem = options.KeepWireNumbersByItem;
        if (kw is { Count: > 0 } || kwItem is { Count: > 0 })
            for (int i = 0; i < inst.Items.Count; i++)
                if (inst.Items[i] is Wire w && ((kwItem != null && kwItem.TryGetValue(frag.Items[i].Id, out var wn))
                        || (kw != null && kw.TryGetValue(WireKey(pageFolios.IndexOf(w.FolioId), w), out wn))))
                    rewrite[w.Id] = w with { Number = wn.Number, NumberLocked = wn.Locked };

        // identité stable des symboles et fils (« E:<élément de la macro>[@x,y de pose] » → entité posée) : la mise à jour retrouve un élément par son
        // identifiant dans la macro, pas par sa position ; omise en bloc si elle dépasserait le nombre de clés autorisé (repli sur les règles positionnelles)
        var identity = new List<(string Key, EntityId Id)>();
        for (int i = 0; i < inst.Items.Count; i++)
            if (frag.Items[i] is SymbolInstance or Wire)
                identity.Add((IdentityKey(frag.Items[i].Id, inst.Items[i] is SymbolInstance ps ? ps.Position : null), inst.Items[i].Id));
        if (keys.Count + identity.Count <= MacroOccurrence.MaxKeys)
            foreach (var (k, id) in identity) keys[k] = id;
        var itemMap = new Dictionary<EntityId, EntityId>();
        for (int i = 0; i < inst.Items.Count; i++) itemMap[frag.Items[i].Id] = inst.Items[i].Id;

        var comps = inst.Components.Select(c => rewrite.GetValueOrDefault(c.Id, c)).ToList();
        var items = inst.Items.Select(e => rewrite.GetValueOrDefault(e.Id, e)).ToList();
        var added = comps.Concat(items).Concat(newStrips).Concat(newTerms).Concat(newCables).Concat(newCores).ToList();
        try { ProjectDocument.ValidateWhole(current.Concat(added).ToList()); }
        catch (InvalidDataException ex) { return Refuse(Text.Format("p20.insert.invalid", ex.Message)); }

        MacroOccurrence? occurrence = null;
        try
        {
            foreach (var e in added) tx.Add(e);
            if (options.Link)
            {
                var vars = macro.Header.Variables.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                occurrence = new MacroOccurrence
                {
                    Id = options.OccurrenceId ?? EntityId.New(), Macro = macro.Header.Name, Fingerprint = MacroRules.Fingerprint(macro),
                    Folios = pageFolios.ToValueList(),
                    Content = added.Select(e => e.Id).ToValueList(),
                    Offset = new Point2(offset.X, offset.Y), QuarterTurns = ((quarterTurns % 4) + 4) % 4, Mirror = mirror,
                    Values = new ValueMap((values ?? new Dictionary<string, string>()).Where(kv => vars.Contains(kv.Key)).Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value))),
                    Keys = new ValueMap(keys.Select(kv => new KeyValuePair<string, string>(kv.Key, kv.Value.ToString()))),
                };
                if (options.OccurrenceId is { } oid && _doc.Contains(oid)) tx.Update(occurrence); else tx.Add(occurrence);
            }
            var autoSymbols = auto.SelectMany(a => a.Symbols).ToList();
            if (autoSymbols.Count > 0) _tagging.Apply(_tagging.PlanTags(true, autoSymbols), name);   // imbriquée : fusionnée
            foreach (var (old, temp, syms, key) in auto)
            {
                var ents = syms.Select(_doc.Get).Append(_doc.Get(key)).Where(e => e != null).Distinct().ToList();
                if (ents.Any(e => TagOf(e!) == temp))
                {
                    foreach (var e in ents.Where(e => TagOf(e!) == temp))
                        tx.Update(e switch { Component k => k with { Tag = "" }, SymbolInstance s => s with { Tag = "" }, _ => e! });
                    warnings.Add(Text.Format("p20.insert.notag", old));
                }
                else
                {
                    var nt = ents.Select(e => TagOf(e!)).FirstOrDefault(t => t.Length > 0) ?? "";
                    if (nt != old) renamed.Add((old, nt));
                }
            }
            if (renumber.Count > 0)
            {
                var strips = newTerms.Where(t => renumber.Contains(t.Id)).Select(t => t.StripId).ToHashSet();
                var plan = TerminalNumbering.Plan(_doc.Entities.ToList(), renumberExisting: false, strips);
                foreach (var c in plan.Changes.Where(c => renumber.Contains(c.Terminal)))
                    if (_doc.Get<Terminal>(c.Terminal) is { } t) tx.Update(TerminalNumberPlan.Apply(t, c));
            }
            if (autoNumberWires) _tagging.Apply(_tagging.PlanWires(false), name);
            tx.Commit();
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or ArgumentException)
        {
            return Refuse(Text.Format("p20.insert.invalid", ex.Message));
        }
        var pasted = items.Select(i => i.Id).ToList();
        return new MacroInsertOutcome(new PasteResult(true, Text.Format("p20.insert.done", m.Header.Name, pasted.Count), pasted, renamed, 0, warnings), occurrence, keys, itemMap);
    }

    /// <summary>Préfixe des clés d'identité d'une occurrence (symboles et fils) dans <see cref="MacroOccurrence.Keys"/>.</summary>
    public const string IdentityPrefix = "E:";

    /// <summary>Clé d'identité : identifiant de l'élément dans la macro, et position de pose pour un symbole (repère des déplacements manuels).</summary>
    public static string IdentityKey(EntityId item, Point2? posed) =>
        IdentityPrefix + item.Value.ToString("N", CultureInfo.InvariantCulture)
        + (posed is { } p ? "@" + p.X.ToString("R", CultureInfo.InvariantCulture) + "," + p.Y.ToString("R", CultureInfo.InvariantCulture) : "");

    /// <summary>Lit une clé d'identité ; faux pour toute autre clé ou une clé mal formée (alors ignorée : pas d'identité).</summary>
    public static bool TryParseIdentityKey(string key, out EntityId item, out Point2? posed)
    {
        item = default;
        posed = null;
        if (key == null || !key.StartsWith(IdentityPrefix, StringComparison.Ordinal) || key.Length < IdentityPrefix.Length + 32) return false;
        if (!Guid.TryParseExact(key.AsSpan(IdentityPrefix.Length, 32), "N", out var g)) return false;
        var rest = key.AsSpan(IdentityPrefix.Length + 32);
        if (rest.Length > 0)
        {
            if (rest[0] != '@') return false;
            var xy = rest[1..].ToString().Split(',');
            if (xy.Length != 2 || !double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) || !double.IsFinite(x) || !double.IsFinite(y)) return false;
            posed = new Point2(x, y);
        }
        item = new EntityId(g);
        return true;
    }

    /// <summary>Clé de tracé d'un fil d'occurrence : page + points arrondis au micromètre (même pose = même clé, quels que soient les identifiants).</summary>
    internal static string WireKey(int page, Wire w) =>
        page.ToString(CultureInfo.InvariantCulture) + "|" + string.Join(";", w.Points.Select(p => Math.Round(p.X, 3).ToString("0.###", CultureInfo.InvariantCulture) + "," + Math.Round(p.Y, 3).ToString("0.###", CultureInfo.InvariantCulture)));

    /// <summary>
    /// Lettres du repère de la macro conservées comme code fonction (M3, ex. « -KM? » → KM) quand les règles le permettent : composant sans code fonction,
    /// schéma non ANSI, lettre de la définition non traduite par le projet, et lettres de la macro qui la prolongent (K → KM). Nul sinon.
    /// </summary>
    private static string? KeptLetters(Device d, TagSettings settings)
    {
        if (d.Component is not { } c || c.FunctionCode.Trim().Length > 0 || settings.Scheme == TagScheme.Ansi) return null;
        var def = d.DefinitionLetter;
        if (def.Length == 0 || settings.MapLetter(def) != def || MacroRules.ParseTag(d.Tag) is not { } p) return null;
        return p.Letter != def && p.Letter.StartsWith(def, StringComparison.Ordinal) ? p.Letter : null;
    }

    private static string TagOf(Entity e) => e switch { Component c => c.Tag, SymbolInstance s => s.Tag, _ => "" };
}
