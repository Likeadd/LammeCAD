using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Navigation;

namespace LammeCAD.Domain.Exchange;

public enum ExchangeKind { Components, Terminals, Cables, Articles }

public enum ExchangeValueKind { Text, Identifier, ArticleRef, Integer, Length3, Meters3, Section3, Kilograms3, Money6, Bool, Enum, Url, Id }

/// <summary>
/// Colonne du schéma d'échange. <see cref="Field"/> = identifiant interne (<c>tag</c>, <c>number</c>…) ; <see cref="Header"/> = en-tête
/// canonique français ; <see cref="Aliases"/> = autres en-têtes acceptés (dont ceux de la création en masse P5) ;
/// <see cref="OnCreate"/>/<see cref="OnUpdate"/> : colonne écrite à la création / à la mise à jour.
/// </summary>
public sealed record ExchangeColumn(string Field, string Header, ValueList<string> Aliases, ExchangeValueKind Kind, bool Required,
    bool OnCreate, bool OnUpdate, int MaxLength, double? Min, double? Max, string? EnumType);

/// <summary>Colonne d'attribut du fichier (<c>Attribut:&lt;nom&gt;</c>) : indice de colonne du fichier et nom d'attribut.</summary>
public sealed record AttributeColumn(int Column, string Name);

/// <summary>
/// Correspondance colonnes du fichier → champs. <see cref="FieldToColumn"/> est indexé comme <see cref="ExchangeSchema.Columns"/> (nul : champ absent) ;
/// <see cref="Attributes"/> : colonnes d'attributs. <see cref="Ignored"/> : colonnes du fichier ignorées.
/// </summary>
public sealed record ColumnMapping(ValueList<int?> FieldToColumn, ValueList<ImportMessage> Messages)
{
    public ValueList<AttributeColumn> Attributes { get; init; }
    public ValueList<int> Ignored { get; init; }
    public bool HasBlockingError => Messages.Any(m => m.Severity == ImportSeverity.Error);
}

/// <summary>Schéma d'échange unique (export et import) : colonnes et en-têtes propres à LammeCAD.</summary>
public static class ExchangeSchema
{
    public const int MaxText = 1000, MaxIdentifier = 100, MaxAttributeName = 64;
    public const string AttributeHeaderPrefix = "Attribut:";

    private static ExchangeColumn C(string field, string header, ExchangeValueKind kind, int max = 0, bool required = false, bool create = true, bool update = true,
        double? min = null, double? maxV = null, string? enumType = null, params string[] aliases) =>
        new(field, header, aliases.ToValueList(), kind, required, create, update, max, min, maxV, enumType);

    private static readonly ExchangeColumn Id = C("id", "Identifiant", ExchangeValueKind.Id, 40, aliases: new[] { "Id", "Guid" });

    private static readonly ValueList<ExchangeColumn> ComponentColumns = new[]
    {
        Id,
        C("tag", "Repère", ExchangeValueKind.Identifier, MaxIdentifier, required: true, aliases: new[] { "Repere", "Tag", "Équipement", "Equipement", "Device" }),
        C("functionCode", "Code fonction", ExchangeValueKind.Text, MaxIdentifier, update: false, aliases: new[] { "FunctionCode", "Fonction" }),
        C("article", "Article", ExchangeValueKind.ArticleRef, MaxText, aliases: new[] { "Références article", "ArticleRef" }),
        C("description", "Description", ExchangeValueKind.Text, MaxText, aliases: new[] { "Désignation", "Designation" }),
        C("location", "Localisation", ExchangeValueKind.Identifier, MaxIdentifier, aliases: new[] { "Location", "Emplacement" }),
    }.ToValueList();

