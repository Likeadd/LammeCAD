using LammeCAD.Domain;
using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Symbols;
using LammeCAD.Application.Exchange;

namespace LammeCAD.Application.Articles;

/// <summary>Aperçu d'un retour arrière : articles rétablis / supprimés, ou motifs de refus. Immuable.</summary>
public sealed record CatalogRollbackPreview(CatalogRollbackPlan Plan, long CurrentVersion)
{
    public int Restored => Plan.Upserts.Count;
    public int Deleted => Plan.Deletes.Count;
    public bool IsNoop => !Plan.IsRefused && Restored + Deleted == 0;
}

/// <summary>Aperçu d'un import JSON versionné (compteurs, doublons, erreurs, avertissements de symboles).</summary>
public sealed record CatalogJsonPreview(string FileName, ArticleFile File, bool ObsoleteMissing, CatalogDiffResult Diff,
    ValueList<string> SymbolWarnings, ValueList<Article?> Before, string Currency)
{
    public bool CanApply => !Diff.HasErrors && Diff.Total > 0;
}

/// <summary>
/// Versions du catalogue (ADR-0019 § 1) : liste, aperçu et application d'un retour arrière, aperçu et import JSON versionné.
/// Le catalogue est hors projet et hors annulation du document : aucune transaction du document n'est ouverte.
/// </summary>
public sealed class CatalogVersionService
{
    private readonly Func<IArticleCatalogEditor?> _editor;
    private readonly Func<ISymbolCatalog?> _symbols;

    public CatalogVersionService(Func<IArticleCatalogEditor?> editor, Func<ISymbolCatalog?>? symbols = null)
    {
        _editor = editor;
        _symbols = symbols ?? (() => null);
    }

    private IArticleCatalogEditor Editor => _editor() ?? throw new InvalidOperationException("aucune base d'articles ouverte");

    public IReadOnlyList<CatalogVersion> Versions() => Editor.Versions;

    public bool HistoryUsable => Editor.HistoryUsable;

    /// <summary>Détail des changements d'une version (articles avant/après).</summary>
    public IReadOnlyList<CatalogChange> Changes(long version) => Editor.ChangesOf(version);

    /// <summary>Aperçu du retour à la version <paramref name="target"/> ; n'écrit rien. Historique illisible → plan refusé avec message.</summary>
    public CatalogRollbackPreview PreviewRollback(long target)
    {
        var ed = Editor;
        var versions = ed.Versions;
        long cur = versions.Count == 0 ? 0 : versions[^1].Id;
        if (!ed.HistoryUsable) return new(Refused(target, "l'historique du catalogue est illisible : retour arrière impossible (les articles restent utilisables)"), cur);
        try
        {
            var changes = ed.ChangesAfter(target);
            return new(CatalogRollback.Plan(ed, versions, changes, target), cur);
        }
        catch (CatalogHistoryException ex)
        {
            return new(Refused(target, ex.Message), cur);
        }
    }

    /// <summary>
    /// Applique le retour arrière prévisualisé. Plan refusé ou catalogue en lecture seule → <see cref="InvalidOperationException"/> ;
    /// catalogue modifié depuis l'aperçu → <see cref="StaleCatalogException"/> (rien d'écrit). Plan vide : aucune version (retourne faux).
    /// </summary>
    public bool ApplyRollback(CatalogRollbackPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var ed = Editor;
        if (preview.Plan.IsRefused) throw new InvalidOperationException(preview.Plan.Refusals[0]);
        if (ed.IsReadOnly) throw new InvalidOperationException("la base d'articles est en lecture seule : retour arrière refusé");
        if (preview.IsNoop) return false;
        ed.Rollback(preview.Plan);
        return true;
    }

    /// <summary>Aperçu d'un fichier JSON déjà lu et validé (<see cref="ArticleJson"/>) ; n'écrit rien.</summary>
    public CatalogJsonPreview PreviewJson(string path, ArticleFile file, bool obsoleteMissing)
    {
        ArgumentNullException.ThrowIfNull(file);
        var ed = Editor;
        var diff = CatalogDiff.Compute(ed, file, obsoleteMissing);
        var written = diff.Added.Concat(diff.Changed).Concat(diff.Obsoleted).ToList();
        var warnings = ArticleSymbolCheck.Warnings(diff.Added.Concat(diff.Changed), _symbols());
        var before = written.Select(a => ed.Find(a.Reference)).ToValueList();
        return new CatalogJsonPreview(System.IO.Path.GetFileName(path ?? ""), file, obsoleteMissing, diff, warnings.ToValueList(), before, file.Currency);
    }

    /// <summary>Applique l'aperçu : une version <see cref="CatalogChangeKind.ImportJson"/> ; catalogue modifié depuis l'aperçu → <see cref="StaleCatalogException"/>. Retourne le nombre d'articles écrits.</summary>
    public int ApplyJson(CatalogJsonPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var ed = Editor;
        if (preview.Diff.HasErrors) throw new InvalidOperationException("l'aperçu contient des erreurs : rien à appliquer");
        if (ed.IsReadOnly) throw new InvalidOperationException("la base d'articles est en lecture seule : import refusé");
        var written = preview.Diff.Added.Concat(preview.Diff.Changed).Concat(preview.Diff.Obsoleted).ToList();
        if (written.Count == 0) return 0;
        var label = $"Import JSON ({preview.FileName})";
        ed.UpsertMany(written, preview.Before, new CatalogVersionInfo(CatalogChangeKind.ImportJson, label, preview.FileName), preview.Currency);
        return written.Count;
    }

    /// <summary>Doublons probables du catalogue courant (lecture seule).</summary>
    public IReadOnlyList<DuplicateGroup> Duplicates() => ArticleDuplicates.Find(Editor.All);

    private static CatalogRollbackPlan Refused(long target, string why) =>
        new(target, ValueList<Article>.Empty, ValueList<string>.Empty, ValueList<Article?>.Empty, ValueList.Of(why));
}
