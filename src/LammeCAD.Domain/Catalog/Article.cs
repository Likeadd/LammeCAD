using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Articles;

/// <summary>Unité de quantité d'un article : pièce, ou mètre (câble : quantité = longueur).</summary>
public enum ArticleUnit { Piece, Meter }

/// <summary>Encombrement L × H × P (mm).</summary>
public sealed record Dimensions(double Width, double Height, double Depth);

/// <summary>
/// Canal (« channel ») d'un article : fonction qu'une représentation dessinée peut occuper (bobine, pôle, contact auxiliaire…).
/// Correspondance : <see cref="SymbolKey"/> exacte, sinon <see cref="Role"/> (si <see cref="SymbolKey"/> est vide). <see cref="Count"/> emplacements.
/// Connectivité (V6) : <see cref="Pins"/> = repères de bornes du matériel dans l'ordre des broches du symbole, soit une fois (tous les
/// emplacements), soit à la suite pour chaque emplacement (13, 14, 23, 24 pour deux contacts) ; vide = non contrôlé.
/// <see cref="Master"/> : symbole maître inséré par « Insérer par article » (sinon le premier canal à symbole).
/// </summary>
public sealed record ArticleChannel(string Id, string SymbolKey = "", SymbolRole? Role = null, int Count = 1, ValueList<string> Pins = default, bool Master = false)
{
    /// <summary>Repères attendus pour l'emplacement <paramref name="slot"/> (0 = premier) d'un symbole à <paramref name="pinCount"/> broches ; nul = non contrôlé ou incohérent.</summary>
    public IReadOnlyList<string>? PinsFor(int slot, int pinCount)
    {
        if (Pins.Count == 0 || pinCount <= 0) return null;
        if (Pins.Count == pinCount) return Pins;
        if (Pins.Count == pinCount * Count && slot >= 0 && slot < Count) return Pins.Skip(slot * pinCount).Take(pinCount).ToList();
        return null;
    }
}

/// <summary>Article lié / accessoire, compté avec l'article parent (× <see cref="Quantity"/>, un seul niveau).</summary>
public sealed record ArticleAccessory(string Reference, decimal Quantity = 1);

/// <summary>
/// Article du catalogue (base <c>.vlib</c>, jamais persisté dans le projet). Identité = <see cref="Key"/> (référence normalisée).
/// <see cref="Price"/> dans la devise du catalogue ; <see cref="Weight"/> en kg ; <see cref="Size"/> en mm.
/// <see cref="Updated"/> est géré par le catalogue (<see cref="InMemoryArticleCatalog.Upsert"/>).
/// </summary>
public sealed record Article
{
    public required string Reference { get; init; }
    public string Manufacturer { get; init; } = "";
    public string Family { get; init; } = "";
    public string Designation { get; init; } = "";
    public string Supplier { get; init; } = "";
    public string SupplierReference { get; init; } = "";
    public ArticleUnit Unit { get; init; }
    public decimal? Price { get; init; }
    public double? Weight { get; init; }
    public Dimensions? Size { get; init; }
    /// <summary>URL http(s) absolue ou vide (jamais un chemin local ni un autre schéma).</summary>
    public string DatasheetUrl { get; init; } = "";
    public ValueMap Characteristics { get; init; } = ValueMap.Empty;
    /// <summary>Clés de symboles de schéma associés.</summary>
    public ValueList<string> SymbolKeys { get; init; }
    /// <summary>Clé de la vue d'implantation (encombrement en armoire).</summary>
    public string LayoutKey { get; init; } = "";
    public ValueList<ArticleChannel> Channels { get; init; }
    public ValueList<ArticleAccessory> Accessories { get; init; }
    /// <summary>
    /// Articles associés SUGGÉRÉS (ex. contacteur → bloc de contacts auxiliaires) : jamais comptés d'office dans la nomenclature
    /// (contrairement à <see cref="Accessories"/>) ; proposés à l'affectation de l'article à un composant.
    /// </summary>
    public ValueList<ArticleAccessory> Associated { get; init; }
    public bool Obsolete { get; init; }
    /// <summary>Référence de remplacement d'un article obsolète (vide : aucune).</summary>
    public string Replacement { get; init; } = "";
    public DateTimeOffset? Updated { get; init; }

    [JsonIgnore] public string Key => CatalogText.Key(Reference);
}

/// <summary>Normalisation des textes du catalogue : insensible à la casse et aux accents, culture invariante.</summary>
public static class CatalogText
{
    /// <summary>
    /// Décomposition canonique, marques diacritiques et caractères de format (U+200B, U+FEFF…) retirés, tirets Unicode (U+2010…)
    /// ramenés à « - », majuscules invariantes, espaces réduits et rognés. Substitut UTF-16 isolé → U+FFFD (jamais d'exception).
    /// Nul → « ».
    /// </summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var d = WellFormed(s).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        bool space = false;
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format) continue;
            if (char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(cat == UnicodeCategory.DashPunctuation ? '-' : char.ToUpperInvariant(ch));
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Clé d'article = <see cref="Fold"/> de la référence (« lc1-d09 » ≡ « LC1-D09 », « réf » ≡ « REF »).</summary>
    public static string Key(string? reference) => Fold(reference);

    internal static bool HasControl(string s) => s.Any(char.IsControl);

    /// <summary>Texte dont chaque substitut isolé est remplacé par U+FFFD (<see cref="string.Normalize()"/> lèverait sinon).</summary>
    internal static string WellFormed(string s)
    {
        char[]? c = null;
        for (int i = 0; i < s.Length; i++)
        {
            if (!char.IsSurrogate(s[i])) continue;
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            (c ??= s.ToCharArray())[i] = '\uFFFD';
        }
        return c == null ? s : new string(c);
    }
}