    private static readonly ValueList<ExchangeColumn> TerminalColumns = new[]
    {
        Id,
        C("strip", "Bornier", ExchangeValueKind.Identifier, MaxIdentifier, required: true, update: false, aliases: new[] { "Repère", "Repere", "Strip" }),
        C("number", "Numéro", ExchangeValueKind.Identifier, MaxIdentifier, required: true, aliases: new[] { "Numero", "Number", "Borne" }),
        C("kind", "Type", ExchangeValueKind.Enum, enumType: nameof(LammeCAD.Domain.Entities.TerminalKind), aliases: new[] { "Kind" }),
        C("order", "Ordre", ExchangeValueKind.Integer, min: -1_000_000, maxV: 1_000_000, aliases: new[] { "Order", "Position" }),
        C("reserved", "Réserve", ExchangeValueKind.Bool, aliases: new[] { "Reserve", "Reserved" }),
        C("levels", "Niveaux", ExchangeValueKind.Text, MaxText, update: false, aliases: new[] { "Niveau", "Level", "Levels" }),
        C("bridge", "Pont", ExchangeValueKind.Text, MaxText, update: false, aliases: new[] { "Bridge", "Ponts" }),
        C("article", "Article", ExchangeValueKind.ArticleRef, MaxText, aliases: new[] { "ArticleRef" }),
    }.ToValueList();

    private static readonly ValueList<ExchangeColumn> CableColumns = new[]
    {
        Id,
        C("tag", "Repère", ExchangeValueKind.Identifier, MaxIdentifier, required: true, aliases: new[] { "Repere", "Câble", "Cable", "Tag" }),
        C("reference", "Référence", ExchangeValueKind.ArticleRef, MaxText, aliases: new[] { "Reference", "Article" }),
        C("type", "Type", ExchangeValueKind.Text, MaxIdentifier),
        C("cores", "Âmes", ExchangeValueKind.Integer, min: 1, maxV: 1000, aliases: new[] { "Ames", "Cores" }),
        C("section", "Section", ExchangeValueKind.Section3, min: 0.001, maxV: 1000),
        C("protective", "Conducteur de protection", ExchangeValueKind.Bool, aliases: new[] { "Protection", "Protective" }),
        C("length", "Longueur", ExchangeValueKind.Meters3, min: 0, maxV: 100_000, aliases: new[] { "Length" }),
        C("colors", "Couleurs", ExchangeValueKind.Text, MaxText, update: false, aliases: new[] { "Colors" }),
        C("from", "Origine", ExchangeValueKind.Identifier, MaxIdentifier, aliases: new[] { "From", "De" }),
        C("to", "Destination", ExchangeValueKind.Identifier, MaxIdentifier, aliases: new[] { "To", "Vers" }),
    }.ToValueList();

    private static readonly ValueList<ExchangeColumn> ArticleColumns = new[]
    {
        C("reference", "Référence", ExchangeValueKind.Identifier, ArticleValidator.MaxReference, required: true, aliases: new[] { "Reference", "Article" }),
        C("manufacturer", "Fabricant", ExchangeValueKind.Text, ArticleValidator.MaxText, aliases: new[] { "Manufacturer" }),
        C("family", "Famille", ExchangeValueKind.Text, ArticleValidator.MaxText, aliases: new[] { "Family" }),
        C("designation", "Désignation", ExchangeValueKind.Text, ArticleValidator.MaxDesignation, aliases: new[] { "Designation", "Description" }),
        C("supplier", "Fournisseur", ExchangeValueKind.Text, ArticleValidator.MaxText, aliases: new[] { "Supplier" }),
        C("supplierReference", "Réf. fournisseur", ExchangeValueKind.Text, ArticleValidator.MaxText, aliases: new[] { "Ref fournisseur", "SupplierReference" }),
        C("unit", "Unité", ExchangeValueKind.Enum, enumType: nameof(ArticleUnit), aliases: new[] { "Unite", "Unit" }),
        C("price", "Prix", ExchangeValueKind.Money6, min: 0, maxV: (double)ArticleValidator.MaxPrice, aliases: new[] { "Price", "Prix unitaire" }),
        C("currency", "Devise", ExchangeValueKind.Text, 8, aliases: new[] { "Currency" }),
        C("weight", "Poids", ExchangeValueKind.Kilograms3, min: 0, maxV: ArticleValidator.MaxWeight, aliases: new[] { "Weight" }),
        C("width", "Largeur", ExchangeValueKind.Length3, min: 0.001, maxV: ArticleValidator.MaxDimension, aliases: new[] { "Width" }),
        C("height", "Hauteur", ExchangeValueKind.Length3, min: 0.001, maxV: ArticleValidator.MaxDimension, aliases: new[] { "Height" }),
        C("depth", "Profondeur", ExchangeValueKind.Length3, min: 0.001, maxV: ArticleValidator.MaxDimension, aliases: new[] { "Depth" }),
        C("datasheet", "Fiche technique", ExchangeValueKind.Url, ArticleValidator.MaxUrl, aliases: new[] { "Datasheet", "URL" }),
        C("obsolete", "Obsolète", ExchangeValueKind.Bool, aliases: new[] { "Obsolete" }),
        C("replacement", "Remplacement", ExchangeValueKind.Identifier, ArticleValidator.MaxText, aliases: new[] { "Replacement" }),
        C("associated", "Articles associés", ExchangeValueKind.ArticleRef, ArticleRefText.MaxText, aliases: new[] { "Articles associes", "Associes", "Associated" }),
    }.ToValueList();

