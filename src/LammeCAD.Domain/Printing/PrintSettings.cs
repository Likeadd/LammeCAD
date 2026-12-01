using System.Globalization;
using LammeCAD.Domain.Entities;

namespace LammeCAD.Domain.Printing;

/// <summary>
/// Mise en page d'impression. Persistée dans <c>ProjectInfo.Settings</c> (clés <c>print.*</c>) ; valeur illisible → défaut + avertissement.
/// </summary>
public sealed record PrintSettings
{
    public PaperKind Paper { get; init; } = PaperKind.A4;
    public double CustomWidth { get; init; }
    public double CustomHeight { get; init; }
    public PaperOrientation Orientation { get; init; } = PaperOrientation.Auto;
    public Margins Margins { get; init; } = Margins.Default;
    public ScaleMode Scale { get; init; } = ScaleMode.Fit;
    public double Factor { get; init; } = 1;
    public double Overlap { get; init; } = 10;
    public bool Monochrome { get; init; }
    public bool Footer { get; init; } = true;

    public const double MinFactor = 0.05, MaxFactor = 4, MinPrintable = 20;

    /// <summary>Papier portrait (largeur, hauteur) ; nul pour <see cref="PaperKind.FolioSize"/>.</summary>
    public (double W, double H)? PaperPortrait => Paper == PaperKind.FolioSize ? null : Paper == PaperKind.Custom ? (CustomWidth, CustomHeight) : PaperSize.Of(Paper);

    /// <summary>Message d'erreur, ou nul si les réglages sont valides.</summary>
    public string? Error()
    {
        if (!Enum.IsDefined(Paper)) return $"format de papier inconnu : {Paper}";
        if (!Enum.IsDefined(Orientation)) return $"orientation inconnue : {Orientation}";
        if (!Enum.IsDefined(Scale)) return $"mode d'échelle inconnu : {Scale}";
        if (Margins == null || !Margins.IsValid) return $"chaque marge doit être comprise entre 0 et {Margins.Max} mm";
        if (!(double.IsFinite(Factor) && Factor >= MinFactor && Factor <= MaxFactor)) return $"facteur d'échelle hors de [0,05 ; {MaxFactor}]";
        if (!double.IsFinite(Overlap) || Overlap < 0) return "recouvrement négatif ou invalide";
        if (Paper == PaperKind.FolioSize) return null;
        if (Paper == PaperKind.Custom && !(Between(CustomWidth) && Between(CustomHeight)))
            return $"format personnalisé : chaque côté doit être compris entre {PaperSize.CustomMin} et {PaperSize.CustomMax} mm";
        var (w, h) = PaperPortrait!.Value;
        double lr = Margins.Left + Margins.Right, tb = Margins.Top + Margins.Bottom;
        foreach (var (pw, ph) in new[] { (w, h), (h, w) })
        {
            double lz = pw - lr, hz = ph - tb;
            if (lz < MinPrintable || hz < MinPrintable) return $"zone imprimable inférieure à {MinPrintable} × {MinPrintable} mm : réduisez les marges";
            if (Scale == ScaleMode.Fixed && Overlap >= Math.Min(lz, hz) / 2) return "recouvrement trop grand (au moins la moitié de la zone imprimable)";
        }
        return null;
    }

    private static bool Between(double v) => double.IsFinite(v) && v >= PaperSize.CustomMin && v <= PaperSize.CustomMax;

    // ---------------- persistance

    public const string KeyPaper = "print.paper", KeyWidth = "print.paper.width", KeyHeight = "print.paper.height", KeyOrientation = "print.orientation",
        KeyMargins = "print.margins", KeyScale = "print.scale", KeyFactor = "print.scale.factor", KeyOverlap = "print.overlap",
        KeyMonochrome = "print.monochrome", KeyFooter = "print.footer";

    public static (PrintSettings Settings, ValueList<string> Warnings) Read(ProjectInfo? info)
    {
        var s = new PrintSettings();
        var w = new List<string>();
        var m = info?.Settings ?? ValueMap.Empty;
        T Enum<T>(string key, T def) where T : struct, Enum
        {
            if (!m.TryGetValue(key, out var v)) return def;
            if (System.Enum.TryParse<T>(v, true, out var r) && System.Enum.IsDefined(r) && !char.IsDigit(v.Trim().FirstOrDefault())) return r;
            w.Add($"réglage « {key} » illisible (« {v} ») : valeur par défaut");
            return def;
        }
        double Dbl(string key, double def)
        {
            if (!m.TryGetValue(key, out var v)) return def;
            if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) && double.IsFinite(r)) return r;
            w.Add($"réglage « {key} » illisible (« {v} ») : valeur par défaut");
            return def;
        }
        bool Bool(string key, bool def)
        {
            if (!m.TryGetValue(key, out var v)) return def;
            if (bool.TryParse(v, out var r)) return r;
            w.Add($"réglage « {key} » illisible (« {v} ») : valeur par défaut");
            return def;
        }
        var margins = Margins.Default;
        if (m.TryGetValue(KeyMargins, out var mv))
        {
            var parts = mv.Split(';');
            if (parts.Length == 4 && parts.All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
            {
                var d = parts.Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray();
                margins = new Margins(d[0], d[1], d[2], d[3]);
            }
            else w.Add($"réglage « {KeyMargins} » illisible (« {mv} ») : valeur par défaut");
        }
        s = s with
        {
            Paper = Enum(KeyPaper, s.Paper), CustomWidth = Dbl(KeyWidth, 0), CustomHeight = Dbl(KeyHeight, 0), Orientation = Enum(KeyOrientation, s.Orientation),
            Margins = margins, Scale = Enum(KeyScale, s.Scale), Factor = Dbl(KeyFactor, 1), Overlap = Dbl(KeyOverlap, 10),
            Monochrome = Bool(KeyMonochrome, false), Footer = Bool(KeyFooter, true),
        };
        if (s.Error() is { } e) { w.Add($"réglages d'impression invalides ({e}) : valeurs par défaut"); s = new PrintSettings(); }
        return (s, w.ToValueList());
    }

    /// <summary>Informations avec les clés <c>print.*</c> (les autres réglages ne sont pas touchés).</summary>
    public ProjectInfo Write(ProjectInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var m = info.Settings
            .With(KeyPaper, Paper.ToString()).With(KeyWidth, N(CustomWidth)).With(KeyHeight, N(CustomHeight)).With(KeyOrientation, Orientation.ToString())
            .With(KeyMargins, string.Join(';', new[] { Margins.Top, Margins.Right, Margins.Bottom, Margins.Left }.Select(N)))
            .With(KeyScale, Scale.ToString()).With(KeyFactor, Factor.ToString("0.####", CultureInfo.InvariantCulture)).With(KeyOverlap, N(Overlap))
            .With(KeyMonochrome, Monochrome ? "true" : "false").With(KeyFooter, Footer ? "true" : "false");
        return info with { Settings = m };
    }
}
