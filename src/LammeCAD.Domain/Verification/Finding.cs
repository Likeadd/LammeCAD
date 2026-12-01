using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Verification;

public enum Severity { Info = 0, Warning = 1, Error = 2 }

public enum RuleOrigin { BuiltIn, Plugin }

/// <summary>Identifiant et libellé de règle. <see cref="Id"/> : <c>^[a-z0-9]+(\.[a-z0-9-]+)+$</c>.</summary>
public sealed record RuleDescriptor(string Id, string Module, Severity DefaultSeverity, RuleOrigin Origin, string Title)
{
    private static readonly Regex IdPattern = new(@"^[a-z0-9]+(\.[a-z0-9-]+)+$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static bool IsValidId(string? id) => id != null && id.Length <= 128 && IdPattern.IsMatch(id);
}

/// <summary>Constat. <see cref="Related"/> : autres entités en cause, triées, sans doublon, sans <see cref="Subject"/>.</summary>
public sealed record Finding(
    string RuleId, Severity Severity, string Module,
    EntityId? Subject, ValueList<EntityId> Related, EntityId? FolioId,
    string Message, string Detail)
{
    /// <summary>SHA-256 hex (minuscules) de « RuleId\nSubject(N ou vide)\nDetail » en UTF-8 : stable entre exécutions et machines.</summary>
    public string Fingerprint =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{RuleId}\n{Subject?.ToString() ?? ""}\n{Detail}"))).ToLowerInvariant();
}

public sealed record RuleSetting(bool Enabled, Severity? Severity);

/// <summary>
/// Réglages de vérification d'un projet : clés <c>check.rule.&lt;id&gt;</c> de <see cref="ProjectInfo.Settings"/>, valeur
/// « off » | « info » | « warning » | « error ». Les valeurs brutes sont conservées ; une valeur illisible est ignorée à l'application
/// (gravité par défaut) et signalée par <see cref="Invalid"/>.
/// </summary>
public sealed record VerificationSettings(ValueMap Rules)
{
    public const string KeyPrefix = "check.rule.";
    public static VerificationSettings Empty { get; } = new(ValueMap.Empty);

    /// <summary>Réglages portés par le projet (nul : aucun). Clés <c>check.rule.*</c> uniquement.</summary>
    public static VerificationSettings Read(ProjectInfo? info)
    {
        if (info == null) return Empty;
        return new VerificationSettings(new ValueMap(info.Settings
            .Where(kv => kv.Key.StartsWith(KeyPrefix, StringComparison.Ordinal) && kv.Key.Length > KeyPrefix.Length)
            .Select(kv => new KeyValuePair<string, string>(kv.Key[KeyPrefix.Length..], kv.Value))));
    }

    /// <summary>Réglage lisible de la règle ; nul si absent ou illisible.</summary>
    public RuleSetting? Get(string ruleId) => Rules.TryGetValue(ruleId, out var v) ? Parse(v) : null;

    public static RuleSetting? Parse(string? value) => value?.Trim() switch
    {
        "off" => new RuleSetting(false, null),
        "info" => new RuleSetting(true, Severity.Info),
        "warning" => new RuleSetting(true, Severity.Warning),
        "error" => new RuleSetting(true, Severity.Error),
        _ => null,
    };

    public static string Format(RuleSetting s) =>
        !s.Enabled ? "off" : (s.Severity ?? Severity.Warning).ToString().ToLowerInvariant();

    /// <summary>Réglages illisibles ou désignant une règle inconnue (identifiant, valeur), triés.</summary>
    public IReadOnlyList<(string RuleId, string Value)> Invalid(Func<string, bool> isKnownRule) =>
        Rules.Where(kv => Parse(kv.Value) == null || !isKnownRule(kv.Key))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)).ToList();

    /// <summary>Copie avec le réglage de la règle ; un réglage « défaut » (actif, gravité nulle) retire la clé.</summary>
    public VerificationSettings With(string ruleId, RuleSetting setting) =>
        setting is { Enabled: true, Severity: null } ? new(Rules.Without(ruleId)) : new(Rules.With(ruleId, Format(setting)));

    /// <summary>Remplace dans le projet les clés <c>check.rule.*</c> (les autres réglages ne sont pas touchés).</summary>
    public ProjectInfo Write(ProjectInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var kept = info.Settings.Where(kv => !kv.Key.StartsWith(KeyPrefix, StringComparison.Ordinal));
        var added = Rules.Select(kv => new KeyValuePair<string, string>(KeyPrefix + kv.Key, kv.Value));
        return info with { Settings = new ValueMap(kept.Concat(added)) };
    }
}

public sealed record SkippedRule(string RuleId, string Reason);

/// <summary>Résultat d'une vérification. Constats triés : gravité décroissante, module, règle, sujet (N), détail.</summary>
public sealed record VerificationReport(
    ValueList<Finding> Findings,
    ValueList<RuleDescriptor> Rules,
    ValueList<SkippedRule> Skipped,
    ValueList<string> Disclaimers)
{
    public int Count(Severity s) => Findings.Count(f => f.Severity == s);

    public Severity? Worst => Findings.Count == 0 ? null : Findings.Max(f => f.Severity);

    /// <summary>Ordre canonique des constats.</summary>
    public static int Compare(Finding a, Finding b)
    {
        int c = b.Severity.CompareTo(a.Severity);
        if (c == 0) c = string.CompareOrdinal(a.Module, b.Module);
        if (c == 0) c = string.CompareOrdinal(a.RuleId, b.RuleId);
        if (c == 0) c = string.CompareOrdinal(a.Subject?.ToString(), b.Subject?.ToString());
        if (c == 0) c = string.CompareOrdinal(a.Detail, b.Detail);
        if (c == 0) c = string.CompareOrdinal(a.Related.Count == 0 ? "" : string.Join(",", a.Related), b.Related.Count == 0 ? "" : string.Join(",", b.Related));
        return c;
    }

    public static string Label(Severity s) => s switch { Severity.Error => "Erreur", Severity.Warning => "Avertissement", _ => "Information" };

    public static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
}
