using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfPath = System.Windows.Shapes.Path;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>Construction logique des menus et de la barre d'outils à partir du registre de commandes (testable sans fenêtre) ; chaque élément porte un nom d'automatisation.</summary>
public static class MenuBuilder
{
    private static readonly string[] MenuNames = { "Fichier", "Édition", "Affichage", "Insertion", "Composants", "Borniers/Connecteurs", "Fils/Câbles", "Automates", "Implantation", "Rapports", "Catalogue d'articles", "Vérification", "Révisions", "Outils", "Fenêtre", "Aide" };

    /// <summary>Première rangée : enregistrer, annuler, rétablir, puis les accès rapides (spec 18 § 4).</summary>
    public static readonly string[] FileToolbarIds =
    {
        "file.save", "edit.undo", "edit.redo", "-", "file.open", "file.print", "view.zoom.fit",
    };

    /// <summary>Outils de dessin et d'insertion (montrés par le domaine « Schématique » ; liste conservée pour le contrôle du jeu d'icônes).</summary>
    public static readonly string[] DrawToolbarIds =
    {
        "draw.select", "symbol.insert", "draw.wire", "terminal.add", "-",
        "draw.line", "draw.rect", "draw.circle", "draw.arc", "draw.polyline", "draw.text", "-", "layout.dimension.add",
    };

    public static IEnumerable<string> ToolbarIds => FileToolbarIds.Concat(DrawToolbarIds).Where(i => i != "-");

    /// <summary>Langues proposées par le menu « Paramètres » (code = paramètre de <c>env.language.set</c>) ; noms dans leur propre langue.</summary>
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

    /// <summary>Contenu de la barre de menus : l'unique bouton « Menus », dont les sous-menus sont tous les menus (<see cref="BuildMenuList"/>).</summary>
    public static IReadOnlyList<MenuItem> BuildMenus(MainViewModel vm)
    {
        var title = Text.Get("shell.menus");
        var root = new MenuItem { Header = title, ToolTip = Text.Get("shell.menus.tip") };
        AutomationProperties.SetName(root, title);
        foreach (var menu in BuildMenuList(vm)) root.Items.Add(menu);
        if (vm.SimpleView)   // retour visible à l'affichage complet, sans chercher dans les menus
        {
            var all = new MenuItem { Header = Text.Get("simple.showall"), Command = vm.Cmd["view.simple.toggle"] };
            AutomationProperties.SetName(all, Text.Get("simple.showall"));
            root.Items.Add(new Separator());
            root.Items.Add(all);
        }
        return new[] { root };
    }

    /// <summary>Un élément par menu du registre, dans l'ordre des menus.</summary>
    public static IReadOnlyList<MenuItem> BuildMenuList(MainViewModel vm)
    {
        var reg = vm.Registry;
        var result = new List<MenuItem>();
        var icons = LoadIcons();
        var groupOf = GroupIndex(vm);
        foreach (var name in MenuNames.Concat(reg.All.Select(d => d.Menu)).Distinct())
        {
            var title = reg.MenuTitle(name);
            var top = new MenuItem { Header = title };
            AutomationProperties.SetName(top, PlainName(title));
            var ids = vm.MenuOrder.Where(i => vm.IsShown(i) && reg.Find(i)?.Menu == name).ToList();
            // plusieurs sous-catégories dans ce menu : regroupées (ordre des groupes, puis ordre d'origine) sous un titre chacune
            var keyed = ids.Select(i => groupOf.TryGetValue(i, out var g) ? g : (Order: int.MaxValue, Title: "")).ToList();
            bool titled = keyed.Select(k => k.Order).Distinct().Count() > 1;
            if (titled) ids = ids.Select((i, n) => (i, n)).OrderBy(p => keyed[p.n].Order).ThenBy(p => p.n).Select(p => p.i).ToList();
            string? currentGroup = null;
            foreach (var id in ids)
            {
                bool headed = false;
                if (titled && groupOf.TryGetValue(id, out var group) && group.Title != currentGroup)
                {
                    if (top.Items.Count > 0) top.Items.Add(new Separator());
                    top.Items.Add(GroupHeader(group.Title));
                    currentGroup = group.Title;
                    headed = true;   // le titre tient lieu de séparateur
                }
                if (AppearanceSubmenuIds.Contains(id)) { if (id == "appearance.open") top.Items.Add(MakeAppearanceMenu(vm, icons)); continue; }
                if (InterfaceSubmenuIds.Contains(id))
                {
                    if (id != "view.interface.set") continue;
                    if (!headed && top.Items.Count > 0) top.Items.Add(new Separator());
                    top.Items.Add(MakeInterfaceMenu(vm));
                    continue;
                }
                if (!headed && vm.SeparatorBefore(id) && top.Items.Count > 0) top.Items.Add(new Separator());
                var item = MakeItem(vm, id, icons);
                if (id == "view.simple.toggle") item.IsChecked = vm.SimpleView;   // les menus sont reconstruits à chaque bascule
                top.Items.Add(item);
                if (id == "file.open") top.Items.Add(MakeRecents(vm));
            }
            if (top.Items.Count > 0) result.Add(top);
        }
        return result;
    }

