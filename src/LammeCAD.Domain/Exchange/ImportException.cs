namespace LammeCAD.Domain.Exchange;

/// <summary>Fichier refusé en bloc (taille, format, contenu hostile, encodage illisible). <see cref="Line"/> : ligne fautive, 0 si sans objet ; <see cref="Code"/> : code <c>file.*</c>. Message en français ; rien n'est écrit.</summary>
public sealed class ImportException : Exception
{
    public ImportException(string message, int line = 0, string code = "file.invalid")
        : base(line > 0 ? $"ligne {line} : {message}" : message)
    {
        Line = line;
        Code = code;
    }

    public int Line { get; }
    public string Code { get; }
}

/// <summary>Forçage de l'utilisateur dans l'aperçu : feuille, encodage (<c>utf-8</c>, <c>utf-16le</c>, <c>utf-16be</c>, <c>windows-1252</c>), séparateur.</summary>
public sealed record TabularReadOptions(string? Sheet = null, string? Encoding = null, char? Delimiter = null);
