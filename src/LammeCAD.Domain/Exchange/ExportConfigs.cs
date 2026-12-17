using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Domain.Exchange;

/// <summary>
/// Configuration d'export nommée (V6) : natures de listes, format, sélection seule. Rangée dans les réglages du projet sous
/// <c>export.config.&lt;nom&gt;</c>, valeur <c>kinds=components,terminals;format=xlsx;selection=0</c>.
/// </summary>
public sealed record ExportConfig(string Name, ValueList<ExchangeKind> Kinds, bool Csv = false, bool SelectionOnly = false)
{
    public const string Prefix = "export.config.";
    public const int MaxName = 40;

    /// <summary>Motif du refus d'un nom (nul si valide) : 1 à <see cref="MaxName"/> caractères, sans « ; », « = », « . » ni espace en bordure.</summary>
    public static string? NameError(string? name) =>
        name == null || name.Length is 0 or > MaxName || name != name.Trim() || name.Any(char.IsControl) || name.IndexOfAny(new[] { ';', '=', '.' }) >= 0
            ? $"nom de configuration invalide : 1 à {MaxName} caractères, sans « ; », « = » ni « . »" : null;

    public static string Format(ExportConfig c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (NameError(c.Name) is { } bad) throw new ArgumentException(bad);
        if (c.Kinds.Count == 0) throw new ArgumentException("aucune nature de liste choisie");
        return $"kinds={string.Join(",", c.Kinds.Distinct().OrderBy(k => k).Select(k => k.ToString().ToLowerInvariant()))};format={(c.Csv ? "csv" : "xlsx")};selection={(c.SelectionOnly ? 1 : 0)}";
    }

    /// <summary>Lecture d'une valeur de réglage (entrée non fiable) : <see cref="FormatException"/> au premier défaut.</summary>
    public static ExportConfig Parse(string name, string? value)
    {
        if (NameError(name) is { } bad) throw new FormatException(bad);
        var kinds = new List<ExchangeKind>();
        bool? csv = null, sel = null;
        bool kindsSeen = false;
        foreach (var raw in (value ?? "").Split(';'))
        {
            var part = raw.Trim();
            if (part.Length == 0) continue;
            int eq = part.IndexOf('=');
            if (eq <= 0) throw new FormatException($"configuration {name} : réglage sans « = » : {part}");
            var (k, v) = (part[..eq].Trim(), part[(eq + 1)..].Trim());
            switch (k)
            {
                case "kinds" when !kindsSeen:
                    kindsSeen = true;
                    foreach (var x in v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (x.Length == 0 || !char.IsAsciiLetter(x[0]) || !Enum.TryParse<ExchangeKind>(x, true, out var kind) || !Enum.IsDefined(kind))
                            throw new FormatException($"configuration {name} : nature de liste inconnue : {x}");
                        if (!kinds.Contains(kind)) kinds.Add(kind);
                    }
                    break;
                case "format" when csv == null:
                    csv = v.ToLowerInvariant() switch { "csv" => true, "xlsx" => false, _ => throw new FormatException($"configuration {name} : format inconnu : {v}") };
                    break;
                case "selection" when sel == null:
                    sel = v switch { "1" => true, "0" => false, _ => throw new FormatException($"configuration {name} : sélection 0 ou 1 attendue : {v}") };
                    break;
                default:
                    throw new FormatException($"configuration {name} : réglage inconnu ou en double : {k}");
            }
        }
        if (kinds.Count == 0) throw new FormatException($"configuration {name} : aucune nature de liste");
        return new ExportConfig(name, kinds.OrderBy(k => k).ToValueList(), csv ?? false, sel ?? false);
    }

    /// <summary>Configurations rangées dans les réglages, par nom ; une valeur illisible est ignorée et signalée dans <paramref name="errors"/>.</summary>
    public static IReadOnlyList<ExportConfig> All(ValueMap settings, List<string>? errors = null)
    {
        var list = new List<ExportConfig>();
        foreach (var (k, v) in settings.Where(kv => kv.Key.StartsWith(Prefix, StringComparison.Ordinal)).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            try { list.Add(Parse(k[Prefix.Length..], v)); }
            catch (FormatException ex) { errors?.Add(ex.Message); }
        }
        return list;
    }
}

/// <summary>Export d'une sélection (V6) : objets choisis et objets logiques qui les portent, lignes de listes restreintes à ces objets.</summary>
public static class ExchangeSelection
{
    /// <summary>
    /// Sélection étendue : objets choisis, composants de leurs symboles, bornes dont un étage représente un symbole choisi, câbles dont une âme
    /// porte un fil choisi.
    /// </summary>
    public static IReadOnlySet<EntityId> Expand(IEnumerable<Entity> all, IEnumerable<EntityId> selected)
    {
        ArgumentNullException.ThrowIfNull(all);
        var set = new HashSet<EntityId>(selected ?? Array.Empty<EntityId>());
        var list = all.ToList();
        foreach (var s in list.OfType<SymbolInstance>()) if (set.Contains(s.Id) && s.ComponentId is { } c) set.Add(c);
        var picked = new HashSet<EntityId>(set);
        foreach (var t in list.OfType<Terminal>())
            if (t.Levels.Any(l => l?.Symbol is { } sl && picked.Contains(sl.Symbol))) set.Add(t.Id);
        foreach (var core in list.OfType<CableCore>())
            if (core.Wire is { } w && picked.Contains(w)) { set.Add(core.Id); set.Add(core.CableId); }
        return set;
    }

    /// <summary>Table réduite aux lignes qui portent un objet de <paramref name="ids"/> ; groupes et totaux retirés (ils ne vaudraient plus).</summary>
    public static ReportTable Restrict(ReportTable table, IReadOnlySet<EntityId> ids)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(ids);
        return table with
        {
            Rows = table.Rows.Where(r => r.Entities.Any(ids.Contains)).ToValueList(),
            Groups = ValueList<ReportGroup>.Empty,
            Totals = ValueList<ReportValue?>.Empty,
        };
    }
}
