using LammeCAD.Domain.Articles;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Reports;

namespace LammeCAD.Application.Exchange;

/// <summary>Lecture d'un fichier tabulaire (Infrastructure) : défaut de conteneur → <see cref="ImportException"/>.</summary>
public interface ITabularFileReader
{
    TabularTable Read(string path, TabularReadOptions? options = null);
    /// <summary>Feuilles d'un classeur (vide pour un CSV).</summary>
    IReadOnlyList<string> Sheets(string path);
}

/// <summary>
/// Catalogue d'articles modifiable (fichier <c>.vlib</c>) : une transaction, péremption contrôlée, sauvegarde avant écriture, journal de versions
/// (ADR-0019 § 1) écrit dans la MÊME transaction que les articles.
/// </summary>
public interface IArticleCatalogEditor : IArticleCatalog
{
    bool IsReadOnly { get; }
    /// <summary>Écrit <paramref name="articles"/> en une transaction ; <paramref name="before"/> = états attendus (nul : article absent). Péremption → <see cref="StaleCatalogException"/>, rien d'écrit.</summary>
    void UpsertMany(IReadOnlyList<Article> articles, IReadOnlyList<Article?> before, CatalogVersionInfo info, string currency = "");
    /// <summary>Surcharge historique : version de nature <see cref="CatalogChangeKind.ImportTable"/>.</summary>
    void UpsertMany(IReadOnlyList<Article> articles, IReadOnlyList<Article?> before) =>
        UpsertMany(articles, before, new CatalogVersionInfo(CatalogChangeKind.ImportTable, "Import de tableur"));
    /// <summary>Versions conservées (≤ <see cref="CatalogRollback.MaxVersions"/>), de la plus ancienne à la plus récente.</summary>
    IReadOnlyList<CatalogVersion> Versions { get; }
    /// <summary>Faux si l'historique est illisible : le catalogue reste utilisable mais tout retour arrière est refusé.</summary>
    bool HistoryUsable { get; }
    /// <summary>Changements des versions strictement postérieures à <paramref name="target"/>. Historique illisible → <see cref="CatalogHistoryException"/>.</summary>
    IReadOnlyList<CatalogChange> ChangesAfter(long target);
    /// <summary>Changements d'UNE version (détail). Historique illisible → <see cref="CatalogHistoryException"/>.</summary>
    IReadOnlyList<CatalogChange> ChangesOf(long version);
    /// <summary>Applique un plan de retour arrière : état attendu contrôlé dans la transaction (<see cref="StaleCatalogException"/>), écrit une version <see cref="CatalogChangeKind.Rollback"/>.</summary>
    void Rollback(CatalogRollbackPlan plan);
}

/// <summary>L'historique du catalogue est illisible (ligne corrompue, numéros incohérents).</summary>
public sealed class CatalogHistoryException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>Le catalogue a changé depuis l'aperçu d'import : rien n'a été écrit, il faut recalculer.</summary>
public sealed class StaleCatalogException : InvalidOperationException
{
    public StaleCatalogException(string reference)
        : base($"Le catalogue d'articles a changé depuis l'aperçu (article « {reference} ») : recalculez l'aperçu avant d'appliquer.")
    {
        Reference = reference;
    }

    public string Reference { get; }
}

public enum ListFormat { Xlsx, Csv }

/// <summary>Écriture des listes (Excel : un classeur multi-feuilles ; CSV : un fichier par nature).</summary>
public interface IListExporter
{
    /// <summary>Retourne les fichiers écrits. Écriture atomique ; fichier existant non remplacé sans <paramref name="overwrite"/> (<see cref="IOException"/>).</summary>
    IReadOnlyList<string> Write(string path, IReadOnlyList<ReportTable> tables, ListFormat format, bool overwrite);
}

/// <summary>Écriture atomique : fichier temporaire puis remplacement ; jamais de fichier partiel.</summary>
public interface IAtomicFileWriter
{
    bool Exists(string path);
    /// <summary>Écrit via <paramref name="write"/> ; <paramref name="overwrite"/> faux et fichier existant → <see cref="IOException"/>. L'exception de <paramref name="write"/> laisse la cible intacte.</summary>
    void Write(string path, Action<Stream> write, bool overwrite);
}
