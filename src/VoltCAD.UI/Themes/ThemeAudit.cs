using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using VoltCAD.Application.Appearance;

namespace VoltCAD.UI;

/// <summary>Pinceau d'interface qui ne vient pas des jetons courants.</summary>
public sealed record StaleBrush(string Element, string Property, string Reason, string Color)
{
    public override string ToString() => $"{Element}.{Property} : {Reason} {Color}";
}

/// <summary>
/// Audit de bascule (spec 17 § 4, A7), sans état : parcourt les arbres visuel et logique (popups ouverts et leur contenu inclus) et liste chaque
/// <c>Background</c>/<c>Foreground</c>/<c>BorderBrush</c> en valeur LOCALE non-expression, ou dont la couleur n'appartient ni aux jetons courants
/// ni à une liste blanche nommée : canevas Skia (<see cref="CanvasTypes"/>), éléments d'AvalonDock (thème propre, remplacé en L6-e),
/// couleurs de signalisation (<see cref="SignalColors"/>, avec leur texte noir). Utilisé par les tests et, en Debug, après chaque bascule.
/// </summary>
public static class ThemeAudit
{
    /// <summary>Types dont le contenu est dessiné par Skia ou hors thème d'interface (canevas, aperçu de symbole).</summary>
    public static readonly string[] CanvasTypes = { "FolioCanvas", "SymbolPreviewCanvas", "SKElement" };

    /// <summary>Couleurs de signalisation (erreur, avertissement, bandeaux) volontairement indépendantes du thème.</summary>
    public static readonly string[] SignalColors =
    {
        "#B22222", "#FF8C00", "#DAA520", "#808080", "#FFF3CD", "#FFD9D9", "#FFE099", "#FFF0C8", "#FFC8C8",
    };

    public static IReadOnlyList<StaleBrush> FindStaleBrushes(DependencyObject root, InterfaceTokens tokens)
    {
        var allowed = tokens.AllColors();
        var result = new List<StaleBrush>();
        var seen = new HashSet<DependencyObject>();
        Walk(root, allowed, result, seen);
        return result;
    }

    /// <summary>Audit de plusieurs racines (fenêtre principale, fenêtres non modales, panneaux flottants).</summary>
    public static IReadOnlyList<StaleBrush> FindStaleBrushes(IEnumerable<DependencyObject> roots, InterfaceTokens tokens)
    {
        var allowed = tokens.AllColors();
        var result = new List<StaleBrush>();
        var seen = new HashSet<DependencyObject>();
        foreach (var r in roots) Walk(r, allowed, result, seen);
        return result;
    }

