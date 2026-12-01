using System.Text;
using System.Text.Json;
using LammeCAD.Domain.Reports;
using LammeCAD.Infrastructure.Export;
using LammeCAD.Infrastructure.Libraries;

namespace LammeCAD.Infrastructure.Reports;

/// <summary>Lecture/écriture des définitions de rapport <c>lammecad-report/1</c> (fichier non fiable : toute erreur → <see cref="LibraryValidationException"/>).</summary>
public static class ReportDefinitionStore
{
    public static ReportDefinition Read(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            if (new FileInfo(path).Length > 4L * ReportJson.MaxInputLength) throw new InvalidDataException("fichier trop volumineux");
            return ReportJson.Parse(File.ReadAllText(path, new UTF8Encoding(false)));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            throw new LibraryValidationException([$"{name} : {ex.Message}"]);
        }
    }

    /// <summary>Écriture atomique ; définition invalide → <see cref="LibraryValidationException"/>, rien n'est écrit.</summary>
    public static void Write(string path, ReportDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Error() is { } e) throw new LibraryValidationException([e]);
        var text = ReportJson.Write(definition);
        TableExport.AtomicWrite(path, tmp => File.WriteAllText(tmp, text, new UTF8Encoding(false)));
    }
}
