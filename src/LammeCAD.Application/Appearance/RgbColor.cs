using System.Globalization;

namespace LammeCAD.Application.Appearance;

/// <summary>Couleur opaque <c>#RRGGBB</c> (ni transparence ni dépendance WPF/Skia : conversion unique côté UI).</summary>
public readonly record struct RgbColor(byte R, byte G, byte B)
{
    /// <summary>Accepte uniquement « # » suivi de six chiffres hexadécimaux (casse libre).</summary>
    public static bool TryParse(string? s, out RgbColor color)
    {
        color = default;
        if (s is not { Length: 7 } || s[0] != '#') return false;
        for (int i = 1; i < 7; i++) if (!Uri.IsHexDigit(s[i])) return false;
        color = new RgbColor(Hex(s, 1), Hex(s, 3), Hex(s, 5));
        return true;
    }

    public static RgbColor Parse(string s) => TryParse(s, out var c) ? c : throw new FormatException("couleur attendue : #RRGGBB");

    private static byte Hex(string s, int i) => byte.Parse(s.AsSpan(i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>Luminance relative WCAG 2.x (0 à 1).</summary>
    public double RelativeLuminance()
    {
        static double L(byte v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return (0.2126 * L(R)) + (0.7152 * L(G)) + (0.0722 * L(B));
    }
}

public static class Contrast
{
    /// <summary>Rapport de contraste WCAG 2.x (1 à 21), symétrique.</summary>
    public static double Ratio(RgbColor a, RgbColor b)
    {
        double x = a.RelativeLuminance(), y = b.RelativeLuminance();
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>Noir ou blanc, au contraste maximal sur <paramref name="bg"/> (toujours ≥ 4,5:1).</summary>
    public static RgbColor BestTextOn(RgbColor bg)
    {
        var black = new RgbColor(0, 0, 0); var white = new RgbColor(255, 255, 255);
        return Ratio(black, bg) >= Ratio(white, bg) ? black : white;
    }
}
