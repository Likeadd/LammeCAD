using System.Windows;
using System.Windows.Media;
using AvalonDock.Themes;
using AvalonDock.Themes.VS2013.Themes;
using AvalonDock.Themes.VS2013.Themes.Menu;
using LammeCAD.Application.Appearance;

namespace LammeCAD.UI;

/// <summary>
/// Thème AvalonDock à jetons (ADR-0020, spec 17 § L6-e) : les gabarits structurels viennent du paquet Vs2013 (<c>Themes/VoltDockTheme.xaml</c> fusionne son
/// <c>Generic.xaml</c> SANS ses dictionnaires de pinceaux), les pinceaux viennent de <see cref="Brushes"/> et vivent dans les ressources d'application
/// (<see cref="ChromeResources"/>). <c>DockingManager.Theme</c> n'est donc affecté qu'UNE fois : une bascule ne recharge plus aucun dictionnaire AvalonDock
/// (le paquet en conservait ~290 Ko à chaque changement de <c>Theme</c>) et l'accent suit le jeton (aucun bleu en noir et blanc).
/// </summary>
public sealed class VoltDockTheme : Theme
{
    public static VoltDockTheme Instance { get; } = new();

    public override Uri GetResourceUri() => new("pack://application:,,,/LammeCAD;component/Themes/VoltDockTheme.xaml", UriKind.Absolute);

    /// <summary>Clés fournies par les gabarits du paquet lui-même (non-pinceaux) : exclues de la correspondance.</summary>
    public static readonly IReadOnlySet<string> NotBrushes = new HashSet<string> { "DockingButtonWidthKey", "DockingButtonHeightKey", "DropShadowEffectKey" };