    private static void Walk(DependencyObject d, IReadOnlySet<RgbColor> allowed, List<StaleBrush> result, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(d)) return;
        if (IsCanvas(d)) return;
        if (d is FrameworkElement { IsLoaded: false }) return;   // éléments non réalisés (éléments d'un sous-menu jamais ouvert) : rien à bascule
        if (d is FrameworkElement or FrameworkContentElement) Check(d, allowed, result);
        if (d is Popup { Child: { } popupChild }) Walk(popupChild, allowed, result, seen);
        if (d is Visual or System.Windows.Media.Media3D.Visual3D)
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i), allowed, result, seen);
        foreach (var child in LogicalTreeHelper.GetChildren(d))
            if (child is DependencyObject c) Walk(c, allowed, result, seen);
        if (d is FrameworkElement fe)
        {
            if (fe.ToolTip is ToolTip tip && tip.IsOpen) Walk(tip, allowed, result, seen);
            if (fe.ContextMenu is { IsOpen: true } menu) Walk(menu, allowed, result, seen);
        }
    }

    private static bool IsCanvas(DependencyObject d) => CanvasTypes.Contains(d.GetType().Name);

    /// <summary>Hôtes du contenu de VoltCAD dans AvalonDock : ce qui est dessous n'est pas du chrome AvalonDock.</summary>
    private static readonly string[] DockContentHosts = { "LayoutAnchorableControl", "LayoutDocumentControl", "LayoutAnchorableItem", "LayoutDocumentItem" };

    /// <summary>
    /// Chrome d'AvalonDock (thème Vs2013 propre, remplacé par un thème à jetons en L6-e) : l'élément est d'un type AvalonDock ou sous un type AvalonDock
    /// avant d'atteindre l'hôte d'un contenu VoltCAD (<see cref="DockContentHosts"/>).
    /// </summary>
    private static bool IsDockInternal(DependencyObject d)
    {
        static bool IsDockType(object? o) => o != null && o.GetType().Assembly.GetName().Name?.StartsWith("AvalonDock", StringComparison.Ordinal) == true;
        for (var cur = d; cur != null;)
        {
            var templated = (cur as FrameworkElement)?.TemplatedParent;
            // frontière du contenu : le présentateur de contenu d'un hôte AvalonDock porte le contenu VoltCAD (et rien d'AvalonDock en dessous)
            if (cur is ContentPresenter && !ReferenceEquals(cur, d) && IsDockType(templated) && DockContentHosts.Contains(templated!.GetType().Name)) return false;
            if (IsDockType(cur) || IsDockType(templated)) return true;
            cur = templated ?? (cur is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(cur) : null) ?? LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private static void Check(DependencyObject d, IReadOnlySet<RgbColor> allowed, List<StaleBrush> result)
    {
        if (IsDockInternal(d)) return;
        foreach (var (name, prop) in PropertiesOf(d))
        {
            var source = DependencyPropertyHelper.GetValueSource(d, prop);
            var value = d.GetValue(prop) as Brush;
            if (value == null) continue;
            var local = source.BaseValueSource == BaseValueSource.Local && !source.IsExpression;
            var description = Describe(d);
            if (value is not SolidColorBrush solid)
            {
                result.Add(new StaleBrush(description, name, "pinceau non uni", value.GetType().Name));
                continue;
            }
            var c = solid.Color;
            var text = $"#{c.R:X2}{c.G:X2}{c.B:X2}" + (c.A < 255 ? $"/{c.A}" : "");
            if (c.A == 0) { continue; }
            var rgb = new RgbColor(c.R, c.G, c.B);
            if (IsSignal(c) || IsSignalText(d, c)) continue;
            if (local) { result.Add(new StaleBrush(description, name, "valeur locale", text)); continue; }
            if (!allowed.Contains(rgb)) result.Add(new StaleBrush(description, name, "couleur hors jetons", text));
        }
    }

    /// <summary>Propriétés de pinceau auditées selon le type (chaque famille a ses propres propriétés de dépendance).</summary>
    private static IEnumerable<(string Name, DependencyProperty Property)> PropertiesOf(DependencyObject d)
    {
        if (d is Control)
        {
            yield return ("Background", Control.BackgroundProperty); yield return ("Foreground", Control.ForegroundProperty); yield return ("BorderBrush", Control.BorderBrushProperty);
        }
        else if (d is Border) { yield return ("Background", Border.BackgroundProperty); yield return ("BorderBrush", Border.BorderBrushProperty); }
        else if (d is Panel) yield return ("Background", Panel.BackgroundProperty);
        else if (d is TextBlock) { yield return ("Background", TextBlock.BackgroundProperty); yield return ("Foreground", TextElement.ForegroundProperty); }
    }

    private static bool IsSignal(Color c) => SignalColors.Contains($"#{c.R:X2}{c.G:X2}{c.B:X2}");

    private static string Describe(DependencyObject d)
    {
        static string One(DependencyObject o)
        {
            var type = o.GetType();
            var name = type.Namespace is "System.Windows.Controls" or "System.Windows.Controls.Primitives" ? type.Name : type.FullName;
            return o is FrameworkElement { Name.Length: > 0 } fe ? $"{name}#{fe.Name}" : name!;
        }
        var chain = new List<string> { One(d) };
        var cur = d;
        for (int i = 0; i < 3; i++)
        {
            cur = (cur as FrameworkElement)?.TemplatedParent ?? (cur is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(cur) : null) ?? LogicalTreeHelper.GetParent(cur);
            if (cur == null) break;
            chain.Add(One(cur));
        }
        return string.Join("<", chain);
    }

    /// <summary>Texte noir sur un bandeau de signalisation : la paire (fond, texte) est choisie ensemble.</summary>
    private static bool IsSignalText(DependencyObject d, Color c)
    {
        if (c is not { R: 0, G: 0, B: 0 }) return false;
        for (DependencyObject? cur = d; cur != null; cur = VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur))
        {
            var bg = cur switch { Border b => b.Background, Panel p => p.Background, Control ctl => ctl.Background, _ => null } as SolidColorBrush;
            if (bg is { Color.A: > 0 }) return IsSignal(bg.Color);
        }
        return false;
    }
}
