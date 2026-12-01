namespace LammeCAD.Domain.Entities;

/// <summary>
/// Image embarquée dans le projet (logo de cartouche) : octets PNG ou JPEG, jamais un chemin. Les dimensions sont celles lues dans l'en-tête
/// par <see cref="ImageFormats"/> (jamais prises sur parole). Égalité structurelle (les octets sont comparés).
/// </summary>
public sealed record ImageAsset : Entity
{
    public string Name { get; init; } = "";
    /// <summary><c>image/png</c> ou <c>image/jpeg</c>.</summary>
    public string MediaType { get; init; } = "";
    public byte[] Data { get; init; } = Array.Empty<byte>();
    public int PixelWidth { get; init; }
    public int PixelHeight { get; init; }

    public bool Equals(ImageAsset? o) =>
        o != null && Id == o.Id && Name == o.Name && MediaType == o.MediaType && PixelWidth == o.PixelWidth && PixelHeight == o.PixelHeight
        && Data.AsSpan().SequenceEqual(o.Data);

    public override int GetHashCode() => HashCode.Combine(Id, Name, MediaType, PixelWidth, PixelHeight, Data.Length);
}