    private static SolidColorBrush Brush(RgbColor c)
    {
        var b = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    /// <summary>
    /// Correspondance clé AvalonDock (<see cref="ResourceKeys"/> et <see cref="MenuKeys"/>) → pinceau, dérivée des seuls jetons : survol = HoverFill/HoverText,
    /// appui = Highlight/HighlightText, onglet ou titre actif = Accent/OnAccent, inactif = SurfaceAlt/Text, bordures = Border.
    /// </summary>
    public static IEnumerable<KeyValuePair<object, object>> Brushes(InterfaceTokens t)
    {
        var s = t.Surface; var alt = t.SurfaceAlt; var bg = t.Bg; var text = t.Text; var muted = t.TextMuted; var border = t.Border;
        var ac = t.Accent; var onAc = t.OnAccent; var hf = t.HoverFill; var ht = t.HoverText; var hl = t.Highlight; var hlt = t.HighlightText;
        var disabled = t.Disabled; var pressed = t.Pressed;
        var transparent = new SolidColorBrush(Colors.Transparent);
        transparent.Freeze();

        // (couleur du fond, couleur de l'élément) par nom de clé de ResourceKeys
        var map = new Dictionary<string, RgbColor>
        {
            ["Background"] = s, ["PanelBorderBrush"] = border, ["TabBackground"] = alt,
            ["AutoHideTabDefaultBackground"] = s, ["AutoHideTabDefaultBorder"] = border, ["AutoHideTabDefaultText"] = text,
            ["AutoHideTabHoveredBackground"] = hf, ["AutoHideTabHoveredBorder"] = hl, ["AutoHideTabHoveredText"] = ht,
            // bouton de débordement de la bande d'onglets
            ["DocumentWellOverflowButtonDefaultGlyph"] = text,
            ["DocumentWellOverflowButtonHoveredBackground"] = hf, ["DocumentWellOverflowButtonHoveredBorder"] = hf, ["DocumentWellOverflowButtonHoveredGlyph"] = ht,
            ["DocumentWellOverflowButtonPressedBackground"] = hl, ["DocumentWellOverflowButtonPressedBorder"] = hl, ["DocumentWellOverflowButtonPressedGlyph"] = hlt,
            // onglets de documents (folios)
            ["DocumentWellTabSelectedActiveBackground"] = ac, ["DocumentWellTabSelectedActiveText"] = onAc,
            ["DocumentWellTabSelectedInactiveBackground"] = bg, ["DocumentWellTabSelectedInactiveText"] = text,
            ["DocumentWellTabUnselectedBackground"] = alt, ["DocumentWellTabUnselectedText"] = text,
            ["DocumentWellTabUnselectedHoveredBackground"] = hf, ["DocumentWellTabUnselectedHoveredText"] = ht,
            // bouton de fermeture d'un onglet : sur onglet actif (sur Accent : inversé), inactif, et onglet survolé
            ["DocumentWellTabButtonSelectedActiveGlyph"] = onAc,
            ["DocumentWellTabButtonSelectedActiveHoveredBackground"] = onAc, ["DocumentWellTabButtonSelectedActiveHoveredBorder"] = onAc, ["DocumentWellTabButtonSelectedActiveHoveredGlyph"] = ac,
            ["DocumentWellTabButtonSelectedActivePressedBackground"] = onAc, ["DocumentWellTabButtonSelectedActivePressedBorder"] = onAc, ["DocumentWellTabButtonSelectedActivePressedGlyph"] = ac,
            ["DocumentWellTabButtonSelectedInactiveGlyph"] = text,
            ["DocumentWellTabButtonSelectedInactiveHoveredBackground"] = hf, ["DocumentWellTabButtonSelectedInactiveHoveredBorder"] = hf, ["DocumentWellTabButtonSelectedInactiveHoveredGlyph"] = ht,
            ["DocumentWellTabButtonSelectedInactivePressedBackground"] = hl, ["DocumentWellTabButtonSelectedInactivePressedBorder"] = hl, ["DocumentWellTabButtonSelectedInactivePressedGlyph"] = hlt,
            ["DocumentWellTabButtonUnselectedTabHoveredGlyph"] = ht,
            ["DocumentWellTabButtonUnselectedTabHoveredButtonHoveredBackground"] = hl, ["DocumentWellTabButtonUnselectedTabHoveredButtonHoveredBorder"] = hl, ["DocumentWellTabButtonUnselectedTabHoveredButtonHoveredGlyph"] = hlt,
            ["DocumentWellTabButtonUnselectedTabHoveredButtonPressedBackground"] = pressed, ["DocumentWellTabButtonUnselectedTabHoveredButtonPressedBorder"] = hl, ["DocumentWellTabButtonUnselectedTabHoveredButtonPressedGlyph"] = text,
            // titre des panneaux ancrés (poignée pointillée fondue dans le fond : titre seul, comme l'interface de dessin)
            ["ToolWindowCaptionActiveBackground"] = ac, ["ToolWindowCaptionActiveGrip"] = ac, ["ToolWindowCaptionActiveText"] = onAc,
            ["ToolWindowCaptionInactiveBackground"] = alt, ["ToolWindowCaptionInactiveGrip"] = alt, ["ToolWindowCaptionInactiveText"] = text,
            ["ToolWindowCaptionButtonActiveGlyph"] = onAc,
            ["ToolWindowCaptionButtonActiveHoveredBackground"] = onAc, ["ToolWindowCaptionButtonActiveHoveredBorder"] = onAc, ["ToolWindowCaptionButtonActiveHoveredGlyph"] = ac,
            ["ToolWindowCaptionButtonActivePressedBackground"] = onAc, ["ToolWindowCaptionButtonActivePressedBorder"] = onAc, ["ToolWindowCaptionButtonActivePressedGlyph"] = ac,
            ["ToolWindowCaptionButtonInactiveGlyph"] = text,
            ["ToolWindowCaptionButtonInactiveHoveredBackground"] = hf, ["ToolWindowCaptionButtonInactiveHoveredBorder"] = hf, ["ToolWindowCaptionButtonInactiveHoveredGlyph"] = ht,
            ["ToolWindowCaptionButtonInactivePressedBackground"] = hl, ["ToolWindowCaptionButtonInactivePressedBorder"] = hl, ["ToolWindowCaptionButtonInactivePressedGlyph"] = hlt,
            // onglets des panneaux ancrés
            ["ToolWindowTabSelectedActiveBackground"] = bg, ["ToolWindowTabSelectedActiveText"] = text,
            ["ToolWindowTabSelectedInactiveBackground"] = bg, ["ToolWindowTabSelectedInactiveText"] = text,
            ["ToolWindowTabUnselectedBackground"] = alt, ["ToolWindowTabUnselectedText"] = text,
            ["ToolWindowTabUnselectedHoveredBackground"] = hf, ["ToolWindowTabUnselectedHoveredText"] = ht,
            // fenêtres flottantes, navigateur (Ctrl+Tab)
            ["FloatingDocumentWindowBackground"] = s, ["FloatingDocumentWindowBorder"] = border, ["FloatingToolWindowBackground"] = s, ["FloatingToolWindowBorder"] = border,
            ["NavigatorWindowBackground"] = s, ["NavigatorWindowForeground"] = text, ["NavigatorWindowSelectedBackground"] = hl, ["NavigatorWindowSelectedText"] = hlt,
            // cibles d'ancrage (superposition de glisser-déposer)
            ["DockingButtonBackgroundBrushKey"] = s, ["DockingButtonForegroundBrushKey"] = text, ["DockingButtonForegroundArrowBrushKey"] = text,
            ["DockingButtonStarBorderBrushKey"] = border, ["DockingButtonStarBackgroundBrushKey"] = alt,
            ["ControlAccentBrushKey"] = ac,
        };
        var menu = new Dictionary<string, RgbColor>
        {
            ["MenuItemHighlightedBackgroundKey"] = hf, ["TopLevelHeaderMenuBackgroundKey"] = s, ["ItemTextDisabledKey"] = disabled,
            ["DisabledSubMenuItemBorderBrushKey"] = border, ["ScrollButtonBrushKey"] = text, ["FocusScrollButtonBrushKey"] = ac,
            ["SubmenuItemBackgroundKey"] = s, ["DisabledSubMenuItemBackgroundBrushKey"] = s, ["CheckMarkForegroundBrushKey"] = text,
            ["TextBrushKey"] = text, ["MenuBackgroundKey"] = s, ["MenuBorderBrushKey"] = border, ["SubmenuItemBackgroundHighlightedKey"] = hf,
            ["ItemBackgroundHoverKey"] = hf, ["NormalBackgroundBrushKey"] = s, ["MenuSeparatorBorderBrushKey"] = border, ["CheckMarkBorderBrushKey"] = border,
        };
        foreach (var (name, color) in map) yield return new(KeyOf(typeof(ResourceKeys), name), Brush(color));
        foreach (var (name, color) in menu) yield return new(KeyOf(typeof(MenuKeys), name), Brush(color));
        // aplats volontairement transparents (survol de l'étiquette, marque de case, aperçu de dépôt : le contenu reste visible)
        foreach (var name in new[] { "PreviewBoxBorderBrushKey", "PreviewBoxBackgroundBrushKey" }) yield return new(KeyOf(typeof(ResourceKeys), name), transparent);
        foreach (var name in new[] { "CheckMarkBackgroundBrushKey", "ItemBackgroundSelectedKey" }) yield return new(KeyOf(typeof(MenuKeys), name), transparent);
        yield return new(ResourceKeys.ControlAccentColorKey, Color.FromRgb(ac.R, ac.G, ac.B));
    }

    /// <summary>Noms des clés de pinceau du paquet (toutes celles que <see cref="Brushes"/> doit couvrir).</summary>
    public static IEnumerable<string> RequiredKeyNames() =>
        Names(typeof(ResourceKeys)).Where(n => n != "ControlAccentColorKey").Select(n => nameof(ResourceKeys) + "." + n)
            .Concat(Names(typeof(MenuKeys)).Select(n => nameof(MenuKeys) + "." + n))
            .Where(n => !NotBrushes.Contains(n[(n.IndexOf('.') + 1)..]));

    /// <summary>Noms (« ResourceKeys.Champ ») des clés réellement fournies par <see cref="Brushes"/>.</summary>
    public static IEnumerable<string> ProvidedKeyNames(InterfaceTokens t)
    {
        var byKey = new Dictionary<object, string>();
        foreach (var holder in new[] { typeof(ResourceKeys), typeof(MenuKeys) })
            foreach (var name in Names(holder)) byKey[KeyOf(holder, name)] = holder.Name + "." + name;
        return Brushes(t).Select(kv => kv.Key).Where(byKey.ContainsKey).Select(k => byKey[k]);
    }

    private static IEnumerable<string> Names(Type holder) =>
        holder.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).Select(p => p.Name);

    private static ResourceKey KeyOf(Type holder, string name) =>
        (ResourceKey)(holder.GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null)
                      ?? throw new InvalidOperationException($"clé AvalonDock inconnue : {holder.Name}.{name}"));
}
