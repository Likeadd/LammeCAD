using LammeCAD.Domain.Drawing;
using LammeCAD.Domain.Printing;

namespace LammeCAD.Application.Exchange;

/// <summary>Écriture d'un folio en DXF R12, ou en DWG selon l'extension du chemin (Infrastructure). Fichier existant non remplacé sans <c>overwrite</c>.</summary>
public interface IDxfWriter
{
    DxfReport WriteFile(FolioDrawing drawing, string path, DxfOptions options, bool overwrite);
}

/// <summary>Métadonnées PDF ; les dates sont fournies par l'appelant (<see cref="TimeProvider"/>), jamais lues par le Rendering.</summary>
public sealed record PdfMetadata(string Title, string Creator, DateTimeOffset Created, string Author = "", string Subject = "");

/// <summary>Écriture vectorielle d'un lot de pages dans un flux fourni (Rendering). Annulation entre les pages.</summary>
public interface IFolioPdfWriter
{
    void Write(Stream stream, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata metadata, CancellationToken cancel, bool monochrome = false);

    /// <summary>Avec signets, liens et/ou PDF/A ; par défaut, ignore la navigation (écrivains qui ne la gèrent pas).</summary>
    void Write(Stream stream, IReadOnlyList<(FolioDrawing Drawing, PrintPage Page)> pages, PdfMetadata metadata, CancellationToken cancel, bool monochrome, PdfNavigation navigation) =>
        Write(stream, pages, metadata, cancel, monochrome);
}
