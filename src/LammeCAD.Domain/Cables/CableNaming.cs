using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Cables;

/// <summary>
/// Repère de câble « origine/destination » (ex. ARMOIRE/POMPE) à partir des repères de ses extrémités (bornier, composant ou automate).
/// Fonction pure : le service écrit le résultat dans une transaction.
/// </summary>
public static class CableNaming
{
    public const char Separator = '/';
    public const int MaxLength = 200;

    /// <summary>
    /// Nouveaux repères des <paramref name="cables"/> (tous les câbles si nul). Câble sans les deux extrémités repérées, ou déjà nommé ainsi : absent du résultat.
    /// Repère déjà pris par un autre câble : suffixe « -2 », « -3 »… (ordre : repère actuel puis identifiant, déterministe).
    /// </summary>
    public static IReadOnlyDictionary<EntityId, string> FromEnds(IEnumerable<Entity> entities, IReadOnlySet<EntityId>? cables = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var all = entities.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        string End(EntityId? id) => id is { } x ? all.GetValueOrDefault(x) switch
        {
            TerminalStrip s => s.Tag.Trim(),
            Component c => c.Tag.Trim(),
            PlcDevice p => p.Tag.Trim(),
            _ => "",
        } : "";

        var list = all.Values.OfType<Cable>().OrderBy(c => c.Tag, StringComparer.Ordinal).ThenBy(c => c.Id.Value).ToList();
        var chosen = list.Where(c => cables == null || cables.Contains(c.Id)).ToList();
        // repères conservés : câbles hors sélection et câbles sans les deux extrémités repérées
        var taken = list.Where(c => !chosen.Contains(c) || End(c.From).Length == 0 || End(c.To).Length == 0)
            .Select(c => c.Tag.Trim()).Where(t => t.Length > 0).ToHashSet(StringComparer.Ordinal);
        var plan = new Dictionary<EntityId, string>();
        foreach (var c in chosen)
        {
            string from = End(c.From), to = End(c.To);
            if (from.Length == 0 || to.Length == 0) continue;
            var name = from + Separator + to;
            if (name.Length > MaxLength) name = name[..MaxLength];
            var unique = name;
            for (int n = 2; taken.Contains(unique); n++) unique = name + "-" + n;
            taken.Add(unique);
            if (unique != c.Tag.Trim()) plan[c.Id] = unique;
        }
        return plan;
    }
}
