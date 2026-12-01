using LammeCAD.Application.Documents;
using LammeCAD.Application.Reports;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Symbols;

namespace LammeCAD.Application.Exchange;

/// <summary>
/// Aperçu d'import : la table lue (gardée en mémoire : le fichier n'est lu qu'une fois), les options et le plan correspondant, avec la révision
/// du document sur laquelle il a été calculé. Immuable ; <see cref="ImportService.Replan"/> en produit un nouveau sur la même table.
/// </summary>
public sealed record ImportPreview(string Path, TabularTable Table, ImportOptions Options, ImportPlan Plan, int DocumentRevision, IReadOnlyList<string> Sheets)
{
    public string FileName => System.IO.Path.GetFileName(Path);
    /// <summary>Nom du profil de correspondance appliqué (journal de version du catalogue) ; vide : aucun.</summary>
    public string Profile { get; init; } = "";
}

/// <summary>Résultat d'une application : nombres d'entités ajoutées, modifiées, supprimées ; articles écrits.</summary>
public sealed record ImportResult(int Added, int Updated, int Removed, int Articles);

/// <summary>
/// Import de listes (F-14, ADR-0012 § 2) : <see cref="Preview"/> lit le fichier UNE fois et planifie, sans aucune écriture ;
/// <see cref="Replan"/> replanifie sur la même table ; <see cref="Apply"/> applique EXACTEMENT ce qui a été prévisualisé en UNE transaction
/// (une étape d'annulation) ; aperçu périmé (document modifié) → <see cref="StalePlanException"/>. Articles : une transaction du catalogue,
/// hors historique d'annulation (le catalogue vit hors du projet).
/// </summary>
public sealed class ImportService
{
    private readonly ProjectDocument _doc;
    private readonly ITabularFileReader _reader;
    private readonly ISymbolCatalog _symbols;
    private readonly Func<IArticleCatalog?> _articles;
    private readonly Func<IArticleCatalogEditor?> _editor;

    public ImportService(ProjectDocument doc, ITabularFileReader reader, ISymbolCatalog symbols, Func<IArticleCatalog?>? articles = null, Func<IArticleCatalogEditor?>? editor = null)
    {
        _doc = doc; _reader = reader; _symbols = symbols; _articles = articles ?? (() => null); _editor = editor ?? (() => null);
    }

    /// <summary>Lit <paramref name="path"/> et planifie. Fichier refusé → <see cref="ImportException"/> ; le document et le catalogue ne changent pas.</summary>
    public ImportPreview Preview(string path, ImportOptions o, TabularReadOptions? read = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(o);
        var sheets = _reader.Sheets(path);
        read ??= new TabularReadOptions();
        if (read.Sheet == null && sheets.Count > 0)
        {
            var wanted = ExchangeSchema.SheetName(o.Kind);
            var hit = sheets.FirstOrDefault(s => string.Equals(s, wanted, StringComparison.OrdinalIgnoreCase));
            if (hit != null) read = read with { Sheet = hit };
        }
        var table = _reader.Read(path, read);
        if (o.Seed == Guid.Empty) o = o with { Seed = Guid.NewGuid() };
        return Plan(path, table, o, sheets);
    }

    /// <summary>Nouveau plan sur la MÊME table (colonnes, mode, politique, nature) : le fichier n'est pas relu ; la graine est conservée.</summary>
    public ImportPreview Replan(ImportPreview preview, ImportOptions o)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(o);
        if (o.Seed == Guid.Empty) o = o with { Seed = preview.Options.Seed };
        return Plan(preview.Path, preview.Table, o, preview.Sheets) with { Profile = preview.Profile };
    }

    private ImportPreview Plan(string path, TabularTable table, ImportOptions o, IReadOnlyList<string> sheets)
    {
        if (_doc.InTransaction) throw new InvalidOperationException("transaction en cours : import impossible");
        var plan = o.Kind == ExchangeKind.Articles
            ? ImportPlanner.PlanArticles(table, o, _articles() ?? throw new InvalidOperationException("aucune base d'articles ouverte"), _symbols)
            : ImportPlanner.Plan(table, o, _doc.Entities.ToList(), _articles(), _symbols);
        return new ImportPreview(path, table, o, plan, _doc.Revision, sheets);
    }

    /// <summary>
    /// Applique le plan de l'aperçu. Refus : plan inapplicable (<see cref="ImportPlan.CanApply"/>) → <see cref="InvalidOperationException"/> ;
    /// document modifié depuis l'aperçu → <see cref="StalePlanException"/> (rien d'écrit) ; articles : catalogue en lecture seule ou modifié → refus.
    /// </summary>
    public ImportResult Apply(ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var plan = preview.Plan;
        if (!plan.CanApply) throw new InvalidOperationException("l'aperçu contient des erreurs ou aucun changement : rien à appliquer");
        if (plan.Kind == ExchangeKind.Articles) return ApplyArticles(preview);

        if (_doc.InTransaction) throw new InvalidOperationException("transaction en cours : import impossible");
        if (_doc.Revision != preview.DocumentRevision) throw new StalePlanException(plan.Updated.Count + plan.Added.Count + plan.Removed.Count);
        if (plan.Stale(_doc.Entities) is { Count: > 0 } stale) throw new StalePlanException(stale.Count);

        int n = plan.Rows.Count(r => r.Action is RowAction.Create or RowAction.Update);
        using var tx = _doc.Begin($"Importer {n} {Nature(plan.Kind, n)} ({preview.FileName})");
        // parents avant enfants : bornier, câble, équipement d'abord ; puis bornes et âmes
        foreach (var e in plan.Added.OrderBy(e => e is Terminal or CableCore ? 1 : 0).ThenBy(e => e.Id.Value)) tx.Add(e);
        foreach (var u in plan.Updated) tx.Update(u.After);
        foreach (var r in plan.Removed) tx.Remove(r.Id);
        tx.Commit();
        return new ImportResult(plan.Added.Count, plan.Updated.Count, plan.Removed.Count, 0);
    }

    private ImportResult ApplyArticles(ImportPreview preview)
    {
        var plan = preview.Plan;
        var editor = _editor() ?? throw new InvalidOperationException("aucune base d'articles ouverte");
        if (editor.IsReadOnly) throw new InvalidOperationException("la base d'articles est en lecture seule : import refusé");
        var file = System.IO.Path.GetFileName(preview.Path);
        var rows = plan.Rows.Count(r => r.Action is RowAction.Create or RowAction.Update);
        var label = $"Import de {rows} ligne(s) de tableur ({file})";
        editor.UpsertMany(plan.ArticleUpserts, plan.ArticleBefore, new CatalogVersionInfo(CatalogChangeKind.ImportTable, label, file, preview.Profile));
        return new ImportResult(0, 0, 0, plan.ArticleUpserts.Count);
    }

    private static string Nature(ExchangeKind k, int n) => k switch
    {
        ExchangeKind.Components => n > 1 ? "équipements" : "équipement",
        ExchangeKind.Terminals => n > 1 ? "bornes" : "borne",
        ExchangeKind.Cables => n > 1 ? "câbles" : "câble",
        _ => n > 1 ? "articles" : "article",
    };
}
