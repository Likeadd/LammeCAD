using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Symbols;

/// <summary>
/// Libellés de broches propres à une occurrence de symbole (P24) : l'instance porte des attributs <c>pin.label.&lt;id de broche&gt;</c> qui l'emportent sur
/// le libellé de la définition à l'affichage, au tracé papier et dans les tableaux de contacts. La définition du symbole n'est jamais modifiée.
/// Usage : contacts successifs d'une bobine (13-14, 23-24, 31-32… : convention usuelle, À VALIDER par le BE).
/// </summary>
public static class PinLabelOverrides
{
    public const string Prefix = "pin.label.";
    public const int MaxLabel = 16;

    /// <summary>Définition vue par cette instance : libellés de broches remplacés (la même définition si l'instance n'a aucune surcharge).</summary>
    public static SymbolDefinition Apply(SymbolDefinition def, SymbolInstance instance)
    {
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.Attributes.Count == 0 || !instance.Attributes.Keys.Any(k => k.StartsWith(Prefix, StringComparison.Ordinal))) return def;
        bool changed = false;
        var points = def.ConnectionPoints.Select(p =>
        {
            if (!instance.Attributes.TryGetValue(Prefix + p.Id, out var label) || label == p.Label || label.Length > MaxLabel || label.Any(char.IsControl)) return p;
            changed = true;
            return p with { Label = label };
        }).ToValueList();
        return changed ? def with { ConnectionPoints = points } : def;
    }

    /// <summary>Libellé affiché de la broche pour cette instance (libellé de la définition, sinon identifiant).</summary>
    public static string LabelOf(SymbolDefinition def, SymbolInstance instance, string pinId)
    {
        var pin = Apply(def, instance).Pin(pinId);
        return pin == null ? pinId : pin.Label.Trim().Length > 0 ? pin.Label.Trim() : pin.Id;
    }

    /// <summary>Instance dont les libellés des broches données sont surchargés (broche inconnue ou libellé vide : ignoré).</summary>
    public static SymbolInstance With(SymbolInstance instance, IEnumerable<KeyValuePair<string, string>> labels)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var attrs = instance.Attributes;
        foreach (var (pin, label) in labels)
            if (!string.IsNullOrWhiteSpace(pin) && !string.IsNullOrWhiteSpace(label)) attrs = attrs.With(Prefix + pin, label.Trim());
        return instance with { Attributes = attrs };
    }
}
