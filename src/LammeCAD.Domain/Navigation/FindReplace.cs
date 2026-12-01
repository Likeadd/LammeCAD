using System.Text.RegularExpressions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;
using LammeCAD.Domain.Tagging;

namespace LammeCAD.Domain.Navigation;

/// <summary>Champs parcourus par la recherche (spec P12 § 5.3).</summary>
[Flags]
public enum FindFields
{
    None = 0,
    Texts = 1,
    Tags = 2,
    WireNumbers = 4,
    Attributes = 8,
    FolioTitles = 16,
    All = Texts | Tags | WireNumbers | Attributes | FolioTitles,
}

/// <summary>Requête : motif (≤ <see cref="FindReplace.MaxPattern"/> caractères), champs, casse, mot entier, expression régulière.</summary>
public sealed record FindQuery(string Pattern, FindFields Fields = FindFields.All, bool MatchCase = false, bool WholeWord = false, bool UseRegex = false);

/// <summary>
/// Ligne d'aperçu : élément (<see cref="Entity"/> : composant ou symbole d'ancrage pour un repère), folio (nul pour un composant sans
/// représentation), champ (<see cref="BulkEdit"/>), valeur avant → après, motif de refus (nul = appliquée), verrou (ligne marquée).
/// </summary>
public sealed record FindMatch(EntityId Entity, EntityId? FolioId, string Field, string Before, string After, string? Refusal, bool Locked);

/// <summary>Plan de « Rechercher et remplacer » : lignes d'aperçu et plan d'édition des lignes acceptées (état attendu de chaque champ).</summary>
public sealed record FindReplacePlan(ValueList<FindMatch> Rows, BulkEditPlan Edit)
{
    public int Accepted => Rows.Count(r => r.Refusal == null);
    /// <summary>Le document a changé depuis le calcul du plan : application refusée, recalcul demandé.</summary>
    public bool IsStale(IEnumerable<Entity> entities) => Edit.IsStale(entities);
}

