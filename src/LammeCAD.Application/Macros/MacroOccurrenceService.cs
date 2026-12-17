using System.Globalization;
using LammeCAD.Application.Clipboard;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Localization;
using LammeCAD.Application.Tools;
using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Geometry;
using LammeCAD.Domain.Macros;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Application.Macros;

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
        var context = Context(macro, occurrences);
        using var tx = _doc.Begin(Text.Format("p24.tx.update", macro.Header.Name));
        foreach (var occ in occurrences)
        {
            if (occ.Fingerprint == fingerprint) { upToDate++; continue; }
            var where = Where(occ.Folios[0]);
            var (reason, notes) = UpdateOne(macro, occ, autoNumberWires, context);
            if (reason != null) skipped.Add(new OccurrenceSkip(occ.Id, where, reason));
            else updated++;
            if (reason == null || !_doc.Contains(occ.Id)) changed = true;   // remplacée, ou lien retiré parce que son contenu a disparu
            warnings.AddRange(notes.Select(n => where + " : " + n));
        }
        if (changed) tx.Commit();
        else tx.Rollback();
        return new OccurrenceUpdateReport(updated, upToDate, skipped, warnings);
    }

    /// <summary>
    /// Change de variante (V6) : l'occurrence est remplacée par <paramref name="variant"/> (même famille, autre nom) avec ses paramètres de pose,
    /// ses valeurs de variables et les repères des équipements de même clé. Une seule étape d'annulation ; refus = message, rien n'est écrit.
    /// </summary>
    public OccurrenceUpdateReport ChangeVariant(EntityId occurrence, Macro current, Macro variant, bool autoNumberWires = false)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(variant);
        var none = new List<OccurrenceSkip>();
        OccurrenceUpdateReport Refuse(string m) => new(0, 0, none, new List<string>(), m);
        if (_doc.InTransaction) return Refuse(Text.Get("p23.macro.busy"));
        if (_doc.Get<MacroOccurrence>(occurrence) is not { } occ) return Refuse(Text.Get("v6.mac.noocc"));
        if (!string.Equals(occ.Macro, current.Header.Name, StringComparison.OrdinalIgnoreCase)) return Refuse(Text.Get("v6.mac.noocc"));
        if (current.Header.Family.Length == 0 || !string.Equals(current.Header.Family, variant.Header.Family, StringComparison.OrdinalIgnoreCase))
            return Refuse(Text.Format("v6.mac.family", variant.Header.Name));
        if (string.Equals(variant.Header.Name, occ.Macro, StringComparison.OrdinalIgnoreCase)) return Refuse(Text.Format("v6.mac.same", variant.Header.Name));
        var where = Where(occ.Folios[0]);
        using var tx = _doc.Begin(Text.Format("v6.mac.tx.variant", occ.Macro, variant.Header.Name));
        var (reason, notes) = UpdateOne(variant, occ, autoNumberWires, Context(variant, new[] { occ }));
        if (reason != null) { tx.Rollback(); return Refuse(where + " : " + reason); }
        tx.Commit();
        return new OccurrenceUpdateReport(1, 0, none, notes.Select(n => where + " : " + n).ToList());
    }

    /// <summary>
    /// Pose une sous-macro sur un point d'option (V6) d'une occurrence de <paramref name="owner"/> : même folio (page 1), mêmes miroir et quarts
    /// de tour, point d'insertion de la sous-macro sur le point d'option. Occurrence liée (mise à jour possible) ; refus = message.
    /// </summary>
    public PasteResult FillOption(EntityId occurrence, Macro owner, string option, Macro sub, IReadOnlyDictionary<string, string>? values = null, bool autoNumberWires = false)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(sub);
        if (_doc.InTransaction) return PasteResult.Refused(Text.Get("p23.macro.busy"));
        if (_doc.Get<MacroOccurrence>(occurrence) is not { } occ || !string.Equals(occ.Macro, owner.Header.Name, StringComparison.OrdinalIgnoreCase))
            return PasteResult.Refused(Text.Get("v6.mac.noocc"));
        // revue lots 2-4 M4 : positions lues sur la version posée, recalées sur un déplacement d'ensemble de l'occurrence
        if (occ.Fingerprint != MacroRules.Fingerprint(owner)) return PasteResult.Refused(Text.Format("v6.mac.outdated", owner.Header.Name));
        if (Shift(occ) is not { } shift) return PasteResult.Refused(Text.Get("v6.mac.moved"));
        if (owner.Options.FirstOrDefault(o => string.Equals(o.Name, option, StringComparison.OrdinalIgnoreCase)) is not { } point)
            return PasteResult.Refused(Text.Format("v6.mac.nooption", option, owner.Header.Name));
        if (!MacroRules.HasFilter(sub.Header, point.Filter)) return PasteResult.Refused(Text.Format("v6.mac.filtered", sub.Header.Name, point.Filter));
        if (string.Equals(sub.Header.Name, owner.Header.Name, StringComparison.OrdinalIgnoreCase)) return PasteResult.Refused(Text.Format("v6.mac.same", sub.Header.Name));
        var at = MacroRules.OptionPosition(owner, point, new Vector2(occ.Offset.X + shift.X, occ.Offset.Y + shift.Y), occ.QuarterTurns, occ.Mirror);
        var offset = new Vector2(at.X - sub.Header.InsertionPoint.X, at.Y - sub.Header.InsertionPoint.Y);
        return _macros.InsertCore(sub, occ.Folios[0], offset, occ.QuarterTurns, occ.Mirror, values, autoNumberWires, allowNested: false, new MacroInsertOptions { Link = true }).Result;
    }

    /// <summary>
    /// Déplacement d'ensemble de l'occurrence depuis sa pose, lu sur ses symboles encore présents (position actuelle − position de pose) ;
    /// nul si les symboles n'ont pas tous bougé de la même façon (occurrence déformée : la position des options n'est plus définie).
    /// </summary>
    private Vector2? Shift(MacroOccurrence occ)
    {
        Vector2? shift = null;
        foreach (var (k, v) in occ.Keys)
        {
            if (!MacroOccurrence.TryParseIdentityKey(k, out _, out var posed) || posed is not { } p || !Guid.TryParse(v, out var g)) continue;
            if (_doc.Get(new EntityId(g)) is not SymbolInstance s) continue;
            var d = new Vector2(s.Position.X - p.X, s.Position.Y - p.Y);
            if (shift is { } prev && (Math.Abs(prev.X - d.X) > MoveTolerance || Math.Abs(prev.Y - d.Y) > MoveTolerance)) return null;
            shift = d;
        }
        return shift ?? new Vector2(0, 0);
    }

    /// <summary>Entité posée par une occurrence de la macro : occurrence, élément de la version posée, position de pose (symboles).</summary>
    private sealed record Origin(MacroOccurrence Occurrence, EntityId Item, Point2? Posed);

    /// <summary>
    /// Données communes à toutes les occurrences d'une mise à jour (instantané avant toute écriture) : origine des entités posées par les occurrences
    /// de CETTE macro (une entité revendiquée par deux occurrences est ignorée) et, si la nouvelle version a été prise sur une occurrence posée,
    /// cette occurrence (repère des coordonnées de la nouvelle version) ; <c>Frame</c> faux si ce repère est inconnu (plusieurs occurrences, rotation, miroir).
    /// </summary>
    private sealed record UpdateContext(IReadOnlyDictionary<EntityId, Origin> Origins, MacroOccurrence? Source, bool Frame);

    private static UpdateContext Context(Macro macro, IReadOnlyList<MacroOccurrence> occurrences)
    {
        var origin = new Dictionary<EntityId, Origin>();
        var contested = new HashSet<EntityId>();
        foreach (var o in occurrences)
        {
            var content = o.Content.ToHashSet();
            foreach (var (k, v) in o.Keys)
            {
                // clé illisible ou hors bornes (tolérée à la lecture) : ignorée, l'élément relève alors des règles par position
                if (!MacroOccurrence.TryParseIdentityKey(k, out var item, out var at) || (at is { } pa && !MacroOccurrence.InBounds(pa)) || !Guid.TryParse(v, out var g)) continue;
                var id = new EntityId(g);
                if (!content.Contains(id) || contested.Contains(id)) continue;
                if (origin.Remove(id)) { contested.Add(id); continue; }
                origin[id] = new Origin(o, item, at);
            }
        }
        var sources = macro.Fragment.Items.Select(i => origin.GetValueOrDefault(i.Id)?.Occurrence).Where(o => o != null).Select(o => o!).DistinctBy(o => o.Id).ToList();
        if (sources.Count == 0) return new UpdateContext(origin, null, true);
        var source = sources.Count == 1 ? sources[0] : null;
        return new UpdateContext(origin, source, source is { QuarterTurns: 0, Mirror: false });
    }

    /// <summary>Correspondance d'un ancien symbole ou fil dans la nouvelle version : élément de la macro, ambiguë, absente, ou sans identité (règles positionnelles).</summary>
    private enum MatchKind { Item, Ambiguous, Absent, Positional }

    private const double MoveTolerance = 1e-6;

    private (string? Reason, List<string> Notes) UpdateOne(Macro macro, MacroOccurrence occ, bool autoNumberWires, UpdateContext context)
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

            // ----- identité stable (clés « E: ») : ancien symbole/fil → élément de la nouvelle version, sans regarder la position. Élément candidat : même
            // identifiant que l'élément de la version posée, ou entité posée par une occurrence de la MÊME macro à partir de cet élément (version refaite
            // depuis une occurrence) — un seul pas, jamais à travers d'autres macros. L'identité fait foi dès qu'un élément de l'occurrence a un candidat ;
            // sinon (occurrence sans clés, version sans lien avec ses sources) règles positionnelles de la revue B2.
            var origin = context.Origins;
            var ident = alive.Where(e => e is SymbolInstance or Wire && origin.TryGetValue(e.Id, out var o) && o.Occurrence.Id == occ.Id)
                .ToDictionary(e => e.Id, e => origin[e.Id]);
            var candidates = new Dictionary<EntityId, List<FolioEntity>>();
            void Candidate(EntityId key, FolioEntity x)
            {
                if (!candidates.TryGetValue(key, out var list)) candidates[key] = list = [];
                if (!list.Contains(x)) list.Add(x);
            }
            foreach (var x in macro.Fragment.Items.Where(i => i is SymbolInstance or Wire))
            {
                Candidate(x.Id, x);
                if (origin.TryGetValue(x.Id, out var ox)) Candidate(ox.Item, x);
            }
            bool authoritative = ident.Values.Any(o => candidates.ContainsKey(o.Item));
            var claims = new Dictionary<EntityId, int>();   // élément de la nouvelle version → nombre d'anciennes entités qui le revendiquent
            foreach (var o in ident.Values)
                if (candidates.TryGetValue(o.Item, out var list) && list.Count == 1) claims[list[0].Id] = claims.GetValueOrDefault(list[0].Id) + 1;
            (MatchKind Kind, FolioEntity? Item) Resolve(Entity old)
            {
                if (!authoritative || !ident.TryGetValue(old.Id, out var o)) return (MatchKind.Positional, null);
                if (!candidates.TryGetValue(o.Item, out var list)) return (MatchKind.Absent, null);
                if (list.Count > 1 || claims.GetValueOrDefault(list[0].Id) > 1) return (MatchKind.Ambiguous, null);
                bool same = (old, list[0]) switch
                {
                    (SymbolInstance a, SymbolInstance n) => string.Equals(a.SymbolKey, n.SymbolKey, StringComparison.Ordinal),
                    (Wire, Wire) => true,
                    _ => false,
                };
                return same ? (MatchKind.Item, list[0]) : (MatchKind.Absent, null);
            }
            var match = alive.Where(e => e is SymbolInstance or Wire).ToDictionary(e => e.Id, Resolve);

            // ----- décalage de pose : celui de l'occurrence, sauf si la nouvelle version a été prise sur une occurrence posée (ses coordonnées incluent déjà
            // la pose de cette occurrence) : la pose est alors recalée sur un élément apparié, ou sur la différence des décalages (sans rotation)
            var offset = new Vector2(occ.Offset.X, occ.Offset.Y);
            if (context.Source is { } src)
            {
                if (!context.Frame) notes.Add(Text.Get("p26b.update.frame"));
                else
                {
                    var pair = symbols.OrderBy(s => s.Id.Value)
                        .Select(s => (Own: ident.GetValueOrDefault(s.Id)?.Posed, Item: match[s.Id].Item))
                        .FirstOrDefault(p => p.Own != null && p.Item != null && origin.TryGetValue(p.Item.Id, out var ox) && ox.Occurrence.Id == src.Id && ox.Posed != null);
                    if (pair.Own is { } own && pair.Item is { } item)
                    {
                        var at = Replay(macro, occ, origin[item.Id].Posed!.Value);
                        offset = new Vector2(own.X - at.X, own.Y - at.Y);
                    }
                    else if (occ is { QuarterTurns: 0, Mirror: false }) offset = new Vector2(occ.Offset.X - src.Offset.X, occ.Offset.Y - src.Offset.Y);
                    else notes.Add(Text.Get("p26b.update.frame"));
                }
            }

            // ----- déplacements manuels : décalage local = position actuelle − position de pose. Un symbole dont la nouvelle version a été prise sur LUI-MÊME
            // a déjà son déplacement dans la version (jamais appliqué deux fois). Occurrence déplacée en bloc = TOUS ses symboles identifiés du même décalage ET
            // tous ses fils au tracé rejoué + ce décalage (ils ont suivi) : rejouée avec ce décalage en plus (textes, formes et fils suivent ; les raccordements
            // extérieurs, posés sur ces broches et extrémités déplacées, sont retrouvés). Sinon (ex. symbole seul déplacé, fil étiré vers un point resté fixe) :
            // décalage symbole par symbole, fils internes étirés (revue P26b M-CR2).
            var moved = new List<(SymbolInstance Old, double Dx, double Dy)>();
            foreach (var s in symbols)
            {
                if (ident.GetValueOrDefault(s.Id)?.Posed is not { } p0) continue;
                if (match[s.Id] is (MatchKind.Item, { } x) && x.Id == s.Id) continue;
                moved.Add((s, s.Position.X - p0.X, s.Position.Y - p0.Y));
            }
            bool Zero(double dx, double dy) => Math.Abs(dx) <= MoveTolerance && Math.Abs(dy) <= MoveTolerance;
            bool Followed(double dx, double dy) => wires.All(w => match[w.Id] is (MatchKind.Item, Wire nw) && nw.Id != w.Id && nw.Points.Count == w.Points.Count
                && nw.Points.Select((p, i) => (At: Replay(macro, occ, p), i)).All(t =>
                    Math.Abs(t.At.X + offset.X + dx - w.Points[t.i].X) <= 1e-3 && Math.Abs(t.At.Y + offset.Y + dy - w.Points[t.i].Y) <= 1e-3));
            bool whole = moved.Count > 0 && moved.Count == symbols.Count && !Zero(moved[0].Dx, moved[0].Dy)
                && moved.All(m => Math.Abs(m.Dx - moved[0].Dx) <= MoveTolerance && Math.Abs(m.Dy - moved[0].Dy) <= MoveTolerance)
                && MacroOccurrence.InBounds(new Point2(offset.X + moved[0].Dx, offset.Y + moved[0].Dy))
                && Followed(moved[0].Dx, moved[0].Dy);
            if (whole)
            {
                offset = new Vector2(offset.X + moved[0].Dx, offset.Y + moved[0].Dy);
                notes.Add(Text.Get("p26b.update.movedwhole"));
            }
            moved.RemoveAll(m => whole || Zero(m.Dx, m.Dy));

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

            // ----- à conserver : repères (relus sur les entités), composants, numéros de fils (par identité ; par tracé seulement sans identité)
            var keepTags = new Dictionary<string, string>(StringComparer.Ordinal);
            var keepComponents = new Dictionary<string, Component>(StringComparer.Ordinal);
            var oldKeyOf = new Dictionary<EntityId, string>();
            foreach (var (key, text) in occ.Keys)
            {
                if (key.StartsWith(MacroOccurrence.IdentityPrefix, StringComparison.Ordinal) || !Guid.TryParse(text, out var g)) continue;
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
                if (match[w.Id] is (MatchKind.Item, { } item)) keepNumbersByItem[item.Id] = (w.Number!, w.NumberLocked);
                else keepNumbers[oldWireKey[w.Id]] = (w.Number!, w.NumberLocked);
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

            // ----- remplacement par la nouvelle version, mêmes paramètres de pose (décalage recalé ci-dessus)
            var values = macro.Header.Variables.ToDictionary(v => v.Name, v => occ.Values.TryGetValue(v.Name, out var val) ? val : v.Default, StringComparer.OrdinalIgnoreCase);
            var options = new MacroInsertOptions
            {
                Link = true, OccurrenceId = occ.Id, ReuseFolios = occ.Folios.ToList(),
                KeepTags = keepTags, KeepComponents = keepComponents, KeepWireNumbers = keepNumbers.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
                KeepWireNumbersByItem = keepNumbersByItem,
            };
            var outcome = _macros.InsertCore(macro, occ.Folios[0], offset, occ.QuarterTurns, occ.Mirror, values, autoNumberWires, allowNested: true, options);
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
            var replayedWires = replayed.OfType<Wire>().ToList();
            int unmatched = wires.Count(w => !string.IsNullOrWhiteSpace(w.Number) && !replayedWires.Any(nw => nw.Number == w.Number));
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
                foreach (var w in replayedWires) newWires.TryAdd(MacroService.WireKey(outcome.Occurrence.Folios.ToList().IndexOf(w.FolioId), w), w.Id);
                var claimed = match.Keys.Select(Fresh).Where(n => n != null).Select(n => n!.Value).ToHashSet();   // déjà attribués par identité
                // sans identité, le rang n'est pas une identité : une correspondance n'est retenue que si elle est non ambiguë (groupe équipement/type seul
                // de son espèce, ou même effectif avant/après et symbole resté à la même position) ; sinon la liaison est « sans correspondance ».
                // Élément absent par identité (ex. redessiné dans la source) : seule la règle stricte (même effectif ET même position) s'applique.
                var oldCount = oldSlots.Values.GroupBy(s => (s.Device, s.SymbolKey)).ToDictionary(g => g.Key, g => g.Count());
                var newCount = newSlots.Values.GroupBy(s => (s.Device, s.SymbolKey)).ToDictionary(g => g.Key, g => g.Count());
                var oldById = symbols.ToDictionary(s => s.Id);
                bool Unambiguous(SymbolSlot slot, SymbolInstance oldSym, SymbolInstance ns, bool strict)
                {
                    var g = (slot.Device, slot.SymbolKey);
                    if (oldCount.GetValueOrDefault(g) != newCount.GetValueOrDefault(g)) return false;
                    if (!strict && oldCount[g] == 1 && slot.Device.Length > 0) return true;
                    return oldSym.FolioId == ns.FolioId && Math.Abs(oldSym.Position.X - ns.Position.X) < 1e-3 && Math.Abs(oldSym.Position.Y - ns.Position.Y) < 1e-3;
                }
                int links = 0, missing = 0, ambiguous = 0;
                SymbolLink? Map(SymbolLink? l)
                {
                    if (!Hit(l)) return l;
                    links++;
                    if (Fresh(l!.Symbol) is { } id && _doc.Get<SymbolInstance>(id) is { } ns && PinExists(ns, l.Pin)) return l with { Symbol = ns.Id };
                    var kind = match[l.Symbol].Kind;
                    if (kind == MatchKind.Ambiguous) { ambiguous++; return null; }
                    if (kind is MatchKind.Positional or MatchKind.Absent
                        && oldSlots.TryGetValue(l.Symbol, out var slot) && bySlot.TryGetValue(slot, out var ps) && !claimed.Contains(ps.Id) && PinExists(ps, l.Pin)
                        && oldById.TryGetValue(l.Symbol, out var oldSym) && Unambiguous(slot, oldSym, ps, strict: kind == MatchKind.Absent)) return l with { Symbol = ps.Id };
                    missing++;
                    return null;
                }
                EntityId? MapWire(EntityId? w)
                {
                    if (w is not { } id || !wireIds.Contains(id)) return w;
                    links++;
                    if (Fresh(id) is { } nw) return nw;
                    if (match[id].Kind == MatchKind.Ambiguous) { ambiguous++; return null; }
                    if (match[id].Kind is MatchKind.Positional or MatchKind.Absent
                        && oldWireKey.TryGetValue(id, out var wk) && newWires.TryGetValue(wk, out var pw) && !claimed.Contains(pw)) return pw;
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

            // ----- déplacements manuels conservés symbole par symbole (décalage local rejoué sur le symbole de même identité, borné au folio) ; les fils
            // internes de la nouvelle version raccordés à ses broches suivent (retenue de câblage limitée aux fils de l'occurrence), les extérieurs restent
            var shifts = new List<(SymbolInstance Symbol, double Dx, double Dy)>();
            int notKept = 0;
            foreach (var (s, dx, dy) in moved)
            {
                var folio = _doc.Get<Folio>(s.FolioId);
                if (Fresh(s.Id) is { } nid && _doc.Get<SymbolInstance>(nid) is { } ns && folio != null && Math.Abs(dx) <= folio.Width && Math.Abs(dy) <= folio.Height)
                    shifts.Add((ns, dx, dy));
                else notKept++;
            }
            if (notKept > 0) notes.Add(Text.Format(authoritative ? "p26b.update.moved.lost" : "p26b.update.moved.noidentity", notKept));
            if (shifts.Count > 0)
            {
                int cut = 0;
                var newWireIds = replayedWires.Select(w => w.Id).ToList();
                var shiftedIds = shifts.Select(x => x.Symbol.Id).ToHashSet();
                foreach (var group in shifts.GroupBy(x => x.Symbol.FolioId))
                {
                    // broche partagée avec un symbole non déplacé (contact broche à broche) : le fil commun reste sur le voisin, compté comme coupé
                    var fixedPins = new List<Point2>();
                    foreach (var other in replayed.OfType<SymbolInstance>().Where(o => o.FolioId == group.Key && !shiftedIds.Contains(o.Id)))
                        if (_catalog.Find(other.SymbolKey) is { } od) fixedPins.AddRange(od.ConnectionPoints.Select(p => other.Transform.Apply(p.Position)));
                    var folioWires = replayedWires.Where(w => w.FolioId == group.Key).ToList();
                    var pins = new List<Point2>();
                    var pairs = new List<(Point2 Before, Point2 After)>();
                    foreach (var (s, dx, dy) in group)
                        if (_catalog.Find(s.SymbolKey) is { } def)
                            foreach (var pin in def.ConnectionPoints)
                            {
                                var b = s.Transform.Apply(pin.Position);
                                if (fixedPins.Any(f => f.Near(b)))
                                {
                                    if (folioWires.Any(w => w.Points[0].Near(b) || w.Points[^1].Near(b))) cut++;
                                    continue;
                                }
                                pins.Add(b);
                                pairs.Add((b, new Point2(b.X + dx, b.Y + dy)));
                            }
                    var candidatesOnFolio = folioWires.Select(w => w.Id).ToList();
                    var rubber = WireRubberBand.Compute(_doc, (_, _) => candidatesOnFolio, group.Key, shiftedIds, pins, WireRubberBand.FromPairs(pairs));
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

    /// <summary>Position d'un point de la macro rejoué avec la rotation et le miroir de l'occurrence, sans translation (comme <c>ClipboardFragment.Instantiate</c>).</summary>
    private static Point2 Replay(Macro macro, MacroOccurrence occ, Point2 p)
    {
        var anchor = macro.Header.InsertionPoint;
        Entity probe = new SymbolInstance { Id = EntityId.New(), FolioId = occ.Folios[0], SymbolKey = "", Position = p };
        if (occ.Mirror) probe = probe.MirrorAcross(anchor.X);
        probe = probe.RotateAround(anchor, occ.QuarterTurns);
        return ((SymbolInstance)probe).Position;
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
