using System.Globalization;
using LammeCAD.Application.Documents;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Application.DataExplorer;

/// <summary>Tables de l'explorateur de données du projet (vue tableur).</summary>
public enum DataTableKind { Components, Wires, Terminals, Cables }

/// <summary>Colonne : clé stable (texte <c>data.col.&lt;clé&gt;</c>), modifiable ou non.</summary>
public sealed record DataColumn(string Key, bool Editable);

/// <summary>Ligne : entité, élément de folio où la montrer (nul : aucun) et cellules dans l'ordre des colonnes.</summary>
public sealed record DataRow(EntityId Id, EntityId? Drawn, IReadOnlyList<string> Cells)
{
    /// <summary>Vrai si une cellule contient <paramref name="filter"/> (casse et accents de la culture invariante ignorés) ; filtre vide : vrai.</summary>
    public bool Matches(string? filter) =>
        string.IsNullOrWhiteSpace(filter) || Cells.Any(c => CultureInfo.InvariantCulture.CompareInfo.IndexOf(c, filter.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
}

/// <summary>
/// Explorateur de données du projet : repères, fils, bornes et câbles en tableaux, triables et filtrables, avec modification en masse d'une colonne
/// sur plusieurs lignes en <b>une</b> étape d'annulation. Les valeurs passent par les mêmes contrôles que l'édition (document) : une valeur refusée
/// annule toute la modification. Les repères et numéros calculés par le repérage automatique restent gérés par leurs commandes (colonnes en lecture seule).
/// </summary>
public static class ProjectDataTables
{
    public const string Description = "description";
    /// <summary>Case cochée (colonnes oui/non) : saisie acceptée aussi en « oui », « yes », « 1 », « x ».</summary>
    public const string Yes = "✓";

    public static IReadOnlyList<DataColumn> Columns(DataTableKind kind) => kind switch
    {
        DataTableKind.Components => new DataColumn[] { new("tag", false), new("function", true), new("article", true), new(Description, true), new("folios", false), new("symbols", false) },
        DataTableKind.Wires => new DataColumn[] { new("folio", false), new("number", true), new("color", true), new("class", true), new("wiretype", true) },
        DataTableKind.Terminals => new DataColumn[] { new("strip", false), new("number", true), new("levels", false), new("article", true), new("reserved", true) },
        _ => new DataColumn[] { new("tag", true), new("reference", true), new("type", true), new("cores", false), new("section", false), new("length", true) },
    };

    public static IReadOnlyList<DataRow> Rows(ProjectDocument doc, DataTableKind kind)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var folioName = doc.Folios.ToDictionary(f => f.Id, f => string.IsNullOrWhiteSpace(f.Name) ? f.Number.ToString(CultureInfo.InvariantCulture) : $"{f.Number} {f.Name}");
        string FolioOf(EntityId id) => folioName.GetValueOrDefault(id, "");
        switch (kind)
        {
            case DataTableKind.Components:
                return doc.All<Component>().Select(c =>
                {
                    var syms = doc.SymbolsOf(c.Id).ToList();
                    var folios = string.Join(", ", syms.Select(s => s.FolioId).Distinct().Select(FolioOf).Order(StringComparer.Ordinal));
                    return new DataRow(c.Id, syms.FirstOrDefault()?.Id, new[] { c.Tag, c.FunctionCode, c.ArticleRef ?? "", (c.Attributes.TryGetValue(Description, out var d) ? d ?? "" : ""), folios, syms.Count.ToString(CultureInfo.InvariantCulture) });
                }).OrderBy(r => r.Cells[0], StringComparer.Ordinal).ToList();
            case DataTableKind.Wires:
                return doc.All<Wire>().Select(w => new DataRow(w.Id, w.Id, new[] { FolioOf(w.FolioId), w.Number ?? "", w.Color, w.Class, w.WireType ?? "" }))
                    .OrderBy(r => r.Cells[0], StringComparer.Ordinal).ThenBy(r => r.Cells[1], StringComparer.Ordinal).ToList();
            case DataTableKind.Terminals:
                var strips = doc.All<TerminalStrip>().ToDictionary(s => s.Id, s => s.Tag);
                return doc.All<Terminal>().Select(t => new DataRow(t.Id, t.Levels.Select(l => l.Symbol?.Symbol).FirstOrDefault(id => id is { } s && doc.Contains(s)),
                        new[] { strips.GetValueOrDefault(t.StripId, ""), t.Number, t.Levels.Count.ToString(CultureInfo.InvariantCulture), t.ArticleRef ?? "", t.Reserved ? Yes : "" }))
                    .OrderBy(r => r.Cells[0], StringComparer.Ordinal).ThenBy(r => r.Cells[1], StringComparer.Ordinal).ToList();
            default:
                return doc.All<Cable>().Select(c => new DataRow(c.Id, null, new[]
                    {
                        c.Tag, c.Reference, c.Type, c.CoreCount.ToString(CultureInfo.InvariantCulture), c.CrossSection.ToString(CultureInfo.InvariantCulture), c.Length.ToString(CultureInfo.InvariantCulture),
                    })).OrderBy(r => r.Cells[0], StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>
    /// Donne la valeur <paramref name="value"/> à la colonne <paramref name="column"/> de toutes les lignes <paramref name="ids"/>, en une transaction.
    /// Retourne nul si c'est fait, sinon le motif du refus (rien n'est modifié).
    /// </summary>
    public static string? Apply(ProjectDocument doc, DataTableKind kind, IReadOnlyCollection<EntityId> ids, string column, string value)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(ids);
        value = (value ?? "").Trim();
        if (Columns(kind).FirstOrDefault(c => c.Key == column) is not { Editable: true }) return $"colonne non modifiable : {column}";
        if (ids.Count == 0) return null;
        try
        {
            using var tx = doc.Begin("Modifier dans le tableau");
            foreach (var id in ids.Distinct())
            {
                var before = doc.Get(id) ?? throw new ArgumentException($"élément inconnu : {id}");
                tx.Update(Change(before, column, value));
            }
            tx.Commit();
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            return ex.Message;
        }
    }

    private static Entity Change(Entity e, string column, string v) => (e, column) switch
    {
        (Component c, "function") => c with { FunctionCode = v },
        (Component c, "article") => c with { ArticleRef = v.Length == 0 ? null : v },
        (Component c, Description) => c with { Attributes = v.Length == 0 ? c.Attributes.Without(Description) : c.Attributes.With(Description, v) },
        (Wire w, "number") => w with { Number = v.Length == 0 ? null : v, NumberLocked = v.Length > 0 },
        (Wire w, "color") => w with { Color = v },
        (Wire w, "class") => w with { Class = v },
        (Wire w, "wiretype") => w with { WireType = v.Length == 0 ? null : v },
        (Terminal t, "number") => t with { Number = v, NumberLocked = v.Length > 0 },
        (Terminal t, "article") => t with { ArticleRef = v.Length == 0 ? null : v },
        (Terminal t, "reserved") => t with { Reserved = ParseBool(v) },
        (Cable c, "tag") => c with { Tag = v },
        (Cable c, "reference") => c with { Reference = v },
        (Cable c, "type") => c with { Type = v },
        (Cable c, "length") => c with { Length = ParseLength(v) },
        _ => throw new ArgumentException($"colonne {column} sans objet pour {e.GetType().Name}"),
    };

    private static bool ParseBool(string v) => v.ToLowerInvariant() switch
    {
        "oui" or "yes" or "true" or "1" or "x" or Yes => true,
        "" or "non" or "no" or "false" or "0" => false,
        _ => throw new FormatException($"oui ou non attendu : {v}"),
    };

    /// <summary>Longueur en m : nombre fini ≥ 0, virgule ou point décimal.</summary>
    private static double ParseLength(string v)
    {
        if (!double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || !double.IsFinite(d) || d < 0 || d > 1e6)
            throw new FormatException($"longueur invalide : {v}");
        return d;
    }
}
