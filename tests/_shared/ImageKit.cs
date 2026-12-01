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
}
