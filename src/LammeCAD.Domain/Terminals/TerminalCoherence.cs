using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Terminals;

/// <summary>
/// Cohérence fil↔borne (spec 14 § 3.3, ADR-0017), à la demande, sur les potentiels du même instantané. Rapport seul : aucune correction.
/// </summary>
public static class TerminalCoherence
{
    // À VALIDER par un électricien/BE avant usage réel : le prédicat PE est celui de CableCheck (nom de potentiel PotentialEngine.EarthName).
    public static IReadOnlyList<TerminalIssue> Run(IReadOnlyList<Entity> all, ISymbolCatalog catalog, PotentialResult potentials)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(potentials);
        var idx = Snapshot.Index(all);
        var issues = new List<TerminalIssue>();
        var linked = new HashSet<EntityId>();
        foreach (var (strip, terms) in TerminalNumbering.Strips(idx))
            foreach (var t in terms)
                for (int lv = 1; lv <= t.Levels.Count; lv++)
                {
                    if (t.Levels[lv - 1].Symbol is not { } link) continue;
                    linked.Add(link.Symbol);
                    var d = TerminalNumbering.Designation(strip, t, lv);
                    if (Links.Resolve(link, idx, catalog, out _) is not { } target) continue;   // lien non résolu : déjà signalé (MissingSymbol)
                    var s = target.Symbol;
                    // T3 : repère affiché périmé
                    if (s.Tag.Trim() is { Length: > 0 } shown && !string.Equals(shown, strip.Tag.Trim(), StringComparison.Ordinal))
                        issues.Add(new(TerminalIssueKind.SymbolTagMismatch, t.Id, $"{d} : symbole « {shown} », bornier « {strip.Tag.Trim()} »"));
                    // T2 : PE ↔ borne protectrice (niveau raccordé seulement)
                    if (potentials.OfPin(s.Id, target.Pins[0]) is { } p && p.Members.Any(n => n.Entity != s.Id))
                    {
                        bool pe = p.Names.Contains(PotentialEngine.EarthName);
                        if (t.Kind == TerminalKind.Protective && !pe)
                            issues.Add(new(TerminalIssueKind.ProtectiveTerminalMismatch, t.Id, $"{d} : borne PE sur un potentiel non PE"));
                        else if (t.Kind != TerminalKind.Protective && pe)
                            issues.Add(new(TerminalIssueKind.ProtectiveTerminalMismatch, t.Id, $"{d} : potentiel PE traversant une borne non protectrice"));
                    }
                }
        // T1 : symbole de rôle borne non désigné
        foreach (var s in idx.Values.OfType<SymbolInstance>().Where(s => !GeneratedContent.IsGenerated(s) && !linked.Contains(s.Id)))
            if (catalog.Find(s.SymbolKey)?.Role == SymbolRole.Terminal)
                issues.Add(new(TerminalIssueKind.UnmanagedTerminalSymbol, s.Id, s.Tag.Trim().Length > 0 ? $"{s.SymbolKey} « {s.Tag.Trim()} »" : s.SymbolKey));
        // T4, T5 et anomalies existantes réutilisées
        issues.AddRange(TerminalNumbering.Check(idx.Values).Where(i => i.Kind == TerminalIssueKind.InvalidJumper));
        var report = ConnectionLists.Build(idx.Values, catalog, potentials);
        issues.AddRange(report.Issues
            .Where(i => i.Kind is TerminalIssueKind.JumperJoinsPotentials or TerminalIssueKind.ReservedTerminalWired or TerminalIssueKind.CoreEndOpen));
        // T6 : fils par côté au-delà du réglage de la borne (ADR-0023 § 8) — À VALIDER : limite saisie par l'utilisateur
        foreach (var (strip, terms) in TerminalNumbering.Strips(idx))
        {
            var rows = (report.ForStrip(strip.Id)?.Rows ?? default).Where(r => r.Target != null)
                .GroupBy(r => (r.Item, r.Level, r.Side)).ToDictionary(g => g.Key, g => g.Count());
            foreach (var t in terms.Where(t => t.MaxWiresPerSide > 0))
                for (int lv = 1; lv <= t.Levels.Count; lv++)
                    foreach (var side in new[] { "A", "B" })
                        if (rows.GetValueOrDefault((t.Id, lv, side)) is var n && n > t.MaxWiresPerSide)
                            issues.Add(new(TerminalIssueKind.TooManyWires, t.Id,
                                $"{TerminalNumbering.Designation(strip, t, lv)} côté {side} : {n} fils pour {t.MaxWiresPerSide} au plus"));
        }
        TerminalNumbering.Sort(issues);
        return issues.AsReadOnly();
    }
}
