using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Terminals;

namespace LammeCAD.Domain.Tagging;

/// <summary>Motif de refus d'un repère manuel de fil.</summary>
public enum ManualWireNumberRefusal
{
    /// <summary>Fil absent de l'instantané.</summary>
    MissingWire,
    /// <summary>Fil d'un folio généré (I5).</summary>
    Generated,
    /// <summary>Valeur trop longue ou contenant un caractère de contrôle.</summary>
    InvalidValue,
    /// <summary>Numéro déjà verrouillé sur un autre potentiel (I3) ; <see cref="ManualWireNumberPlan.Conflict"/> désigne l'un de ses fils.</summary>
    LockedElsewhere,
}

/// <summary>
/// Plan d'un repère manuel : <see cref="Updated"/> = fils modifiés (triés par Id, vide si rien ne change), ou refus.
/// <see cref="Potential"/> = fils du potentiel désigné (le fil seul s'il n'appartient à aucun potentiel calculé).
/// </summary>
public sealed record ManualWireNumberPlan(ValueList<Wire> Updated, ValueList<EntityId> Potential, ManualWireNumberRefusal? Refusal, EntityId? Conflict = null)
{
    public bool IsRefused => Refusal != null;
}

/// <summary>
/// Repère manuel de fil (spec P12 § 7, <c>wire.number.manual</c>). Le numéro est porté par le <b>potentiel</b> : valeur non blanche →
/// <c>Number</c> + <c>NumberLocked = true</c> sur tous les fils du potentiel du fil désigné ; valeur blanche → numéro effacé et verrou
/// levé (retour à la numérotation automatique). Le potentiel est lu dans un résultat calculé sur le même instantané (jamais stocké).
/// Fonction pure.
/// </summary>
public static class ManualWireNumber
{
    public const int MaxLength = 64;

    public static ManualWireNumberPlan Plan(IEnumerable<Entity> entities, PotentialResult potentials, EntityId wire, string? value)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(potentials);
        var all = Snapshot.Index(entities);
        var v = value?.Trim() ?? "";
        if (all.GetValueOrDefault(wire) is not Wire target) return Refuse(ManualWireNumberRefusal.MissingWire);
        if (GeneratedContent.IsGenerated(target)) return Refuse(ManualWireNumberRefusal.Generated);
        if (v.Length > MaxLength || v.Any(char.IsControl)) return Refuse(ManualWireNumberRefusal.InvalidValue);

        var members = potentials.OfWire(wire) is { } p
            ? p.Members.Where(m => m.IsWire).Select(m => all.GetValueOrDefault(m.Entity)).OfType<Wire>().Where(w => !GeneratedContent.IsGenerated(w)).ToList()
            : new List<Wire>();
        if (!members.Any(w => w.Id == wire)) members.Add(target);
        var ids = members.Select(w => w.Id).ToHashSet();
        var potential = ids.OrderBy(i => i.Value).ToValueList();

        if (v.Length > 0)
        {
            var conflict = all.Values.OfType<Wire>()
                .Where(w => !ids.Contains(w.Id) && w.NumberLocked && string.Equals(w.Number?.Trim(), v, StringComparison.Ordinal))
                .Select(w => (EntityId?)w.Id).OrderBy(i => i!.Value.Value).FirstOrDefault();
            if (conflict != null) return new ManualWireNumberPlan(ValueList<Wire>.Empty, potential, ManualWireNumberRefusal.LockedElsewhere, conflict);
        }

        var updated = new List<Wire>();
        foreach (var w in members.OrderBy(w => w.Id.Value))
        {
            var after = v.Length > 0 ? w with { Number = v, NumberLocked = true } : w with { Number = null, NumberLocked = false };
            if (after != w) updated.Add(after);
        }
        return new ManualWireNumberPlan(updated.ToValueList(), potential, null);

        static ManualWireNumberPlan Refuse(ManualWireNumberRefusal r) => new(ValueList<Wire>.Empty, ValueList<EntityId>.Empty, r);
    }
}
