using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Reports;

/// <summary>Source des lignes d'un rapport.</summary>
/// <summary><see cref="Connections"/> : une ligne par extrémité de liaison (broche → broche), d'après les listes de raccordement.</summary>
public enum ReportSource { Bom, Components, Symbols, Wires, Cables, Terminals, Io, CrossReferences, Folios, Signals, Issues, Connections }

/// <summary>Nature logique d'un champ (pilote le format du texte, le tri numérique et les agrégats ; le rendu choisit le style).</summary>
/// <summary><see cref="UnitPrice"/> : prix unitaire exact (jamais arrondi au centime ; 6 décimales au plus, format <c>0.00####</c>).</summary>
public enum FieldKind { Text, Integer, Decimal, Currency, Quantity, UnitPrice }

public enum ReportAggregate { None, Sum, Count }

public enum FilterOperator { Equals, NotEquals, Contains, StartsWith, In, Blank, NotBlank }

/// <summary>Drapeaux de ligne (mise en forme logique : le rendu associe un style).</summary>
[Flags]
public enum ReportRowFlags { None = 0, Warning = 1, Error = 2, Unknown = 4, Obsolete = 8 }

public sealed record ReportField(string Id, string Header, FieldKind Kind);

/// <summary>Colonne : champ identifié, en-tête (vide : celui du champ), agrégat (Sum : champs numériques seulement).</summary>
public sealed record ReportColumn(string Field, string Header = "", ReportAggregate Aggregate = ReportAggregate.None);

public sealed record ReportSort(string Field, bool Descending = false);

/// <summary>Filtre sur un champ ; comparaison pliée (casse et accents ignorés). <see cref="FilterOperator.In"/> : valeurs séparées par « | ».</summary>
public sealed record ReportFilter(string Field, FilterOperator Operator, string Value = "");

/// <summary>Définition de rapport, sérialisable (<c>lammecad-report/1</c>). Champs : <see cref="ReportFields.For"/> ou <c>attr.&lt;nom&gt;</c>.</summary>
public sealed record ReportDefinition
{
    public const string FormatName = "lammecad-report/1";

    [JsonRequired]
    public string Format { get; init; } = FormatName;
    public required string Key { get; init; }
    public string Title { get; init; } = "";
    public ReportSource Source { get; init; }
    public ValueList<ReportColumn> Columns { get; init; }
    public ValueList<ReportSort> Sort { get; init; }
    /// <summary>Champ de regroupement (vide : aucun).</summary>
    public string GroupBy { get; init; } = "";
    public ValueList<ReportFilter> Filters { get; init; }
    public bool Totals { get; init; }

    public const int MaxColumns = 64, MaxSorts = 8, MaxFilters = 32, MaxText = 200, MaxFilterValue = 500;

