using LammeCAD.Domain.Articles;
using LammeCAD.Domain.CrossRef;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Reports;

/// <summary>
/// Moteur de rapports (spec phase 6 § Rapports) : source → filtres → recherche → tri (stable) → regroupement → agrégats.
/// Fonction pure ; sortie déterministe, indépendante de l'ordre d'entrée, culture invariante.
/// </summary>
public static class ReportEngine
{
    /// <param name="entities">Tout le document (Id en double → <see cref="ArgumentException"/>).</param>
    /// <param name="symbols">Catalogue de symboles.</param>
    /// <param name="articles">Nul : catalogue vide (tous les articles « inconnus »).</param>
    /// <param name="potentials">Nul : sources Signaux vide, anomalies de potentiels absentes, potentiels des fils vides.</param>
    /// <param name="crossReferences">Nul : calculés à la demande.</param>
    /// <param name="definition">Invalide (<see cref="ReportDefinition.Error"/>) → <see cref="ArgumentException"/>.</param>
    public static ReportTable Run(IEnumerable<Entity> entities, ISymbolCatalog symbols, IArticleCatalog? articles, PotentialResult? potentials,
        CrossReferences? crossReferences, ReportDefinition definition)
    {
        Validate(definition);
        var ctx = new ReportContext(entities, symbols, articles, potentials, crossReferences);
        return Shape(Records(ctx, definition), definition, "", skipBomPreFilters: true);
    }

    internal static void Validate(ReportDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Error() is { } e) throw new ArgumentException($"définition de rapport invalide ({definition.Key}) : {e}", nameof(definition));
    }

    internal static List<ReportRecord> Records(ReportContext ctx, ReportDefinition def) =>
        def.Source == ReportSource.Bom
            ? ReportSources.Bom(ctx, def.Filters.Where(IsBomPreFilter).ToList())
            : ReportSources.Collect(ctx, def.Source);

    private static bool IsBomPreFilter(ReportFilter f) => ReportSources.BomOccurrenceFields.Contains(f.Field);

    internal static ReportTable Shape(IEnumerable<ReportRecord> records, ReportDefinition def, string search, bool skipBomPreFilters)
    {
        var filters = def.Filters.Where(f => !(skipBomPreFilters && def.Source == ReportSource.Bom && IsBomPreFilter(f))).ToList();
        var cols = def.Columns.Select(c => new ReportColumnInfo(c.Field, c.Header.Length > 0 ? c.Header : ReportFields.Header(def.Source, c.Field),
            ReportFields.Kind(def.Source, c.Field), c.Aggregate)).ToValueList();
        var words = CatalogText.Fold(search).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var rows = records.Where(r => filters.All(f => Matches(r, f)))
            .Select(r => (R: r, Cells: cols.Select(c => r.Get(c.Field)).ToValueList()))
            .Where(x => words.Length == 0 || words.All(w => x.Cells.Any(c => CatalogText.Fold(c.Text).Contains(w, StringComparison.Ordinal))))
            .ToList();

        var keys = new List<ReportSort>();
        if (def.GroupBy.Length > 0) keys.Add(new ReportSort(def.GroupBy));
        keys.AddRange(def.Sort);
        IEnumerable<(ReportRecord R, ValueList<ReportValue> Cells)> sorted = rows;
        if (keys.Count > 0)
            sorted = rows.OrderBy(x => x.R, Comparer<ReportRecord>.Create((a, b) =>
            {
                foreach (var k in keys)
                {
                    int c = CompareValues(a.Get(k.Field), b.Get(k.Field), k.Field.StartsWith(ReportFields.AttributePrefix, StringComparison.Ordinal));
                    if (c != 0) return k.Descending ? -c : c;
                }
                return 0;
            }));
        var final = sorted.ToList();

        var groups = new List<ReportGroup>();
        if (def.GroupBy.Length > 0)
            for (int i = 0; i < final.Count;)
            {
                var key = final[i].R.Get(def.GroupBy).Text;
                int j = i;
                while (j < final.Count && string.Equals(final[j].R.Get(def.GroupBy).Text, key, StringComparison.Ordinal)) j++;
                groups.Add(new ReportGroup(key, i, j - i, Aggregates(cols, final.Skip(i).Take(j - i).Select(x => x.Cells).ToList())));
                i = j;
            }

        return new ReportTable(def.Key, def.Title, def.Source, cols,
            final.Select(x => new ReportRow(x.Cells, x.R.Entities.ToValueList(), x.R.Flags, x.R.Folio)).ToValueList(),
            groups.ToValueList(), def.Totals ? Aggregates(cols, final.Select(x => x.Cells).ToList()) : ValueList<ReportValue?>.Empty);
    }

    /// <summary>Somme exacte (décimale) des nombres de la colonne ; Count = cellules non blanches ; None → nul.</summary>
    private static ValueList<ReportValue?> Aggregates(ValueList<ReportColumnInfo> cols, List<ValueList<ReportValue>> cells) =>
        cols.Select((c, i) => c.Aggregate switch
        {
            ReportAggregate.Sum => ReportValue.Of(cells.Sum(r => r[i].Number ?? 0), c.Kind), // nombres déjà arrondis (ReportValue.Of) : somme exacte
            ReportAggregate.Count => ReportValue.Of(cells.Count(r => r[i].Text.Trim().Length > 0), FieldKind.Integer),
            _ => (ReportValue?)null,
        }).ToValueList();

    /// <summary>Deux nombres : ordre numérique ; blanc avant tout ; sinon ordre naturel du texte.</summary>
    public static int CompareValues(ReportValue a, ReportValue b) => CompareValues(a, b, numericText: false);

    /// <summary>
    /// <paramref name="numericText"/> (colonnes <c>attr.*</c>, toujours du texte) : un texte lisible comme décimal invariant
    /// (« 1.25 ») est comparé numériquement (« 1.25 » &lt; « 1.5 ») et placé avant les autres textes ; égalité départagée par
    /// l'ordre naturel. Ordre total (transitif). Les champs texte identifiés (n° de fil « 1.10 »…) gardent l'ordre naturel.
    /// </summary>
    internal static int CompareValues(ReportValue a, ReportValue b, bool numericText)
    {
        if (a.Number is { } x && b.Number is { } y) return x.CompareTo(y);
        bool ba = a.Text.Length == 0, bb = b.Text.Length == 0;
        if (ba || bb) return ba == bb ? 0 : ba ? -1 : 1;
        if (numericText)
        {
            decimal? p = AsNumber(a.Text), q = AsNumber(b.Text);
            if (p != null || q != null)
            {
                if (p == null) return 1;
                if (q == null) return -1;
                if (p.Value.CompareTo(q.Value) is var c && c != 0) return c;
            }
        }
        return NaturalOrder.Compare(a.Text, b.Text);
    }

    private static decimal? AsNumber(string text) =>
        decimal.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;

    internal static bool Matches(ReportRecord r, ReportFilter f)
    {
        var v = CatalogText.Fold(r.Get(f.Field).Text);
        var t = CatalogText.Fold(f.Value);
        return f.Operator switch
        {
            FilterOperator.Equals => v == t,
            FilterOperator.NotEquals => v != t,
            FilterOperator.Contains => v.Contains(t, StringComparison.Ordinal),
            FilterOperator.StartsWith => v.StartsWith(t, StringComparison.Ordinal),
            FilterOperator.In => f.Value.Split('|').Any(x => CatalogText.Fold(x) == v),
            FilterOperator.Blank => v.Length == 0,
            FilterOperator.NotBlank => v.Length > 0,
            _ => false,
        };
    }
}
