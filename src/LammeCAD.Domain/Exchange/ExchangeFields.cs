using System.Globalization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Domain.Exchange;

/// <summary>
/// Lecture/écriture des champs d'échange que l'édition en masse ne couvre pas (<c>BulkEdit</c> couvre repère, description, article, localisation,
/// attributs). Valeurs <b>canoniques</b> en texte : nombres tels qu'affichés par <see cref="ReportValue"/>, booléens « oui »/« non »,
/// énumérations en libellé français. Une valeur importée vaut ce que la cellule exportée afficherait (règle d'arrondi ADR-0007 § 13 f).
/// </summary>
public static class ExchangeFields
{
    public const string Yes = "oui", No = "non";

    public static string Num(double v, FieldKind kind = FieldKind.Decimal) => ReportValue.Of(StableDecimal.From(v), kind).Text;
    public static string Num(decimal v, FieldKind kind = FieldKind.Decimal) => ReportValue.Of(v, kind).Text;
    public static string YesNo(bool b) => b ? Yes : No;

    /// <summary>Attributs de l'entité (nul si elle n'en porte pas).</summary>
    public static ValueMap? Attributes(Entity e) => e switch
    {
        Component c => c.Attributes, SymbolInstance s => s.Attributes, TerminalStrip s => s.Attributes, Terminal t => t.Attributes,
        Cable c => c.Attributes, PlcDevice p => p.Attributes, _ => null,
    };

    /// <summary>Attributs exportables : hors repère verrouillé, article, description, localisation (colonnes propres).</summary>
    public static bool IsExchangeAttribute(string name) =>
        !Navigation.BulkEdit.ReservedAttributes.Contains(name, StringComparer.OrdinalIgnoreCase)
        && !name.Equals(Navigation.BulkEdit.Description, StringComparison.OrdinalIgnoreCase)
        && !name.Equals(Tagging.TagEngine.LocationAttribute, StringComparison.OrdinalIgnoreCase);

    /// <summary>Valeur courante du champ (« » si absente), nul si le champ n'existe pas pour ce type. Champs <c>from</c>/<c>to</c> : <paramref name="tagOf"/>.</summary>
    public static string? Read(Entity e, string field, Func<EntityId, string>? tagOf = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        return (field, e) switch
        {
            ("tag", Component c) => c.Tag,
            ("functionCode", Component c) => c.FunctionCode,
            ("strip", Terminal) => null,
            ("number", Terminal t) => t.Number,
            ("kind", Terminal t) => ExchangeLabels.Of(t.Kind),
            ("order", Terminal t) => t.Order.ToString(CultureInfo.InvariantCulture),
            ("reserved", Terminal t) => YesNo(t.Reserved),
            ("levels", Terminal t) => string.Join(";", t.Levels.Select(l => l.Name)),
            ("bridge", Terminal t) => string.Join(";", t.Levels.Select(l => l.Bridge)),
            ("tag", Cable c) => c.Tag,
            ("reference", Cable c) => c.Reference,
            ("type", Cable c) => c.Type,
            ("cores", Cable c) => c.CoreCount.ToString(CultureInfo.InvariantCulture),
            ("section", Cable c) => Num(c.CrossSection),
            ("protective", Cable c) => YesNo(c.HasProtectiveCore),
            ("length", Cable c) => Num(c.Length),
            ("from", Cable c) => c.From is { } f ? tagOf?.Invoke(f) ?? "" : "",
            ("to", Cable c) => c.To is { } t ? tagOf?.Invoke(t) ?? "" : "",
            _ => null,
        };
    }

    /// <summary>
    /// Entité modifiée (valeur canonique de <see cref="Read"/>), nul si le champ n'existe pas pour ce type ou n'est pas modifiable ici
    /// (<c>from</c>/<c>to</c> : écrits par le planificateur, qui résout le repère).
    /// </summary>
    public static Entity? Write(Entity e, string field, string value)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(value);
        return (field, e) switch
        {
            ("tag", Component c) => c with { Tag = value },
            ("functionCode", Component c) => c with { FunctionCode = value },
            ("number", Terminal t) => t with { Number = value },
            ("kind", Terminal t) => ExchangeValue.Enum<TerminalKind>(value) is { Blank: false, Ok: true } k ? t with { Kind = k.Value } : null,
            ("order", Terminal t) => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var o) ? t with { Order = o } : null,
            ("reserved", Terminal t) => t with { Reserved = value == Yes },
            ("tag", Cable c) => c with { Tag = value },
            ("reference", Cable c) => c with { Reference = value },
            ("type", Cable c) => c with { Type = value },
            ("cores", Cable c) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? c with { CoreCount = n } : null,
            ("section", Cable c) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? c with { CrossSection = s } : null,
            ("protective", Cable c) => c with { HasProtectiveCore = value == Yes },
            ("length", Cable c) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var l) ? c with { Length = l } : null,
            _ => null,
        };
    }

    // ---- articles ----

    /// <summary>Valeur canonique d'un champ d'article (« » si absente).</summary>
    public static string ReadArticle(Article a, string field) => field switch
    {
        "reference" => a.Reference,
        "manufacturer" => a.Manufacturer,
        "family" => a.Family,
        "designation" => a.Designation,
        "supplier" => a.Supplier,
        "supplierReference" => a.SupplierReference,
        "unit" => ExchangeLabels.Of(a.Unit),
        "price" => a.Price is { } p ? Num(p, FieldKind.UnitPrice) : "",
        "weight" => a.Weight is { } w ? Num(w) : "",
        "width" => a.Size is { } s ? Num(s.Width) : "",
        "height" => a.Size is { } s ? Num(s.Height) : "",
        "depth" => a.Size is { } s ? Num(s.Depth) : "",
        "datasheet" => a.DatasheetUrl,
        "obsolete" => YesNo(a.Obsolete),
        "replacement" => a.Replacement,
        "associated" => ArticleRefText.Display(a.Associated.Select(x => new ArticleRefEntry(x.Reference, x.Quantity))),
        _ => "",
    };

    /// <summary>Article modifié ; champ inconnu → inchangé. Les dimensions manquantes valent 0 jusqu'à la validation de l'ensemble.</summary>
    public static Article WriteArticle(Article a, string field, string value)
    {
        double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
        var size = a.Size ?? new Dimensions(0, 0, 0);
        return field switch
        {
            "manufacturer" => a with { Manufacturer = value },
            "family" => a with { Family = value },
            "designation" => a with { Designation = value },
            "supplier" => a with { Supplier = value },
            "supplierReference" => a with { SupplierReference = value },
            "unit" => ExchangeValue.Enum<ArticleUnit>(value) is { Blank: false, Ok: true } u ? a with { Unit = u.Value } : a,
            "price" => a with { Price = decimal.Parse(value, CultureInfo.InvariantCulture) },
            "weight" => a with { Weight = D(value) },
            "width" => a with { Size = size with { Width = D(value) } },
            "height" => a with { Size = size with { Height = D(value) } },
            "depth" => a with { Size = size with { Depth = D(value) } },
            "datasheet" => a with { DatasheetUrl = value },
            "obsolete" => a with { Obsolete = value == Yes },
            "replacement" => a with { Replacement = value },
            "associated" => a with { Associated = ArticleRefText.Parse(value).Entries.Select(e => new ArticleAccessory(e.Reference, e.Quantity)).ToValueList() },
            _ => a,
        };
    }
}
