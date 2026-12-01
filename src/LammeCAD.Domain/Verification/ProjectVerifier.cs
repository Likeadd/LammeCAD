using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Verification;

/// <summary>
/// Vérificateur de projet (spec phase 9 § 3) : agrège les contrôleurs existants sous un modèle commun. Chaque moteur est appelé au plus
/// une fois par exécution, jamais si aucune de ses règles n'est demandée et active, jamais si son résultat est fourni par l'appelant.
/// Fonction pure et déterministe : sortie indépendante de l'ordre des entités.
/// </summary>
public static class ProjectVerifier
{
    /// <summary>Règles intégrées exposées (hors doublons <c>tag.wire-number-*</c>, relayés par <c>potential.*</c>).</summary>
    public static IReadOnlyList<RuleDescriptor> BuiltInRules { get; } =
        BuiltInAdapters.Groups.SelectMany(g => g.Rules).Select(r => r.Descriptor).OrderBy(r => r.Id, StringComparer.Ordinal).ToList().AsReadOnly();

    public static VerificationReport Run(VerificationContext ctx, Func<string, bool>? ruleFilter = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var filter = ruleFilter ?? (_ => true);
        var settings = ctx.Settings;
        var findings = new List<Finding>();
        var evaluated = new List<RuleDescriptor>();
        var skipped = new List<SkippedRule>();

        // 1. règles demandées, activées, et dont les prérequis sont là
        var plan = new List<(RuleGroup Group, List<RuleSpec> Active)>();
        var extraPlan = new List<IVerificationRule>();
        var activeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var g in BuiltInAdapters.Groups)
        {
            var active = new List<RuleSpec>();
            foreach (var spec in g.Rules.Where(r => filter(r.Descriptor.Id)))
            {
                var id = spec.Descriptor.Id;
                if (settings.Get(id) is { Enabled: false }) skipped.Add(new SkippedRule(id, "désactivée"));
                else if (spec.NeedsPotentials && !ctx.HasPotentials) skipped.Add(new SkippedRule(id, "potentiels non calculés"));
                else if (spec.NeedsArticles && !ctx.HasArticleCatalog) skipped.Add(new SkippedRule(id, "catalogue d'articles absent"));
                else { active.Add(spec); activeIds.Add(id); }
            }
            if (active.Count > 0) plan.Add((g, active));
        }
        foreach (var r in ctx.ExtraRules.OrderBy(r => r.Descriptor.Id, StringComparer.Ordinal))
        {
            var id = r.Descriptor.Id;
            if (!filter(id)) continue;
            if (settings.Get(id) is { Enabled: false }) skipped.Add(new SkippedRule(id, "désactivée"));
            else { extraPlan.Add(r); activeIds.Add(id); }
        }

        // 2. évaluation : un moteur par groupe, une seule fois
        foreach (var (group, active) in plan)
        {
            var ids = active.Select(a => a.Descriptor.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var f in group.Run(ctx, activeIds))
                if (ids.Contains(f.RuleId)) findings.Add(Apply(f, settings));
            evaluated.AddRange(active.Select(a => a.Descriptor));
        }
        foreach (var rule in extraPlan)
        {
            foreach (var f in rule.Evaluate(ctx))
                if (f.RuleId == rule.Descriptor.Id) findings.Add(Apply(f, settings));
            evaluated.Add(rule.Descriptor);
        }

        findings.Sort(VerificationReport.Compare);
        var disclaimers = findings.Select(f => BuiltInAdapters.DisclaimerOf(f.Module)).Where(d => d != null)
            .Select(d => d!).Distinct(StringComparer.Ordinal).OrderBy(d => d, StringComparer.Ordinal).ToValueList();
        return new VerificationReport(
            findings.ToValueList(),
            evaluated.OrderBy(r => r.Id, StringComparer.Ordinal).ToValueList(),
            skipped.OrderBy(s => s.RuleId, StringComparer.Ordinal).ToValueList(),
            disclaimers);
    }

    private static Finding Apply(Finding f, VerificationSettings settings) =>
        settings.Get(f.RuleId) is { Severity: { } s } ? f with { Severity = s } : f;
}
