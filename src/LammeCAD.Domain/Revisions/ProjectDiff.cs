using System.Text.Json;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Revisions;

public enum DiffKind { Added, Removed, Modified }

/// <summary>Différence d'une entité. <see cref="ChangedProperties"/> : noms JSON de premier niveau (ordinal), vide sauf pour <see cref="DiffKind.Modified"/>.</summary>
public sealed record EntityDiff(DiffKind Kind, EntityId Id, string EntityType, Entity? Before, Entity? After,
    ValueList<string> ChangedProperties, bool Generated);

/// <summary>Différences triées (type de différence, type d'entité, Id en format N).</summary>
public sealed record ProjectDiffReport(ValueList<EntityDiff> Entries)
{
    public bool IsEmpty => Entries.Count == 0;

    public IReadOnlyDictionary<(string EntityType, DiffKind Kind), int> Counts =>
        Entries.GroupBy(e => (e.EntityType, e.Kind)).ToDictionary(g => g.Key, g => g.Count());

    public int Count(DiffKind kind) => Entries.Count(e => e.Kind == kind);
}

/// <summary>Comparaison d'états (état contre état), pure et déterministe : indépendante de l'ordre des entités.</summary>
public static class ProjectDiff
{
    public static ProjectDiffReport Compare(IEnumerable<Entity> before, IEnumerable<Entity> after)
    {
        var a = Index(before, nameof(before));
        var b = Index(after, nameof(after));
        var pairs = new List<(EntityId, Entity?, Entity?)>(Math.Max(a.Count, b.Count));
        foreach (var (id, e) in a) pairs.Add((id, e, b.GetValueOrDefault(id)));
        foreach (var (id, e) in b) if (!a.ContainsKey(id)) pairs.Add((id, null, e));
        return FromPairs(pairs);
    }

    /// <summary>Même résultat à partir de paires (avant, après) déjà formées ; une paire sans avant ni après est ignorée.</summary>
    public static ProjectDiffReport FromPairs(IEnumerable<(EntityId Id, Entity? Before, Entity? After)> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        var list = new List<EntityDiff>();
        var seen = new HashSet<EntityId>();
        foreach (var (id, before, after) in pairs)
        {
            if (!seen.Add(id)) throw new ArgumentException($"identifiant en double : {id}", nameof(pairs));
            if (before == null && after == null) continue;
            if (before == null) list.Add(Entry(DiffKind.Added, id, null, after));
            else if (after == null) list.Add(Entry(DiffKind.Removed, id, before, null));
            else if (before.GetType() != after.GetType())
            {
                list.Add(Entry(DiffKind.Removed, id, before, null));
                list.Add(Entry(DiffKind.Added, id, null, after));
            }
            else if (!before.Equals(after))
                list.Add(Entry(DiffKind.Modified, id, before, after) with { ChangedProperties = Changed(before, after).ToValueList() });
        }
        list.Sort((x, y) =>
        {
            int c = x.Kind.CompareTo(y.Kind);
            if (c == 0) c = string.CompareOrdinal(x.EntityType, y.EntityType);
            return c != 0 ? c : string.CompareOrdinal(x.Id.ToString(), y.Id.ToString());
        });
        return new ProjectDiffReport(list.ToValueList());
    }

    private static EntityDiff Entry(DiffKind kind, EntityId id, Entity? before, Entity? after)
    {
        var e = after ?? before!;
        return new EntityDiff(kind, id, e.GetType().Name, before, after, ValueList<string>.Empty, GeneratedContent.IsGenerated(e));
    }

    private static Dictionary<EntityId, Entity> Index(IEnumerable<Entity> entities, string what)
    {
        ArgumentNullException.ThrowIfNull(entities, what);
        var d = new Dictionary<EntityId, Entity>();
        foreach (var e in entities)
        {
            if (e == null) throw new ArgumentException("entité nulle", what);
            if (!d.TryAdd(e.Id, e)) throw new ArgumentException($"identifiant d'entité en double : {e.Id}", what);
        }
        return d;
    }

    /// <summary>Propriétés JSON de premier niveau dont le texte brut canonique diffère.</summary>
    private static List<string> Changed(Entity before, Entity after)
    {
        using var x = JsonDocument.Parse(DomainJson.Serialize(before));
        using var y = JsonDocument.Parse(DomainJson.Serialize(after));
        var xs = x.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText(), StringComparer.Ordinal);
        var ys = y.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetRawText(), StringComparer.Ordinal);
        var names = new SortedSet<string>(xs.Keys.Concat(ys.Keys), StringComparer.Ordinal);
        return names.Where(n => !xs.TryGetValue(n, out var vx) || !ys.TryGetValue(n, out var vy) || vx != vy).ToList();
    }
}

/// <summary>Désignation lisible des entités d'un état (repère, n° de fil, désignation de borne…), pour les listes de différences.</summary>
public sealed class EntityDescriber
{
    private readonly ReportContext _ctx;

    public EntityDescriber(IEnumerable<Entity> entities, ISymbolCatalog? symbols = null)
    {
        _ctx = new ReportContext(entities, symbols ?? new InMemorySymbolCatalog(), null, null, null);
    }

    public string Describe(EntityId id) => ReportSources.Describe(_ctx, id);

    /// <summary>Numéro du folio de l'entité (le folio lui-même, ou celui d'une entité dessinée), nul sinon.</summary>
    public int? FolioNumber(EntityId id) =>
        _ctx.All.GetValueOrDefault(id) switch
        {
            FolioEntity fe when _ctx.Folios.TryGetValue(fe.FolioId, out var f) => f.Number,
            Folio f => f.Number,
            _ => null,
        };

    /// <summary>Vrai si l'entité existe (hors contenu généré) dans cet état.</summary>
    public bool Contains(EntityId id) => _ctx.All.ContainsKey(id);
}
