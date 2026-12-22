using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Écran d'accueil : menu latéral (Accueil, Projets, Bibliothèque, Paramètres), salutation, deux actions principales, illustration au trait et cartes des projets
/// récents avec l'aperçu de leur premier folio. La fenêtre ne fait que CHOISIR une commande ; elle est exécutée une fois la fenêtre fermée. Toutes les couleurs
/// viennent des jetons <c>Volt.*</c>.
/// </summary>
public sealed class StartWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ContentControl _page = new() { Focusable = false };
    private readonly List<(Button Button, Border Tint, string Id)> _nav = new();
    private readonly TextBox _search = new() { Width = 300 };
    private readonly StackPanel _recentList = new();
    private readonly WrapPanel _cards = new();

    /// <summary>Commande choisie (et son paramètre), nulle si l'écran est fermé sans choix.</summary>
    internal (string Id, object? Parameter)? Choice { get; private set; }

    internal List<Button> ActionButtons { get; } = new();
    internal List<Button> RecentButtons { get; } = new();
    internal List<Button> ProjectCards { get; } = new();
    internal CheckBox ShowAtLaunch { get; } = new() { VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Page affichée : <c>home</c> ou <c>projects</c>.</summary>
    internal string Page { get; private set; } = "home";

    /// <summary>Affiche l'écran puis exécute la commande choisie.</summary>
    internal static void Run(MainViewModel vm, Window? owner)
    {
        var window = new StartWindow(vm) { Owner = owner };
        window.ShowDialog();
        if (window.Choice is { } c) vm.Registry.Execute(c.Id, c.Parameter);
    }

    /// <summary>Écran obligatoire du lancement : rend la commande choisie sans l'exécuter, nulle si l'écran est fermé (l'appelant quitte l'application).</summary>
    internal static (string Id, object? Parameter)? Pick(MainViewModel vm, Window? owner)
    {
        var window = new StartWindow(vm, required: true) { Owner = owner };
        window.ShowDialog();
        return window.Choice;
    }

    /// <summary>Écran obligatoire : ni « Afficher au démarrage » ni « Continuer sans projet » ; Bibliothèque et Paramètres (non modaux) masqués.</summary>
    internal bool Required { get; }

    public StartWindow(MainViewModel vm, bool required = false)
    {
        _vm = vm;
        Required = required;
        Resources.MergedDictionaries.Add(Visuals.Styles());
        Title = Text.Get("start.title");
        Width = 1120; Height = 720; MinWidth = 860; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetName(this, Title);
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");
        SetResourceReference(FontFamilyProperty, "Volt.FontFamily");
        SetResourceReference(FontSizeProperty, "Volt.FontSize");

        var root = new DockPanel();
        var side = Sidebar();
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(side);
        root.Children.Add(_page);
        Content = root;
        _search.TextChanged += (_, _) => FilterCards();
        Show("home");
        Loaded += (_, _) => ActionButtons.FirstOrDefault()?.Focus();
    }

    // ---------- menu latéral ----------

    private FrameworkElement Sidebar()
    {
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 22, 18, 26) };
        brand.Children.Add(Logo(30));
        var name = Visuals.Title("LammeCAD", 17);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(10, 0, 0, 0);
        brand.Children.Add(name);

        var nav = new StackPanel { Margin = new Thickness(12, 0, 12, 0) };
        nav.Children.Add(NavItem("home", "shell.home", "start.nav.home"));
        nav.Children.Add(NavItem("projects", "rail.project", "start.nav.projects"));
        if (!Required)
        {
            nav.Children.Add(NavItem("library", "rail.symbols", "start.nav.library"));
            nav.Children.Add(NavItem("settings", "shell.settings", "start.nav.settings"));
        }

        ShowAtLaunch.Content = Text.Get("start.show");
        ShowAtLaunch.SetResourceReference(ForegroundProperty, "Volt.TextMuted");
        AutomationProperties.SetName(ShowAtLaunch, Text.Get("start.show"));
        ShowAtLaunch.IsChecked = _vm.ShowStartScreenAtLaunch;
        ShowAtLaunch.Click += (_, _) => _vm.StorePreference(PrefKeys.StartScreen, ShowAtLaunch.IsChecked == true);
        ShowAtLaunch.Margin = new Thickness(20, 0, 16, 10);

        var closeKey = Required ? "start.quit" : "start.close";
        var close = new Button { Content = Visuals.IconText("shell.chevron", Text.Get(closeKey), "Volt.TextMuted"), IsCancel = true, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(12, 0, 12, 8) };
        close.Style = (Style)Resources["Modern.Flat"];
        close.SetResourceReference(ForegroundProperty, "Volt.TextMuted");
        close.HorizontalContentAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(close, Text.Get(closeKey));
        close.Click += (_, _) => Close();

        var bottom = new StackPanel { Children = { close, User() } };
        if (!Required) bottom.Children.Insert(0, ShowAtLaunch);
        var dock = new DockPanel();
        DockPanel.SetDock(brand, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(brand);
        dock.Children.Add(bottom);
        dock.Children.Add(nav);
        var side = new Border { Width = 236, Child = dock, BorderThickness = new Thickness(0, 0, 1, 0) };
        side.SetResourceReference(Border.BackgroundProperty, "Volt.SurfaceAlt");
        side.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        return side;
    }

    /// <summary>Logo : carré d'accent arrondi portant l'éclair.</summary>
    internal static FrameworkElement Logo(double size)
    {
        var square = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.26) };
        square.SetResourceReference(Border.BackgroundProperty, "Volt.Accent");
        var path = new System.Windows.Shapes.Path { Data = (Geometry)MenuBuilder.LoadIcons()[MenuBuilder.IconKey("shell.bolt")], Width = 16, Height = 16 };
        path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Volt.OnAccent");
        square.Child = new Viewbox { Width = size * 0.6, Height = size * 0.6, Child = new Canvas { Width = 16, Height = 16, Children = { path } } };
        return square;
    }

    private Button NavItem(string id, string icon, string key)
    {
        var tint = new Border { Visibility = Visibility.Collapsed };   // page affichée : pastille pleine d'accent (style « Cartes »)
        tint.SetResourceReference(Border.BackgroundProperty, "Volt.Accent");
        tint.SetResourceReference(Border.CornerRadiusProperty, "Volt.RadiusPill");
        var row = Visuals.IconText(icon, Text.Get(key), "Volt.TextMuted");
        row.Margin = new Thickness(12, 9, 12, 9);
        var button = new Button { Content = new Grid { Children = { tint, row } }, Padding = new Thickness(0), Margin = new Thickness(0, 1, 0, 1), Tag = id };
        button.Style = (Style)Resources["Modern.Flat"];
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(button, Text.Get(key));
        button.Click += (_, _) =>
        {
            switch (id)
            {
                case "library": Choose("window.space.toggle", "symbols"); break;
                case "settings": Choose("settings.open"); break;
                default: Show(id); break;
            }
        };
        _nav.Add((button, tint, id));
        return button;
    }

    private static FrameworkElement User()
    {
        var name = DisplayName();
        var avatar = new Grid { Width = 32, Height = 32 };
        var disc = new Border { CornerRadius = new CornerRadius(16) };
        disc.SetResourceReference(Border.BackgroundProperty, "Volt.Accent");
        var initials = new TextBlock { Text = Initials(name), FontWeight = FontWeights.SemiBold, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        initials.SetResourceReference(TextBlock.ForegroundProperty, "Volt.OnAccent");
        avatar.Children.Add(disc);
        avatar.Children.Add(initials);
        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 8, 16, 18), Children = { avatar, label } };
        AutomationProperties.SetName(row, name);
        return row;
    }

    /// <summary>Nom de la session Windows, initiale en capitale.</summary>
    internal static string DisplayName()
    {
        var name = Environment.UserName;
        return string.IsNullOrWhiteSpace(name) ? "" : char.ToUpper(name[0], CultureInfo.CurrentCulture) + name[1..];
    }

    internal static string Initials(string name)
    {
        var parts = name.Split(new[] { ' ', '.', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "?";
        var s = parts.Length >= 2 ? $"{parts[0][0]}{parts[1][0]}" : parts[0][..Math.Min(2, parts[0].Length)];
        return s.ToUpper(CultureInfo.CurrentCulture);
    }

    /// <summary>Affiche une page (<c>home</c>, <c>projects</c>).</summary>
    internal void Show(string page)
    {
        Page = page;
        foreach (var (button, tint, id) in _nav)
        {
            bool on = id == page;
            tint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            var row = (StackPanel)((Grid)button.Content).Children[1];
            foreach (var child in row.Children.OfType<FrameworkElement>())
            {
                if (child is TextBlock t) { t.SetResourceReference(TextBlock.ForegroundProperty, on ? "Volt.OnAccent" : "Volt.Text"); t.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal; }
                else if (child is Viewbox { Child: Canvas { Children: [System.Windows.Shapes.Path p] } }) p.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, on ? "Volt.OnAccent" : "Volt.TextMuted");
            }
        }
        ActionButtons.Clear();
        RecentButtons.Clear();
        ProjectCards.Clear();
        _page.Content = page == "projects" ? ProjectsPage() : HomePage();
    }

    // ---------- page d'accueil ----------

    private FrameworkElement HomePage()
    {
        var column = new StackPanel { Margin = new Thickness(40, 22, 40, 24) };
        column.Children.Add(SearchRow());
        column.Children.Add(Hero());

        var head = new DockPanel { Margin = new Thickness(0, 34, 0, 14) };
        var label = new TextBlock { Text = Text.Get("start.recent.all"), VerticalAlignment = VerticalAlignment.Center };
        var arrow = Visuals.Icon("shell.chevron", 14, "Volt.Accent");
        arrow.Margin = new Thickness(6, 0, 0, 0);
        var all = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, arrow } }, Padding = new Thickness(8, 4, 8, 4) };
        all.Style = (Style)Resources["Modern.Flat"];
        all.SetResourceReference(ForegroundProperty, "Volt.Accent");
        AutomationProperties.SetName(all, Text.Get("start.recent.all"));
        all.Click += (_, _) => Show("projects");
        DockPanel.SetDock(all, Dock.Right);
        head.Children.Add(all);
        head.Children.Add(Visuals.Title(Text.Get("start.recent.title"), 16));
        column.Children.Add(head);

        if (_cards.Parent is Panel oldCards) oldCards.Children.Remove(_cards);   // la page est reconstruite à chaque affichage
        _cards.Children.Clear();
        _cards.Margin = new Thickness(-8, 0, -8, 0);
        var paths = _vm.Settings.RecentProjects.ToList();
        foreach (var path in paths) _cards.Children.Add(ProjectCard(path));
        column.Children.Add(paths.Count == 0 ? NoRecent() : _cards);
        FilterCards();
        return new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    private FrameworkElement SearchRow()
    {
        var icon = Visuals.Icon("tools.search", 15, "Volt.TextMuted");
        icon.Margin = new Thickness(12, 0, 0, 0);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        var hint = Visuals.Muted(Text.Get("start.search"));
        hint.Margin = new Thickness(36, 0, 0, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.IsHitTestVisible = false;
        _search.Padding = new Thickness(32, 6, 8, 6);
        AutomationProperties.SetName(_search, Text.Get("start.search"));
        _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_search.Parent is Panel old) old.Children.Remove(_search);
        return new Grid { HorizontalAlignment = HorizontalAlignment.Left, Children = { _search, icon, hint } };
    }

    private FrameworkElement Hero()
    {
        var greeting = Visuals.Title(Text.Format("start.hello", DisplayName()), 30);
        greeting.Margin = new Thickness(0, 30, 0, 6);
        var sub = new TextBlock { Text = Text.Get("start.ready"), FontSize = 17, TextWrapping = TextWrapping.Wrap };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");

        var create = new Button { Content = Visuals.IconText("dock.add", Text.Get("start.new"), "Volt.OnAccent"), Padding = new Thickness(18, 10, 20, 10), Margin = new Thickness(0, 0, 12, 0) };
        create.Style = (Style)Resources["Modern.Primary"];
        var open = new Button { Content = Visuals.IconText("file.open", Text.Get("start.open"), "Volt.Accent"), Padding = new Thickness(18, 10, 20, 10) };
        open.Style = (Style)Resources["Modern.Outline"];
        open.SetResourceReference(ForegroundProperty, "Volt.Accent");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 26, 0, 0) };
        foreach (var (button, key, command) in new[] { (create, "start.new", "file.new"), (open, "start.open", "file.open") })
        {
            if (_vm.Registry.Find(command) == null) continue;
            AutomationProperties.SetName(button, Text.Get(key));
            AutomationProperties.SetHelpText(button, Text.Get(key + ".hint"));
            button.Tag = command;
            button.Click += (_, _) => Choose(command);
            ActionButtons.Add(button);
            buttons.Children.Add(button);
        }

        // actions secondaires : liens discrets sous les deux boutons
        var more = new WrapPanel { Margin = new Thickness(-8, 14, 0, 0) };
        foreach (var (icon, key, command) in new[] { ("shell.template", "start.template", "file.new.template"), ("file.import.assistant", "start.import", "file.import.assistant") })
            if (_vm.Registry.Find(command) != null) more.Children.Add(Link(icon, key, command));

        var left = new StackPanel { Children = { greeting, sub, buttons, more }, VerticalAlignment = VerticalAlignment.Center };
        var art = Pylon();
        art.HorizontalAlignment = HorizontalAlignment.Right;
        art.VerticalAlignment = VerticalAlignment.Bottom;
        return new Grid { MinHeight = 250, Children = { art, left } };
    }

    /// <summary>Illustration au trait : pylône haute tension et ses lignes (dessin original, couleurs des jetons).</summary>
    private static FrameworkElement Pylon()
    {
        const string tower = "M170,230 L196,50 L200,20 L204,50 L230,230 M196,50 H204 M140,70 H260 M150,106 H250 M188,106 L212,70 M188,70 L212,106 "
            + "M182,150 L218,106 M182,106 L218,150 M176,192 L224,150 M176,150 L224,192 M172,228 L228,192 M172,192 L228,228 M140,70 L196,56 M260,70 L204,56 "
            + "M150,106 L192,90 M250,106 L208,90 M142,70 V82 M258,70 V82 M152,106 V118 M248,106 V118";
        const string lines = "M142,82 Q60,124 0,108 M258,82 Q330,122 400,102 M152,118 Q70,154 0,140 M248,118 Q330,156 400,134";
        var t = new System.Windows.Shapes.Path { Data = Geometry.Parse(tower), StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round };
        t.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Volt.TextMuted");
        var l = new System.Windows.Shapes.Path { Data = Geometry.Parse(lines), StrokeThickness = 1.3, Opacity = 0.8 };
        l.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Volt.Accent");
        var ground = new System.Windows.Shapes.Path { Data = Geometry.Parse("M90,232 H310"), StrokeThickness = 1.2, Opacity = 0.6 };
        ground.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Volt.Border");
        var canvas = new Canvas { Width = 400, Height = 240, Children = { l, ground, t } };
        return new Viewbox { Width = 360, Height = 216, Child = canvas, Opacity = 0.75, IsHitTestVisible = false };
    }

    private Button ProjectCard(string path)
    {
        bool local = LocalPaths.IsLocalAbsolute(path);
        bool exists = local && File.Exists(path);   // jamais de sonde sur un chemin réseau au démarrage
        bool usable = exists || !local;

        var preview = new Border { Height = 132, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), ClipToBounds = true };
        preview.SetResourceReference(Border.BackgroundProperty, "Volt.Bg");
        preview.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");
        var placeholder = Visuals.Icon("shell.file", 30, "Volt.TextMuted", 1.2);
        placeholder.HorizontalAlignment = HorizontalAlignment.Center;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        preview.Child = placeholder;
        if (exists) LoadPreview(preview, path);

        var name = Visuals.Title(Path.GetFileNameWithoutExtension(path), 13.5);
        var when = Visuals.Muted(exists ? Ago(File.GetLastWriteTime(path), DateTime.Now) : usable ? CompactPath(Path.GetDirectoryName(path) ?? path, 34) : Text.Get("start.recent.missing"));
        var more = new Button { Content = Visuals.Icon("shell.more", 16, "Volt.TextMuted"), Padding = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
        more.Style = (Style)Resources["Modern.Flat"];
        AutomationProperties.SetName(more, Text.Format("start.card.menu", Path.GetFileNameWithoutExtension(path)));
        more.ContextMenu = CardMenu(path, usable);
        more.Click += (_, e) => { more.ContextMenu.PlacementTarget = more; more.ContextMenu.IsOpen = true; e.Handled = true; };
        var info = new DockPanel { Margin = new Thickness(2, 10, 0, 0) };
        DockPanel.SetDock(more, Dock.Right);
        info.Children.Add(more);
        info.Children.Add(new StackPanel { Children = { name, when } });

        var button = new Button { Content = new StackPanel { Children = { preview, info } }, Width = 232, Margin = new Thickness(8), Padding = new Thickness(10, 10, 8, 10), Tag = path, ToolTip = path };
        button.Style = (Style)Resources["Modern.Card"];
        AutomationProperties.SetName(button, Path.GetFileNameWithoutExtension(path));
        if (usable) button.Click += (_, _) => Choose("file.open", path);
        else
        {
            // fichier introuvable : la carte est atténuée et ouvre son menu (« Retirer ») au lieu d'ouvrir le projet
            button.Opacity = 0.6;
            button.Click += (_, _) => { more.ContextMenu.PlacementTarget = button; more.ContextMenu.IsOpen = true; };
        }
        ProjectCards.Add(button);
        return button;
    }

    private void LoadPreview(Border preview, string path)
    {
        const double scale = 1.5;   // aperçu net sur un écran à 150 %
        var task = ProjectThumbnails.RenderAsync(path, _vm.Catalog, (int)(230 * scale), (int)(132 * scale));
        if (task.IsCompleted) { Apply(task); return; }
        task.ContinueWith(Apply, TaskScheduler.FromCurrentSynchronizationContext());

        void Apply(Task<System.Windows.Media.Imaging.BitmapSource?> t)
        {
            if (t.Status != TaskStatus.RanToCompletion || t.Result is not { } bmp) return;
            preview.Child = new Image { Source = bmp, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
        }
    }

    private ContextMenu CardMenu(string path, bool usable)
    {
        var menu = new ContextMenu();
        if (usable)
        {
            menu.Items.Add(MenuItem(Text.Get("start.card.open"), () => Choose("file.open", path)));
            menu.Items.Add(MenuItem(Text.Get("start.readonly"), () => Choose("file.open.readonly", path)));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(MenuItem(Text.Get("start.recent.forget"), () => Forget(path)));
        return menu;
    }

    private static MenuItem MenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private void Forget(string path)
    {
        _vm.ForgetRecent(path);
        Show(Page);
    }

    private void FilterCards()
    {
        var q = _search.Text.Trim();
        foreach (var card in ProjectCards)
            card.Visibility = q.Length == 0 || Path.GetFileNameWithoutExtension((string)card.Tag).Contains(q, StringComparison.CurrentCultureIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>« Modifié il y a 2 h », « il y a 3 j »… ; au-delà d'une semaine, la date.</summary>
    internal static string Ago(DateTime then, DateTime now)
    {
        var d = now - then;
        if (d < TimeSpan.FromMinutes(1)) return Text.Get("start.ago.now");
        if (d < TimeSpan.FromHours(1)) return Text.Format("start.ago.minutes", (int)d.TotalMinutes);
        if (d < TimeSpan.FromDays(1)) return Text.Format("start.ago.hours", (int)d.TotalHours);
        if (d < TimeSpan.FromDays(7)) return Text.Format("start.ago.days", (int)d.TotalDays);
        return Text.Format("start.ago.date", then.ToString("d MMM yyyy", CultureInfo.CurrentCulture));
    }

    // ---------- page « Projets » ----------

    private FrameworkElement ProjectsPage()
    {
        var column = new StackPanel { Margin = new Thickness(40, 30, 40, 24) };
        column.Children.Add(Visuals.Title(Text.Get("start.nav.projects"), 26));
        var sub = Visuals.Muted(Text.Get("start.projects.sub"), wrap: true);
        sub.Margin = new Thickness(0, 4, 0, 20);
        column.Children.Add(sub);

        var actions = new WrapPanel { Margin = new Thickness(-8, 0, 0, 18) };
        foreach (var (icon, key, command) in new[]
        {
            ("dock.add", "start.new", "file.new"), ("shell.template", "start.template", "file.new.template"), ("file.open", "start.open", "file.open"),
            ("file.import.assistant", "start.import", "file.import.assistant"),
        })
            if (_vm.Registry.Find(command) != null)
            {
                var button = Link(icon, key, command);
                button.Style = (Style)Resources["Modern.Outline"];
                button.Margin = new Thickness(8, 0, 0, 8);
                ActionButtons.Add(button);
                actions.Children.Add(button);
            }
        column.Children.Add(actions);

        var title = Visuals.Muted(Text.Get("start.recent").ToUpper(CultureInfo.CurrentCulture));
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(0, 8, 0, 8);
        column.Children.Add(title);
        column.Children.Add(Recent());
        column.Children.Add(MoreLinks());
        return new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    private FrameworkElement Recent()
    {
        var list = _recentList;
        if (list.Parent is Panel oldList) oldList.Children.Remove(list);
        list.Children.Clear();
        var paths = _vm.Settings.RecentProjects.ToList();
        if (paths.Count == 0)
        {
            list.Children.Add(NoRecent());
        }
        foreach (var path in paths)
        {
            list.Children.Add(Line());
            list.Children.Add(RecentRow(path));
        }
        if (paths.Count > 0) list.Children.Add(Line());
        return list;
    }

    /// <summary>Aucun projet récent : le message, et de quoi en commencer un.</summary>
    private FrameworkElement NoRecent()
    {
        var text = Visuals.Muted(Text.Get("start.recent.none"), wrap: true);
        text.Margin = new Thickness(0, 12, 0, 10);
        var create = Link("dock.add", "start.new", "file.new");
        create.Style = (Style)Resources["Modern.Outline"];
        create.HorizontalAlignment = HorizontalAlignment.Left;
        return new StackPanel { Children = { text, create } };
    }

    private static Border Line()
    {
        var line = new Border { Height = 1 };
        line.SetResourceReference(Border.BackgroundProperty, "Volt.Border");
        return line;
    }

    private FrameworkElement RecentRow(string path)
    {
        bool local = LocalPaths.IsLocalAbsolute(path);
        bool exists = local && File.Exists(path);
        var name = new TextBlock { Text = Path.GetFileNameWithoutExtension(path), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var dir = CompactPath(Path.GetDirectoryName(path) ?? path, 56);
        var where = Visuals.Muted(exists || !local ? dir : $"{Text.Get("start.recent.missing")} — {dir}");
        where.VerticalAlignment = VerticalAlignment.Center;
        where.Margin = new Thickness(14, 0, 14, 0);
        var icon = Visuals.Icon("shell.file", 16, "Volt.TextMuted", 1.3);
        icon.Margin = new Thickness(0, 0, 12, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var date = Visuals.Muted(exists ? Ago(File.GetLastWriteTime(path), DateTime.Now) : "");
        date.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(date, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(date);
        row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { name, where } });
        var button = new Button { Content = row, Tag = path, ToolTip = path, IsEnabled = exists || !local, Padding = new Thickness(8, 10, 8, 10) };
        button.Style = (Style)Resources["Modern.Flat"];
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(button, Path.GetFileNameWithoutExtension(path));
        button.Click += (_, _) => Choose("file.open", path);
        RecentButtons.Add(button);
        if (!local || exists) return button;

        // fichier introuvable : la ligne est désactivée, seul « Retirer » reste cliquable (bouton frère, pas enfant de la ligne)
        var forget = new Button { Content = Text.Get("start.recent.forget"), Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        forget.Style = (Style)Resources["Modern.Flat"];
        forget.SetResourceReference(ForegroundProperty, "Volt.TextMuted");
        AutomationProperties.SetName(forget, $"{Text.Get("start.recent.forget")} {Path.GetFileNameWithoutExtension(path)}");
        forget.Click += (_, _) => Forget(path);
        var line = new DockPanel();
        DockPanel.SetDock(forget, Dock.Right);
        line.Children.Add(forget);
        line.Children.Add(button);
        return line;
    }

    /// <summary>Chemin raccourci au milieu (« C:\\Users\\…\\dossier ») : le début (lecteur) et la fin (dossier du projet) restent lisibles.</summary>
    internal static string CompactPath(string path, int max)
    {
        if (path.Length <= max) return path;
        var parts = path.Split(Path.DirectorySeparatorChar);
        if (parts.Length < 3) return "…" + path[^(max - 1)..];
        string head = parts[0] + Path.DirectorySeparatorChar + parts[1];
        string tail = parts[^1];
        for (int i = parts.Length - 2; i > 1 && head.Length + tail.Length + parts[i].Length + 3 <= max; i--) tail = parts[i] + Path.DirectorySeparatorChar + tail;
        var result = head + Path.DirectorySeparatorChar + "…" + Path.DirectorySeparatorChar + tail;
        return result.Length <= max ? result : "…" + path[^(max - 1)..];
    }

    private FrameworkElement MoreLinks()
    {
        var row = new WrapPanel { Margin = new Thickness(-8, 18, 0, 0) };
        row.Children.Add(Link("shell.lock", "start.readonly", "file.open.readonly"));
        row.Children.Add(Link("shell.restore", "start.recovery", "file.recovery.list"));
        row.Children.Add(Link("shell.keyboard", "start.shortcuts", "help.shortcuts.sheet"));
        row.Children.Add(Link("shell.book", "start.docs", "help.docs.open"));
        return row;
    }

    private Button Link(string icon, string key, string command)
    {
        var button = new Button { Content = Visuals.IconText(icon, Text.Get(key), "Volt.TextMuted"), Padding = new Thickness(8, 6, 10, 6), Margin = new Thickness(0, 0, 4, 0) };
        button.Style = (Style)Resources["Modern.Flat"];
        button.SetResourceReference(ForegroundProperty, "Volt.TextMuted");
        AutomationProperties.SetName(button, Text.Get(key));
        button.Click += (_, _) => Choose(command);
        button.IsEnabled = _vm.Registry.Find(command) != null;
        return button;
    }

    private void Choose(string id, object? parameter = null)
    {
        Choice = (id, parameter);
        Close();
    }
}
