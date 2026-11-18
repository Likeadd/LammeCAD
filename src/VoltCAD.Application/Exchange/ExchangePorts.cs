using VoltCAD.Domain.Articles;
using VoltCAD.Domain.Exchange;
using VoltCAD.Domain.Reports;

namespace VoltCAD.Application.Exchange;

/// <summary>Lecture d'un fichier tabulaire (Infrastructure) : défaut de conteneur → <see cref="ImportException"/>.</summary>
public interface ITabularFileReader
{
    TabularTable Read(string path, TabularReadOptions? options = null);
    /// <summary>Feuilles d'un classeur (vide pour un CSV).</summary>
    IReadOnlyList<string> Sheets(string path);
}

/// <summary>Catalogue d'articles modifiable (fichier <c>.vlib</c>) : une transaction, péremption contrôlée, sauvegarde avant écriture.</summary>
public interface IArticleCatalogEditor : IArticleCatalog
{
    bool IsReadOnly { get; }
    /// <summary>Écrit <paramref name="articles"/> en une transaction ; <paramref name="before"/> = états attendus (nul : article absent). Péremption → <see cref="StaleCatalogException"/>, rien d'écrit.</summary>
    void UpsertMany(IReadOnlyList<Article> articles, IReadOnlyList<Article?> before);
}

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