/// <summary>Entrée d'une référence d'article saisie dans le projet : <c>[n*]RÉFÉRENCE</c>.</summary>
public sealed record ArticleRefEntry(string Reference, decimal Quantity)
{
    public string Key => CatalogText.Key(Reference);
}

/// <summary>
/// Syntaxe d'un champ de référence d'article du projet : entrées séparées par « ; », chacune <c>[n*]RÉFÉRENCE</c>
/// (n décimal invariant, 0 &lt; n ≤ 1 000 000 ; défaut 1). Entrées blanches ignorées. Une référence ne contient ni « * » ni « ; »
/// et a une clé non vide. Texte &gt; <see cref="MaxText"/> caractères : refusé en bloc. <c>Parse(Format(x)) = x</c>.
/// </summary>
public static class ArticleRefText
{
    public const decimal MaxQuantity = 1_000_000;
    public const int MaxText = 2000;

    /// <summary>Entrées valides et erreurs (entrée invalide : ignorée, erreur décrite ; jamais réinterprétée).</summary>
    public static (IReadOnlyList<ArticleRefEntry> Entries, IReadOnlyList<string> Errors) Parse(string? text)
    {
        var entries = new List<ArticleRefEntry>();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return (entries, errors);
        if (text.Length > MaxText)
        {
            errors.Add($"texte de référence > {MaxText} caractères");
            return (entries, errors);
        }
        foreach (var raw in text.Split(';'))
        {
            var e = raw.Trim();
            if (e.Length == 0) continue;
            decimal q = 1;
            int star = e.IndexOf('*', StringComparison.Ordinal);
            if (star >= 0)
            {
                var qs = e[..star].Trim();
                if (!decimal.TryParse(qs, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out q) || q <= 0 || q > MaxQuantity)
                {
                    errors.Add($"quantité invalide « {qs} » dans « {e} »");
                    continue;
                }
                e = e[(star + 1)..].Trim();
            }
            if (ReferenceError(e) is { } why)
            {
                errors.Add($"référence invalide « {raw.Trim()} » : {why}");
                continue;
            }
            entries.Add(new ArticleRefEntry(e, q));
        }
        return (entries, errors);
    }

    /// <summary>
    /// Texte canonique : « ; »-séparé, préfixe « n* » si n ≠ 1 (n écrit sans perte). Entrée non représentable (référence non rognée,
    /// vide, contenant « * », « ; » ou un contrôle, quantité hors ]0, <see cref="MaxQuantity"/>]) → <see cref="ArgumentException"/>.
    /// </summary>
    public static string Format(IEnumerable<ArticleRefEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return string.Join("; ", entries.Select(e =>
        {
            if (e == null) throw new ArgumentException("entrée nulle", nameof(entries));
            if (!string.Equals(e.Reference, e.Reference?.Trim(), StringComparison.Ordinal) || ReferenceError(e.Reference) is not null)
                throw new ArgumentException($"référence non représentable : « {e.Reference} »", nameof(entries));
            if (e.Quantity <= 0 || e.Quantity > MaxQuantity) throw new ArgumentException($"quantité hors ]0, {MaxQuantity}] : {e.Quantity}", nameof(entries));
            return e.Quantity == 1 ? e.Reference : Quantity(e.Quantity) + "*" + e.Reference;
        }));
    }

    /// <summary>Texte d'affichage sans contrôle (somme d'entrées pouvant dépasser les bornes de saisie) ; jamais d'exception.</summary>
    internal static string Display(IEnumerable<ArticleRefEntry> entries) =>
        string.Join("; ", entries.Select(e => e.Quantity == 1 ? e.Reference : Quantity(e.Quantity) + "*" + e.Reference));

    /// <summary>Quantité en décimal invariant, sans perte ni zéro final.</summary>
    public static string Quantity(decimal q) => q.ToString("0.############################", CultureInfo.InvariantCulture);

    /// <summary>Motif de refus d'une référence (rognée), nul si elle est valide.</summary>
    internal static string? ReferenceError(string? r) =>
        string.IsNullOrEmpty(r) ? "vide"
        : r.Length > ArticleValidator.MaxReference ? $"> {ArticleValidator.MaxReference} caractères"
        : CatalogText.HasControl(r) ? "caractère de contrôle"
        : !ReferenceEquals(CatalogText.WellFormed(r), r) ? "texte Unicode invalide (substitut isolé)"
        : r.AsSpan().IndexOfAny('*', ';') >= 0 ? "« * » ou « ; » interdit"
        : CatalogText.Key(r).Length == 0 ? "clé vide (caractères invisibles ou marques seules)"
        : null;
}

/// <summary>
/// Clés conventionnelles de <see cref="Article.Characteristics"/> (champs libres) : provenance et statut de validation d'un article.
/// Les caractéristiques techniques réutilisent les clés du catalogue de démonstration (« Tension bobine », « In », « Pôles », « Contacts »…).
/// </summary>
public static class ArticleKeys
{
    /// <summary>Provenance de l'article (ex. « nomenclature utilisateur »).</summary>
    public const string Source = "Source";
    /// <summary>Statut de validation (ex. « À VALIDER »).</summary>
    public const string Status = "Statut";
    public const string ToValidate = "À VALIDER";
    /// <summary>Famille de caractéristiques déduites de la désignation (non vérifiées).</summary>
    public const string Deduced = "Caractéristiques déduites";
}