    /// <summary>Sous-catégorie de chaque commande (rang global et titre), d'après les groupes des domaines ; le premier domaine qui la cite l'emporte.</summary>
    private static Dictionary<string, (int Order, string Title)> GroupIndex(MainViewModel vm)
    {
        var map = new Dictionary<string, (int, string)>(StringComparer.Ordinal);
        int order = 0;
        foreach (var domain in LammeCAD.Application.Navigation.NavigationCatalog.Domains)
            foreach (var group in Panels.CommandGroups.For(domain.Id, vm.DomainCommandIds(domain)))
            {
                foreach (var id in group.All) map.TryAdd(id, (order, group.Title));
                order++;
            }
        return map;
    }

    public static IReadOnlyList<object> BuildToolbar(MainViewModel vm) => BuildFileToolbar(vm).Concat(BuildDrawToolbar(vm)).ToList();

    public static IReadOnlyList<object> BuildFileToolbar(MainViewModel vm) => Build(vm, FileToolbarIds);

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
            var sc = LammeCAD.Application.Commands.ShortcutRules.Display(reg.ShortcutOf(id));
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
        var icons = new ResourceDictionary { Source = new Uri("pack://application:,,,/LammeCAD;component/Themes/Icons.xaml", UriKind.Absolute) };
        foreach (var domain in IconDomains)
            icons.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri($"pack://application:,,,/LammeCAD;component/Themes/Icons.{domain}.xaml", UriKind.Absolute) });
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

    /// <summary>Géométrie de l'icône d'une clé (<c>tools.search</c>, <c>dock.add</c>…) des dictionnaires de domaine, nulle si absente.</summary>
    internal static Geometry? IconGeometry(string id) => LoadIcons()[IconKey(id)] as Geometry;

    /// <summary>Icône à une taille et un trait donnés en pixels (interface épurée : 20 px, trait de 1,8) ; remplace les références aux jetons d'échelle de l'icône.</summary>
    internal static FrameworkElement IconSized(FrameworkElement icon, double px, double strokePx)
    {
        icon.Width = px;
        icon.Height = px;
        if (icon is Viewbox { Child: Canvas canvas } && canvas.Children.OfType<WpfPath>().LastOrDefault() is { } stroke) stroke.StrokeThickness = strokePx * 16 / px;
        return icon;
    }

    /// <summary>Menu « Paramètres » : apparence, raccourcis, langue (le choix de langue est appliqué au prochain démarrage).</summary>
    public static MenuItem BuildSettingsMenu(MainViewModel vm)
    {
        var icons = LoadIcons();
        var title = Text.Get("shell.settings");
        var root = new MenuItem { Header = IconOrText(icons, "shell.settings", title), ToolTip = title };
        AutomationProperties.SetName(root, title);
        foreach (var id in new[] { "settings.open", "appearance.open", "env.shortcuts.config", "help.shortcuts.sheet" })
            if (vm.Registry.Find(id) != null) root.Items.Add(MakeItem(vm, id, icons));
        if (vm.Registry.Find("env.language.set") != null)
        {
            var languageTitle = Text.Get("mainwindowui.032");
            var language = new MenuItem { Header = languageTitle };
            AutomationProperties.SetName(language, languageTitle);
            var current = Text.Current.TwoLetterISOLanguageName;   // langue appliquée (le choix enregistré ne prend effet qu'au redémarrage)
            foreach (var (code, name) in LanguageChoices)
            {
                var item = new MenuItem { Header = name, Command = vm.Cmd["env.language.set"], CommandParameter = code, IsChecked = code == current };
                AutomationProperties.SetName(item, name);
                language.Items.Add(item);
            }
            root.Items.Add(language);
        }
        return root;
    }

    /// <summary>Bouton d'une commande pour la rangée des domaines : icône si elle existe, sinon libellé ; infobulle avec raccourci.</summary>
    internal static Button BuildCommandButton(MainViewModel vm, ResourceDictionary icons, string id)
    {
        var sc = LammeCAD.Application.Commands.ShortcutRules.Display(vm.Registry.ShortcutOf(id));
        var title = vm.Registry.Title(id);
        var plain = PlainName(title).Replace("…", "");
        var button = new Button
        {
            Content = icons[IconKey(id)] is Geometry g ? IconVisual(icons, id, g, typeof(ButtonBase)) : new TextBlock { Text = plain },
            Command = vm.Cmd[id], Padding = new Thickness(4, 2, 4, 2), MinWidth = 26, MinHeight = 26, Margin = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center, ToolTip = sc == null ? title : $"{title} ({sc})", Tag = id,
        };
        button.SetResourceReference(FrameworkElement.StyleProperty, ToolBar.ButtonStyleKey);
        ToolTipService.SetShowOnDisabled(button, true);
        AutomationProperties.SetName(button, plain);
        if (sc != null) AutomationProperties.SetAcceleratorKey(button, sc);
        return button;
    }

    /// <summary>Pictogramme du domaine Shell dans un hôte de menu, sinon texte.</summary>
    private static object IconOrText(ResourceDictionary icons, string id, string text) =>
        icons[IconKey(id)] is Geometry g ? IconVisual(icons, id, g, typeof(MenuItem)) : text;

    /// <summary>Titre de sous-catégorie dans un menu (petites capitales grisées, ni focalisable ni cliquable).</summary>
    internal static MenuItem GroupHeader(string title)
    {
        var item = new MenuItem { Header = title.ToUpper(Text.Current), Focusable = false, IsHitTestVisible = false };
        item.SetResourceReference(FrameworkElement.StyleProperty, "Volt.MenuGroupHeader");
        AutomationProperties.SetName(item, title);
        return item;
    }

    internal static MenuItem MakeItem(MainViewModel vm, string id, ResourceDictionary icons)
    {
        var title = vm.Registry.Title(id);
        var sc = LammeCAD.Application.Commands.ShortcutRules.Display(vm.Registry.ShortcutOf(id));
        var item = new MenuItem { Header = title, Command = vm.Cmd[id], InputGestureText = sc ?? "" };
        if (icons[IconKey(id)] is Geometry g) item.Icon = IconVisual(icons, id, g, typeof(MenuItem));
        AutomationProperties.SetName(item, PlainName(title).Replace("…", ""));
        if (sc != null) AutomationProperties.SetAcceleratorKey(item, sc);
        return item;
    }

    private static readonly HashSet<string> InterfaceSubmenuIds = new()
    {
        "view.interface.set", "view.dock.toggle", "view.card.toggle", "view.minibar.toggle", "view.statusbar.toggle", "view.rail.labels.toggle", "view.dock.reset",
    };

    /// <summary>
    /// Sous-menu « Interface » d'Affichage (spec 19) : habillage Épuré / Classique (<c>view.interface.set</c>), puis les éléments à afficher (dock, carte de propriétés,
    /// mini-barre, barre d'état, libellés du rail) et la réinitialisation du dock. Les coches sont relues à chaque ouverture.
    /// </summary>
    internal static MenuItem MakeInterfaceMenu(MainViewModel vm)
    {
        var title = Text.Get("chrome.interface.menu");
        var menu = new MenuItem { Header = title };
        AutomationProperties.SetName(menu, title);
        var sync = new List<Action>();
        MenuItem Radio(string mode, Func<bool> on)
        {
            var name = Text.Get("layouts.preset." + mode);
            var item = new MenuItem { Header = name, Command = vm.Cmd["view.interface.set"], CommandParameter = mode, IsCheckable = false };
            AutomationProperties.SetName(item, name);
            sync.Add(() => item.IsChecked = on());
            return item;
        }
        menu.Items.Add(Radio("epure", () => vm.Chrome.IsEpure));
        menu.Items.Add(Radio("classic", () => vm.Chrome.IsClassic));
        menu.Items.Add(new Separator());
        foreach (var (id, on) in new (string, Func<bool>)[]
        {
            ("view.dock.toggle", () => vm.Chrome.ShowDock), ("view.card.toggle", () => vm.Chrome.ShowCard), ("view.minibar.toggle", () => vm.Chrome.ShowMiniBar),
            ("view.statusbar.toggle", () => vm.Chrome.ShowStatusBar), ("view.toolbar.toggle", () => vm.Chrome.ShowToolBar), ("view.rail.labels.toggle", () => vm.Chrome.ShowRailLabels),
        })
        {
            var item = new MenuItem { Header = vm.Registry.Title(id), Command = vm.Cmd[id], IsCheckable = false };
            AutomationProperties.SetName(item, PlainName(vm.Registry.Title(id)));
            sync.Add(() => item.IsChecked = on());
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem(vm, "view.dock.reset", LoadIcons()));
        void Refresh() { foreach (var s in sync) s(); }
        menu.SubmenuOpened += (_, _) => Refresh();
        Refresh();
        return menu;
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
