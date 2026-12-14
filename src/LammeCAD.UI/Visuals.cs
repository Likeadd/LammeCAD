using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LammeCAD.UI;

/// <summary>Briques visuelles des écrans d'accueil et de paramètres : icônes à la taille voulue, pastilles d'icône, textes. Couleurs = jetons <c>Volt.*</c>.</summary>
internal static class Visuals
{
    private static readonly Uri ModernUri = new("pack://application:,,,/LammeCAD;component/Themes/Modern.xaml", UriKind.Absolute);
    private static ResourceDictionary? _icons;

    /// <summary>Gabarits <c>Themes/Modern.xaml</c> (cartes, boutons plats, bouton principal, sections).</summary>
    internal static ResourceDictionary Styles() => new() { Source = ModernUri };

    private static Geometry? Geometry(string id) => (_icons ??= MenuBuilder.LoadIcons())[MenuBuilder.IconKey(id)] as Geometry;

    /// <summary>Icône vectorielle (grille de 16) en <paramref name="px"/> pixels, trait de la couleur du jeton <paramref name="brush"/>.</summary>
    internal static FrameworkElement Icon(string id, double px, string brush = "Volt.Text", double stroke = 1.5)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry(id) ?? Geometry("app"), Width = 16, Height = 16, StrokeThickness = stroke * 16 / px,   // trait de « stroke » pixels après mise à l'échelle
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
        path.SetResourceReference(Shape.StrokeProperty, brush);
        return new Viewbox { Width = px, Height = px, Child = new Canvas { Width = 16, Height = 16, Children = { path } }, IsHitTestVisible = false };
    }

    /// <summary>Pastille arrondie teintée (accent à 14 %) portant une icône d'accent.</summary>
    internal static Border Tile(string id, double size = 40, double icon = 20)
    {
        var tint = new Border { CornerRadius = new CornerRadius(size / 4), Opacity = 0.14 };
        tint.SetResourceReference(Border.BackgroundProperty, "Volt.Accent");
        var glyph = Icon(id, icon, "Volt.Accent", 1.6);
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = size, Height = size, Child = new Grid { Children = { tint, glyph } }, VerticalAlignment = VerticalAlignment.Center };
    }

    internal static TextBlock Title(string text, double size, FontWeight? weight = null) => new() { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };

    internal static TextBlock Muted(string text, bool wrap = false)
    {
        var t = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        t.SetResourceReference(TextBlock.FontSizeProperty, "Volt.FontSecondary");
        return t;
    }

    /// <summary>Contenu d'un bouton : icône puis texte.</summary>
    internal static StackPanel IconText(string id, string text, string brush = "Volt.Text")
    {
        var icon = Icon(id, 16, brush);
        icon.Margin = new Thickness(0, 0, 8, 0);
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } };
    }

    /// <summary>Carte (bord fin, coins arrondis, fond de surface).</summary>
    internal static Border Card(UIElement child, Thickness? padding = null)
    {
        var card = new Border { Child = child, BorderThickness = new Thickness(1), Padding = padding ?? new Thickness(4, 2, 4, 2), Margin = new Thickness(0, 0, 0, 14) };
        card.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        card.SetResourceReference(Border.CornerRadiusProperty, "Volt.RadiusCard");
        return card;
    }

    /// <summary>Trait de séparation horizontal.</summary>
    internal static Border Rule()
    {
        var line = new Border { Height = 1, Margin = new Thickness(12, 0, 12, 0) };
        line.SetResourceReference(Border.BackgroundProperty, "Volt.Border");
        return line;
    }
}
