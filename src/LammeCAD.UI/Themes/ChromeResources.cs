using System.Windows;
using System.Windows.Media;
using LammeCAD.Application.Appearance;

namespace LammeCAD.UI;

/// <summary>
/// Jetons d'interface <c>Volt.*</c> (ADR-0020, spec 17 § 4) en ressources d'APPLICATION, lus par <c>DynamicResource</c> partout (menus, barres, listes,
/// popups, fenêtres non modales, panneaux flottants). Aucune valeur locale de pinceau dans le chrome : une bascule remplace le dictionnaire de jetons
/// en une seule opération (une seule invalidation des références dynamiques), le nombre de dictionnaires fusionnés reste constant.
/// </summary>
public static class ChromeResources
{
    /// <summary>Famille par défaut (liste de repli) quand l'utilisateur n'en choisit pas ; la saisie utilisateur refuse toujours la virgule.</summary>
    public const string DefaultFontFamily = "Segoe UI Variable Text, Segoe UI";

    private const string Marker = "Volt.TokensMarker";
    private static readonly Uri ControlsUri = new("pack://application:,,,/LammeCAD;component/Themes/Controls.xaml", UriKind.Absolute);
    private static readonly Uri IconsUri = new("pack://application:,,,/LammeCAD;component/Themes/Icons.xaml", UriKind.Absolute);
    private static readonly Uri ChromeUri = new("pack://application:,,,/LammeCAD;component/Themes/WindowChrome.xaml", UriKind.Absolute);

    /// <summary>Clés de pinceau gelé (<see cref="SolidColorBrush"/>) des jetons de couleur.</summary>
    public static readonly string[] BrushKeys =
    {
        "Volt.Bg", "Volt.Surface", "Volt.SurfaceAlt", "Volt.Text", "Volt.TextMuted", "Volt.Border", "Volt.Accent", "Volt.OnAccent", "Volt.Hover",
        "Volt.Pressed", "Volt.Selection", "Volt.SelectionText", "Volt.Focus", "Volt.Disabled", "Volt.TitleBar", "Volt.TitleBarText",
        "Volt.Highlight", "Volt.HighlightText", "Volt.HoverFill", "Volt.HoverText", "Volt.ErrorBg", "Volt.ErrorText", "Volt.WarningBg", "Volt.WarningText",
        "Volt.Field", "Volt.BorderStrong", "Volt.Success", "Volt.Warning", "Volt.Error", "Volt.ErrorInk",
    };

    /// <summary>Clés de métriques (double, <see cref="CornerRadius"/>, <see cref="FontFamily"/>, <see cref="Thickness"/>).</summary>
    public static readonly string[] MetricKeys =
    {
        "Volt.FontFamily", "Volt.FontSize", "Volt.Scale", "Volt.IconSize", "Volt.IconStroke", "Volt.Radius", "Volt.Pad", "Volt.PadThickness", "Volt.RowHeight", "Volt.FocusThickness",
        "Volt.RadiusValue", "Volt.RadiusPill", "Volt.RadiusPillValue", "Volt.RadiusCard", "Volt.RadiusField", "Volt.RadiusFieldValue", "Volt.TitleBarHeight", "Volt.IconGrid", "Volt.IconFillOpacity",
        "Volt.FontTitle", "Volt.FontSection", "Volt.FontValue", "Volt.FontSecondary",
    };

    public static readonly ResourceKey[] SystemKeys =
    {
        SystemColors.MenuBrushKey, SystemColors.MenuBarBrushKey, SystemColors.MenuTextBrushKey, SystemColors.ControlBrushKey,
        SystemColors.ControlTextBrushKey, SystemColors.WindowBrushKey, SystemColors.WindowTextBrushKey, SystemColors.HighlightBrushKey,
        SystemColors.HighlightTextBrushKey, SystemColors.ControlLightBrushKey, SystemColors.GrayTextBrushKey,
    };

    /// <summary>Jetons appliqués en dernier (nul avant la première application).</summary>
    public static InterfaceTokens? Current { get; private set; }

    /// <summary>Nombre de remplacements effectués (diagnostic des tests de fuite).</summary>
    public static int ApplyCount { get; private set; }

