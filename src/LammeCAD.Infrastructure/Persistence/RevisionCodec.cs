using System.IO.Compression;
using LammeCAD.Application.Documents;
using LammeCAD.Application.Revisions;
using LammeCAD.Domain.Entities;
using LammeCAD.Domain.Revisions;

namespace LammeCAD.Infrastructure.Persistence;

/// <summary>
/// Format de stockage <c>lammecad-revision/1</c> (ADR-0011 § 2) : GZip (<c>Optimal</c>) des octets canoniques de
/// <see cref="RevisionPayload.Canonical"/>. Le décodage traite le fichier comme non fiable : taille compressée bornée, décompression en
/// flux arrêtée au-delà de 1 Gio ou d'un rapport décompressé/compressé de 200 (bombe de décompression), empreinte recalculée,
/// JSON strict, contenu validé comme un <c>Load</c>. Tout échec : <see cref="InvalidDataException"/>.
/// </summary>
public static class RevisionCodec
{
    public const long MaxCompressedBytes = 256L * 1024 * 1024;
    public const long MaxDecompressedBytes = 1024L * 1024 * 1024;
    public const int MaxRatio = 200;
    /// <summary>Marge de sortie autorisée avant que le rapport ne soit contrôlé (petites charges très compressibles).</summary>
    private const long RatioSlackBytes = 256 * 1024;

    public static byte[] Compress(byte[] canonical)
    {
        ArgumentNullException.ThrowIfNull(canonical);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(canonical);
        return ms.ToArray();
    }

    /// <summary>Charge utile compressée et son empreinte (SHA-256 des octets canoniques).</summary>
    public static (byte[] Compressed, string Sha256) Encode(IEnumerable<Entity> entities)
    {
        var canonical = RevisionPayload.Canonical(entities);
        return (Compress(canonical), RevisionPayload.Sha256Hex(canonical));
    }

    /// <summary>Décompression bornée. Le rapport est contrôlé en continu : une bombe est arrêtée après quelques Mo de sortie.</summary>
    public static byte[] Decompress(byte[] compressed, long maxOutput = MaxDecompressedBytes)
    {
        ArgumentNullException.ThrowIfNull(compressed);
        if (compressed.LongLength > MaxCompressedBytes) throw new InvalidDataException("charge utile compressée de plus de 256 Mio");
        using var input = new MemoryStream(compressed, writable: false);
        using var output = new MemoryStream();
        try
        {
            using var gz = new GZipStream(input, CompressionMode.Decompress);
            var buffer = new byte[64 * 1024];
            int n;
            while ((n = gz.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, n);
                if (output.Length > maxOutput)
                    throw maxOutput >= MaxDecompressedBytes ? new InvalidDataException("charge utile décompressée de plus de 1 Gio (bombe de décompression)") : new DecompressionBudgetException();
                // octets d'entrée consommés (le décompresseur lit par blocs) : borne le rapport en continu
                if (output.Length > RatioSlackBytes + (long)MaxRatio * input.Position)
                    throw new InvalidDataException($"rapport de décompression supérieur à {MaxRatio} (bombe de décompression)");
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or EndOfStreamException or InvalidOperationException)
        {
            if (ex is InvalidDataException) throw;
            throw new InvalidDataException($"charge utile illisible : {ex.Message}", ex);
        }
        return output.ToArray();
    }

    /// <summary>Vérifie sans analyser le JSON : décompression bornée puis empreinte. Rend les octets canoniques.</summary>
    public static byte[] DecodeVerified(byte[] compressed, string expectedSha256, long maxOutput = MaxDecompressedBytes)
    {
        var canonical = Decompress(compressed, maxOutput);
        if (!string.Equals(RevisionPayload.Sha256Hex(canonical), expectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("empreinte de la charge utile incorrecte");
        return canonical;
    }

    /// <summary>Décodage complet : bornes, empreinte, JSON strict, puis validation du contenu comme un chargement (document non touché).</summary>
    public static List<Entity> Decode(byte[] compressed, string expectedSha256)
    {
        var entities = RevisionPayload.Parse(DecodeVerified(compressed, expectedSha256), ProjectStore.MaxEntityJsonBytes);
        ProjectDocument.ValidateWhole(entities);
        return entities;
    }
}

/// <summary>Budget global de décompression épuisé (la vérification est reportée à l'emploi) : pas une corruption.</summary>
internal sealed class DecompressionBudgetException : Exception
{
    public DecompressionBudgetException() : base("budget de décompression épuisé") { }
}

/// <summary>Ligne de la table <c>revisions</c>, telle que stockée (conservée telle quelle tant que la révision n'est pas modifiée).</summary>
internal sealed record RevisionRow(string Id, string Name, string Note, string CreatedUtc, string Author, long EntityCount, string Sha256, byte[] Payload);

/// <summary>Contenu d'une révision enregistrée : décodé à la demande (le résultat n'est pas conservé).</summary>
internal sealed class StoredRevisionContent : IRevisionContent
{
    public StoredRevisionContent(RevisionRow row, string? corruption)
    {
        Row = row;
        Corruption = corruption;
    }

    public RevisionRow Row { get; }
    public string? Corruption { get; }

    public IReadOnlyList<Entity> Load()
    {
        if (Corruption != null) throw new InvalidDataException($"révision corrompue : {Corruption}");
        var entities = RevisionCodec.Decode(Row.Payload, Row.Sha256);
        // métadonnée affichée recoupée avec le contenu : un nombre d'entités falsifié rend la révision inutilisable
        if (entities.Count != Row.EntityCount) throw new InvalidDataException($"nombre d'entités incohérent ({Row.EntityCount} annoncées, {entities.Count} lues)");
        return entities;
    }
}
