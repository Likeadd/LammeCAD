using System.Globalization;
using System.Text;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Exchange;

/// <summary>Noms de fichiers d'export de folios : <c>{Number:000}-{nom}</c>, assainis (caractères interdits, noms réservés Windows, longueur, collisions).</summary>
public static class ExportFileNames
{
    public const int MaxNameLength = 80;
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Nom de fichier (avec <paramref name="extension"/>, ex. « .dxf ») ; <paramref name="taken"/> (casse ignorée) reçoit le nom retenu.</summary>
    public static string ForFolio(Folio f, string extension, ISet<string> taken)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentNullException.ThrowIfNull(extension);
        var number = Math.Abs((long)f.Number).ToString("000", CultureInfo.InvariantCulture);
        if (f.Number < 0) number = "-" + number;
        var name = Sanitize(!string.IsNullOrWhiteSpace(f.Name) ? f.Name : f.Title);
        var stem = Fit(number + "-" + name, MaxNameLength);
        for (int i = 2; ; i++)
        {
            var candidate = stem + extension;
            if (taken.Add(candidate.ToUpperInvariant())) return candidate;
            var suffix = "-" + i.ToString(CultureInfo.InvariantCulture);
            stem = Fit(number + "-" + name, MaxNameLength - suffix.Length) + suffix;
        }
    }

    private static string Fit(string s, int max) => s.Length <= max ? s.TrimEnd('.', ' ') : s[..max].TrimEnd('.', ' ');

    /// <summary>Nom assaini (jamais vide, sans caractère interdit, nom réservé préfixé).</summary>
    public static string Sanitize(string? raw)
    {
        var s = ExchangeText.Nfc(raw ?? "");
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
            sb.Append(char.IsControl(ch) || "<>:\"/\\|?*".Contains(ch) ? '_' : ch);
        var t = sb.ToString().TrimEnd('.', ' ');
        if (t.Length == 0) t = "folio";
        var stem = t.Contains('.') ? t[..t.IndexOf('.')] : t;
        if (Reserved.Contains(stem.Trim())) t = "_" + t;
        return t;
    }
}
