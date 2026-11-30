using System.Globalization;
using VoltCAD.Domain.Entities;
using VoltCAD.Domain.Projects;

namespace VoltCAD.Domain.Dossier;

/// <summary>Clés des propriétés d'un folio écrites par la gestion du dossier (aucune migration : <see cref="Folio.Properties"/>).</summary>
public static class FolioProps
{
    /// <summary>Numéro affiché libre (« 2a », « A-03 ») ; remplace entièrement le numéro calculé.</summary>
    public const string Label = "folio.label";
    /// <summary>Indice ajouté au numéro calculé (« a » : folio 2 → « 2a »).</summary>
    public const string Index = "folio.index";
    /// <summary>Section du folio : clé intégrée (<see cref="FolioSections"/>) ou nom libre.</summary>
    public const string Section = "folio.section";
}

/// <summary>
/// Numérotation du dossier : <see cref="Folio.Number"/> reste l'entier d'ordre (tri, renvois, impression) ; le numéro <b>affiché</b> est
/// <c>préfixe + numéro sur n chiffres + indice</c>, ou le libellé libre du folio. Réglages dans <see cref="ProjectInfo.Settings"/>.
/// </summary>
public readonly record struct FolioNumbering(string Prefix, int Digits, bool Auto)
{
    public const int MaxPrefix = 16, MaxDigits = 4, MaxLabel = 32;
    public static readonly FolioNumbering Default = new("", 0, false);

    public static FolioNumbering Of(ProjectInfo? info)
    {
        if (info == null) return Default;
        string S(string k) => info.Settings.TryGetValue(k, out var v) ? v : "";
        var prefix = S(ProjectKeys.FolioNumPrefix);
        if (prefix.Length > MaxPrefix || prefix.Any(char.IsControl)) prefix = "";
        int digits = int.TryParse(S(ProjectKeys.FolioNumDigits), NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d <= MaxDigits ? d : 0;
        return new FolioNumbering(prefix, digits, string.Equals(S(ProjectKeys.FolioNumAuto), "auto", StringComparison.Ordinal));
    }

    /// <summary>Numéro affiché du folio.</summary>
    public string Label(Folio f)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Properties.TryGetValue(FolioProps.Label, out var free) && free.Trim().Length > 0) return free.Trim();
        var number = f.Number.ToString("D" + Digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return Prefix + number + (f.Properties.TryGetValue(FolioProps.Index, out var idx) ? idx.Trim() : "");
    }

    /// <summary>Motif d'un refus de saisie (préfixe, chiffres, mode), nul si valide.</summary>
    public static string? Check(string prefix, string digits, string auto)
    {
        if (prefix.Length > MaxPrefix || prefix.Any(char.IsControl)) return $"préfixe de numérotation invalide : {MaxPrefix} caractères au plus, sans caractère de contrôle";
        if (digits.Length > 0 && !(int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var d) && d <= MaxDigits))
            return $"nombre de chiffres invalide : entier entre 0 et {MaxDigits} attendu";
        if (auto.Length > 0 && auto is not ("auto" or "free")) return "mode de numérotation inconnu : auto ou free";
        return null;
    }

    /// <summary>Motif d'un refus d'un numéro libre ou d'un indice (longueur, contrôle), nul si valide.</summary>
    public static string? CheckLabel(string text) =>
        text.Length > MaxLabel || text.Any(char.IsControl) ? $"numéro de folio invalide : {MaxLabel} caractères au plus, sans caractère de contrôle" : null;
}
