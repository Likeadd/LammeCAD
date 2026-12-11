namespace LammeCAD.Domain.Entities;

/// <summary>
/// Document joint au projet (notice, schéma fournisseur, PV d'essai…) : octets embarqués, jamais un chemin. Le contenu n'est ni ouvert ni
/// interprété par l'application ; il est seulement conservé et ré-exporté. Égalité structurelle (les octets sont comparés).
/// </summary>
public sealed record ProjectAttachment : Entity
{
    /// <summary>
    /// Octets par pièce jointe : le JSON d'une entité (base64, × 4/3) doit rester sous la limite de 16 Mio du fichier projet, marge comprise
    /// (12 Mio − 64 Kio → 16,7 Mo de base64). <see cref="MaxTotalBytes"/> borne la somme (révisions, sauvegarde automatique).
    /// </summary>
    public const int MaxBytes = 12 * 1024 * 1024 - 64 * 1024, MaxTotalBytes = 96 * 1024 * 1024, MaxCount = 32, MaxName = 128, MaxDescription = 256;

    /// <summary>Nom de fichier seul (sans dossier).</summary>
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public byte[] Data { get; init; } = Array.Empty<byte>();

    public bool Equals(ProjectAttachment? o) =>
        o != null && Id == o.Id && Name == o.Name && Description == o.Description && Data.AsSpan().SequenceEqual(o.Data);

    public override int GetHashCode() => HashCode.Combine(Id, Name, Description, Data?.Length ?? 0);

    /// <summary>Anomalie (nulle : valide) : nom de fichier sûr (pas de dossier, de caractère interdit ni de nom réservé), taille bornée.</summary>
    public static string? Check(ProjectAttachment a)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (NameError(a.Name) is { } bad) return bad;
        if (a.Description == null || a.Description.Length > MaxDescription || a.Description.Any(char.IsControl)) return $"description de pièce jointe : {MaxDescription} caractères au plus, sans caractère de contrôle";
        if (a.Data == null || a.Data.Length == 0) return "pièce jointe vide";
        if (a.Data.Length > MaxBytes) return $"pièce jointe trop volumineuse : {a.Data.Length} octets (maximum {MaxBytes})";
        return null;
    }

    /// <summary>Contrôle d'un nom de fichier de pièce jointe (nul : valide).</summary>
    public static string? NameError(string? name)
    {
        var n = name ?? "";
        if (n.Trim().Length == 0 || n.Length > MaxName) return $"nom de pièce jointe : 1 à {MaxName} caractères";
        if (n != n.Trim() || n.EndsWith('.')) return "nom de pièce jointe : pas d'espace ni de point en fin";
        if (n.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c))) return "nom de pièce jointe : caractère interdit";
        if (n is "." or "..") return "nom de pièce jointe réservé";
        var stem = n.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])))
            return "nom de pièce jointe réservé";
        return null;
    }
}
