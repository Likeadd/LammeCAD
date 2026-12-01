namespace LammeCAD.Domain.Entities;

/// <summary>
/// Contrôle d'une image non fiable (logo) sans décodeur : signature, dimensions lues dans l'en-tête, taille bornée.
/// Seuls PNG et JPEG (SOF baseline/progressif) sont acceptés ; tout autre contenu est refusé avec un motif.
/// </summary>
public static class ImageFormats
{
    public const int MaxBytes = 2 * 1024 * 1024, MaxSide = 8192, MaxPixels = 40_000_000;
    public const string Png = "image/png", Jpeg = "image/jpeg";

    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] IhdrType = { 0x49, 0x48, 0x44, 0x52 };

    public readonly record struct Info(string MediaType, int Width, int Height);

    private static Result<Info, string> Fail(string m) => Result<Info, string>.Fail(m);

    /// <summary>Format et dimensions, ou motif de refus. Jamais d'exception.</summary>
    public static Result<Info, string> Inspect(ReadOnlySpan<byte> d)
    {
        if (d.Length == 0) return Fail("image vide");
        if (d.Length > MaxBytes) return Fail($"image trop volumineuse ({d.Length} octets > {MaxBytes})");
        Info info;
        if (d.Length >= 8 && d[..8].SequenceEqual(PngSignature))
        {
            // IHDR : longueur 13, type « IHDR », largeur et hauteur sur 4 octets big-endian
            if (d.Length < 33 || d[8] != 0 || d[9] != 0 || d[10] != 0 || d[11] != 13 || !d.Slice(12, 4).SequenceEqual(IhdrType)) return Fail("PNG illisible : en-tête IHDR absent");
            long w = ((long)d[16] << 24) | ((long)d[17] << 16) | ((long)d[18] << 8) | d[19];
            long h = ((long)d[20] << 24) | ((long)d[21] << 16) | ((long)d[22] << 8) | d[23];
            if (w > MaxSide || h > MaxSide) return Fail($"dimensions hors bornes ({w} × {h}, maximum {MaxSide})");
            info = new Info(Png, (int)w, (int)h);
        }
        else if (d.Length >= 4 && d[0] == 0xFF && d[1] == 0xD8)
        {
            var j = ScanJpeg(d);
            if (!j.IsOk) return j;
            info = j.Value;
        }
        else return Fail("format d'image non pris en charge (PNG ou JPEG attendu)");
        if (info.Width < 1 || info.Height < 1) return Fail("dimensions nulles");
        if (info.Width > MaxSide || info.Height > MaxSide) return Fail($"dimensions hors bornes ({info.Width} × {info.Height}, maximum {MaxSide})");
        if ((long)info.Width * info.Height > MaxPixels) return Fail("trop de pixels");
        return Result<Info, string>.Ok(info);
    }

    /// <summary>
    /// Dimensions lues dans le premier segment SOF. Aucune borne sur le nombre de segments (EXIF/XMP/ICC découpés en dizaines de segments APPn
    /// sont valides) : la borne est le nombre d'octets parcourus (≤ <see cref="MaxBytes"/>, vérifié avant), chaque pas avançant d'au moins un octet.
    /// </summary>
    private static Result<Info, string> ScanJpeg(ReadOnlySpan<byte> d)
    {
        int p = 2;
        int end = Math.Min(d.Length, MaxBytes);
        while (true)
        {
            if (p + 4 > end) return Fail("JPEG illisible : fin des données avant l'en-tête de dimensions (SOF)");
            if (d[p] != 0xFF) return Fail("JPEG illisible : marqueur attendu");
            int m = d[p + 1];
            if (m == 0xFF) { p++; continue; }
            if (m is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { p += 2; continue; }
            if (m is 0xD9 or 0xDA) return Fail("JPEG illisible : aucun en-tête de dimensions (SOF) avant les données d'image");
            int len = (d[p + 2] << 8) | d[p + 3];
            if (len < 2 || p + 2 + len > end) return Fail("JPEG illisible : segment tronqué");
            if (m is >= 0xC0 and <= 0xCF && m is not (0xC4 or 0xC8 or 0xCC))
            {
                if (len < 8) return Fail("JPEG illisible : segment SOF trop court");
                int h = (d[p + 5] << 8) | d[p + 6], w = (d[p + 7] << 8) | d[p + 8];
                return Result<Info, string>.Ok(new Info(Jpeg, w, h));
            }
            p += 2 + len;
        }
    }

    /// <summary>Règles d'une entité image (fichier ou édition) : nom, format déclaré = format réel, dimensions déclarées = dimensions lues. Nul = valide.</summary>
    public static string? Check(ImageAsset a)
    {
        if (a.Name == null || a.Name.Length > 128 || a.Name.Any(char.IsControl)) return "nom d'image : 128 caractères au plus, sans caractère de contrôle";
        if (a.Data == null) return "image sans données";
        var r = Inspect(a.Data);
        if (!r.IsOk) return r.Error;
        var i = r.Value;
        if (a.MediaType != i.MediaType) return "type d'image déclaré différent du contenu";
        if (a.PixelWidth != i.Width || a.PixelHeight != i.Height) return "dimensions déclarées différentes de celles de l'image";
        return null;
    }

    /// <summary>Crée l'entité depuis des octets non fiables ; refus = motif.</summary>
    public static Result<ImageAsset, string> Create(byte[] data, string name)
    {
        ArgumentNullException.ThrowIfNull(data);
        var r = Inspect(data);
        if (!r.IsOk) return Result<ImageAsset, string>.Fail(r.Error!);
        name = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length > 128) name = name[..(char.IsHighSurrogate(name[127]) ? 127 : 128)];   // jamais une moitié de paire de substitution
        return Result<ImageAsset, string>.Ok(new ImageAsset
        {
            Id = EntityId.New(), Name = name, MediaType = r.Value.MediaType, Data = (byte[])data.Clone(), PixelWidth = r.Value.Width, PixelHeight = r.Value.Height,
        });
    }
}
