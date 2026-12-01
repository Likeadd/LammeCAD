using System.Globalization;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Localization;
using VoltCAD.Application.Scene;
using VoltCAD.Application.Tools;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Macros;
using VoltCAD.Domain.Symbols;
using VoltCAD.Domain.Tagging;

namespace VoltCAD.Application.Macros;

/// <summary>Occurrence non mise à jour : identifiant, emplacement lisible (folio) et motif.</summary>
public sealed record OccurrenceSkip(EntityId Occurrence, string Where, string Reason);

/// <summary>
/// Rapport de <see cref="MacroOccurrenceService.Update"/> : occurrences remplacées, déjà à jour, non mises à jour (avec le motif) et avertissements
/// (raccordements extérieurs perdus, numéros de fil non repris, folios laissés vides).
/// </summary>
public sealed record OccurrenceUpdateReport(int Updated, int UpToDate, IReadOnlyList<OccurrenceSkip> Skipped, IReadOnlyList<string> Warnings, string? Error = null)
{
    public int Total => Updated + UpToDate + Skipped.Count;
}

/// <summary>
/// Mise à jour des occurrences d'une macro (P24). Chaque occurrence liée (<see cref="MacroOccurrence"/>) est remplacée par la nouvelle version de la
/// macro, rejouée avec les mêmes paramètres de pose (décalage, rotation, miroir, valeurs de variables), en UNE transaction annulable pour l'ensemble.
/// Conservés quand c'est possible : repères des équipements, borniers et câbles (relus sur les entités, donc aussi les repères modifiés à la main),
/// article et attributs des composants, numéros de fils de même tracé, cibles d'implantation, fils extérieurs raccordés aux mêmes points.
/// Les voies d'E/S, bornes et âmes extérieures qui visent le contenu sont reportées sur les nouveaux symboles et fils par identité (élément de la macro
/// dont l'entité est issue, clés « E: » de l'occurrence) ; sans identité (occurrence plus ancienne), par clé de macro non ambiguë (équipement, type, position ;
/// fils par tracé). Un symbole déplacé à la main garde son décalage local par rapport à sa position de pose. Une liaison ambiguë ou sans correspondance,
/// un équipement partagé avec du contenu extérieur, un folio supprimé ou un refus de validation laissent l'occurrence intacte, avec son motif au rapport.
/// </summary>
public sealed class MacroOccurrenceService
{
    private readonly ProjectDocument _doc;
    private readonly MacroService _macros;
    private readonly ISymbolCatalog _catalog;

    public MacroOccurrenceService(ProjectDocument doc, MacroService macros, ISymbolCatalog catalog)
    {
        _doc = doc ?? throw new ArgumentNullException(nameof(doc));
        _macros = macros ?? throw new ArgumentNullException(nameof(macros));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    }

    /// <summary>Occurrences liées de la macro de ce nom (insensible à la casse), par identifiant.</summary>
    public IReadOnlyList<MacroOccurrence> Occurrences(string macroName) =>
        _doc.All<MacroOccurrence>().Where(o => string.Equals(o.Macro, macroName, StringComparison.OrdinalIgnoreCase)).OrderBy(o => o.Id.Value).ToList();

    /// <summary>Occurrences de la macro dont l'empreinte diffère de celle de <paramref name="macro"/> (à mettre à jour).</summary>
    public int Outdated(Macro macro) =>
        Occurrences(macro.Header.Name).Count(o => o.Fingerprint != MacroRules.Fingerprint(macro));

    private string Where(EntityId folio) =>
        _doc.Get<Folio>(folio) is { } f ? Text.Format("p24.update.where", f.Number, f.Title.Length > 0 ? f.Title : f.Name) : Text.Get("p24.update.where.unknown");

