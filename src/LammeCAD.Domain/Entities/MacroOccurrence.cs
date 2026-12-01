using System.Globalization;
using LammeCAD.Domain.Geometry;

namespace LammeCAD.Domain.Entities;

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

    /// <summary>
    /// Motif du refus d'une occurrence (nul si valide) : bornes, caractères, valeurs finies, identifiants distincts. <paramref name="strictIdentity"/> :
    /// clés « E: » contrôlées (forme canonique, bornes, contenu) — à l'écriture seulement ; à la lecture elles ne sont qu'indicatives
    /// (<see cref="WithoutInvalidIdentityKeys"/> écarte les invalides, la mise à jour ignore celles qu'elle ne peut pas lire).
    /// </summary>
    public static string? Check(MacroOccurrence o, bool strictIdentity = true)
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
        HashSet<EntityId>? content = null;
        foreach (var kv in o.Keys)
        {
            if (kv.Key.Length > MaxKeyLength || kv.Key.Any(char.IsControl) || !Guid.TryParse(kv.Value, out var g)) return "occurrence : repère mémorisé invalide";
            if (!strictIdentity || !kv.Key.StartsWith(IdentityPrefix, StringComparison.Ordinal)) continue;
            content ??= new HashSet<EntityId>(o.Content);
            if (!ValidIdentity(kv.Key, g, content)) return "occurrence : clé d'identité invalide";
        }
        return null;
    }

    /// <summary>Clé d'identité valide : forme canonique, position de pose bornée comme le décalage, entité posée faisant partie du contenu.</summary>
    private static bool ValidIdentity(string key, Guid value, HashSet<EntityId> content) =>
        TryParseIdentityKey(key, out _, out var posed) && (posed is not { } p || InBounds(p)) && content.Contains(new EntityId(value));

    /// <summary>
    /// Occurrence lue d'un fichier sans ses clés « E: » invalides (ex. position de pose hors bornes écrite par une version antérieure) : la mise à jour
    /// de ces éléments retombe sur les règles par position. <paramref name="dropped"/> = nombre de clés écartées (0 : occurrence rendue telle quelle).
    /// </summary>
    public static MacroOccurrence WithoutInvalidIdentityKeys(MacroOccurrence o, out int dropped)
    {
        ArgumentNullException.ThrowIfNull(o);
        dropped = 0;
        var content = new HashSet<EntityId>(o.Content);
        var bad = o.Keys.Where(kv => kv.Key != null && kv.Key.StartsWith(IdentityPrefix, StringComparison.Ordinal)
            && !(Guid.TryParse(kv.Value, out var g) && ValidIdentity(kv.Key, g, content))).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        if (bad.Count == 0) return o;
        dropped = bad.Count;
        return o with { Keys = new ValueMap(o.Keys.Where(kv => !bad.Contains(kv.Key))) };
    }

    /// <summary>Préfixe des clés d'identité (symboles et fils) : « E:élément de la macro[@x,y de pose] » → entité posée.</summary>
    public const string IdentityPrefix = "E:";

    /// <summary>Borne des coordonnées mémorisées (mm), comme <see cref="Offset"/>.</summary>
    public const double MaxCoordinate = 1e6;

    /// <summary>Point fini dont les coordonnées sont dans ±<see cref="MaxCoordinate"/>.</summary>
    public static bool InBounds(Point2 p) =>
        double.IsFinite(p.X) && double.IsFinite(p.Y) && Math.Abs(p.X) <= MaxCoordinate && Math.Abs(p.Y) <= MaxCoordinate;

    /// <summary>Clé d'identité : identifiant de l'élément dans la macro, et position de pose pour un symbole (repère des déplacements manuels).</summary>
    public static string IdentityKey(EntityId item, Point2? posed) =>
        IdentityPrefix + item.Value.ToString("N", CultureInfo.InvariantCulture)
        + (posed is { } p ? "@" + p.X.ToString("R", CultureInfo.InvariantCulture) + "," + p.Y.ToString("R", CultureInfo.InvariantCulture) : "");

    /// <summary>
    /// Lit une clé d'identité ; faux pour toute autre clé ou une clé non canonique (blancs, majuscules, séparateurs, valeurs non finies) :
    /// elle est alors refusée par <see cref="Check"/>.
    /// </summary>
    public static bool TryParseIdentityKey(string key, out EntityId item, out Point2? posed)
    {
        item = default;
        posed = null;
        if (key == null || !key.StartsWith(IdentityPrefix, StringComparison.Ordinal) || key.Length < IdentityPrefix.Length + 32) return false;
        if (!Guid.TryParseExact(key.AsSpan(IdentityPrefix.Length, 32), "N", out var g)) return false;
        var rest = key.AsSpan(IdentityPrefix.Length + 32);
        Point2? at = null;
        if (rest.Length > 0)
        {
            if (rest[0] != '@') return false;
            var xy = rest[1..].ToString().Split(',');
            const NumberStyles strict = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
            if (xy.Length != 2 || !double.TryParse(xy[0], strict, CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(xy[1], strict, CultureInfo.InvariantCulture, out var y) || !double.IsFinite(x) || !double.IsFinite(y)) return false;
            at = new Point2(x, y);
        }
        if (IdentityKey(new EntityId(g), at) != key) return false;   // forme canonique : une seule écriture par identité et position
        item = new EntityId(g);
        posed = at;
        return true;
    }

    /// <summary>Clé d'équipement : repère tel qu'écrit dans la macro + rang parmi les équipements de même repère.</summary>
    public static string Key(char kind, string macroTag, int ordinal) =>
        kind + ":" + macroTag + "#" + ordinal.ToString(CultureInfo.InvariantCulture);
}