    /// <summary>Colonnes fixes de la nature (hors colonnes d'attributs, dynamiques).</summary>
    public static ValueList<ExchangeColumn> Columns(ExchangeKind k) => k switch
    {
        ExchangeKind.Components => ComponentColumns,
        ExchangeKind.Terminals => TerminalColumns,
        ExchangeKind.Cables => CableColumns,
        ExchangeKind.Articles => ArticleColumns,
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    /// <summary>
    /// Vrai si la nature porte des attributs EXPORTÉS (colonnes <c>Attribut:&lt;nom&gt;</c>). À l'import, toute nature accepte ces colonnes ;
    /// pour les articles elles deviennent des caractéristiques libres (<see cref="Article.Characteristics"/>).
    /// </summary>
    public static bool HasAttributes(ExchangeKind k) => k != ExchangeKind.Articles;

    public static string SheetName(ExchangeKind k) => k switch
    {
        ExchangeKind.Components => "Équipements",
        ExchangeKind.Terminals => "Bornes",
        ExchangeKind.Cables => "Câbles",
        ExchangeKind.Articles => "Articles",
        _ => throw new ArgumentOutOfRangeException(nameof(k)),
    };

    /// <summary>Nom d'attribut d'un en-tête <c>Attribut:&lt;nom&gt;</c> ou <c>attr.&lt;nom&gt;</c> (casse ignorée, espaces tolérés) ; nul sinon ou si le nom est refusé.</summary>
    public static string? AttributeName(string header)
    {
        var h = (header ?? "").Trim();
        string? name = null;
        if (h.StartsWith("attr.", StringComparison.OrdinalIgnoreCase)) name = h[5..];
        else if (h.StartsWith("attribut", StringComparison.OrdinalIgnoreCase))
        {
            var rest = h[8..].TrimStart();
            if (rest.StartsWith(':')) name = rest[1..];
        }
        if (name == null) return null;
        name = ExchangeText.Nfc(name.Trim());
        if (name.Length is < 1 or > MaxAttributeName || name.Any(char.IsControl)) return null;
        if (!ExchangeFields.IsExchangeAttribute(name)) return null;
        return name;
    }

    /// <summary>
    /// Correspondance des en-têtes. <paramref name="overrides"/> : clé = en-tête du fichier plié (<see cref="ExchangeText.Fold"/>), valeur = champ
    /// (<c>tag</c>, <c>attr.nom</c>…) ou « » (ignorer). Messages : <c>header.unknown</c> (Warning), <c>header.duplicate</c> et
    /// <c>header.missing-required</c> (Error, ligne 0).
    /// </summary>
    public static ColumnMapping Map(ExchangeKind k, ValueList<string> header, ValueMap overrides)
    {
        var cols = Columns(k);
        var byName = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < cols.Count; i++)
        {
            byName.TryAdd(ExchangeText.Fold(cols[i].Header), i);
            foreach (var a in cols[i].Aliases) byName.TryAdd(ExchangeText.Fold(a), i);
        }
        var field = new int?[cols.Count];
        var all = new List<List<int>>();
        for (int i = 0; i < cols.Count; i++) all.Add(new List<int>());
        var attrs = new List<AttributeColumn>();
        var ignored = new List<int>();
        var msgs = new List<ImportMessage>();
        for (int i = 0; i < header.Count; i++)
        {
            var raw = header[i] ?? "";
            var folded = ExchangeText.Fold(raw);
            if (folded.Length == 0) { ignored.Add(i); continue; }
            if (overrides.TryGetValue(folded, out var target))
            {
                if (target.Length == 0) { ignored.Add(i); continue; }
                if (target.StartsWith("attr.", StringComparison.Ordinal) && AttributeName(target) is { } on) { attrs.Add(new AttributeColumn(i, on)); continue; }
                int fi = IndexOf(cols, target);
                if (fi >= 0) { all[fi].Add(i); continue; }
                ignored.Add(i);
                msgs.Add(new ImportMessage(0, raw.Trim(), ImportSeverity.Warning, "header.unknown", $"colonne « {raw.Trim()} » : champ de correspondance inconnu « {target} », ignorée"));
                continue;
            }
            if (byName.TryGetValue(folded, out var idx)) { all[idx].Add(i); continue; }
            if (AttributeName(raw) is { } an) { attrs.Add(new AttributeColumn(i, an)); continue; }
            ignored.Add(i);
            msgs.Add(new ImportMessage(0, raw.Trim(), ImportSeverity.Warning, "header.unknown", $"colonne « {raw.Trim()} » inconnue, ignorée"));
        }
        for (int i = 0; i < cols.Count; i++)
        {
            if (all[i].Count == 1) field[i] = all[i][0];
            else if (all[i].Count > 1)
            {
                foreach (var c in all[i])
                    msgs.Add(new ImportMessage(0, (header[c] ?? "").Trim(), ImportSeverity.Error, "header.duplicate", $"plusieurs colonnes désignent « {cols[i].Header} »"));
                field[i] = all[i][0];
            }
            else if (cols[i].Required)
                msgs.Add(new ImportMessage(0, cols[i].Header, ImportSeverity.Error, "header.missing-required", $"colonne obligatoire « {cols[i].Header} » absente"));
        }
        // deux colonnes d'attributs de même nom : doublon bloquant
        foreach (var g in attrs.GroupBy(a => a.Name, StringComparer.Ordinal).Where(g => g.Count() > 1))
            foreach (var a in g)
                msgs.Add(new ImportMessage(0, (header[a.Column] ?? "").Trim(), ImportSeverity.Error, "header.duplicate", $"plusieurs colonnes désignent l'attribut « {g.Key} »"));
        msgs.Sort(CompareMessages);
        return new ColumnMapping(field.ToValueList(), msgs.ToValueList()) { Attributes = attrs.ToValueList(), Ignored = ignored.ToValueList() };
    }

    /// <summary>Ordre canonique des messages : (ligne, colonne, code, texte), ordinal.</summary>
    public static int CompareMessages(ImportMessage a, ImportMessage b)
    {
        int c = a.Line.CompareTo(b.Line);
        if (c == 0) c = string.CompareOrdinal(a.Column, b.Column);
        if (c == 0) c = string.CompareOrdinal(a.Code, b.Code);
        return c != 0 ? c : string.CompareOrdinal(a.Text, b.Text);
    }

    private static int IndexOf(ValueList<ExchangeColumn> cols, string field)
    {
        for (int i = 0; i < cols.Count; i++) if (cols[i].Field == field) return i;
        return -1;
    }

    /// <summary>Indice du champ dans <see cref="Columns"/>, -1 si absent.</summary>
    public static int FieldIndex(ExchangeKind k, string field) => IndexOf(Columns(k), field);
}
