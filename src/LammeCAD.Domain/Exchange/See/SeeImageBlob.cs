using System.Buffers.Binary;
using System.Text;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Exchange.See;

/// <summary>Image posée sur un folio SEE (objet graphique de type 16) : octets de l'image, nom de fichier d'origine, cadre de placement (unités du folio ou du plan).</summary>
public sealed record SeeImage(long Id, long SheetId, string Name, byte[] Data, double X1, double Y1, double X2, double Y2);

/// <summary>Plan d'implantation SEE : le rectangle du plan (unités du plan) est dessiné dans le rectangle du folio (mm).</summary>
public sealed record SeePlan(long SheetId, double PlanMinX, double PlanMinY, double PlanMaxX, double PlanMaxY, double SheetMinX, double SheetMinY, double SheetMaxX, double SheetMaxY)
{
    /// <summary>Point du plan converti en point du folio ; nul si le plan est dégénéré.</summary>
    public (double X, double Y)? ToSheet(double x, double y)
    {
        double pw = PlanMaxX - PlanMinX, ph = PlanMaxY - PlanMinY;
        if (!(pw > 0 && ph > 0 && SheetMaxX > SheetMinX && SheetMaxY > SheetMinY)) return null;
        return (SheetMinX + ((x - PlanMinX) * (SheetMaxX - SheetMinX) / pw), SheetMinY + ((y - PlanMinY) * (SheetMaxY - SheetMinY) / ph));
    }
}

/// <summary>
/// Lecture du contenu binaire d'une image SEE (entrée non fiable, jamais d'exception). Structure relevée sur un seul projet (version 5250000) :
/// longueur de l'image (uint32), octets de l'image, longueur du nom en octets (uint32), nom UTF-16, puis quatre réels simple précision
/// (deux coins du cadre de placement) ; la suite est ignorée. À VALIDER sur d'autres projets.
/// </summary>
public static class SeeImageBlob
{
    /// <summary>Nom de fichier lu au plus (caractères).</summary>
    public const int MaxName = 260;

    public static SeeImage? Parse(long id, long sheetId, byte[]? blob)
    {
        if (blob == null || blob.Length < 8) return null;
        var span = blob.AsSpan();
        uint n = BinaryPrimitives.ReadUInt32LittleEndian(span);
        if (n == 0 || n > ImageFormats.MaxBytes || n > blob.Length - 8L) return null;
        int at = 4 + (int)n;
        uint k = BinaryPrimitives.ReadUInt32LittleEndian(span[at..]);
        at += 4;
        if (k > MaxName * 2 || k % 2 != 0 || k > blob.Length - at - 16L) return null;   // calcul signé : jamais de débordement
        var name = Encoding.Unicode.GetString(span.Slice(at, (int)k));
        at += (int)k;
        var r = new double[4];
        for (int i = 0; i < 4; i++)
        {
            r[i] = BinaryPrimitives.ReadSingleLittleEndian(span[(at + (4 * i))..]);
            if (!double.IsFinite(r[i]) || Math.Abs(r[i]) > 100_000) return null;
        }
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return new SeeImage(id, sheetId, name, span.Slice(4, (int)n).ToArray(), r[0], r[1], r[2], r[3]);
    }
}
