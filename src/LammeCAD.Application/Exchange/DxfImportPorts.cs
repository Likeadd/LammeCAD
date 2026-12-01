namespace LammeCAD.Application.Exchange;

/// <summary>
/// Lecture d'un fichier DXF (Infrastructure) : taille vérifiée AVANT lecture, lecture bornée, signatures binaires refusées (DXF binaire, format de dessin binaire propriétaire).
/// Défaut → <see cref="LammeCAD.Domain.Exchange.ImportException"/> (message en français) ; rien n'est écrit.
/// </summary>
public interface IDxfFileSource
{
    /// <summary>Octets du fichier (au plus <see cref="LammeCAD.Domain.Exchange.Dxf.DxfLimits.MaxFileBytes"/>).</summary>
    byte[] Read(string path);
}
