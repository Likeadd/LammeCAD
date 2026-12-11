using LammeCAD.Domain.Verification;

namespace LammeCAD.Application.Verification;

/// <summary>Bilan d'une vérification en continu : compteurs et constats apparus depuis le bilan précédent (les plus graves d'abord).</summary>
public sealed record CoherenceDigest(int Errors, int Warnings, int Infos, IReadOnlyList<Finding> NewFindings, int NewCount)
{
    public static readonly CoherenceDigest Empty = new(0, 0, 0, Array.Empty<Finding>(), 0);
    public int Total => Errors + Warnings + Infos;
}

/// <summary>
/// Assistant de cohérence : suit les constats d'une vérification relancée en arrière-plan, repère ceux qui viennent d'apparaître
/// (par empreinte) et propose une commande de correction existante. Il ne corrige jamais seul : chaque correction est une commande
/// lancée par l'utilisateur, donc une étape d'annulation. Le premier bilan après <see cref="Reset"/> sert de référence (aucune annonce).
/// </summary>
public sealed class CoherenceAssistant
{
    /// <summary>Nombre maximal de constats nouveaux annoncés par bilan (les autres restent dans le panneau Vérification).</summary>
    public const int MaxAnnounced = 3;

    private static readonly IReadOnlyDictionary<string, string> Fixes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["layout.handle-misaligned"] = "layout.handle.align",
        ["layout.unplaced"] = "layout.auto.arrange",
        ["terminal.symbol-tag-mismatch"] = "terminal.designate",
        ["terminal.unnumbered"] = "terminal.number.auto",
        ["terminal.duplicate-number"] = "terminal.number.auto",
        ["cable.core-unassigned"] = "cable.terminals.connect",
        ["tag.duplicate-tag"] = "tag.auto",
        ["potential.wire-number-conflict"] = "wire.number.auto",
        ["potential.wire-number-duplicate"] = "wire.number.auto",
        ["article.unknown-article"] = "catalog.reference.adopt",
    };

    private HashSet<string>? _known;

    /// <summary>Dernier bilan calculé.</summary>
    public CoherenceDigest Last { get; private set; } = CoherenceDigest.Empty;

    /// <summary>Commande de correction proposée pour une règle (nulle : aucune correction automatique sûre).</summary>
    public static string? FixFor(string ruleId) => Fixes.TryGetValue(ruleId, out var c) ? c : null;

    /// <summary>Oublie les constats connus (projet ouvert ou fermé) : le prochain bilan redevient la référence.</summary>
    public void Reset()
    {
        _known = null;
        Last = CoherenceDigest.Empty;
    }

    /// <summary>Compare le rapport aux constats connus et retient les nouveaux ; un constat corrigé puis réapparu est annoncé de nouveau.</summary>
    public CoherenceDigest Observe(VerificationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var prints = report.Findings.ToDictionary(f => f.Fingerprint, f => f, StringComparer.Ordinal);
        var fresh = _known == null ? new List<Finding>()
            : prints.Where(p => !_known.Contains(p.Key)).Select(p => p.Value)
                .OrderByDescending(f => f.Severity).ThenBy(f => f.RuleId, StringComparer.Ordinal).ToList();
        _known = prints.Keys.ToHashSet(StringComparer.Ordinal);
        Last = new CoherenceDigest(report.Count(Severity.Error), report.Count(Severity.Warning), report.Count(Severity.Info),
            fresh.Take(MaxAnnounced).ToList(), fresh.Count);
        return Last;
    }

    /// <summary>Constat à corriger en priorité : le plus grave ayant une correction proposée (le constat préféré d'abord s'il en a une).</summary>
    public static Finding? NextFixable(VerificationReport? report, Finding? preferred = null)
    {
        if (preferred != null && FixFor(preferred.RuleId) != null) return preferred;
        return report?.Findings.Where(f => FixFor(f.RuleId) != null)
            .OrderByDescending(f => f.Severity).ThenBy(f => f.RuleId, StringComparer.Ordinal).FirstOrDefault();
    }
}