    /// <summary>
    /// Remplace les occurrences de la macro par sa version courante. Refus global (aucune écriture) : transaction déjà ouverte. Sinon une seule
    /// transaction « Mettre à jour les occurrences de la macro « nom » » ; aucune occurrence modifiée = aucune étape d'annulation.
    /// </summary>
    public OccurrenceUpdateReport Update(Macro macro, bool autoNumberWires = false)
    {
        ArgumentNullException.ThrowIfNull(macro);
        var warnings = new List<string>();
        var skipped = new List<OccurrenceSkip>();
        if (_doc.InTransaction) return new OccurrenceUpdateReport(0, 0, skipped, warnings, Text.Get("p23.macro.busy"));
        var occurrences = Occurrences(macro.Header.Name);
        var fingerprint = MacroRules.Fingerprint(macro);
        int updated = 0, upToDate = 0;
        bool changed = false;
        // origine des entités posées (instantané avant toute écriture) : entité posée → élément de la macro dont elle vient, pour toutes les occurrences ;
        // une macro refaite depuis une occurrence garde ainsi l'identité de la version dont elle vient
        var origin = new Dictionary<EntityId, EntityId>();
        foreach (var o in _doc.All<MacroOccurrence>())
            foreach (var (k, v) in o.Keys)
                if (MacroService.TryParseIdentityKey(k, out var item, out _) && Guid.TryParse(v, out var g)) origin.TryAdd(new EntityId(g), item);
        using var tx = _doc.Begin(Text.Format("p24.tx.update", macro.Header.Name));
        foreach (var occ in occurrences)
        {
            if (occ.Fingerprint == fingerprint) { upToDate++; continue; }
            var where = Where(occ.Folios[0]);
            var (reason, notes) = UpdateOne(macro, occ, autoNumberWires, origin);
            if (reason != null) skipped.Add(new OccurrenceSkip(occ.Id, where, reason));
            else updated++;
            if (reason == null || !_doc.Contains(occ.Id)) changed = true;   // remplacée, ou lien retiré parce que son contenu a disparu
            warnings.AddRange(notes.Select(n => where + " : " + n));
        }
        if (changed) tx.Commit();
        else tx.Rollback();
        return new OccurrenceUpdateReport(updated, upToDate, skipped, warnings);
    }

    /// <summary>Correspondance d'un ancien symbole ou fil dans la nouvelle version : élément de la macro, ambiguë, absente, ou sans identité (règles positionnelles).</summary>
    private enum MatchKind { Item, Ambiguous, Absent, Positional }

