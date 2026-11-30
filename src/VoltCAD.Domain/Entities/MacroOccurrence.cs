using System.Globalization;
using VoltCAD.Domain.Geometry;

namespace VoltCAD.Domain.Entities;

/// <summary>
/// Occurrence d'une macro posée dans le projet (P24) : lie le contenu inséré à la macro (nom + empreinte de la version posée) pour que la macro
/// puisse être mise à jour. Entité de projet à part entière (JSON polymorphe <c>macroOccurrence</c>) : les fils, textes et formes n'ont pas d'attributs
/// où porter ce lien. Un projet sans occurrence liée ne change pas ; un lecteur antérieur refuse seulement le type inconnu.
/// </summary>
public sealed record MacroOccurrence : Entity
{
    /// <summary>Nom de la macro (en-tête) ; la mise à jour retrouve les occurrences par ce nom (insensible à la casse).</summary>
    public string Macro { get; init; } = "";

    /// <summary>Empreinte (<c>MacroRules.Fingerprint</c>) de la version posée.</summary>
    public string Fingerprint { get; init; } = "";

    /// <summary>Folios de l'occurrence, dans l'ordre des pages de la macro (le premier est celui où elle a été posée).</summary>
    public ValueList<EntityId> Folios { get; init; }

    /// <summary>Entités créées à la pose : composants, entités de folio, et objets logiques créés (borniers nouveaux, bornes, câbles, âmes).</summary>
    public ValueList<EntityId> Content { get; init; }

    /// <summary>Translation, quarts de tour et miroir de la pose (mm) : rejoués à la mise à jour.</summary>
    public Point2 Offset { get; init; }
    public int QuarterTurns { get; init; }
    public bool Mirror { get; init; }

    /// <summary>Valeurs des variables saisies à la pose.</summary>
    public ValueMap Values { get; init; } = ValueMap.Empty;

    /// <summary>
    /// Équipements, borniers et câbles posés : clé (<c>D:repère#n</c>, <c>S:…</c>, <c>C:…</c>, repère tel qu'écrit dans la macro après variables) →
    /// identifiant de l'entité qui porte le repère courant. La mise à jour relit le repère actuel (modifié ou non à la main) pour le conserver.
    /// </summary>
    public ValueMap Keys { get; init; } = ValueMap.Empty;

    public const int MaxContent = 12000, MaxKeys = 4096, MaxKeyLength = 256;

    /// <summary>Motif du refus d'une occurrence (nul si valide) : bornes, caractères, valeurs finies, identifiants distincts.</summary>
    public static string? Check(MacroOccurrence o)
    {
        if (o.Macro == null || o.Fingerprint == null) return "occurrence de macro incomplète";
        if (o.Macro.Length is 0 or > 64 || o.Fingerprint.Length > 64 || o.Macro.Any(char.IsControl) || o.Fingerprint.Any(char.IsControl)) return "occurrence : nom ou empreinte invalide";
        if (o.Folios.Count is < 1 or > 33) return "occurrence : nombre de folios invalide";
        if (o.Content.Count > MaxContent) return $"occurrence : plus de {MaxContent} entités";
        if (new HashSet<EntityId>(o.Folios).Count != o.Folios.Count || new HashSet<EntityId>(o.Content).Count != o.Content.Count) return "occurrence : identifiant en double";
        if (!(double.IsFinite(o.Offset.X) && double.IsFinite(o.Offset.Y) && Math.Abs(o.Offset.X) <= 1e6 && Math.Abs(o.Offset.Y) <= 1e6)) return "occurrence : décalage invalide";
        if (o.QuarterTurns is < 0 or > 3) return "occurrence : rotation invalide";
        if (o.Values.Count > 16 || o.Values.Any(kv => kv.Key.Length > 32 || kv.Value == null || kv.Value.Length > 128 || kv.Value.Any(char.IsControl))) return "occurrence : valeurs de variables invalides";
        if (o.Keys.Count > MaxKeys) return "occurrence : trop de repères mémorisés";
        foreach (var kv in o.Keys)
            if (kv.Key.Length > MaxKeyLength || kv.Key.Any(char.IsControl) || !Guid.TryParse(kv.Value, out _)) return "occurrence : repère mémorisé invalide";
        return null;
    }

    /// <summary>Clé d'équipement : repère tel qu'écrit dans la macro + rang parmi les équipements de même repère.</summary>
    public static string Key(char kind, string macroTag, int ordinal) =>
        kind + ":" + macroTag + "#" + ordinal.ToString(CultureInfo.InvariantCulture);
}
