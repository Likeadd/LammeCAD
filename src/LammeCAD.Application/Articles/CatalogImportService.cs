using LammeCAD.Application.Exchange;
using LammeCAD.Domain.Articles;

namespace LammeCAD.Application.Articles;

/// <summary>
/// Aperçu d'un import de catalogue fabricant : articles lus (<see cref="Incoming"/>), lignes refusées à la lecture, avertissements de lecture et
/// <see cref="Plan"/> de fusion (rapport : ajoutés, mis à jour, inchangés, ignorés avec raison). Immuable ; <see cref="CatalogImportService.Replan"/> change la règle.
/// </summary>
public sealed record CatalogImportPreview(string Source, IReadOnlyList<Article> Incoming, IReadOnlyList<MergeLine> Rejected, IReadOnlyList<string> Warnings, CatalogMergePlan Plan)
{
    public bool CanApply => Plan.HasWork;
}

/// <summary>
/// Import de catalogues fabricants (BMEcat, tableurs) dans la base d'articles : aperçu sans écriture, puis UNE transaction du catalogue
/// (<see cref="IArticleCatalogEditor.UpsertMany(IReadOnlyList{Article}, IReadOnlyList{Article?}, CatalogVersionInfo, string)"/>) qui sauvegarde le fichier avant écriture
/// et journalise une version : l'import est annulable par « Revenir à une version du catalogue » (le catalogue est hors historique d'annulation du projet).
/// Catalogue modifié depuis l'aperçu → <see cref="StaleCatalogException"/>, rien n'est écrit.
/// </summary>
public sealed class CatalogImportService
{
    private readonly Func<IArticleCatalogEditor?> _editor;

    public CatalogImportService(Func<IArticleCatalogEditor?> editor) => _editor = editor;

    private IArticleCatalogEditor Editor => _editor() ?? throw new InvalidOperationException("aucune base d'articles ouverte");

    public CatalogImportPreview Preview(string source, IReadOnlyList<Article> incoming, IReadOnlyList<MergeLine> rejected, IReadOnlyList<string> warnings, CatalogMergeMode mode)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(rejected);
        ArgumentNullException.ThrowIfNull(warnings);
        return new(Path.GetFileName(source ?? ""), incoming, rejected, warnings, CatalogMerge.Plan(incoming, Editor, mode, rejected));
    }

    /// <summary>Même lot, autre règle de fusion, catalogue relu.</summary>
    public CatalogImportPreview Replan(CatalogImportPreview preview, CatalogMergeMode mode) =>
        preview with { Plan = CatalogMerge.Plan(preview.Incoming, Editor, mode, preview.Rejected) };

    /// <summary>Écrit le plan en une transaction (version <see cref="CatalogChangeKind.ImportTable"/>) ; retourne le nombre d'articles écrits.</summary>
    public int Apply(CatalogImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var ed = Editor;
        if (!preview.CanApply) return 0;
        if (ed.IsReadOnly) throw new InvalidOperationException("la base d'articles est en lecture seule");
        var plan = preview.Plan;
        var label = $"Import de catalogue fabricant ({Mode(plan.Mode)} : {plan.Added} ajouté(s), {plan.Updated} mis à jour)";
        ed.UpsertMany(plan.Upserts, plan.Before, new CatalogVersionInfo(CatalogChangeKind.ImportTable, label, preview.Source));
        return plan.Upserts.Count;
    }

    private static string Mode(CatalogMergeMode m) => m switch
    {
        CatalogMergeMode.AddOnly => "ajouter seulement",
        CatalogMergeMode.Update => "mettre à jour",
        _ => "remplacer",
    };
}
