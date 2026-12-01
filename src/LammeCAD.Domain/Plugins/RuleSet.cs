using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Verification;

namespace LammeCAD.Domain.Plugins;

public enum RuleCheckKind { Required, Pattern, Unique, Range }

/// <summary>Règle déclarative <c>lammecad-rules/1</c> (aucun code : un champ, un contrôle).</summary>
public sealed record DeclarativeRule(string Id, string Title, Severity Severity, ReportSource Source, string Field,
    RuleCheckKind Kind, string? Pattern = null, double? Min = null, double? Max = null);

/// <summary>
/// Jeu de règles déclaratives d'une extension. Lecture d'une entrée non fiable : JSON strict, tailles bornées, motifs en
/// <c>NonBacktracking</c> (temps linéaire) avec délai. Une règle invalide rend <b>tout</b> le jeu invalide (message nommant la règle).
/// </summary>
public sealed class RuleSet
{
    public const string FormatName = "lammecad-rules/1";
    public const int MaxBytes = 1024 * 1024;
    public const int MaxRules = 500;
    public const int MaxPattern = 256;
    public static readonly TimeSpan PatternTimeout = TimeSpan.FromMilliseconds(50);

    private static readonly Regex IdPattern = new(@"^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static RuleSet Empty { get; } = new(Array.Empty<DeclarativeRule>());

    public RuleSet(IReadOnlyList<DeclarativeRule> rules) => Rules = rules;

    public IReadOnlyList<DeclarativeRule> Rules { get; }

    public static RuleSet Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new InvalidDataException("règles : fichier de plus de 1 Mio");
        try
        {
            StrictJson.CheckUniqueKeys(json, 8);
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("règles : objet attendu");
            foreach (var p in root.EnumerateObject())
                if (p.Name is not ("format" or "rules")) throw new InvalidDataException($"règles : propriété inconnue « {PluginManifest.Short(p.Name)} »");
            if (!root.TryGetProperty("format", out var f) || f.ValueKind != JsonValueKind.String || f.GetString() != FormatName)
                throw new InvalidDataException($"règles : format inconnu (attendu {FormatName})");
            if (!root.TryGetProperty("rules", out var arr) || arr.ValueKind != JsonValueKind.Array) throw new InvalidDataException("règles : tableau « rules » attendu");
            if (arr.GetArrayLength() > MaxRules) throw new InvalidDataException($"règles : plus de {MaxRules} règles");
            var list = new List<DeclarativeRule>();
            int n = 0;
            foreach (var r in arr.EnumerateArray())
            {
                n++;
                list.Add(ParseRule(r, n));
            }
            return new RuleSet(list);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            throw new InvalidDataException($"règles illisibles : {e.Message}", e);
        }
    }