/// <summary>Recherche et remplacement purs (spec P12 § 5.3) : expressions sans retour arrière, délai borné, aucune écriture.</summary>
public static class FindReplace
{
    public const int MaxPattern = 500;
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);

    /// <summary>Expression compilée (<see cref="RegexOptions.NonBacktracking"/>, délai <see cref="MatchTimeout"/>), ou motif du refus.</summary>
    public static Result<Regex, string> Compile(FindQuery q)
    {
        ArgumentNullException.ThrowIfNull(q);
        if (string.IsNullOrEmpty(q.Pattern)) return Result<Regex, string>.Fail("motif vide");
        if (q.Pattern.Length > MaxPattern) return Result<Regex, string>.Fail($"motif de plus de {MaxPattern} caractères");
        var core = q.UseRegex ? q.Pattern : Regex.Escape(q.Pattern);
        if (q.WholeWord) core = $@"\b(?:{core})\b";
        var opt = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | (q.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        try { return Result<Regex, string>.Ok(new Regex(core, opt, MatchTimeout)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return Result<Regex, string>.Fail("expression invalide : " + ex.Message); }
    }

    /// <summary>Occurrences seules (lignes « avant = après »), triées par champ puis Id.</summary>
    public static Result<IReadOnlyList<FindMatch>, string> Find(IEnumerable<Entity> entities, FindQuery query, ISymbolCatalog? symbols = null)
    {
        var r = Plan(entities, query, null, symbols);
        return r.IsOk ? Result<IReadOnlyList<FindMatch>, string>.Ok(r.Value!.Rows) : Result<IReadOnlyList<FindMatch>, string>.Fail(r.Error!);
    }

    /// <summary>
    /// Plan pur : une ligne par occurrence. Remplacement littéral sans expression régulière, avec substitutions (<c>$1</c>) sinon.
    /// Refus par ligne : contenu généré, repère vide, repère ou numéro de fil verrouillé déjà porté par un autre élément (I3), valeur
    /// trop longue ou à caractère de contrôle. Repère : une ligne par équipement, changement de toutes ses représentations (composant et
    /// symboles). Délai d'expression dépassé : refus global.
    /// </summary>
    public static Result<FindReplacePlan, string> Plan(IEnumerable<Entity> entities, FindQuery query, string? replacement, ISymbolCatalog? symbols = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var compiled = Compile(query);
        if (!compiled.IsOk) return Result<FindReplacePlan, string>.Fail(compiled.Error!);
        var rx = compiled.Value!;
        var all = entities.ToList();
        try { return Result<FindReplacePlan, string>.Ok(Build(all, query, rx, replacement, symbols ?? new InMemorySymbolCatalog())); }
        catch (RegexMatchTimeoutException) { return Result<FindReplacePlan, string>.Fail($"recherche interrompue : délai de {MatchTimeout.TotalMilliseconds} ms dépassé"); }
    }

    private sealed record Row(EntityId Entity, EntityId? Folio, string Field, string Before, string After, List<(Entity Target, string Old)> Targets, bool Locked, bool Generated);

    private static FindReplacePlan Build(List<Entity> all, FindQuery q, Regex rx, string? replacement, ISymbolCatalog symbols)
    {
        string Replace(string s) => replacement == null ? s : q.UseRegex ? rx.Replace(s, replacement) : rx.Replace(s, _ => replacement);
        var rows = new List<Row>();

        if (q.Fields.HasFlag(FindFields.Texts))
            foreach (var t in all.OfType<TextItem>())
                if (t.Text != null && rx.IsMatch(t.Text))
                    rows.Add(new Row(t.Id, t.FolioId, BulkEdit.TextContent, t.Text, Replace(t.Text), new() { (t, t.Text) }, false, GeneratedContent.IsGenerated(t)));

        DeviceModel? model = null;
        if (q.Fields.HasFlag(FindFields.Tags))
        {
            model = DeviceModel.Build(all, symbols);
            foreach (var d in model.Devices.Where(d => d.Tag.Length > 0 && rx.IsMatch(d.Tag)))
            {
                var targets = new List<(Entity, string)>();
                if (d.Component is { } c) targets.Add((c, c.Tag));
                targets.AddRange(d.Members.Select(m => ((Entity)m.Symbol, m.Symbol.Tag)));
                rows.Add(new Row(d.Id, d.Anchor.Symbol.FolioId, BulkEdit.Tag, d.Tag, Replace(d.Tag).Trim(), targets, d.Locked,
                    d.Members.Any(m => GeneratedContent.IsGenerated(m.Symbol))));
            }
        }

        if (q.Fields.HasFlag(FindFields.WireNumbers))
            foreach (var w in all.OfType<Wire>())
                if (w.Number is { Length: > 0 } n && rx.IsMatch(n))
                    rows.Add(new Row(w.Id, w.FolioId, BulkEdit.WireNumber, n, Replace(n).Trim(), new() { (w, n) }, w.NumberLocked, GeneratedContent.IsGenerated(w)));

        if (q.Fields.HasFlag(FindFields.Attributes))
            foreach (var e in all)
            {
                var (attrs, folio) = e switch { SymbolInstance s => (s.Attributes, (EntityId?)s.FolioId), Component c => (c.Attributes, null), _ => (ValueMap.Empty, null) };
                foreach (var (k, v) in attrs)
                {
                    if (BulkEdit.ReservedAttributes.Contains(k, StringComparer.OrdinalIgnoreCase) || !rx.IsMatch(v)) continue;
                    var field = BulkEdit.AttributePrefix + k;
                    rows.Add(new Row(e.Id, folio, field, v, Replace(v), new() { (e, v) }, false, GeneratedContent.IsGenerated(e)));
                }
            }

        if (q.Fields.HasFlag(FindFields.FolioTitles))
            foreach (var f in all.OfType<Folio>())
                if (f.Title != null && rx.IsMatch(f.Title))
                    rows.Add(new Row(f.Id, f.Id, BulkEdit.FolioTitle, f.Title, Replace(f.Title), new() { (f, f.Title) }, false, false));

        var refusals = Refuse(rows, all, model, replacement != null, symbols);
        var matches = new List<FindMatch>();
        var changes = new List<BulkEditChange>();
        var rejected = new List<BulkEditRejected>();
        foreach (var r in rows)
        {
            var why = refusals.GetValueOrDefault(r);
            matches.Add(new FindMatch(r.Entity, r.Folio, r.Field, r.Before, r.After, why, r.Locked));
            if (why != null) { rejected.Add(new BulkEditRejected(r.Entity, BulkEditRejection.InvalidValue, why)); continue; }
            foreach (var (t, old) in r.Targets)
                if (!string.Equals(old, r.After, StringComparison.Ordinal)) changes.Add(new BulkEditChange(t.Id, r.Field, BulkEdit.Read(t, r.Field)!, r.After));
        }
        var sorted = matches.OrderBy(m => m.Field, StringComparer.Ordinal).ThenBy(m => m.Entity.Value).ToValueList();
        var edit = new BulkEditPlan("", changes.DistinctBy(c => (c.Entity, c.Field)).OrderBy(c => c.Entity.Value).ThenBy(c => c.Field, StringComparer.Ordinal).ToValueList(),
            rejected.OrderBy(r => r.Entity.Value).ToValueList(), ValueList<string>.Empty);
        return new FindReplacePlan(sorted, edit);
    }

    private static Dictionary<Row, string> Refuse(List<Row> rows, List<Entity> all, DeviceModel? model, bool replacing, ISymbolCatalog symbols)
    {
        var why = new Dictionary<Row, string>();
        if (!replacing) return why;
        foreach (var r in rows)
        {
            if (r.Generated) why[r] = "contenu généré";
            else if (string.Equals(r.Before, r.After, StringComparison.Ordinal)) why[r] = "inchangé";
            else if (r.After.Length > BulkEdit.MaxValue) why[r] = $"valeur de plus de {BulkEdit.MaxValue} caractères";
            else if (CatalogText.HasControl(r.After)) why[r] = "caractère de contrôle";
            else if (r.Field == BulkEdit.Tag && r.After.Length == 0) why[r] = "repère vide";
        }

        // repères : point fixe (un refus rend son ancien repère à l'équipement, qui peut alors gêner un autre)
        var tagRows = rows.Where(r => r.Field == BulkEdit.Tag).ToList();
        if (model != null && tagRows.Count > 0)
        {
            var renamed = tagRows.Select(r => r.Entity).ToHashSet();
            var fixedTags = model.Devices.Where(d => !renamed.Contains(d.Id) && d.Tag.Length > 0).Select(d => d.Tag)
                .Concat(model.UnusedComponents.Select(c => c.Tag.Trim()).Where(t => t.Length > 0)).ToList();
            bool changed = true;
            while (changed)
            {
                changed = false;
                var occupied = new Dictionary<string, int>(StringComparer.Ordinal);
                void Take(string t) => occupied[t] = occupied.GetValueOrDefault(t) + 1;
                foreach (var t in fixedTags) Take(t);
                foreach (var r in tagRows) Take(why.ContainsKey(r) ? r.Before : r.After);
                foreach (var r in tagRows.Where(r => !why.ContainsKey(r)))
                    if (occupied[r.After] > 1) { why[r] = $"repère déjà utilisé : {r.After}"; changed = true; }
            }
        }

        // numéros de fil verrouillés : jamais partagés par deux potentiels (I3). Point fixe par potentiel, comme pour les repères :
        // un numéro porté (après plan) par ≥ 2 potentiels dont au moins un le verrouille est refusé à toute ligne qui y mène.
        var wireRows = rows.Where(r => r.Field == BulkEdit.WireNumber).ToList();
        if (wireRows.Any(r => !why.ContainsKey(r)))
        {
            var potentials = new PotentialEngine(symbols).Compute(all.OfType<FolioEntity>());
            var wires = all.OfType<Wire>().ToList();
            var key = new Dictionary<EntityId, NodeRef>();
            foreach (var w in wires) key[w.Id] = potentials.OfWire(w.Id)?.Id ?? new NodeRef(w.Id);
            var byWire = wireRows.ToDictionary(r => r.Entity);
            bool changed = true;
            while (changed)
            {
                changed = false;
                var carriers = new Dictionary<string, (HashSet<NodeRef> Potentials, bool Locked)>(StringComparer.Ordinal);
                foreach (var w in wires)
                {
                    var n = byWire.TryGetValue(w.Id, out var r) && !why.ContainsKey(r) ? r.After : w.Number?.Trim();
                    if (string.IsNullOrEmpty(n)) continue;
                    if (!carriers.TryGetValue(n, out var c)) carriers[n] = c = (new HashSet<NodeRef>(), false);
                    c.Potentials.Add(key[w.Id]);
                    carriers[n] = (c.Potentials, c.Locked || w.NumberLocked);
                }
                foreach (var r in wireRows.Where(r => !why.ContainsKey(r) && r.After.Length > 0))
                    if (carriers[r.After] is { Locked: true } c && c.Potentials.Count > 1)
                    {
                        why[r] = $"numéro de fil verrouillé déjà utilisé : {r.After}";
                        changed = true;
                    }
            }
        }
        return why;
    }
}
