using LammeCAD.Application.Exchange;
using LammeCAD.Domain.Exchange;
using LammeCAD.Domain.Exchange.Dxf;

namespace LammeCAD.Infrastructure.Import;

/// <summary>
/// Lecture bornée d'un fichier DXF (entrée non fiable, spec P15 § 5.3) : taille vérifiée AVANT lecture (<see cref="FileInfo"/>), signatures binaires détectées sur
/// les premiers octets (DXF binaire, format de dessin binaire propriétaire : message de contournement), puis flux borné à <see cref="DxfLimits.MaxFileBytes"/> octets
/// (un fichier qui grossit pendant la lecture est refusé). Aucune écriture, aucune interprétation du contenu.
/// </summary>
public sealed class DxfFileSource : IDxfFileSource
{
    public byte[] Read(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("fichier introuvable", path);
        if (info.Length > DxfLimits.MaxFileBytes) throw TooBig();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var head = new byte[32];
        int n = stream.Read(head, 0, head.Length);
        if (DxfReader.DetectRefusedFormat(head.AsSpan(0, n)) is { } refused) throw new ImportException(refused, 0, "file.dxf.format");
        stream.Position = 0;
        var buffer = new byte[(int)info.Length];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read == 0) break;
            total += read;
        }
        if (total != buffer.Length || stream.ReadByte() != -1) throw new ImportException("fichier modifié pendant la lecture : refusé", 0, "file.changed");
        return buffer;
    }

    private static ImportException TooBig() => new($"fichier de plus de {DxfLimits.MaxFileBytes / (1024 * 1024)} Mio : refusé", 0, "file.too-big");
}