    private (string? Reason, List<string> Notes) UpdateOne(Macro macro, MacroOccurrence occ, bool autoNumberWires, IReadOnlyDictionary<EntityId, EntityId> origin)
    {
        var notes = new List<string>();
        using var sub = _doc.Begin("occurrence");
        try
        {
            if (occ.Folios.Any(f => _doc.Get<Folio>(f) == null)) return (Text.Get("p24.update.reason.folio"), notes);
            var content = occ.Content.ToHashSet();
            var alive = occ.Content.Select(_doc.Get).Where(e => e != null).Select(e => e!).ToList();
            if (alive.Count == 0)
            {
                sub.Remove(occ.Id);   // plus rien à mettre à jour : le lien est retiré (jamais d'occurrence fantôme)
                sub.Commit();
                notes.Add(Text.Get("p24.update.dropped"));
                return (Text.Get("p24.update.reason.empty"), notes);
            }
            var symbols = alive.OfType<SymbolInstance>().ToList();
            var wires = alive.OfType<Wire>().ToList();
            var symbolIds = symbols.Select(s => s.Id).ToHashSet();
            var wireIds = wires.Select(w => w.Id).ToHashSet();

            // ----- identité stable (clés « E: » posées avec l'occurrence) : ancien symbole/fil → élément de la nouvelle macro, sans regarder la position.
            // L'identité fait foi dès qu'au moins un élément de l'occurrence se retrouve dans la nouvelle version ; sinon (occurrence posée avant les clés
            // d'identité, macro refaite sans lien avec ses sources) on revient aux règles positionnelles de la revue B2.
            var posed = new Dictionary<EntityId, Point2?>();
            foreach (var (k, v) in occ.Keys)
                if (MacroService.TryParseIdentityKey(k, out _, out var at) && Guid.TryParse(v, out var g)) posed[new EntityId(g)] = at;
            EntityId Canon(EntityId id)
            {
                var seen = new HashSet<EntityId>();
                while (origin.TryGetValue(id, out var next) && seen.Add(id)) id = next;
                return id;
            }
            var identified = alive.Where(e => e is SymbolInstance or Wire && posed.ContainsKey(e.Id)).ToList();
            var oldByIdentity = identified.GroupBy(e => Canon(e.Id)).ToDictionary(g => g.Key, g => g.Count());
            var newByIdentity = macro.Fragment.Items.Where(i => i is SymbolInstance or Wire).GroupBy(i => Canon(i.Id)).ToDictionary(g => g.Key, g => g.ToList());
            bool authoritative = oldByIdentity.Keys.Any(newByIdentity.ContainsKey);
            (MatchKind Kind, FolioEntity? Item) Resolve(Entity old)
            {
                if (!authoritative || !posed.ContainsKey(old.Id)) return (MatchKind.Positional, null);
                var id = Canon(old.Id);
                newByIdentity.TryGetValue(id, out var items);
                if (oldByIdentity[id] > 1 || items is { Count: > 1 }) return (MatchKind.Ambiguous, null);
                var item = items?[0];
                bool same = (old, item) switch
                {
                    (SymbolInstance o, SymbolInstance n) => string.Equals(o.SymbolKey, n.SymbolKey, StringComparison.Ordinal),
                    (Wire, Wire) => true,
                    _ => false,
                };
                return same ? (MatchKind.Item, item) : (MatchKind.Absent, null);
            }
            var match = alive.Where(e => e is SymbolInstance or Wire).ToDictionary(e => e.Id, Resolve);

            // liaisons extérieures (voies d'E/S, bornes, âmes) visant le contenu : détachées avant le remplacement, reportées sur les nouveaux symboles
            // par identité (sinon clé de macro : équipement, type de symbole, rang) ; une liaison sans correspondance sûre fait refuser l'occurrence
            bool Hit(SymbolLink? l) => l != null && symbolIds.Contains(l.Symbol);
            var extIo = _doc.All<IoPoint>().Where(p => !content.Contains(p.Id) && Hit(p.Symbol)).ToList();
            var extTerm = _doc.All<Terminal>().Where(t => !content.Contains(t.Id) && t.Levels.Any(l => Hit(l?.Symbol))).ToList();
            var extCore = _doc.All<CableCore>().Where(k => !content.Contains(k.Id) && (Hit(k.From) || Hit(k.To) || (k.Wire is { } w && wireIds.Contains(w)))).ToList();
            bool external = extIo.Count + extTerm.Count + extCore.Count > 0;
            var oldKeys = new Dictionary<string, string>(StringComparer.Ordinal);   // identifiant (texte) → clé « D:… »
            foreach (var (k, v) in occ.Keys) if (k.StartsWith("D:", StringComparison.Ordinal)) oldKeys[v] = k;
            var oldSlots = external ? Slots(symbols, DeviceModel.Build(_doc.Entities, _catalog), oldKeys, occ.Folios.ToList()) : [];
            var oldWireKey = wires.ToDictionary(w => w.Id, w => MacroService.WireKey(occ.Folios.ToList().IndexOf(w.FolioId), w));

            // ----- à conserver : repères (relus sur les entités), composants, numéros de fils
            var keepTags = new Dictionary<string, string>(StringComparer.Ordinal);
            var keepComponents = new Dictionary<string, Component>(StringComparer.Ordinal);
            var oldKeyOf = new Dictionary<EntityId, string>();
            foreach (var (key, text) in occ.Keys)
            {
                if (key.StartsWith(MacroService.IdentityPrefix, StringComparison.Ordinal) || !Guid.TryParse(text, out var g)) continue;
                var id = new EntityId(g);
                var tag = _doc.Get(id) switch { Component c => c.Tag, SymbolInstance s => s.Tag, TerminalStrip t => t.Tag, Cable c => c.Tag, _ => "" };
                if (tag.Trim().Length > 0) keepTags[key] = tag.Trim();
                if (_doc.Get(id) is Component comp) keepComponents[key] = comp;
                if (_doc.Get(id) is Component or TerminalStrip or Terminal or Cable) oldKeyOf[id] = key;   // cibles possibles d'un élément d'implantation
            }
            var keepNumbers = new Dictionary<string, (string, bool)>(StringComparer.Ordinal);
            var keepNumbersByItem = new Dictionary<EntityId, (string, bool)>();
            foreach (var w in wires.Where(w => !string.IsNullOrWhiteSpace(w.Number)))
            {
                keepNumbers[MacroService.WireKey(occ.Folios.ToList().IndexOf(w.FolioId), w)] = (w.Number!, w.NumberLocked);
                if (match[w.Id] is (MatchKind.Item, { } item)) keepNumbersByItem[item.Id] = (w.Number!, w.NumberLocked);
            }
            var layout = _doc.All<LayoutItem>().Where(i => i.Target is { } t && oldKeyOf.ContainsKey(t)).ToList();

            // raccordements extérieurs : extrémités de fils extérieurs posées sur une broche ou une extrémité de fil de l'occurrence
            var folios = occ.Folios.ToHashSet();
            var before = Anchors(symbols, wires);
            var touching = _doc.All<Wire>().Where(w => !content.Contains(w.Id) && folios.Contains(w.FolioId))
                .SelectMany(w => new[] { w.Points[0], w.Points[^1] }.Select(p => Quant(w.FolioId, p))).Where(before.Contains).ToHashSet();

            foreach (var p in extIo) sub.Update(p with { Symbol = null });
            foreach (var t in extTerm) sub.Update(t with { Levels = t.Levels.Select(l => Hit(l?.Symbol) ? l! with { Symbol = null } : l!).ToValueList() });
            foreach (var k in extCore)
                sub.Update(k with { From = Hit(k.From) ? null : k.From, To = Hit(k.To) ? null : k.To, Wire = k.Wire is { } kw && wireIds.Contains(kw) ? null : k.Wire });

            // ----- retrait de l'ancien contenu (ordre : liaisons, bornes, entités de folio, composants, câbles, borniers sans autre borne)
            foreach (var e in alive.OfType<CableCore>()) sub.Remove(e.Id);
            foreach (var e in alive.OfType<Terminal>()) sub.Remove(e.Id);
            foreach (var e in alive.OfType<FolioEntity>()) sub.Remove(e.Id);
            foreach (var e in alive.OfType<Component>()) sub.Remove(e.Id);
            foreach (var e in alive.OfType<Cable>()) sub.Remove(e.Id);
            foreach (var e in alive.OfType<TerminalStrip>()) if (!_doc.ChildrenOf(e.Id).Any()) sub.Remove(e.Id);

            // ----- remplacement par la nouvelle version, mêmes paramètres de pose
            var values = macro.Header.Variables.ToDictionary(v => v.Name, v => occ.Values.TryGetValue(v.Name, out var val) ? val : v.Default, StringComparer.OrdinalIgnoreCase);
            var options = new MacroInsertOptions
            {
                Link = true, OccurrenceId = occ.Id, ReuseFolios = occ.Folios.ToList(),
                KeepTags = keepTags, KeepComponents = keepComponents, KeepWireNumbers = keepNumbers.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
                KeepWireNumbersByItem = keepNumbersByItem,
            };
            var outcome = _macros.InsertCore(macro, occ.Folios[0], new Vector2(occ.Offset.X, occ.Offset.Y), occ.QuarterTurns, occ.Mirror, values, autoNumberWires, allowNested: true, options);
            if (!outcome.Result.Ok || outcome.Occurrence == null) return (outcome.Result.Message, notes);
            notes.AddRange(outcome.Result.Warnings);
            var itemMap = outcome.ItemMap ?? new Dictionary<EntityId, EntityId>();
            EntityId? Fresh(EntityId oldId) => match.TryGetValue(oldId, out var r) && r.Kind == MatchKind.Item && itemMap.TryGetValue(r.Item!.Id, out var n) ? n : null;

            // ----- contrôles et reports après remplacement
            int orphaned = 0;
            foreach (var item in layout)
            {
                var old = item.Target!.Value;
                if (_doc.Get(old) != null) continue;   // cible conservée (bornier partagé…) : rien à recibler
                if (oldKeyOf.TryGetValue(old, out var key) && outcome.Keys.TryGetValue(key, out var fresh) && _doc.Get(fresh) is { } target
                    && target.GetType() == (alive.FirstOrDefault(e => e.Id == old)?.GetType() ?? target.GetType()))
                    sub.Update(item with { Target = fresh });
                else orphaned++;
            }
            if (orphaned > 0) notes.Add(Text.Format("p24.update.layoutorphans", orphaned));
            var replayed = outcome.Occurrence.Content.Select(_doc.Get).Where(e => e != null).Select(e => e!).ToList();
            int unmatched = wires.Count(w => !string.IsNullOrWhiteSpace(w.Number) && Fresh(w.Id) == null
                && !replayed.OfType<Wire>().Any(nw => MacroService.WireKey(outcome.Occurrence.Folios.ToList().IndexOf(nw.FolioId), nw) == oldWireKey[w.Id]));
            if (unmatched > 0) notes.Add(Text.Format("p24.update.wirenumbers", unmatched));
            if (external)
            {
                // correspondances calculées sur la nouvelle version telle que rejouée (avant la reprise des déplacements manuels)
                var newSymbols = replayed.OfType<SymbolInstance>().ToList();
                var newKeys = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (k, v) in outcome.Keys) if (k.StartsWith("D:", StringComparison.Ordinal)) newKeys[v.ToString()] = k;
                var newSlots = Slots(newSymbols, DeviceModel.Build(_doc.Entities, _catalog), newKeys, outcome.Occurrence.Folios.ToList());
                var bySlot = new Dictionary<SymbolSlot, SymbolInstance>();
                foreach (var s in newSymbols) if (newSlots.TryGetValue(s.Id, out var slot)) bySlot.TryAdd(slot, s);
                var newWires = new Dictionary<string, EntityId>(StringComparer.Ordinal);
                foreach (var w in replayed.OfType<Wire>()) newWires.TryAdd(MacroService.WireKey(outcome.Occurrence.Folios.ToList().IndexOf(w.FolioId), w), w.Id);
                // sans identité, le rang n'est pas une identité : une correspondance n'est retenue que si elle est non ambiguë (groupe équipement/type seul
                // de son espèce, ou même effectif avant/après et symbole resté à la même position) ; sinon la liaison est « sans correspondance »
                var oldCount = oldSlots.Values.GroupBy(s => (s.Device, s.SymbolKey)).ToDictionary(g => g.Key, g => g.Count());
                var newCount = newSlots.Values.GroupBy(s => (s.Device, s.SymbolKey)).ToDictionary(g => g.Key, g => g.Count());
                var oldById = symbols.ToDictionary(s => s.Id);
                bool Unambiguous(SymbolSlot slot, SymbolInstance oldSym, SymbolInstance ns)
                {
                    var g = (slot.Device, slot.SymbolKey);
                    if (oldCount.GetValueOrDefault(g) != newCount.GetValueOrDefault(g)) return false;
                    if (oldCount[g] == 1 && slot.Device.Length > 0) return true;
                    return oldSym.FolioId == ns.FolioId && Math.Abs(oldSym.Position.X - ns.Position.X) < 1e-3 && Math.Abs(oldSym.Position.Y - ns.Position.Y) < 1e-3;
                }
                int links = 0, missing = 0, ambiguous = 0;
                bool Refused(EntityId oldId)   // identité ambiguë ou absente : jamais de repli sur la position
                {
                    var kind = match[oldId].Kind;
                    if (kind == MatchKind.Positional) return false;
                    if (kind == MatchKind.Ambiguous) ambiguous++; else missing++;
                    return true;
                }
                SymbolLink? Map(SymbolLink? l)
                {
                    if (!Hit(l)) return l;
                    links++;
                    if (Fresh(l!.Symbol) is { } id && _doc.Get<SymbolInstance>(id) is { } ns && PinExists(ns, l.Pin)) return l with { Symbol = ns.Id };
                    if (Refused(l.Symbol)) return null;
                    if (oldSlots.TryGetValue(l.Symbol, out var slot) && bySlot.TryGetValue(slot, out var ps) && PinExists(ps, l.Pin)
                        && oldById.TryGetValue(l.Symbol, out var oldSym) && Unambiguous(slot, oldSym, ps)) return l with { Symbol = ps.Id };
                    missing++;
                    return null;
                }
                EntityId? MapWire(EntityId? w)
                {
                    if (w is not { } id || !wireIds.Contains(id)) return w;
                    links++;
                    if (Fresh(id) is { } nw) return nw;
                    if (Refused(id)) return null;
                    if (oldWireKey.TryGetValue(id, out var wk) && newWires.TryGetValue(wk, out var pw)) return pw;
                    missing++;
                    return null;
                }
                var relinked = new List<Entity>();
                foreach (var p in extIo) relinked.Add(p with { Symbol = Map(p.Symbol) });
                foreach (var t in extTerm) relinked.Add(t with { Levels = t.Levels.Select(l => Hit(l?.Symbol) ? l! with { Symbol = Map(l!.Symbol) } : l!).ToValueList() });
                foreach (var k in extCore) relinked.Add(k with { From = Map(k.From), To = Map(k.To), Wire = MapWire(k.Wire) });
                if (ambiguous > 0) return (Text.Format("p26b.update.reason.ambiguous", ambiguous), notes);   // sub annulée : l'occurrence reste intacte
                if (missing > 0) return (Text.Format("p26.update.reason.nomatch", missing), notes);
                foreach (var e in relinked) sub.Update(e);
                notes.Add(Text.Format("p26.update.relinked", links));
            }

            // ----- déplacements manuels conservés : décalage local (position actuelle − position de pose) rejoué sur le symbole de même identité ;
            // les fils internes de la nouvelle version raccordés à ses broches suivent (retenue de câblage), les extérieurs restent en place
            var shifts = new List<(SymbolInstance Symbol, double Dx, double Dy)>();
            int notKept = 0;
            foreach (var s in symbols)
            {
                if (!posed.TryGetValue(s.Id, out var at) || at is not { } p0 || (Math.Abs(s.Position.X - p0.X) <= 1e-6 && Math.Abs(s.Position.Y - p0.Y) <= 1e-6)) continue;
                if (Fresh(s.Id) is { } nid && _doc.Get<SymbolInstance>(nid) is { } ns) shifts.Add((ns, s.Position.X - p0.X, s.Position.Y - p0.Y));
                else notKept++;   // symbole retiré de la nouvelle version, ou identité ambiguë : rien sur quoi reporter le déplacement
            }
            if (notKept > 0) notes.Add(Text.Format("p26b.update.moved.lost", notKept));
            if (shifts.Count > 0)
            {
                int cut = 0;
                var newIds = outcome.Occurrence.Content.ToHashSet();
                using var index = new SceneIndex(_doc, _catalog);
                foreach (var group in shifts.GroupBy(x => x.Symbol.FolioId))
                {
                    var pins = new List<Point2>();
                    var pairs = new List<(Point2 Before, Point2 After)>();
                    foreach (var (s, dx, dy) in group)
                        if (_catalog.Find(s.SymbolKey) is { } def)
                            foreach (var pin in def.ConnectionPoints)
                            {
                                var b = s.Transform.Apply(pin.Position);
                                pins.Add(b);
                                pairs.Add((b, new Point2(b.X + dx, b.Y + dy)));
                            }
                    var exclude = _doc.EntitiesOf(group.Key).Where(e => e is not Wire || !newIds.Contains(e.Id)).Select(e => e.Id).ToHashSet();
                    var rubber = WireRubberBand.Compute(_doc, index, group.Key, exclude, pins, WireRubberBand.FromPairs(pairs));
                    foreach (var (s, dx, dy) in group) sub.Update(s with { Position = new Point2(s.Position.X + dx, s.Position.Y + dy) });
                    foreach (var w in rubber.Moved) sub.Update(w);
                    cut += rubber.Disconnected;
                }
                notes.Add(Text.Format("p26b.update.moved", shifts.Count));
                if (cut > 0) notes.Add(Text.Format("p26b.update.moved.cut", cut));
            }

            var newContent = outcome.Occurrence.Content.Select(_doc.Get).Where(e => e != null).Select(e => e!).ToList();
            var after = Anchors(newContent.OfType<SymbolInstance>().ToList(), newContent.OfType<Wire>().ToList());
            int lost = touching.Count(p => !after.Contains(p));
            if (lost > 0) notes.Add(Text.Format("p24.update.lostconn", lost));
            int newPages = macro.IsMultiFolio ? macro.Pages.Count : 1;
            if (occ.Folios.Count > newPages) notes.Add(Text.Format("p24.update.emptyfolios", occ.Folios.Count - newPages));
            sub.Commit();
            return (null, notes);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException)
        {
            return (Text.Format("p24.update.reason.refused", ex.Message), notes);   // ex. équipement encore utilisé par du contenu extérieur : sub est annulée par Dispose
        }
    }

    /// <summary>Emplacement d'un symbole dans une occurrence : clé de macro de son équipement (vide si non repéré), type de symbole et rang (page, Y, X).</summary>
    private sealed record SymbolSlot(string Device, string SymbolKey, int Rank);

    private static Dictionary<EntityId, SymbolSlot> Slots(IReadOnlyList<SymbolInstance> symbols, DeviceModel model, IReadOnlyDictionary<string, string> deviceKeyById, List<EntityId> folios)
    {
        string Device(SymbolInstance s) =>
            model.DeviceOf(s.Id) is { } d && deviceKeyById.TryGetValue((d.Component?.Id ?? d.Members[0].Symbol.Id).ToString(), out var k) ? k : "";
        var result = new Dictionary<EntityId, SymbolSlot>();
        foreach (var g in symbols.GroupBy(s => (Device: Device(s), s.SymbolKey)))
        {
            int rank = 0;
            foreach (var s in g.OrderBy(s => folios.IndexOf(s.FolioId)).ThenBy(s => Math.Round(s.Position.Y, 3)).ThenBy(s => Math.Round(s.Position.X, 3)).ThenBy(s => s.Id.Value))
                result[s.Id] = new SymbolSlot(g.Key.Device, g.Key.SymbolKey, ++rank);
        }
        return result;
    }

    /// <summary>Une broche vide convient toujours ; sinon elle doit exister sur le nouveau symbole (définition connue).</summary>
    private bool PinExists(SymbolInstance s, string pin) =>
        pin.Length == 0 || _catalog.Find(s.SymbolKey) is not { } def || def.ConnectionPoints.Any(p => p.Id == pin);

    private static (EntityId, long, long) Quant(EntityId folio, Point2 p) =>
        (folio, (long)Math.Round(p.X * 1000, MidpointRounding.AwayFromZero), (long)Math.Round(p.Y * 1000, MidpointRounding.AwayFromZero));

    /// <summary>Points de raccordement d'un contenu : broches des symboles et extrémités des fils (au micromètre, par folio).</summary>
    private HashSet<(EntityId, long, long)> Anchors(IReadOnlyList<SymbolInstance> symbols, IReadOnlyList<Wire> wires)
    {
        var set = new HashSet<(EntityId, long, long)>();
        foreach (var s in symbols)
            if (_catalog.Find(s.SymbolKey) is { } def)
                foreach (var pin in def.ConnectionPoints) set.Add(Quant(s.FolioId, s.Transform.Apply(pin.Position)));
        foreach (var w in wires) { set.Add(Quant(w.FolioId, w.Points[0])); set.Add(Quant(w.FolioId, w.Points[^1])); }
        return set;
    }
}
