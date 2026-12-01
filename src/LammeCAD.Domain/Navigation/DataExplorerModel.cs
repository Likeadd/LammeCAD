using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Potentials;
using LammeCAD.Domain.Reports;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Domain.Navigation;

public enum ExplorerList { Components, Terminals, Cables, Wires, Signals, Io }

/// <summary>
/// Explorateur de données (F-20) : listes d'un même instantané, collectées une fois puis vues (colonnes, tri, filtres, recherche)
/// via <see cref="ReportDefinition"/>. Synchronisation : <see cref="Locate"/> donne, pour une entité, les lignes de chaque vue qui la
/// citent (une ligne cite son objet et ses objets liés : borne → bornier et symboles, fil → âme et câble…). Instantané immuable :
/// reconstruire après chaque ChangeSet.
/// </summary>
public sealed class DataExplorerModel
{
    private readonly ReportContext _ctx;
    private readonly Dictionary<ExplorerList, List<ReportRecord>> _records = new();
    private readonly Dictionary<ExplorerList, ReportTable> _defaults = new();

    private DataExplorerModel(ReportContext ctx, long version) => (_ctx, Version) = (ctx, version);

    /// <summary>Jeton de version de l'instantané (fourni à la construction, non interprété) : l'appelant vérifie que le modèle est à jour.</summary>
    public long Version { get; }

    /// <summary>Modèle d'un instantané ; le contenu généré (<see cref="GeneratedContent"/>) n'apparaît dans aucune liste.</summary>
    public static DataExplorerModel Build(IEnumerable<Entity> entities, ISymbolCatalog symbols, IArticleCatalog? articles = null, PotentialResult? potentials = null,
        long version = 0) =>
        new(new ReportContext(entities, symbols, articles, potentials, null), version);

    public static ReportSource SourceOf(ExplorerList list) => list switch
    {
        ExplorerList.Components => ReportSource.Components,
        ExplorerList.Terminals => ReportSource.Terminals,
        ExplorerList.Cables => ReportSource.Cables,
        ExplorerList.Wires => ReportSource.Wires,
        ExplorerList.Signals => ReportSource.Signals,
        ExplorerList.Io => ReportSource.Io,
        _ => throw new ArgumentOutOfRangeException(nameof(list)),
    };

    /// <summary>Vue par défaut : tous les champs de la source, ordre de la source.</summary>
    public static ReportDefinition DefaultView(ExplorerList list) => new()
    {
        Key = "explorer." + list.ToString().ToLowerInvariant(),
        Title = list.ToString(),
        Source = SourceOf(list),
        Columns = ReportFields.For(SourceOf(list)).Select(f => new ReportColumn(f.Id)).ToValueList(),
    };

    /// <summary>
    /// Vue d'une liste. <paramref name="view"/> nul : <see cref="DefaultView"/> ; sa source doit être celle de la liste et elle doit
    /// être valide (sinon <see cref="ArgumentException"/>). <paramref name="search"/> : mots pliés, tous présents dans une cellule.
    /// </summary>
    public ReportTable View(ExplorerList list, ReportDefinition? view = null, string search = "")
    {
        view ??= DefaultView(list);
        ReportEngine.Validate(view);
        if (view.Source != SourceOf(list)) throw new ArgumentException($"la vue {view.Key} ne porte pas sur {SourceOf(list)}", nameof(view));
        if (!_records.TryGetValue(list, out var recs)) _records[list] = recs = ReportSources.Collect(_ctx, SourceOf(list));
        return ReportEngine.Shape(recs, view, search ?? "", skipBomPreFilters: false);
    }

    /// <summary>Lignes (indices) citant <paramref name="id"/> dans chaque vue par défaut ; listes sans ligne absentes.</summary>
    public IReadOnlyDictionary<ExplorerList, IReadOnlyList<int>> Locate(EntityId id)
    {
        var d = new Dictionary<ExplorerList, IReadOnlyList<int>>();
        foreach (var l in Enum.GetValues<ExplorerList>())
        {
            if (!_defaults.TryGetValue(l, out var t)) _defaults[l] = t = View(l);
            if (t.RowsOf(id) is { Count: > 0 } rows) d[l] = rows;
        }
        return d;
    }
}
