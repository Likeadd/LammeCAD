using System.Globalization;
using VoltCAD.Application.Documents;
using VoltCAD.Application.Localization;
using VoltCAD.Domain;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Geometry;
using VoltCAD.Domain.Macros;
using VoltCAD.Domain.Symbols;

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
/// Une occurrence qui ne peut pas être remplacée sans rien casser (liaisons d'E/S ou de bornes extérieures, équipement partagé avec du contenu
/// extérieur, folio supprimé, refus de validation) reste intacte et figure au rapport avec son motif.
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
        using var tx = _doc.Begin(Text.Format("p24.tx.update", macro.Header.Name));
        foreach (var occ in occurrences)
        {
            if (occ.Fingerprint == fingerprint) { upToDate++; continue; }
            var where = Where(occ.Folios[0]);
            var (reason, notes) = UpdateOne(macro, occ, autoNumberWires);
            if (reason != null) skipped.Add(new OccurrenceSkip(occ.Id, where, reason));
            else updated++;
            if (reason == null || !_doc.Contains(occ.Id)) changed = true;   // remplacée, ou lien retiré parce que son contenu a disparu
            warnings.AddRange(notes.Select(n => where + " : " + n));
        }
        if (changed) tx.Commit();
        else tx.Rollback();
        return new OccurrenceUpdateReport(updated, upToDate, skipped, warnings);
    }

    private (string? Reason, List<string> Notes) UpdateOne(Macro macro, MacroOccurrence occ, bool autoNumberWires)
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

            // liaisons extérieures qui ne survivraient pas au remplacement des symboles : refus (aucune occurrence modifiée à moitié)
            bool Hit(SymbolLink? l) => l != null && symbolIds.Contains(l.Symbol);
            bool external = _doc.All<IoPoint>().Any(p => !content.Contains(p.Id) && Hit(p.Symbol))
                || _doc.All<Terminal>().Any(t => !content.Contains(t.Id) && t.Levels.Any(l => Hit(l?.Symbol)))
                || _doc.All<CableCore>().Any(k => !content.Contains(k.Id) && (Hit(k.From) || Hit(k.To) || (k.Wire is { } w && wireIds.Contains(w))));
            if (external) return (Text.Get("p24.update.reason.links"), notes);

            // ----- à conserver : repères (relus sur les entités), composants, numéros de fils
            var keepTags = new Dictionary<string, string>(StringComparer.Ordinal);
            var keepComponents = new Dictionary<string, Component>(StringComparer.Ordinal);
            var oldKeyOf = new Dictionary<EntityId, string>();
            foreach (var (key, text) in occ.Keys)
            {
                if (!Guid.TryParse(text, out var g)) continue;
                var id = new EntityId(g);
                var tag = _doc.Get(id) switch { Component c => c.Tag, SymbolInstance s => s.Tag, TerminalStrip t => t.Tag, Cable c => c.Tag, _ => "" };
                if (tag.Trim().Length > 0) keepTags[key] = tag.Trim();
                if (_doc.Get(id) is Component comp) keepComponents[key] = comp;
                if (_doc.Get(id) is Component or TerminalStrip or Terminal or Cable) oldKeyOf[id] = key;   // cibles possibles d'un élément d'implantation
            }
            var keepNumbers = new Dictionary<string, (string, bool)>(StringComparer.Ordinal);
            foreach (var w in wires.Where(w => !string.IsNullOrWhiteSpace(w.Number)))
                keepNumbers[MacroService.WireKey(occ.Folios.ToList().IndexOf(w.FolioId), w)] = (w.Number!, w.NumberLocked);
            var layout = _doc.All<LayoutItem>().Where(i => i.Target is { } t && oldKeyOf.ContainsKey(t)).ToList();

            // raccordements extérieurs : extrémités de fils extérieurs posées sur une broche ou une extrémité de fil de l'occurrence
            var folios = occ.Folios.ToHashSet();
            var before = Anchors(symbols, wires);
            var touching = _doc.All<Wire>().Where(w => !content.Contains(w.Id) && folios.Contains(w.FolioId))
                .SelectMany(w => new[] { w.Points[0], w.Points[^1] }.Select(p => Quant(w.FolioId, p))).Where(before.Contains).ToHashSet();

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
            };
            var outcome = _macros.InsertCore(macro, occ.Folios[0], new Vector2(occ.Offset.X, occ.Offset.Y), occ.QuarterTurns, occ.Mirror, values, autoNumberWires, allowNested: true, options);
            if (!outcome.Result.Ok || outcome.Occurrence == null) return (outcome.Result.Message, notes);
            notes.AddRange(outcome.Result.Warnings);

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
            var newContent = outcome.Occurrence.Content.Select(_doc.Get).Where(e => e != null).Select(e => e!).ToList();
            var after = Anchors(newContent.OfType<SymbolInstance>().ToList(), newContent.OfType<Wire>().ToList());
            int lost = touching.Count(p => !after.Contains(p));
            if (lost > 0) notes.Add(Text.Format("p24.update.lostconn", lost));
            int unmatched = keepNumbers.Keys.Count(k => !newContent.OfType<Wire>().Any(w => MacroService.WireKey(outcome.Occurrence.Folios.ToList().IndexOf(w.FolioId), w) == k));
            if (unmatched > 0) notes.Add(Text.Format("p24.update.wirenumbers", unmatched));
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
