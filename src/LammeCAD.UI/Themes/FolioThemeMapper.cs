using SkiaSharp;
using LammeCAD.Application.Appearance;
using LammeCAD.Rendering;

namespace LammeCAD.UI;

/// <summary>Seul point de conversion <see cref="RgbColor"/> (modèle d'apparence) vers <see cref="SKColor"/> (moteur de rendu, non modifié).</summary>
public static class FolioThemeMapper
{
    public static SKColor ToSk(RgbColor c) => new(c.R, c.G, c.B);

    public static Theme ToTheme(FolioPalette p) => new(
        Background: ToSk(p.Background), Paper: ToSk(p.Paper), Ink: ToSk(p.Ink), Wire: ToSk(p.Wire),
        Grid: ToSk(p.Grid), Accent: ToSk(p.Accent), Pin: ToSk(p.Pin), Muted: ToSk(p.Muted));
}
