using System.Text.Json.Serialization;
using System.Windows;
using Microsoft.Win32;
using SkiaSharp;
using VoltCAD.Rendering;

namespace VoltCAD.UI;

/// <summary>Choix de thème de l'utilisateur ; <see cref="System"/> suit Windows (contraste élevé d'abord, puis thème d'application).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemeMode { Light, Dark, HighContrast, System }

/// <summary>Réglages Windows pertinents pour résoudre <see cref="ThemeMode.System"/>.</summary>
public readonly record struct SystemThemeInfo(bool HighContrast, bool DarkApps);

public static class ThemeResolver
{
    /// <summary>Thème effectif (jamais <see cref="ThemeMode.System"/>).</summary>
    public static ThemeMode Resolve(ThemeMode mode, SystemThemeInfo system) =>
        mode != ThemeMode.System ? mode
        : system.HighContrast ? ThemeMode.HighContrast
        : system.DarkApps ? ThemeMode.Dark : ThemeMode.Light;

    /// <summary>Lit les réglages Windows (contraste élevé, « AppsUseLightTheme » du registre) ; clair si illisible.</summary>
    public static SystemThemeInfo QuerySystem()
    {
        bool dark = false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            dark = key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        return new SystemThemeInfo(SystemParameters.HighContrast, dark);
    }

    /// <summary>Thème suivant du cycle de la commande <c>view.theme.toggle</c>.</summary>
    public static ThemeMode Next(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => ThemeMode.Dark,
        ThemeMode.Dark => ThemeMode.HighContrast,
        ThemeMode.HighContrast => ThemeMode.System,
        _ => ThemeMode.Light,
    };
}

/// <summary>Palettes de rendu du canevas par thème (le contraste élevé est défini ici : le moteur de rendu n'est pas modifié).</summary>
public static class AppThemes
{
    /// <summary>Fond noir, encre blanche, fils jaunes, accent cyan.</summary>
    public static Theme HighContrast { get; } = new(
        Background: new SKColor(0x00, 0x00, 0x00), Paper: new SKColor(0x00, 0x00, 0x00), Ink: new SKColor(0xFF, 0xFF, 0xFF),
        Wire: new SKColor(0xFF, 0xFF, 0x00), Grid: new SKColor(0x80, 0x80, 0x80), Accent: new SKColor(0x00, 0xFF, 0xFF),
        Pin: new SKColor(0xFF, 0x80, 0x80), Muted: new SKColor(0xC0, 0xC0, 0xC0));

    // Grille éclaircie/assombrie par rapport aux palettes du moteur de rendu (non modifié) pour atteindre 3:1 sur le papier (WCAG, P11/L3 C1).
    public static Theme Light { get; } = Theme.Light with { Grid = new SKColor(0x7A, 0x86, 0x92) };
    public static Theme Dark { get; } = Theme.Dark with { Grid = new SKColor(0x4A, 0x5F, 0x99) };

    /// <summary>Palette d'un thème effectif (<see cref="ThemeMode.System"/> doit avoir été résolu avant).</summary>
    public static Theme For(ThemeMode resolved) => resolved switch
    {
        ThemeMode.Dark => Dark,
        ThemeMode.HighContrast => HighContrast,
        ThemeMode.Light => Light,
        _ => throw new ArgumentOutOfRangeException(nameof(resolved), "thème système non résolu"),
    };
}

/// <summary>Dictionnaires de ressources de la coquille WPF (<c>Themes/*.xaml</c>) : un par thème effectif.</summary>
public static class ThemeDictionaries
{
    /// <summary>Clés système surchargées par chaque dictionnaire (menus, barres, panneaux).</summary>
    public static readonly ResourceKey[] SystemKeys =
    {
        SystemColors.MenuBrushKey, SystemColors.MenuBarBrushKey, SystemColors.MenuTextBrushKey, SystemColors.ControlBrushKey,
        SystemColors.ControlTextBrushKey, SystemColors.WindowBrushKey, SystemColors.WindowTextBrushKey, SystemColors.HighlightBrushKey,
        SystemColors.HighlightTextBrushKey, SystemColors.ControlLightBrushKey, SystemColors.GrayTextBrushKey,
    };

    public static ResourceDictionary Load(ThemeMode resolved)
    {
        var name = resolved switch { ThemeMode.Dark => "Dark", ThemeMode.HighContrast => "HighContrast", ThemeMode.Light => "Light", _ => throw new ArgumentOutOfRangeException(nameof(resolved)) };
        return new ResourceDictionary { Source = new Uri($"pack://application:,,,/VoltCAD;component/Themes/{name}.xaml", UriKind.Absolute) };
    }
}