    /// <summary>Ombre douce des éléments flottants (dock, carte, mini-barre) ; supprimée en contraste élevé, où seuls les contours comptent.</summary>
    private static System.Windows.Media.Effects.DropShadowEffect Shadow(InterfaceTokens t)
    {
        var e = t.Mode == LammeCAD.Application.Appearance.ThemeMode.HighContrast
            ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 0, ShadowDepth = 0, Opacity = 0 }
            : new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.28, Color = Colors.Black };
        e.Freeze();
        return e;
    }

    private static SolidColorBrush Brush(RgbColor c)
    {
        var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    /// <summary>
    /// Dictionnaire de jetons seul (sans le toucher dans l'application) : utile aux tests et aux fenêtres isolées.
    /// Contient les jetons <c>Volt.*</c> et les 11 clés <c>SystemColors</c> dérivées.
    /// </summary>
    public static ResourceDictionary Build(InterfaceTokens t)
    {
        var d = new ResourceDictionary
        {
            [Marker] = true,
            ["Volt.Bg"] = Brush(t.Bg), ["Volt.Surface"] = Brush(t.Surface), ["Volt.SurfaceAlt"] = Brush(t.SurfaceAlt), ["Volt.Text"] = Brush(t.Text),
            ["Volt.TextMuted"] = Brush(t.TextMuted), ["Volt.Border"] = Brush(t.Border), ["Volt.Accent"] = Brush(t.Accent), ["Volt.OnAccent"] = Brush(t.OnAccent),
            ["Volt.Hover"] = Brush(t.Hover), ["Volt.Pressed"] = Brush(t.Pressed), ["Volt.Selection"] = Brush(t.Selection), ["Volt.SelectionText"] = Brush(t.SelectionText),
            ["Volt.Focus"] = Brush(t.Focus), ["Volt.Disabled"] = Brush(t.Disabled), ["Volt.TitleBar"] = Brush(t.TitleBar), ["Volt.TitleBarText"] = Brush(t.TitleBarText),
            ["Volt.Highlight"] = Brush(t.Highlight), ["Volt.HighlightText"] = Brush(t.HighlightText), ["Volt.HoverFill"] = Brush(t.HoverFill), ["Volt.HoverText"] = Brush(t.HoverText),
            ["Volt.ErrorBg"] = Brush(t.ErrorBg), ["Volt.ErrorText"] = Brush(t.ErrorText), ["Volt.WarningBg"] = Brush(t.WarningBg), ["Volt.WarningText"] = Brush(t.WarningText),
            ["Volt.Field"] = Brush(t.Field), ["Volt.BorderStrong"] = Brush(t.BorderStrong), ["Volt.Success"] = Brush(t.Success), ["Volt.Warning"] = Brush(t.Warning),
            ["Volt.Error"] = Brush(t.Error), ["Volt.ErrorInk"] = Brush(t.ErrorInk),
            ["Volt.FontFamily"] = new FontFamily(t.FontFamily ?? DefaultFontFamily),
            ["Volt.FontSize"] = t.FontSize, ["Volt.FontTitle"] = t.FontTitle, ["Volt.FontSection"] = t.FontSection, ["Volt.FontValue"] = t.FontValue, ["Volt.FontSecondary"] = t.FontSecondary, ["Volt.Scale"] = t.Scale, ["Volt.IconSize"] = t.IconSize, ["Volt.IconStroke"] = t.IconStroke,
            ["Volt.Radius"] = new CornerRadius(t.Radius), ["Volt.Pad"] = t.Pad, ["Volt.PadThickness"] = new Thickness(t.Pad), ["Volt.RowHeight"] = t.RowHeight,
            ["Volt.FocusThickness"] = t.FocusThickness, ["Volt.RadiusValue"] = t.Radius,
            // style « Cartes » : arrondis dérivés du rayon choisi (4 → bouton/onglet en pilule 15, carte 12, champ 8 ; 0 → tout carré)
            ["Volt.RadiusPill"] = new CornerRadius(t.Radius * 3.75), ["Volt.RadiusPillValue"] = t.Radius * 3.75,
            ["Volt.RadiusCard"] = new CornerRadius(t.Radius * 3), ["Volt.RadiusField"] = new CornerRadius(t.Radius * 2), ["Volt.RadiusFieldValue"] = t.Radius * 2, ["Volt.TitleBarHeight"] = t.TitleBarHeight,
            ["Volt.Shadow"] = Shadow(t),
            ["Volt.IconGrid"] = t.IconGrid, ["Volt.IconFillOpacity"] = t.IconFilled ? 0.28 : 0.0,
        };
        var sys = t.SystemColors();
        d[SystemColors.MenuBrushKey] = Brush(sys["MenuBrushKey"]); d[SystemColors.MenuBarBrushKey] = Brush(sys["MenuBarBrushKey"]);
        d[SystemColors.ControlBrushKey] = Brush(sys["ControlBrushKey"]); d[SystemColors.MenuTextBrushKey] = Brush(sys["MenuTextBrushKey"]);
        d[SystemColors.ControlTextBrushKey] = Brush(sys["ControlTextBrushKey"]); d[SystemColors.WindowBrushKey] = Brush(sys["WindowBrushKey"]);
        d[SystemColors.WindowTextBrushKey] = Brush(sys["WindowTextBrushKey"]); d[SystemColors.HighlightBrushKey] = Brush(sys["HighlightBrushKey"]);
        d[SystemColors.HighlightTextBrushKey] = Brush(sys["HighlightTextBrushKey"]); d[SystemColors.ControlLightBrushKey] = Brush(sys["ControlLightBrushKey"]);
        d[SystemColors.GrayTextBrushKey] = Brush(sys["GrayTextBrushKey"]);
        foreach (var (key, value) in VoltDockTheme.Brushes(t)) d[key] = value;   // pinceaux du thème AvalonDock (jetons, VoltDockTheme.cs)
        return d;
    }

    /// <summary>
    /// Installe dans <paramref name="appResources"/> les jetons (dictionnaire fusionné unique, remplacé à chaque appel) et, une seule fois,
    /// les gabarits <c>Themes/Controls.xaml</c>. Un dictionnaire de jetons précédent est remplacé à son rang : le nombre de dictionnaires est constant.
    /// </summary>
    public static void Apply(ResourceDictionary appResources, InterfaceTokens tokens)
    {
        var merged = appResources.MergedDictionaries;
        var fresh = Build(tokens);
        var index = merged.ToList().FindIndex(d => d.Contains(Marker));
        if (index >= 0) merged[index] = fresh;
        else merged.Insert(0, fresh);
        if (!merged.Any(d => d.Source == ControlsUri)) merged.Add(new ResourceDictionary { Source = ControlsUri });
        if (!merged.Any(d => d.Source == ChromeUri)) merged.Add(new ResourceDictionary { Source = ChromeUri });
        if (!merged.Any(d => d.Source == IconsUri)) merged.Add(MenuBuilder.LoadIcons());   // avec les dictionnaires de domaine (Shell, Canvas…)
        Current = tokens;
        ApplyCount++;
    }

    /// <summary>Applique les jetons aux ressources de l'application courante (création de l'application par l'appelant).</summary>
    public static void Apply(InterfaceTokens tokens) => Apply(System.Windows.Application.Current.Resources, tokens);
}
