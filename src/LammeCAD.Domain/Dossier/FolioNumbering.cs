using System.Globalization;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Projects;

namespace LammeCAD.Domain.Dossier;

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
/// Numéros affichés des folios (par Id) pour les textes de renvoi ; un folio inconnu garde son numéro d'ordre. Ne change jamais le calcul
/// des renvois (<see cref="Tagging.FolioGrid"/>) : texte seulement.
/// </summary>
public sealed class FolioLabels(IReadOnlyDictionary<EntityId, string> byId)
{
    public static readonly FolioLabels Empty = new(new Dictionary<EntityId, string>());

    /// <summary>Numéro affiché du folio de cette case.</summary>
    public string Of(Tagging.GridLocation l) =>
        byId.TryGetValue(l.FolioId, out var s) ? s : l.FolioNumber.ToString(CultureInfo.InvariantCulture);

    /// <summary>Numéro affiché du folio (vide si inconnu).</summary>
    public string Of(EntityId folio) => byId.GetValueOrDefault(folio, "");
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

    /// <summary>Numéros affichés des folios d'un instantané (par Id) : ProjectInfo de plus petit Id, folios de l'instantané.</summary>
    public static FolioLabels LabelsOf(IEnumerable<Entity> entities)
    {
        var list = entities as IReadOnlyCollection<Entity> ?? entities.ToList();
        var numbering = Of(list.OfType<ProjectInfo>().MinBy(p => p.Id.Value));
        return new FolioLabels(list.OfType<Folio>().GroupBy(f => f.Id).ToDictionary(g => g.Key, g => numbering.Label(g.First())));
    }

    /// <summary>Ordre naturel de deux numéros affichés : suites de chiffres comparées comme des nombres (« 2 » avant « 10 », « A-2 » avant « A-10 »), le reste sans tenir compte de la casse.</summary>
    public static int CompareLabels(string? a, string? b)
    {
        a ??= ""; b ??= "";
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var da = a[si..i].TrimStart('0'); var db = b[sj..j].TrimStart('0');
                int c = da.Length != db.Length ? da.Length.CompareTo(db.Length) : string.CompareOrdinal(da, db);
                if (c != 0) return c;
            }
            else
            {
                int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                if (c != 0) return c;
                i++; j++;
            }
        }
        int rest = (a.Length - i).CompareTo(b.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(a, b);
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
