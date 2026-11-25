using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfPath = System.Windows.Shapes.Path;
using VoltCAD.Application.Localization;
using VoltCAD.UI.ViewModels;

namespace VoltCAD.UI;

/// <summary>Construction logique des menus et de la barre d'outils à partir du registre de commandes (testable sans fenêtre) ; chaque élément porte un nom d'automatisation.</summary>
public static class MenuBuilder
{
    private static readonly string[] MenuNames = { "Fichier", "Édition", "Affichage", "Insertion", "Composants", "Borniers/Connecteurs", "Fils/Câbles", "Automates", "Implantation", "Rapports", "Catalogue d'articles", "Vérification", "Révisions", "Outils", "Fenêtre", "Aide" };

    /// <summary>Barre 1 : fichier, édition, annuler/rétablir, zoom, impression, thème (la liste de langue s'ajoute après).</summary>
    public static readonly string[] FileToolbarIds =
    {
        "file.new", "file.open", "file.save", "file.print", "-", "edit.undo", "edit.redo", "-",
        "view.zoom.in", "view.zoom.out", "view.zoom.fit", "-", "view.theme.toggle",
    };

    /// <summary>Barre 2 : outils de dessin et d'insertion.</summary>
    public static readonly string[] DrawToolbarIds =
    {
        "draw.select", "symbol.insert", "draw.wire", "terminal.add", "-",
        "draw.line", "draw.rect", "draw.circle", "draw.arc", "draw.polyline", "draw.text", "-", "layout.dimension.add",
    };

    public static IEnumerable<string> ToolbarIds => FileToolbarIds.Concat(DrawToolbarIds).Where(i => i != "-");

    /// <summary>Langues proposées par la liste de la barre 1 (code = paramètre de <c>env.language.set</c>) ; noms dans leur propre langue.</summary>
    public static readonly (string Code, string Name)[] LanguageChoices = { ("fr", "Français"), ("en", "English") };

