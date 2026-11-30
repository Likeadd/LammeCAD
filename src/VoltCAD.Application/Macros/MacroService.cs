using System.Globalization;
using VoltCAD.Application.Clipboard;
using VoltCAD.Application.Documents;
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

    public MacroService(ProjectDocument doc, ISymbolCatalog catalog, ClipboardService clipboard, TaggingService tagging)
    {
        _doc = doc; _catalog = catalog; _clipboard = clipboard; _tagging = tagging;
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
        ArgumentNullException.ThrowIfNull(draft);
        var r = _clipboard.CreateFragment(folio, selection);
        if (!r.IsOk) return Fail(r.Error!);
        var fragment = r.Value! with { Token = Guid.Empty, SourceProject = "" };
        var logic = CollectLogic(fragment);
        if (MacroCodec.ValidateLogic(fragment, logic) is { } badLogic) return Fail(Text.Format("p20.header.invalid", badLogic));

        var vars = new List<MacroVariable>(draft.Variables ?? Array.Empty<MacroVariable>());
        foreach (var token in MacroRules.FindTokens(fragment, logic))
            if (!vars.Any(v => string.Equals(v.Name, token, StringComparison.OrdinalIgnoreCase))) vars.Add(new MacroVariable(token, token, ""));
        var grid = _doc.Get<Folio>(folio)?.GridSpacing ?? 0;
        var header = new MacroHeader(draft.Name.Trim(), draft.Description.Trim(), draft.Category.Trim(), now ?? DateTimeOffset.UtcNow,
            InsertionPoint(fragment, draft.Anchor, grid), draft.RenumberTags, vars.ToValueList());
        if (MacroRules.ValidateHeader(header) is { } bad) return Fail(Text.Format("p20.header.invalid", bad));
        var macro = new Macro(header, fragment, logic);
        var bytes = MacroCodec.Encode(macro);
        if (bytes.Length > MacroCodec.MaxBytes) return Fail(Text.Get("p20.toolarge"));
        var check = MacroCodec.TryDecode(bytes);   // la macro doit être relisible (limites du fragment et de la partie logique)
        return check.IsOk ? Result<Macro, string>.Ok(macro) : Fail(Text.Format("p20.header.invalid", check.Error));
    }

    private static Result<Macro, string> Fail(string message) => Result<Macro, string>.Fail(message);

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
        IReadOnlyDictionary<string, string>? values = null, bool autoNumberWires = false, bool allowNested = false)
    {
        ArgumentNullException.ThrowIfNull(macro);
        var name = InsertionName(macro);
        if (_doc.Get<Folio>(folioId) == null || (_doc.InTransaction && !allowNested)) return PasteResult.Refused(Text.Format("p20.insert.invalid", "folio"));
        if (macro.Fragment.Items.Count == 0) return PasteResult.Refused(Text.Get("p20.insert.empty"));
        var applied = MacroRules.ApplyVariables(macro, values);
        if (!applied.IsOk) return PasteResult.Refused(Text.Format("p20.insert.invalid", applied.Error));
        var m = applied.Value!;
        var frag = m.Fragment with { Anchor = m.Header.InsertionPoint };
        var current = _doc.Entities.ToList();
        var inst = frag.Instantiate(current, folioId, offset, quarterTurns, mirror, EntityId.New);
        var map = inst.IdMap;
        var renamed = new List<(string Old, string New)>();
        var warnings = new List<string>();
        TagSettings settings;
        try { settings = TagSettings.FromSettings(_doc.Info?.Settings ?? ValueMap.Empty); }
        catch (FormatException ex) { return PasteResult.Refused(Text.Format("p20.insert.invalid", ex.Message)); }

        // ----- équipements : repère provisoire unique par équipement à repérer (sinon il rejoindrait un équipement existant), verrou levé
        var target = DeviceModel.Build(current, _catalog);
        var used = target.Devices.Where(d => d.Tag.Length > 0).Select(d => d.Tag)
            .Concat(target.UnusedComponents.Select(c => c.Tag.Trim()).Where(t => t.Length > 0)).ToHashSet(StringComparer.Ordinal);
        var pastedModel = DeviceModel.Build(inst.Components.Cast<Entity>().Concat(inst.Items), _catalog);
        var rewrite = new Dictionary<EntityId, Entity>();
        var auto = new List<(string Old, string Temp, List<EntityId> Symbols, EntityId Key)>();
        int n = 0;
        foreach (var d in pastedModel.Devices)
        {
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
        foreach (var s in m.Logic.Strips)
        {
            var old = s.Tag.Trim();
            var parsed = MacroRules.ParseTag(old);
            string Next() => parsed is { } p ? MacroRules.NextLogicalTag(settings, p.Letter, stripTags) : MacroRules.NextFreeTag(old, stripTags);
            var tag = parsed is { Number: { } num } q ? MacroRules.LogicalTag(settings, q.Letter, num)
                : parsed != null || MacroRules.IsPlaceholderTag(old) ? Next() : old;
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
        EntityId? End(EntityId? e) => e is not { } id ? null
            : stripMap.TryGetValue(id, out var s) ? s : map.TryGetValue(id, out var c) ? c : null;
        foreach (var c in m.Logic.Cables)
        {
            var old = c.Tag.Trim();
            var parsed = MacroRules.ParseTag(old);
            string? tag = parsed is { Number: { } num } q ? MacroRules.LogicalTag(settings, q.Letter, num)
                : parsed != null || MacroRules.IsPlaceholderTag(old) ? null : old;
            if (tag == null || (tag.Length > 0 && cableTags.Contains(tag)))
                tag = parsed is { } p ? MacroRules.NextLogicalTag(settings, p.Letter, cableTags) : MacroRules.NextFreeTag(old, cableTags);
            if (tag.Length > 0) cableTags.Add(tag);
            if (tag != old) renamed.Add((old, tag));
            var cable = c with { Id = EntityId.New(), Tag = tag, From = End(c.From), To = End(c.To) };
            if (cable.Attributes.TryGetValue(MacroRules.CrossSectionAttribute, out var section))   // section venue d'une variable (I2)
            {
                if (MacroRules.ParseCrossSection(section) is not { } mm2) return PasteResult.Refused(Text.Format("p20.insert.section", section));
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

        var comps = inst.Components.Select(c => rewrite.GetValueOrDefault(c.Id, c)).ToList();
        var items = inst.Items.Select(e => rewrite.GetValueOrDefault(e.Id, e)).ToList();
        var added = comps.Concat(items).Concat(newStrips).Concat(newTerms).Concat(newCables).Concat(newCores).ToList();
        try { ProjectDocument.ValidateWhole(current.Concat(added).ToList()); }
        catch (InvalidDataException ex) { return PasteResult.Refused(Text.Format("p20.insert.invalid", ex.Message)); }

        try
        {
            using var tx = _doc.Begin(name);
            foreach (var e in added) tx.Add(e);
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
            return PasteResult.Refused(Text.Format("p20.insert.invalid", ex.Message));
        }
        var pasted = items.Select(i => i.Id).ToList();
        return new PasteResult(true, Text.Format("p20.insert.done", m.Header.Name, pasted.Count), pasted, renamed, 0, warnings);
    }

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
