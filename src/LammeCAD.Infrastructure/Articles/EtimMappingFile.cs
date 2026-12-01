using System.Text;
using System.Text.Json;
using LammeCAD.Domain.Articles;

namespace LammeCAD.Infrastructure.Articles;

/// <summary>Lecture d'une table <c>lammecad-etim-mapping/1</c> (fichier non fiable : taille bornée avant lecture, UTF-8 strict).</summary>
public static class EtimMappingFile
{
    public const string DefaultFileName = "etim-classes-familles.json";

    /// <summary>Fichier absent, trop gros ou invalide → <see cref="InvalidDataException"/> (message nommant le fichier).</summary>
    public static EtimMapping Read(string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            if (new FileInfo(path).Length > 4L * EtimMapping.MaxInputLength) throw new InvalidDataException("fichier trop volumineux");
            return EtimMapping.Parse(File.ReadAllText(path, new UTF8Encoding(false, throwOnInvalidBytes: true)));
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or DecoderFallbackException or InvalidDataException)
        {
            throw new InvalidDataException($"table ETIM « {name} » refusée : {e.Message}", e);
        }
    }
}