    /// <summary>Libellé sans marque de mnémonique (« _Fichier » → « Fichier », « __ » → « _ »).</summary>
    public static string PlainName(string header)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < header.Length; i++)
        {
            if (header[i] == '_' && i + 1 < header.Length) { sb.Append(header[++i]); continue; }
            if (header[i] == '_') continue;
            sb.Append(header[i]);
        }
        return sb.ToString();
    }

    public static IReadOnlyList<MenuItem> BuildMenus(MainViewModel vm)
    {
        var reg = vm.Registry;
        var result = new List<MenuItem>();
        var icons = LoadIcons();
        foreach (var name in MenuNames.Concat(reg.All.Select(d => d.Menu)).Distinct())
        {
            var title = reg.MenuTitle(name);
            var top = new MenuItem { Header = title };
            AutomationProperties.SetName(top, PlainName(title));
            foreach (var id in vm.MenuOrder.Where(i => reg.Find(i)?.Menu == name))
            {
                if (AppearanceSubmenuIds.Contains(id)) { if (id == "appearance.open") top.Items.Add(MakeAppearanceMenu(vm, icons)); continue; }
                if (vm.SeparatorBefore(id) && top.Items.Count > 0) top.Items.Add(new Separator());
                top.Items.Add(MakeItem(vm, id, icons));
                if (id == "file.open") top.Items.Add(MakeRecents(vm));
            }
            if (top.Items.Count > 0) result.Add(top);
        }
        return result;
    }

    public static IReadOnlyList<object> BuildToolbar(MainViewModel vm) => BuildFileToolbar(vm).Concat(BuildDrawToolbar(vm)).ToList();

    public static IReadOnlyList<object> BuildFileToolbar(MainViewModel vm)
    {
        var result = Build(vm, FileToolbarIds);
        if (vm.Registry.Find("env.language.set") != null) { result.Add(new Separator()); result.Add(BuildLanguageSelector(vm)); }
        return result;
    }

    public static IReadOnlyList<object> BuildDrawToolbar(MainViewModel vm) => Build(vm, DrawToolbarIds);

    private static List<object> Build(MainViewModel vm, IEnumerable<string> ids)
    {
        var reg = vm.Registry;
        var icons = LoadIcons();
        var result = new List<object>();
        foreach (var id in ids)
        {
            if (id == "-") { if (result.Count > 0 && result[^1] is not Separator) result.Add(new Separator()); continue; }
            if (reg.Find(id) == null) continue;
            var sc = reg.ShortcutOf(id);
            var title = reg.Title(id);
            var button = new Button
            {
                Content = icons[IconKey(id)] is Geometry g ? IconVisual(icons, id, g, typeof(ButtonBase)) : title.Replace("…", ""),
                Command = vm.Cmd[id], Padding = new Thickness(4), MinWidth = 26, MinHeight = 26,
                ToolTip = sc == null ? title : $"{title} ({sc})",
            };
            AutomationProperties.SetName(button, PlainName(title).Replace("…", ""));
            if (sc != null) AutomationProperties.SetAcceleratorKey(button, sc);
            result.Add(button);
        }
        if (result.Count > 0 && result[^1] is Separator) result.RemoveAt(result.Count - 1);
        return result;
    }

    /// <summary>Clé de l'icône vectorielle d'une commande (<c>Themes/Icons.xaml</c>).</summary>
    public static string IconKey(string id) => "Icon." + id;

    /// <summary>Dictionnaire des icônes (<c>Themes/Icons.xaml</c>).</summary>
    internal static ResourceDictionary LoadIcons()
    {
        var icons = new ResourceDictionary { Source = new Uri("pack://application:,,,/VoltCAD;component/Themes/Icons.xaml", UriKind.Absolute) };
        foreach (var domain in IconDomains)
            icons.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/VoltCAD;component/Themes/Icons.{domain}.xaml", UriKind.Absolute) });
        return icons;
    }

    /// <summary>Dictionnaires d'icônes de domaine (spec 18 § 2), fusionnés au dictionnaire principal.</summary>
    internal static readonly string[] IconDomains = { "Shell", "Explorer", "Inspector", "Canvas", "Exchange", "Layouts" };

    /// <summary>
    /// Icône d'une commande : grille de 16 dessinée dans un <see cref="Viewbox"/> de <c>Volt.IconGrid</c> (16, 20 ou 24 px selon l'échelle), trait de <c>Volt.IconStroke</c>,
    /// surfaces fermées remplies à <c>Volt.IconFillOpacity</c> (0 en style « contour », positif en style « plein ») ; la couleur est le texte de l'hôte (<paramref name="host"/>).
    /// </summary>
    internal static FrameworkElement IconVisual(ResourceDictionary icons, string id, Geometry g, Type host)
    {
        Binding Foreground() => new("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, host, 1) };
        var canvas = new Canvas { Width = 16, Height = 16, SnapsToDevicePixels = true };
        if (icons[IconKey(id) + ".fill"] is Geometry fill)
        {
            var area = new WpfPath { Data = fill, StrokeThickness = 0, IsHitTestVisible = false };
            area.SetBinding(Shape.FillProperty, Foreground());
            area.SetResourceReference(UIElement.OpacityProperty, "Volt.IconFillOpacity");
            canvas.Children.Add(area);
        }
        var p = new WpfPath { Data = g, Width = 16, Height = 16, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, SnapsToDevicePixels = true };
        p.SetResourceReference(Shape.StrokeThicknessProperty, "Volt.IconStroke");   // épaisseur : jeton d'application, jamais de valeur figée
        p.SetBinding(Shape.StrokeProperty, Foreground());
        canvas.Children.Add(p);
        var box = new Viewbox { Child = canvas, Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
        box.SetResourceReference(FrameworkElement.WidthProperty, "Volt.IconGrid");
        box.SetResourceReference(FrameworkElement.HeightProperty, "Volt.IconGrid");
        var dim = new Style(typeof(Viewbox));
        dim.Triggers.Add(new DataTrigger
        {
            Binding = new Binding("IsEnabled") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, host, 1) }, Value = false,
            Setters = { new Setter(UIElement.OpacityProperty, 0.45) },
        });
        box.Style = dim;
        return box;
    }

    /// <summary>Liste de langue (commande <c>env.language.set</c>) : le choix est enregistré, appliqué au prochain démarrage.</summary>
    public static ComboBox BuildLanguageSelector(MainViewModel vm)
    {
        var combo = new ComboBox { MinWidth = 86, ToolTip = Text.Get("mainwindowui.032") };
        combo.SetResourceReference(FrameworkElement.StyleProperty, "VoltCombo");   // style thématisé (Themes/Controls.xaml), résolu une fois la liste dans la fenêtre
        AutomationProperties.SetName(combo, Text.Get("mainwindowui.032"));
        var current = Text.Current.TwoLetterISOLanguageName;   // langue appliquée (le choix enregistré ne prend effet qu'au redémarrage)
        foreach (var (code, name) in LanguageChoices)
        {
            var item = new ComboBoxItem { Content = name, Tag = code };
            combo.Items.Add(item);
            if (code == current) combo.SelectedItem = item;
        }
        combo.SelectionChanged += (_, e) =>
        {
            if (e.AddedItems.Count == 1 && e.RemovedItems.Count == 1 && e.AddedItems[0] is ComboBoxItem { Tag: string code }) vm.Registry.Execute("env.language.set", code);
        };
        return combo;
    }

    private static MenuItem MakeItem(MainViewModel vm, string id, ResourceDictionary icons)
    {
        var title = vm.Registry.Title(id);
        var sc = vm.Registry.ShortcutOf(id);
        var item = new MenuItem { Header = title, Command = vm.Cmd[id], InputGestureText = sc ?? "" };
        if (icons[IconKey(id)] is Geometry g) item.Icon = IconVisual(icons, id, g, typeof(MenuItem));
        AutomationProperties.SetName(item, PlainName(title).Replace("…", ""));
        if (sc != null) AutomationProperties.SetAcceleratorKey(item, sc);
        return item;
    }

    private static readonly HashSet<string> AppearanceSubmenuIds = new() { "appearance.open", "appearance.theme.apply", "appearance.reset" };

    /// <summary>Sous-menu « Apparence » : fenêtre, thèmes intégrés (<c>appearance.theme.apply</c> avec le nom en paramètre), réinitialisation.</summary>
    private static MenuItem MakeAppearanceMenu(MainViewModel vm, ResourceDictionary icons)
    {
        var title = Text.Get("appearance.title");
        var menu = new MenuItem { Header = title };
        AutomationProperties.SetName(menu, PlainName(title));
        menu.Items.Add(MakeItem(vm, "appearance.open", icons));
        menu.Items.Add(new Separator());
        foreach (var theme in vm.Themes.BuiltIn)
        {
            var item = new MenuItem { Header = theme.Name.Replace("_", "__"), Command = vm.Cmd["appearance.theme.apply"], CommandParameter = theme.Name };
            AutomationProperties.SetName(item, theme.Name);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem(vm, "appearance.reset", icons));
        return menu;
    }

    private static MenuItem MakeRecents(MainViewModel vm)
    {
        var header = Text.Get("mainwindowxaml.006");
        var recents = new MenuItem { Header = header, IsEnabled = vm.RecentProjects.Count > 0 };
        AutomationProperties.SetName(recents, PlainName(header));
        foreach (var p in vm.RecentProjects)
        {
            var item = new MenuItem { Header = p.Replace("_", "__"), Command = vm.Cmd["file.open"], CommandParameter = p };
            AutomationProperties.SetName(item, p);
            recents.Items.Add(item);
        }
        return recents;
    }
}
