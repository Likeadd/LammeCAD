using System.Security.Cryptography;
using System.Text;

namespace LammeCAD.Domain.Entities;

/// <summary>
/// Ligne du tableau de révisions du projet (indice A/B/C…). <see cref="Date"/> : texte <c>yyyy-MM-dd</c> saisi (jamais l'horloge implicite du rendu).
/// <see cref="Fingerprints"/> : empreinte du contenu de chaque folio (clé = identifiant du folio) au moment de la révision, pour détecter les folios
/// modifiés depuis ; ce n'est pas un instantané (voir les révisions nommées de <c>RevisionService</c>). Seule la <b>dernière</b> ligne porte des
/// empreintes (les précédentes sont vidées à chaque nouvelle révision : volume borné à un jeu par projet, sous la limite de 16 Mo par entité) ;
/// une ligne plus ancienne d'un fichier déjà écrit peut encore en porter : elle est lue telle quelle et ignorée.
/// </summary>
public sealed record DrawingRevision(string Index, string Date, string Author, string Description, ValueMap Fingerprints);

/// <summary>Règles pures du tableau de révisions : indices, validation, empreintes de folio, lignes du cartouche.</summary>
public static class DrawingRevisions
{
    public const int MaxRevisions = 200, MaxIndex = 6, MaxText = 200, TableRows = 6, MaxFingerprints = 10_000;

    /// <summary>Indice suivant : vide → A ; lettres A→B…Z→AA (majuscules) ; chiffres +1 ; autre → A.</summary>
    public static string NextIndex(string? previous)
    {
        var p = (previous ?? "").Trim();
        if (p.Length == 0 || p == "-") return "A";
        if (p.All(c => c is >= '0' and <= '9') && p.Length < MaxIndex && int.TryParse(p, out var n)) return (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!p.All(c => c is >= 'A' and <= 'Z')) return "A";
        var chars = p.ToCharArray();
        for (int i = chars.Length - 1; i >= 0; i--)
        {
            if (chars[i] < 'Z') { chars[i]++; return new string(chars); }
            chars[i] = 'A';
        }
        return "A" + new string(chars);
    }

    /// <summary>Indice valide : 1 à 6 caractères imprimables, sans espace.</summary>
    public static bool IsIndex(string? s) => s != null && s.Length is >= 1 and <= MaxIndex && s.All(c => c > ' ' && c < 127);

    /// <summary>Date <c>yyyy-MM-dd</c> valide.</summary>
    public static bool IsDate(string? s) =>
        s != null && DateTime.TryParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);

    /// <summary>Motif d'invalidité d'une ligne, ou nul. Auteur et description : ≤ 200 caractères, sans contrôle.</summary>
    public static string? Check(DrawingRevision r)
    {
        if (r == null) return "révision nulle";
        if (!IsIndex(r.Index)) return "indice de révision : 1 à 6 caractères imprimables, sans espace";
        if (!IsDate(r.Date)) return "date de révision : format aaaa-mm-jj attendu";
        if (r.Author == null || r.Author.Length > MaxText || r.Author.Any(char.IsControl)) return "auteur de révision : 200 caractères au plus, sans caractère de contrôle";
        if (r.Description == null || r.Description.Length > MaxText || r.Description.Any(char.IsControl)) return "description de révision : 200 caractères au plus, sans caractère de contrôle";
        if (r.Fingerprints.Count > MaxFingerprints) return $"plus de {MaxFingerprints} empreintes par révision";
        foreach (var kv in r.Fingerprints)
            if (kv.Key == null || kv.Value == null || !Guid.TryParse(kv.Key, out _) || kv.Value.Length != 16 || !kv.Value.All(Uri.IsHexDigit))
                return "empreintes de révision invalides : identifiant de folio (GUID) et 16 hexadécimaux attendus";
        return null;
    }

    /// <summary>Motif d'invalidité de la liste (nombre, lignes), ou nul.</summary>
    public static string? Check(ValueList<DrawingRevision> rows)
    {
        if (rows.Count > MaxRevisions) return $"plus de {MaxRevisions} révisions";
        foreach (var r in rows) if (Check(r) is { } e) return e;
        return null;
    }

    /// <summary>Empreinte (16 hexadécimaux) du contenu d'un folio : le folio sans son indice et ses entités triées par identifiant. Déterministe.</summary>
    public static string Fingerprint(Folio folio, IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(folio);
        ArgumentNullException.ThrowIfNull(entities);
        return Hash(folio, entities.OfType<FolioEntity>().Where(e => e.FolioId == folio.Id));
    }

    /// <summary>
    /// Empreintes de tous les folios en un seul passage : entités regroupées par folio une fois (coût linéaire, pas folios × entités).
    /// Valeurs identiques à <see cref="Fingerprint"/> folio par folio (empreintes déjà enregistrées toujours comparables).
    /// </summary>
    public static Dictionary<EntityId, string> Fingerprints(IEnumerable<Folio> folios, IEnumerable<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(folios);
        ArgumentNullException.ThrowIfNull(entities);
        var byFolio = entities.OfType<FolioEntity>().ToLookup(e => e.FolioId);
        var result = new Dictionary<EntityId, string>();
        foreach (var f in folios) result[f.Id] = Hash(f, byFolio[f.Id]);
        return result;
    }

    private static string Hash(Folio folio, IEnumerable<FolioEntity> ofFolio)
    {
        var sb = new StringBuilder(DomainJson.Serialize(folio with { Revision = "" }));
        foreach (var e in ofFolio.OrderBy(e => e.Id.Value))
            sb.Append('\n').Append(DomainJson.Serialize(e));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    /// <summary>Indice du projet = celui de la dernière ligne ; « - » sans révision.</summary>
    public static string Current(ProjectInfo? info) => info is { Revisions.Count: > 0 } ? info.Revisions[^1].Index : "-";
}
