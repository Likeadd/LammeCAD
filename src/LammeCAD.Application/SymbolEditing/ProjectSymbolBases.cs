using LammeCAD.Domain;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.SymbolEditing;

/// <summary>Base de symboles citée par un projet : identifiant stable et nom au moment du choix (affiché si la base manque sur ce poste).</summary>
public sealed record SymbolBaseRef(string Id, string Name);

/// <summary>
/// Bases de symboles actives d'un projet, par ordre de priorité, dans <see cref="ProjectInfo.Settings"/>. Absent = toutes les bases sont actives
/// (projets antérieurs inchangés). Les bases livrées ont l'identifiant <c>std.&lt;norme&gt;</c> ; la base personnelle est <see cref="Personal"/>.
/// </summary>
public static class ProjectSymbolBases
{
    public const string SettingKey = "symbols.bases";
    public const string Personal = "user";
    public const string ShippedPrefix = "std.";
    public const int MaxBases = 64, MaxNameLength = 80;

    public static IReadOnlyList<SymbolStandard> Standards { get; } = Enum.GetValues<SymbolStandard>();

    public static string ShippedId(SymbolStandard s) => ShippedPrefix + s.ToString().ToLowerInvariant();

    public static bool IsShipped(string id) => id.StartsWith(ShippedPrefix, StringComparison.Ordinal);

    /// <summary>Choix enregistré dans le projet, ou nul (aucun choix : toutes les bases).</summary>
    public static IReadOnlyList<SymbolBaseRef>? Read(ProjectInfo? info) =>
        info != null && info.Settings.TryGetValue(SettingKey, out var raw) ? Parse(raw) : null;

    /// <summary>Une base par ligne, <c>identifiant|nom</c>. Entrée non fiable : lignes sans identifiant, doublons et excédent ignorés.</summary>
    public static IReadOnlyList<SymbolBaseRef>? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var list = new List<SymbolBaseRef>();
        foreach (var line in raw.Split('\n'))
        {
            int cut = line.IndexOf('|');
            var id = (cut < 0 ? line : line[..cut]).Trim();
            if (id.Length is 0 or > 64 || list.Any(b => b.Id == id)) continue;
            list.Add(new SymbolBaseRef(id, CleanName(cut < 0 ? "" : line[(cut + 1)..])));
            if (list.Count == MaxBases) break;
        }
        return list.Count == 0 ? null : list;
    }

    public static string Format(IEnumerable<SymbolBaseRef> bases) => string.Join("\n", bases.Take(MaxBases).Select(b => b.Id + "|" + CleanName(b.Name)));

    /// <summary>Nom sur une ligne, sans séparateur ni caractère de contrôle, tronqué.</summary>
    public static string CleanName(string? name)
    {
        var s = new string((name ?? "").Select(c => char.IsControl(c) || c == '|' ? ' ' : c).ToArray()).Trim();
        return s.Length > MaxNameLength ? s[..MaxNameLength].TrimEnd() : s;
    }
}

/// <summary>Vue d'un catalogue réduite aux symboles visibles (bases actives). Lit toujours le catalogue courant : aucune copie à rafraîchir.</summary>
public sealed class FilteredSymbolCatalog : ISymbolCatalog
{
    private readonly ISymbolCatalog _inner;
    private readonly Func<SymbolDefinition, bool> _visible;

    public FilteredSymbolCatalog(ISymbolCatalog inner, Func<SymbolDefinition, bool> visible)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _visible = visible ?? throw new ArgumentNullException(nameof(visible));
    }

    public SymbolDefinition? Find(string key) => _inner.Find(key) is { } d && _visible(d) ? d : null;
    public IEnumerable<SymbolDefinition> All => _inner.All.Where(_visible);
}

public enum SymbolBaseDifference { OnlyLeft, OnlyRight, Changed }

/// <summary>Écart entre deux bases pour un élément (symbole, bloc ou macro).</summary>
public sealed record SymbolBaseDiff<T>(string Key, SymbolBaseDifference Kind, T? Left, T? Right) where T : class;

public static class SymbolBaseComparer
{
    /// <summary>Éléments présents d'un seul côté ou différents, triés par clé (casse ignorée) ; <paramref name="same"/> nul : égalité de valeur.</summary>
    public static IReadOnlyList<SymbolBaseDiff<T>> Compare<T>(IEnumerable<T> left, IEnumerable<T> right, Func<T, string> key, Func<T, T, bool>? same = null) where T : class
    {
        Dictionary<string, T> Map(IEnumerable<T> items)
        {
            var d = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in items) d.TryAdd(key(x), x);
            return d;
        }
        var l = Map(left);
        var r = Map(right);
        var result = new List<SymbolBaseDiff<T>>();
        foreach (var k in l.Keys.Union(r.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))
        {
            var a = l.GetValueOrDefault(k);
            var b = r.GetValueOrDefault(k);
            if (a == null) result.Add(new SymbolBaseDiff<T>(k, SymbolBaseDifference.OnlyRight, null, b));
            else if (b == null) result.Add(new SymbolBaseDiff<T>(k, SymbolBaseDifference.OnlyLeft, a, null));
            else if (!(same?.Invoke(a, b) ?? a.Equals(b))) result.Add(new SymbolBaseDiff<T>(k, SymbolBaseDifference.Changed, a, b));
        }
        return result;
    }
}
