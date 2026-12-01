using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Printing;

/// <summary>Intervalle de numéros de folio ; <see cref="To"/> = <see cref="int.MaxValue"/> pour « n- ».</summary>
public sealed record SelectionRange(int From, int To);

/// <summary>Sélection de folios : tous, des numéros (<c>1-3;5;7-</c>) ou des Id. Résolution triée (numéro, nom ordinal, Id).</summary>
public sealed record FolioSelection
{
    public const int MaxText = 1000;

    public bool IsAll { get; init; }
    public ValueList<SelectionRange> Ranges { get; init; }
    public ValueList<EntityId> Ids { get; init; }

    public static FolioSelection All { get; } = new() { IsAll = true };

    public static FolioSelection Of(IEnumerable<EntityId> ids) => new() { Ids = ids.Distinct().ToValueList() };

    /// <summary>Grammaire : <c>tous</c> | liste de <c>n</c>, <c>n-m</c>, <c>n-</c> séparés par « , » ou « ; » (espaces tolérés).</summary>
    public static (FolioSelection Sel, ValueList<string> Warnings, string? Error) Parse(string? text)
    {
        var none = ValueList<string>.Empty;
        var t = (text ?? "").Trim();
        if (t.Length > MaxText) return (All, none, $"sélection de plus de {MaxText} caractères");
        if (t.Length == 0) return (All, none, "sélection vide");
        if (string.Equals(t, "tous", StringComparison.OrdinalIgnoreCase)) return (All, none, null);
        var ranges = new List<SelectionRange>();
        foreach (var raw in t.Split(',', ';'))
        {
            var p = raw.Trim();
            if (p.Length == 0) continue;
            var dash = p.IndexOf('-', StringComparison.Ordinal);
            if (dash < 0)
            {
                if (!Num(p, out var n)) return (All, none, $"numéro de folio illisible : « {p} »");
                ranges.Add(new SelectionRange(n, n));
                continue;
            }
            var a = p[..dash].Trim();
            var b = p[(dash + 1)..].Trim();
            if (!Num(a, out var from)) return (All, none, $"numéro de folio illisible : « {p} »");
            int to = int.MaxValue;
            if (b.Length > 0 && !Num(b, out to)) return (All, none, $"numéro de folio illisible : « {p} »");
            if (to < from) return (All, none, $"plage inversée : « {p} »");
            ranges.Add(new SelectionRange(from, to));
        }
        if (ranges.Count == 0) return (All, none, "sélection vide");
        return (new FolioSelection { Ranges = ranges.ToValueList() }, none, null);
    }

    private static bool Num(string s, out int n)
    {
        n = 0;
        return s.Length > 0 && s.All(char.IsAsciiDigit) && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n);
    }

    /// <summary>Folios retenus, triés par (numéro, nom ordinal, Id).</summary>
    public ValueList<Folio> Resolve(IEnumerable<Folio> folios) => Check(folios).Folios;

    /// <summary>Folios retenus, avertissements (numéro absent du projet) et erreur (résultat vide).</summary>
    public (ValueList<Folio> Folios, ValueList<string> Warnings, string? Error) Check(IEnumerable<Folio> folios)
    {
        ArgumentNullException.ThrowIfNull(folios);
        var all = folios.ToList();
        var warnings = new List<string>();
        IEnumerable<Folio> kept;
        if (IsAll) kept = all;
        else if (Ranges.Count > 0)
        {
            kept = all.Where(f => Ranges.Any(r => f.Number >= r.From && f.Number <= r.To));
            foreach (var r in Ranges.Where(r => r.From == r.To && !all.Any(f => f.Number == r.From)))
                warnings.Add($"folio n° {r.From} absent du projet");
            foreach (var r in Ranges.Where(r => r.From != r.To && !all.Any(f => f.Number >= r.From && f.Number <= r.To)))
                warnings.Add($"aucun folio dans la plage {r.From}-{(r.To == int.MaxValue ? "" : r.To.ToString(CultureInfo.InvariantCulture))}");
        }
        else
        {
            var set = Ids.ToHashSet();
            kept = all.Where(f => set.Contains(f.Id));
        }
        var list = kept.OrderBy(f => f.Number).ThenBy(f => f.Name, StringComparer.Ordinal).ThenBy(f => f.Id.Value).ToValueList();
        return (list, warnings.ToValueList(), list.Count == 0 ? "aucun folio sélectionné" : null);
    }
}