    /// <summary>Message d'erreur, ou nul si la définition est valide.</summary>
    public string? Error()
    {
        if (Format != FormatName) return $"format inconnu : {Format}";
        if (Key == null || Key.Length is < 1 or > 64 || !Key.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-'))
            return $"clé invalide (1 à 64 caractères a-z 0-9 . _ -) : {Key}";
        if (Title == null || Title.Length > MaxText || CatalogText.HasControl(Title)) return "titre invalide";
        if (!Enum.IsDefined(Source)) return $"source inconnue : {Source}";
        if (Columns.Count is < 1 or > MaxColumns) return $"1 à {MaxColumns} colonnes";
        foreach (var c in Columns)
        {
            if (c == null) return "colonne nulle";
            if (FieldError(c.Field) is { } e) return e;
            if (c.Header == null || c.Header.Length > MaxText || CatalogText.HasControl(c.Header)) return $"en-tête invalide ({c.Field})";
            if (!Enum.IsDefined(c.Aggregate)) return $"agrégat inconnu ({c.Field})";
            if (c.Aggregate == ReportAggregate.Sum && ReportFields.Kind(Source, c.Field) == FieldKind.Text) return $"somme d'un champ texte : {c.Field}";
        }
        if (Sort.Count > MaxSorts) return $"plus de {MaxSorts} tris";
        foreach (var s in Sort)
            if (s == null) return "tri nul";
            else if (FieldError(s.Field) is { } e) return e;
        if (GroupBy == null) return "regroupement nul";
        if (GroupBy.Length > 0 && FieldError(GroupBy) is { } g) return g;
        if (Filters.Count > MaxFilters) return $"plus de {MaxFilters} filtres";
        foreach (var f in Filters)
        {
            if (f == null) return "filtre nul";
            if (FieldError(f.Field) is { } e) return e;
            if (!Enum.IsDefined(f.Operator)) return $"opérateur inconnu ({f.Field})";
            if (f.Value == null || f.Value.Length > MaxFilterValue || CatalogText.HasControl(f.Value)) return $"valeur de filtre invalide ({f.Field})";
        }
        return null;
    }

    private string? FieldError(string? field) =>
        field != null && ReportFields.IsValid(Source, field) ? null : $"champ inconnu pour {Source} : {field}";
}

/// <summary>
/// Valeur de cellule : texte formaté (culture invariante) et nombre éventuel (<see cref="decimal"/>).
/// <b>Règle d'arrondi unique</b> : <see cref="Of(decimal, FieldKind)"/> arrondit le nombre à la précision affichée de sa nature
/// (<see cref="Digits"/> : entier 0, monnaie 2, autres 3 ; demi loin de zéro) ; <see cref="Number"/> est donc exactement la valeur
/// lue dans <see cref="Text"/>, et un total (somme exacte des <see cref="Number"/>) est égal à la somme des cellules affichées.
/// </summary>
public readonly record struct ReportValue(string Text, decimal? Number)
{
    public static readonly ReportValue Blank = new("", null);

    public static ReportValue Of(string? text) => new(text ?? "", null);

    public static ReportValue Of(decimal n, FieldKind kind)
    {
        var r = Math.Round(n, Digits(kind), MidpointRounding.AwayFromZero);
        return new(Format(r, kind), r);
    }

    /// <summary>Décimales affichées d'une nature de champ.</summary>
    public static int Digits(FieldKind kind) => kind switch { FieldKind.Integer => 0, FieldKind.Currency => 2, FieldKind.UnitPrice => 6, _ => 3 };

    public static string Format(decimal n, FieldKind kind) => kind switch
    {
        FieldKind.Integer => n.ToString("0", CultureInfo.InvariantCulture),
        FieldKind.Currency => n.ToString("0.00", CultureInfo.InvariantCulture),
        FieldKind.UnitPrice => n.ToString("0.00####", CultureInfo.InvariantCulture),
        _ => n.ToString("0.###", CultureInfo.InvariantCulture),
    };
}

public sealed record ReportColumnInfo(string Field, string Header, FieldKind Kind, ReportAggregate Aggregate);

/// <summary>Ligne : cellules (ordre des colonnes), entités concernées (la première = entité principale, éditable), drapeaux, folio éventuel.</summary>
public sealed record ReportRow(ValueList<ReportValue> Cells, ValueList<EntityId> Entities, ReportRowFlags Flags, EntityId? Folio);

/// <summary>Groupe : lignes [<see cref="First"/>, <see cref="First"/> + <see cref="Count"/>[ ; sous-totaux par colonne (nul : sans agrégat).</summary>
public sealed record ReportGroup(string Key, int First, int Count, ValueList<ReportValue?> Subtotals);

/// <summary>Table neutre (prête pour tableur, PDF, CSV, folio). <see cref="Totals"/> vide si la définition n'en demande pas.</summary>
public sealed record ReportTable(string Key, string Title, ReportSource Source, ValueList<ReportColumnInfo> Columns, ValueList<ReportRow> Rows,
    ValueList<ReportGroup> Groups, ValueList<ReportValue?> Totals)
{
    /// <summary>Indices des lignes dont <see cref="ReportRow.Entities"/> contient <paramref name="id"/>.</summary>
    public IReadOnlyList<int> RowsOf(EntityId id) =>
        Enumerable.Range(0, Rows.Count).Where(i => Rows[i].Entities.Contains(id)).ToList().AsReadOnly();
}

/// <summary>Lecture/écriture <c>lammecad-report/1</c>. Entrée non fiable : violation → <see cref="JsonException"/>.</summary>
public static class ReportJson
{
    public const int MaxInputLength = 1024 * 1024;

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 8,
        NumberHandling = JsonNumberHandling.Strict,
        Converters = { new StrictEnumConverter() },
    };

    public static ReportDefinition Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > MaxInputLength) throw new JsonException($"taille du fichier > {MaxInputLength} caractères");
        StrictJson.CheckUniqueKeys(json, 8, ReportDefinition.MaxColumns);
        var d = StrictJson.Deserialize<ReportDefinition>(json, Options) ?? throw new JsonException("fichier vide");
        if (d.Error() is { } e) throw new JsonException($"rapport {d.Key} : {e}");
        return d;
    }

    public static string Write(ReportDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return JsonSerializer.Serialize(definition, Options);
    }
}

/// <summary>Ordre « naturel » : séquences de chiffres comparées numériquement (K2 &lt; K10), texte plié ; égalité départagée en ordinal.</summary>
public static class NaturalOrder
{
    public static readonly IComparer<string> Comparer = Comparer<string>.Create(Compare);

    public static int Compare(string? a, string? b)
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
                var x = a.AsSpan(si, i - si).TrimStart('0');
                var y = b.AsSpan(sj, j - sj).TrimStart('0');
                int c = x.Length != y.Length ? x.Length.CompareTo(y.Length) : x.SequenceCompareTo(y);
                if (c != 0) return c;
            }
            else
            {
                int si = i, sj = j;
                while (i < a.Length && !char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && !char.IsAsciiDigit(b[j])) j++;
                int c = string.CompareOrdinal(CatalogText.Fold(a[si..i]), CatalogText.Fold(b[sj..j]));
                if (c != 0) return c;
            }
        }
        int r = (a.Length - i).CompareTo(b.Length - j);
        return r != 0 ? r : string.CompareOrdinal(a, b);
    }
}
