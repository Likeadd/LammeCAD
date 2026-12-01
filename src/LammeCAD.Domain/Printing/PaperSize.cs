namespace LammeCAD.Domain.Printing;

public enum PaperKind { FolioSize, A4, A3, A2, A1, A0, Letter, Legal, Tabloid, Custom }

public enum PaperOrientation { Auto, Portrait, Landscape }

public enum ScaleMode { Fit, FitReduceOnly, Fixed }

/// <summary>Marges (mm) : chacune dans [0, 50].</summary>
public sealed record Margins(double Top, double Right, double Bottom, double Left)
{
    public const double Max = 50;
    public static Margins Uniform(double v) => new(v, v, v, v);
    public static Margins Default { get; } = Uniform(10);
    public bool IsValid => new[] { Top, Right, Bottom, Left }.All(v => double.IsFinite(v) && v >= 0 && v <= Max);
}

/// <summary>Formats de papier (mm, portrait) : ISO 216 (A0–A4), ANSI/ASME Y14.1 (Letter, Legal, Tabloid).</summary>
public static class PaperSize
{
    public const double CustomMin = 50, CustomMax = 5080;

    /// <summary>Dimensions portrait ; <see cref="PaperKind.FolioSize"/> et <see cref="PaperKind.Custom"/> : (0, 0) (fournies par l'appelant).</summary>
    public static (double Width, double Height) Of(PaperKind k) => k switch
    {
        PaperKind.A4 => (210, 297),
        PaperKind.A3 => (297, 420),
        PaperKind.A2 => (420, 594),
        PaperKind.A1 => (594, 841),
        PaperKind.A0 => (841, 1189),
        PaperKind.Letter => (215.9, 279.4),
        PaperKind.Legal => (215.9, 355.6),
        PaperKind.Tabloid => (279.4, 431.8),
        _ => (0, 0),
    };
}