    /// <summary>Concatène des jeux de règles ; deux règles de même identifiant : <see cref="InvalidDataException"/>.</summary>
    public static RuleSet Merge(IEnumerable<RuleSet> sets)
    {
        var all = sets.SelectMany(s => s.Rules).ToList();
        var dup = all.GroupBy(r => r.Id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new InvalidDataException($"règle en double : « {dup.Key} »");
        if (all.Count > MaxRules) throw new InvalidDataException($"plus de {MaxRules} règles");
        return new RuleSet(all);
    }

    private static DeclarativeRule ParseRule(JsonElement r, int index)
    {
        string where = $"règle n°{index.ToString(CultureInfo.InvariantCulture)}";
        if (r.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"{where} : objet attendu");
        var id = Str(r, "id", where, true);
        where = $"règle « {PluginManifest.Short(id)} »";
        foreach (var p in r.EnumerateObject())
            if (p.Name is not ("id" or "title" or "severity" or "source" or "field" or "check"))
                throw new InvalidDataException($"{where} : propriété inconnue « {PluginManifest.Short(p.Name)} »");
        if (id.Length is < 1 or > 64 || !IdPattern.IsMatch(id)) throw new InvalidDataException($"{where} : identifiant invalide (a-z 0-9 -, 64 caractères au plus)");
        var title = Str(r, "title", where, false);
        if (title.Length == 0) title = id;
        if (title.Length > 200 || title.Any(char.IsControl)) throw new InvalidDataException($"{where} : titre invalide (200 caractères au plus)");
        var sev = r.TryGetProperty("severity", out _) ? Str(r, "severity", where, true) : "warning";
        var severity = sev switch { "info" => Severity.Info, "warning" => Severity.Warning, "error" => Severity.Error, _ => throw new InvalidDataException($"{where} : gravité inconnue « {PluginManifest.Short(sev)} » (info, warning, error)") };
        var srcName = Str(r, "source", where, true);
        if (!Enum.TryParse<ReportSource>(srcName, ignoreCase: false, out var source) || !Enum.IsDefined(source) || srcName.Length == 0 || char.IsDigit(srcName[0]))
            throw new InvalidDataException($"{where} : source inconnue « {PluginManifest.Short(srcName)} »");
        if (source is ReportSource.Issues or ReportSource.Bom) throw new InvalidDataException($"{where} : la source {source} n'est pas autorisée");
        var field = Str(r, "field", where, true);
        if (ReportFields.Find(source, field) == null) throw new InvalidDataException($"{where} : champ inconnu « {PluginManifest.Short(field)} » pour la source {source}");
        if (!r.TryGetProperty("check", out var c) || c.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"{where} : « check » attendu");
        var kindName = Str(c, "kind", where, true);
        switch (kindName)
        {
            case "required":
            case "unique":
                foreach (var p in c.EnumerateObject())
                    if (p.Name != "kind") throw new InvalidDataException($"{where} : propriété inconnue « {PluginManifest.Short(p.Name)} » dans « check »");
                return new DeclarativeRule(id, title, severity, source, field, kindName == "required" ? RuleCheckKind.Required : RuleCheckKind.Unique);
            case "pattern":
            {
                foreach (var p in c.EnumerateObject())
                    if (p.Name is not ("kind" or "pattern")) throw new InvalidDataException($"{where} : propriété inconnue « {PluginManifest.Short(p.Name)} » dans « check »");
                var pattern = Str(c, "pattern", where, true);
                if (pattern.Length is < 1 or > MaxPattern) throw new InvalidDataException($"{where} : motif de 1 à {MaxPattern} caractères");
                Compile(pattern, where);
                return new DeclarativeRule(id, title, severity, source, field, RuleCheckKind.Pattern, Pattern: pattern);
            }
            case "range":
            {
                foreach (var p in c.EnumerateObject())
                    if (p.Name is not ("kind" or "min" or "max")) throw new InvalidDataException($"{where} : propriété inconnue « {PluginManifest.Short(p.Name)} » dans « check »");
                double min = Num(c, "min", where), max = Num(c, "max", where);
                if (min > max) throw new InvalidDataException($"{where} : min supérieur à max");
                return new DeclarativeRule(id, title, severity, source, field, RuleCheckKind.Range, Min: min, Max: max);
            }
            default:
                throw new InvalidDataException($"{where} : type de contrôle inconnu « {PluginManifest.Short(kindName)} »");
        }
    }

    /// <summary>Compile en temps linéaire (<c>NonBacktracking</c>) ; motif refusé (syntaxe, construction non prise en charge) : règle invalide.</summary>
    internal static Regex Compile(string pattern, string where)
    {
        try { return new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, PatternTimeout); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            throw new InvalidDataException($"{where} : motif refusé ({e.Message})");
        }
    }

    private static string Str(JsonElement o, string name, string where, bool required)
    {
        if (!o.TryGetProperty(name, out var v)) return required ? throw new InvalidDataException($"{where} : « {name} » absent") : "";
        return v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new InvalidDataException($"{where} : « {name} » : texte attendu");
    }

