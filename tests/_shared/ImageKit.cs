namespace LammeCAD.TestSupport;

/// <summary>Octets d'image minimaux pour les tests : en-têtes PNG/JPEG valides pour <c>ImageFormats.Inspect</c> (non décodables par un moteur de rendu).</summary>
internal static class ImageKit
{
    /// <summary>33 octets : signature, IHDR (largeur, hauteur, 8 bits RVB) et CRC factice.</summary>
    public static byte[] PngHeader(long width, long height)
    {
        var b = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 };
        foreach (var v in new[] { width, height }) { b.Add((byte)(v >> 24)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 8)); b.Add((byte)v); }
        b.AddRange(new byte[] { 8, 2, 0, 0, 0, 0, 0, 0, 0 });
        return b.ToArray();
    }

    /// <summary>JPEG minimal : SOI + SOF0 (3 composantes).</summary>
    public static byte[] JpegHeader(int width, int height) => new byte[]
    {
        0xFF, 0xD8, 0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width,
        0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01,
    };

    /// <summary>
    /// Contenu binaire d'une image SEE inventé (structure de <c>SeeImageBlob</c>) : longueur et octets de l'image, longueur et nom UTF-16,
    /// quatre réels du cadre, puis <paramref name="tail"/> octets ignorés.
    /// </summary>
    public static byte[] SeeImage(byte[] image, string name, float x1, float y1, float x2, float y2, int tail = 14)
    {
        var n = System.Text.Encoding.Unicode.GetBytes(name);
        var b = new byte[4 + image.Length + 4 + n.Length + 16 + tail];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)image.Length);
        image.CopyTo(b, 4);
        int at = 4 + image.Length;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), (uint)n.Length);
        n.CopyTo(b, at + 4);
        at += 4 + n.Length;
        foreach (var v in new[] { x1, y1, x2, y2 }) { System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at), v); at += 4; }
        return b;
    }
}