    private static double Num(JsonElement o, string name, string where)
    {
        if (!o.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var d) || !double.IsFinite(d))
            throw new InvalidDataException($"{where} : « {name} » : nombre fini attendu");
        return d;
    }

    /// <summary>Règles évaluables du contexte de vérification. Identifiant final : <c>plugin.&lt;pluginId&gt;.&lt;id&gt;</c>, module <c>plugin</c>.</summary>
    public IReadOnlyList<IVerificationRule> ToRules(string pluginId)
    {
        ArgumentNullException.ThrowIfNull(pluginId);
        return Rules.Select(r => (IVerificationRule)new Evaluator(pluginId, r)).ToList();
    }

    private sealed class Evaluator : IVerificationRule
    {
        private readonly DeclarativeRule _rule;
        private readonly Regex? _regex;

        public Evaluator(string pluginId, DeclarativeRule rule)
        {
            _rule = rule;
            _regex = rule.Pattern == null ? null : Compile(rule.Pattern, $"règle « {rule.Id} »");
            Descriptor = new RuleDescriptor($"plugin.{pluginId}.{rule.Id}", "plugin", rule.Severity, RuleOrigin.Plugin, rule.Title);
        }

        public RuleDescriptor Descriptor { get; }

        public IEnumerable<Finding> Evaluate(VerificationContext ctx)
        {
            var records = ctx.Records(_rule.Source);
            switch (_rule.Kind)
            {
                case RuleCheckKind.Unique:
                    foreach (var g in records.Select(r => (R: r, V: r.Get(_rule.Field).Text.Trim())).Where(x => x.V.Length > 0)
                        .GroupBy(x => x.V, StringComparer.Ordinal).Where(g => g.Count() > 1).OrderBy(g => g.Key, StringComparer.Ordinal))
                        foreach (var (r, v) in g)
                            yield return Make(ctx, r, $"{_rule.Field} en double : {v}");
                    yield break;
                default:
                    foreach (var r in records)
                        if (Check(r.Get(_rule.Field)) is { } detail) yield return Make(ctx, r, detail);
                    yield break;
            }
        }

        /// <summary>Détail du constat, ou nul si la valeur convient. Valeurs vides : seul <c>required</c> les signale.</summary>
        private string? Check(ReportValue v)
        {
            var text = v.Text;
            switch (_rule.Kind)
            {
                case RuleCheckKind.Required:
                    return text.Trim().Length == 0 ? $"{_rule.Field} absent" : null;
                case RuleCheckKind.Pattern:
                    if (text.Trim().Length == 0) return null;
                    try { return _regex!.IsMatch(text) ? null : $"{_rule.Field} = « {Clip(text)} » ne respecte pas le motif"; }
                    catch (RegexMatchTimeoutException) { return $"{_rule.Field} : motif non évalué (délai dépassé)"; }
                case RuleCheckKind.Range:
                    if (text.Trim().Length == 0) return null;
                    decimal? n = v.Number;
                    if (n == null && decimal.TryParse(text.Trim(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d)) n = d;
                    if (n == null) return $"{_rule.Field} = « {Clip(text)} » n'est pas numérique";
                    return (double)n.Value < _rule.Min || (double)n.Value > _rule.Max
                        ? $"{_rule.Field} = {n.Value.ToString(CultureInfo.InvariantCulture)} hors de [{_rule.Min!.Value.ToString(CultureInfo.InvariantCulture)} ; {_rule.Max!.Value.ToString(CultureInfo.InvariantCulture)}]"
                        : null;
                default:
                    return null;
            }
        }

        private Finding Make(VerificationContext ctx, ReportRecord r, string detail)
        {
            EntityId? subject = r.Entities.Count > 0 ? r.Entities[0] : null;
            return new Finding(Descriptor.Id, Descriptor.DefaultSeverity, Descriptor.Module, subject,
                r.Entities.Skip(1).Where(e => e != subject).Distinct().OrderBy(e => e.Value).ToValueList(),
                r.Folio ?? ctx.FolioOf(subject), Descriptor.Title, detail);
        }

        private static string Clip(string s) => s.Length > 80 ? string.Concat(s.AsSpan(0, 80), "…") : s;
    }
}
