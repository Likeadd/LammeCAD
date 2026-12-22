using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using LammeCAD.Application.Localization;
using LammeCAD.UI.ViewModels;

namespace LammeCAD.UI;

/// <summary>
/// Éditeur de raccourcis (liste recherchable, capture de touche, conflit, réinitialisation, import/export). Aucune couleur posée à la main : tout vient des jetons <c>Volt.*</c>.
/// </summary>
public sealed class ShortcutEditorView : UserControl
{
    private readonly ShortcutEditorViewModel _model;
    private readonly Func<string?>? _pickOpen;
    private readonly Func<string, string?>? _pickSave;

    internal TextBox SearchBox { get; } = new() { Margin = new Thickness(0, 0, 0, 6) };
    internal ListBox List { get; } = new() { BorderThickness = new Thickness(0) };
    internal TextBlock StatusText { get; } = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    internal Border ConflictBar { get; } = new() { Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
    internal Button ReplaceButton { get; } = new() { MinWidth = 80, Margin = new Thickness(6, 0, 0, 0) };
    internal Button CancelButton { get; } = new() { MinWidth = 80, Margin = new Thickness(6, 0, 0, 0) };

    /// <param name="model">Modèle de l'éditeur.</param>
    /// <param name="pickOpen">Choix d'un fichier à importer (nul : boîte de dialogue du système).</param>
    /// <param name="pickSave">Choix d'un fichier d'export (nul : boîte de dialogue du système).</param>
    public ShortcutEditorView(ShortcutEditorViewModel model, Func<string?>? pickOpen = null, Func<string, string?>? pickSave = null)
    {
        _model = model;
        _pickOpen = pickOpen;
        _pickSave = pickSave;
        AutomationProperties.SetName(SearchBox, Text.Get("keys.search"));
        SearchBox.TextChanged += (_, _) => { _model.Search = SearchBox.Text; List.ItemsSource = _model.Filtered; };
        AutomationProperties.SetName(List, Text.Get("keys.list"));
        List.ItemTemplate = RowTemplate();
        List.ItemsSource = _model.Filtered;
        List.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ScrollViewer.SetHorizontalScrollBarVisibility(List, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(List, true);

        var import = Button(Text.Get("keys.import"), Import);
        var export = Button(Text.Get("keys.export"), Export);
        var resetAll = Button(Text.Get("keys.resetall.button"), () => _model.ResetAll());
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { import, export, resetAll } };

        ReplaceButton.Content = Text.Get("keys.replace");
        CancelButton.Content = Text.Get("dialogs.009");
        AutomationProperties.SetName(ReplaceButton, Text.Get("keys.replace"));
        AutomationProperties.SetName(CancelButton, Text.Get("dialogs.009"));
        ReplaceButton.Click += (_, _) => _model.ConfirmReplace();
        CancelButton.Click += (_, _) => _model.CancelPending();
        var conflictText = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        conflictText.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShortcutEditorViewModel.Status)) { Source = _model });
        conflictText.SetResourceReference(TextBlock.ForegroundProperty, "Volt.WarningText");
        var conflictRow = new DockPanel();
        DockPanel.SetDock(CancelButton, Dock.Right);
        DockPanel.SetDock(ReplaceButton, Dock.Right);
        conflictRow.Children.Add(CancelButton);
        conflictRow.Children.Add(ReplaceButton);
        conflictRow.Children.Add(conflictText);
        ConflictBar.Child = conflictRow;
        ConflictBar.SetResourceReference(Border.BackgroundProperty, "Volt.WarningBg");

        StatusText.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        StatusText.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShortcutEditorViewModel.Status)) { Source = _model });
        AutomationProperties.SetLiveSetting(StatusText, AutomationLiveSetting.Polite);

        var footer = new StackPanel { Children = { ConflictBar, StatusText, bar } };
        var root = new DockPanel();
        var searchField = GridKit.Hinted(SearchBox, Text.Get("keys.search"));   // texte d'aide visible tant que le champ est vide
        DockPanel.SetDock(searchField, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(searchField);
        root.Children.Add(footer);
        root.Children.Add(List);
        Content = root;
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShortcutEditorViewModel.HasPending))
            {
                ConflictBar.Visibility = _model.HasPending ? Visibility.Visible : Visibility.Collapsed;
                StatusText.Visibility = _model.HasPending ? Visibility.Collapsed : Visibility.Visible;
            }
        };
    }

    private static Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0), MinWidth = 70 };
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    private DataTemplate RowTemplate()
    {
        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.SetValue(Grid.MarginProperty, new Thickness(0, 1, 0, 1));
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(110), new GridLength(170), GridLength.Auto, GridLength.Auto })
        {
            var c = new FrameworkElementFactory(typeof(ColumnDefinition));
            c.SetValue(ColumnDefinition.WidthProperty, w);
            grid.AppendChild(c);
        }
        FrameworkElementFactory Cell(Type type, int column)
        {
            var f = new FrameworkElementFactory(type);
            f.SetValue(Grid.ColumnProperty, column);
            grid.AppendChild(f);
            return f;
        }
        var title = Cell(typeof(TextBlock), 0);
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShortcutRow.Title)));
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        title.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var menu = Cell(typeof(TextBlock), 1);
        menu.SetBinding(TextBlock.TextProperty, new Binding(nameof(ShortcutRow.Menu)));
        menu.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        menu.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        menu.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
        var key = Cell(typeof(TextBox), 2);
        key.SetValue(TextBox.IsReadOnlyProperty, true);
        key.SetValue(TextBox.IsReadOnlyCaretVisibleProperty, false);
        key.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
        key.SetBinding(TextBox.TextProperty, new Binding(nameof(ShortcutRow.Display)) { Mode = BindingMode.OneWay });
        key.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(ShortcutRow.Title)));
        key.SetValue(FrameworkElement.ToolTipProperty, Text.Get("keys.capture.tip"));
        key.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnCaptureKey));
        var clear = Cell(typeof(Button), 3);
        clear.SetValue(ContentControl.ContentProperty, "✕");
        clear.SetValue(FrameworkElement.ToolTipProperty, Text.Get("keys.clear"));
        clear.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 0, 0));
        clear.SetValue(Control.PaddingProperty, new Thickness(0));
        clear.SetValue(FrameworkElement.WidthProperty, 26.0);
        clear.SetValue(FrameworkElement.HeightProperty, 26.0);
        clear.SetValue(FrameworkElement.MinHeightProperty, 0.0);
        clear.SetValue(AutomationProperties.NameProperty, Text.Get("keys.clear"));
        clear.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, _) => { if (((FrameworkElement)s).DataContext is ShortcutRow r) _model.Clear(r.Id); }));
        var reset = Cell(typeof(Button), 4);
        reset.SetValue(ContentControl.ContentProperty, "↺");
        reset.SetValue(FrameworkElement.ToolTipProperty, Text.Get("keys.reset.tip"));
        reset.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 0, 0));
        reset.SetValue(Control.PaddingProperty, new Thickness(0));
        reset.SetValue(FrameworkElement.WidthProperty, 26.0);
        reset.SetValue(FrameworkElement.HeightProperty, 26.0);
        reset.SetValue(FrameworkElement.MinHeightProperty, 0.0);
        reset.SetValue(AutomationProperties.NameProperty, Text.Get("keys.reset.tip"));
        reset.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(ShortcutRow.IsCustomized)) { Converter = new BooleanToVisibilityConverter() });
        reset.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, _) => { if (((FrameworkElement)s).DataContext is ShortcutRow r) _model.Reset(r.Id); }));
        return new DataTemplate { VisualTree = grid };
    }

    /// <summary>Capture : la combinaison pressée dans la case devient le raccourci ; Retour arrière le retire ; Échap abandonne.</summary>
    private void OnCaptureKey(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (((FrameworkElement)sender).DataContext is not ShortcutRow row) return;
        var k = e.Key == Key.System ? e.SystemKey : e.Key;
        if (k == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) { List.Focus(); return; }
        if (k == Key.Back && Keyboard.Modifiers == ModifierKeys.None) { _model.Clear(row.Id); return; }
        CaptureGesture(row.Id, Gestures.From(e));
    }

    /// <summary>Capture d'une combinaison (nulle pour une touche de modification seule : rien ne se passe).</summary>
    internal void CaptureGesture(string id, string? gesture)
    {
        if (gesture != null) _model.Capture(id, gesture);
    }

    private void Export()
    {
        var file = _pickSave?.Invoke("lammecad-raccourcis.json") ?? new Microsoft.Win32.SaveFileDialog { Filter = "JSON|*.json", DefaultExt = ".json", FileName = "lammecad-raccourcis" }.Also(d => d.ShowDialog() == true ? d.FileName : null);
        if (file == null) return;
        try { File.WriteAllText(file, _model.Export()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageWindow.Show(Window.GetWindow(this), ex.Message, MessageButtons.Ok, MessageKind.Error); }
    }

    private void Import()
    {
        var file = _pickOpen?.Invoke() ?? new Microsoft.Win32.OpenFileDialog { Filter = "JSON|*.json" }.Also(d => d.ShowDialog() == true ? d.FileName : null);
        if (file == null) return;
        try
        {
            if (new FileInfo(file).Length > LammeCAD.Application.Commands.CommandRegistry.MaxProfileChars * 4L) { _model.Import(null); return; }
            _model.Import(File.ReadAllText(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _model.Import(null); }
    }
}

internal static class ControlExtensions
{
    /// <summary>Applique <paramref name="f"/> à l'objet et rend son résultat (écriture compacte des boîtes de dialogue).</summary>
    public static R Also<T, R>(this T value, Func<T, R> f) => f(value);
}

/// <summary>
/// Fenêtre « Paramètres » (P19/c) : barre latérale (recherche, sections par module avec icône), en-tête de section, réglages en cartes, actions rapides ; effet immédiat.
/// Non modale et unique par fenêtre principale ; se met à jour quand un réglage change ailleurs. Aucune couleur posée à la main : tout vient des jetons <c>Volt.*</c>.
/// </summary>
public sealed class SettingsWindow : Window
{
    private static SettingsWindow? _current;

    /// <summary>Icône de chaque section (clés de <c>Themes/Icons*.xaml</c>).</summary>
    internal static readonly IReadOnlyDictionary<string, string> SectionIcons = new Dictionary<string, string>
    {
        ["general"] = "shell.settings", ["draw"] = "view.grid.toggle", ["wires"] = "draw.wire", ["symbols"] = "symbol.insert", ["project"] = "rail.project",
        ["tagging"] = "tag.auto", ["interface"] = "view.theme.toggle", ["files"] = "file.save", ["catalog"] = "report.bom", ["cables"] = "rail.terminals",
        ["cabinet"] = "rail.layout", ["outputs"] = "file.print", ["shortcuts"] = "shell.keyboard",
    };

    /// <summary>Icône d'une action rapide dont la commande n'a pas d'icône propre (sinon toutes les cartes porteraient la même icône de section).</summary>
    internal static readonly IReadOnlyDictionary<string, string> ActionIcons = new Dictionary<string, string>
    {
        ["file.home"] = "shell.home", ["help.docs.open"] = "shell.book", ["help.about"] = "shell.info", ["block.library"] = "macro.insert",
        ["file.project.properties"] = "rail.project", ["appearance.open"] = "view.theme.toggle", ["view.dock.reset"] = "shell.restore", ["window.workspace.reset"] = "shell.restore",
        ["file.backup.create"] = "file.save", ["file.backup.restore"] = "shell.restore", ["file.recovery.list"] = "shell.clock", ["catalog.open"] = "report.bom",
        ["catalog.starter"] = "shell.template", ["catalog.import.table"] = "file.import.assistant", ["catalog.import.bmecat"] = "file.import.assistant",
        ["catalog.import.etim"] = "file.import.assistant", ["catalog.versions"] = "shell.clock", ["cable.check"] = "check.project", ["plc.new"] = "plc.module.add",
        ["plc.io.wizard"] = "plc.address.auto", ["plc.io.check"] = "check.project", ["window.layout"] = "rail.layout", ["layout.thermal.settings"] = "layout.check",
        ["layout.ductfill.settings"] = "layout.duct.add", ["power.boards"] = "rail.layout", ["power.network.settings"] = "draw.wire", ["file.page.setup"] = "file.print",
        ["file.export.dxf"] = "file.export.pdf", ["file.export.dwg"] = "file.export.pdf", ["file.export.data"] = "file.export.xml",
    };

    internal static string IconOf(string sectionId) => SectionIcons.TryGetValue(sectionId, out var icon) ? icon : "shell.settings";

    private readonly StackPanel _panel = new() { Margin = new Thickness(32, 24, 32, 16) };
    private readonly List<Action> _syncs = new();
    private readonly Func<string?>? _pickOpen;
    private readonly Func<string, string?>? _pickSave;
    private bool _syncing;

    public SettingsViewModel Model { get; }
    internal TextBox SearchBox { get; } = new() { Padding = new Thickness(28, 5, 6, 5), VerticalContentAlignment = VerticalAlignment.Center };
    internal ListBox SectionList { get; } = new() { BorderThickness = new Thickness(0), Background = null, Margin = new Thickness(0, 10, 0, 0) };
    internal Button ResetSectionButton { get; } = new();
    internal Button ImportButton { get; } = new();
    internal Button ExportButton { get; } = new();
    internal TextBlock MessageText { get; } = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
    internal ShortcutEditorView? ShortcutsView { get; private set; }
    internal IReadOnlyList<FrameworkElement> Editors => _editors;
    private readonly List<FrameworkElement> _editors = new();

    public SettingsWindow(MainViewModel main, Func<string?>? pickOpen = null, Func<string, string?>? pickSave = null)
    {
        _pickOpen = pickOpen;
        _pickSave = pickSave;
        Model = new SettingsViewModel(main);
        Resources.MergedDictionaries.Add(Visuals.Styles());
        Title = Text.Get("set.title");
        Width = 1060; Height = 720; MinWidth = 820; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetName(this, Text.Get("set.title"));
        SetResourceReference(BackgroundProperty, "Volt.Bg");
        SetResourceReference(ForegroundProperty, "Volt.Text");

        AutomationProperties.SetName(SearchBox, Text.Get("set.search"));
        SearchBox.ToolTip = Text.Get("set.search");
        var placeholder = Visuals.Muted(Text.Get("set.search.placeholder"));
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(30, 0, 0, 0);
        SearchBox.TextChanged += (_, _) =>
        {
            placeholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Model.Search = SearchBox.Text;
            Rebuild();
        };
        var searchIcon = Visuals.Icon("tools.search", 14, "Volt.TextMuted");
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.Margin = new Thickness(9, 0, 0, 0);
        var search = new Grid { Children = { SearchBox, searchIcon, placeholder } };

        SectionList.ItemsSource = Model.Sections;
        SectionList.ItemTemplate = SectionTemplate();
        SectionList.ItemContainerStyle = (Style)Resources["Modern.NavItem"];
        ScrollViewer.SetHorizontalScrollBarVisibility(SectionList, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(SectionList, Text.Get("set.sections"));
        SectionList.SelectedItem = Model.Sections.First(s => s.Id == Model.SelectedSectionId);
        SectionList.SelectionChanged += (_, _) =>
        {
            if (SectionList.SelectedItem is SettingsSection s) { Model.SelectedSectionId = s.Id; Rebuild(); }
        };

        var brand = Visuals.IconText("shell.settings", Text.Get("set.title"));
        ((TextBlock)brand.Children[1]).FontSize = 18;
        ((TextBlock)brand.Children[1]).FontWeight = FontWeights.SemiBold;
        brand.Margin = new Thickness(4, 0, 0, 14);
        var sideTop = new StackPanel { Children = { brand, search } };
        var side = new DockPanel { Margin = new Thickness(14, 18, 14, 14) };
        DockPanel.SetDock(sideTop, Dock.Top);
        side.Children.Add(sideTop);
        side.Children.Add(SectionList);
        var sidebar = new Border { Width = 260, Child = side, BorderThickness = new Thickness(0, 0, 1, 0) };
        sidebar.SetResourceReference(Border.BackgroundProperty, "Volt.SurfaceAlt");
        sidebar.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");

        SetButton(ResetSectionButton, "shell.restore", Text.Get("set.resetsection"), () => { Model.ResetSection(Model.SelectedSectionId); Rebuild(); Say(Text.Get("set.reset.done"), false); });
        SetButton(ImportButton, "file.open", Text.Get("set.import"), Import);
        SetButton(ExportButton, "file.save", Text.Get("set.export"), Export);
        var close = new Button { Content = Text.Get("set.close"), MinWidth = 96, IsCancel = true };
        close.Style = (Style)Resources["Modern.Primary"];
        AutomationProperties.SetName(close, Text.Get("set.close"));
        close.Click += (_, _) => Close();
        MessageText.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");

        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { ResetSectionButton, ImportButton, ExportButton } };
        var footerRow = new DockPanel { Margin = new Thickness(24, 10, 24, 10) };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(left, Dock.Left);
        footerRow.Children.Add(close);
        footerRow.Children.Add(left);
        footerRow.Children.Add(MessageText);
        var footer = new Border { Child = footerRow, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BackgroundProperty, "Volt.Surface");
        footer.SetResourceReference(Border.BorderBrushProperty, "Volt.Border");

        var scroll = new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var content = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        content.Children.Add(footer);
        content.Children.Add(scroll);

        var root = new DockPanel();
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(sidebar);
        root.Children.Add(content);
        Content = root;

        Model.Changed += SyncAll;
        main.Registry.Executed += OnExecuted;
        Closed += (_, _) =>
        {
            Model.Changed -= SyncAll;
            main.Registry.Executed -= OnExecuted;
            if (ReferenceEquals(_current, this)) _current = null;
        };
        Loaded += (_, _) => SearchBox.Focus();
        Rebuild();
    }

    /// <summary>Ouvre la fenêtre (ou ramène celle qui existe).</summary>
    internal static void ShowSingle(MainViewModel vm, Window? owner, string? section = null)
    {
        if (_current == null)
        {
            _current = new SettingsWindow(vm) { Owner = owner };
            _current.Show();
        }
        else _current.Activate();
        if (section != null) _current.Model.SelectedSectionId = section;   // section inconnue : ignorée par le modèle
    }

    private void OnExecuted(string id)
    {
        if (id == "settings.open") return;
        Dispatcher.BeginInvoke(new Action(() => { Model.Refresh(); }));
    }

    /// <summary>Élément de la liste des sections : icône puis titre.</summary>
    private static DataTemplate SectionTemplate()
    {
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        var icon = new FrameworkElementFactory(typeof(ContentControl));
        icon.SetBinding(ContentControl.ContentProperty, new Binding(nameof(SettingsSection.Id)) { Converter = new SectionIconConverter() });
        icon.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 10, 0));
        icon.SetValue(UIElement.FocusableProperty, false);
        icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        row.AppendChild(icon);
        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(SettingsSection.Title)));
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        title.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        row.AppendChild(title);
        return new DataTemplate { VisualTree = row };
    }

    private sealed class SectionIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            var icon = Visuals.Icon(IconOf(value as string ?? ""), 17, "Volt.TextMuted", 1.5);
            // l'icône suit la couleur du texte de la ligne : blanche sur la pastille d'accent de la section choisie
            if (icon is Viewbox { Child: Canvas { Children: [System.Windows.Shapes.Path p] } })
                p.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new Binding(nameof(Control.Foreground)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListBoxItem), 1) });
            return icon;
        }
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
    }

    private void SetButton(Button b, string icon, string text, Action click)
    {
        b.Content = Visuals.IconText(icon, text);
        b.Style = (Style)Resources["Modern.Outline"];
        b.Margin = new Thickness(0, 0, 8, 0);
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
    }

    private void Say(string text, bool error)
    {
        MessageText.Text = text;
        MessageText.SetResourceReference(TextBlock.ForegroundProperty, error ? "Volt.ErrorText" : "Volt.TextMuted");
    }

    // ---------- contenu ----------

    private void SyncAll()
    {
        _syncing = true;
        try { foreach (var s in _syncs) s(); }
        finally { _syncing = false; }
    }

    private static string Description(SettingsSection s) => Text.Has("set.section." + s.Id + ".desc", Text.Current) ? Text.Get("set.section." + s.Id + ".desc") : "";

    /// <summary>En-tête d'une section : grande pastille d'icône, titre et description (petite version pendant une recherche).</summary>
    private static FrameworkElement Header(SettingsSection s, bool compact)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(compact ? 10 : 16, 0, 0, 0) };
        var title = Visuals.Title(s.Title, compact ? 15 : 22);
        AutomationProperties.SetName(title, s.Title);
        text.Children.Add(title);
        if (!compact && Description(s) is { Length: > 0 } d) text.Children.Add(Visuals.Muted(d, wrap: true));
        var row = new DockPanel { Margin = new Thickness(0, compact ? 8 : 0, 0, compact ? 8 : 20) };
        var tile = Visuals.Tile(IconOf(s.Id), compact ? 30 : 52, compact ? 16 : 26);
        DockPanel.SetDock(tile, Dock.Left);
        row.Children.Add(tile);
        row.Children.Add(text);
        return row;
    }

    private static TextBlock GroupTitle(string text)
    {
        var t = Visuals.Muted(text.ToUpper(CultureInfo.CurrentCulture));
        t.FontWeight = FontWeights.SemiBold;
        t.Margin = new Thickness(4, 0, 0, 6);
        return t;
    }

    private void Rebuild()
    {
        _panel.Children.Clear();
        _syncs.Clear();
        _editors.Clear();
        ShortcutsView = null;
        var views = Model.Visible;
        bool multiple = views.Count > 1 || Model.Search.Trim().Length > 0;
        foreach (var view in views)
        {
            _panel.Children.Add(Header(view.Section, multiple));
            if (view.Section.IsShortcuts)
            {
                ShortcutsView = new ShortcutEditorView(Model.Shortcuts, _pickOpen, _pickSave) { MinHeight = 420, Margin = new Thickness(12) };
                _panel.Children.Add(Visuals.Card(ShortcutsView));
                continue;
            }
            var settings = view.Items.Where(i => i.Def.Kind != SettingKind.Action).ToList();
            var actions = view.Items.Where(i => i.Def.Kind == SettingKind.Action).ToList();
            if (settings.Count > 0)
            {
                if (!multiple) _panel.Children.Add(GroupTitle(Text.Get("set.group.settings")));
                var list = new StackPanel();
                for (int i = 0; i < settings.Count; i++)
                {
                    if (i > 0) list.Children.Add(Visuals.Rule());
                    list.Children.Add(Row(settings[i]));
                }
                _panel.Children.Add(Visuals.Card(list, new Thickness(0, 4, 0, 4)));
            }
            if (actions.Count > 0)
            {
                if (!multiple) _panel.Children.Add(GroupTitle(Text.Get("set.group.actions")));
                var grid = new UniformGrid { Columns = 2, Margin = new Thickness(-5, -5, -5, 9) };
                foreach (var item in actions) grid.Children.Add(ActionCard(item));
                _panel.Children.Add(grid);
            }
        }
        if (views.Count == 0)
        {
            var none = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 60, 0, 0) };
            var icon = Visuals.Icon("tools.search", 36, "Volt.TextMuted", 1.4);
            icon.Margin = new Thickness(0, 0, 0, 10);
            none.Children.Add(icon);
            none.Children.Add(Visuals.Muted(Text.Get("set.nomatch")));
            _panel.Children.Add(none);
        }
        SyncAll();
    }

    /// <summary>Action rapide : carte avec l'icône de la commande, son libellé et une flèche.</summary>
    private FrameworkElement ActionCard(SettingItem item)
    {
        var icons = MenuBuilder.LoadIcons();
        var id = item.Def.CommandId ?? "";
        var tile = Visuals.Tile(icons[MenuBuilder.IconKey(id)] is Geometry ? id : ActionIcons.TryGetValue(id, out var own) ? own : IconOf(item.Def.Section), 32, 17);
        var chevron = Visuals.Icon("shell.chevron", 14, "Volt.TextMuted");
        var label = new TextBlock { Text = item.Label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) };
        var row = new DockPanel();
        DockPanel.SetDock(tile, Dock.Left);
        DockPanel.SetDock(chevron, Dock.Right);
        row.Children.Add(tile);
        row.Children.Add(chevron);
        row.Children.Add(label);
        var button = new Button { Content = row, Margin = new Thickness(5), Padding = new Thickness(10, 8, 12, 8) };
        button.Style = (Style)Resources["Modern.Card"];
        button.Click += (_, _) => Model.RunAction(item.Key);
        AutomationProperties.SetName(button, item.Label);
        AutomationProperties.SetAutomationId(button, item.Key);
        if (item.Hint.Length > 0) { button.ToolTip = item.Hint; AutomationProperties.SetHelpText(button, item.Hint); }
        _editors.Add(button);
        return button;
    }

    private UIElement Row(SettingItem item)
    {
        var def = item.Def;
        var grid = new Grid { Margin = new Thickness(16, 10, 10, 10), MinHeight = 32 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        label.Children.Add(new TextBlock { Text = item.Label, TextWrapping = TextWrapping.Wrap });
        if (item.Hint.Length > 0) label.Children.Add(Visuals.Muted(item.Hint, wrap: true));
        grid.Children.Add(label);

        FrameworkElement editor;
        switch (def.Kind)
        {
            case SettingKind.Toggle:
            {
                var cb = new CheckBox { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
                cb.Style = (Style)Resources["Modern.Switch"];
                cb.Click += (_, _) => { if (!_syncing) Model.Set(item.Key, cb.IsChecked == true ? "true" : "false"); };
                _syncs.Add(() => cb.IsChecked = item.BoolValue);
                editor = cb;
                break;
            }
            case SettingKind.Choice:
            {
                var combo = new ComboBox { DisplayMemberPath = nameof(SettingChoice.Label), SelectedValuePath = nameof(SettingChoice.Value), Width = 300, VerticalAlignment = VerticalAlignment.Center };
                combo.ItemsSource = def.Choices!();
                combo.SelectionChanged += (_, _) => { if (!_syncing && combo.SelectedValue is string v && v != item.Value) Model.Set(item.Key, v); };
                _syncs.Add(() => combo.SelectedValue = item.Value);
                editor = combo;
                break;
            }
            case SettingKind.Number or SettingKind.Text or SettingKind.Path:
            {
                var box = new TextBox { Width = def.Kind == SettingKind.Number ? 110 : 320, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 4, 6, 4) };
                if (def.Kind == SettingKind.Number) box.TextAlignment = TextAlignment.Right;
                void Commit() { if (!_syncing && box.Text != item.Value) Model.Set(item.Key, box.Text); }
                box.LostFocus += (_, _) => Commit();
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
                _syncs.Add(() => box.Text = item.Value);
                editor = box;
                break;
            }
            default:
            {
                var info = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 380, TextAlignment = TextAlignment.Right };
                info.SetResourceReference(TextBlock.ForegroundProperty, "Volt.TextMuted");
                _syncs.Add(() => info.Text = item.Value);
                editor = info;
                break;
            }
        }
        AutomationProperties.SetName(editor, item.Label);
        AutomationProperties.SetAutomationId(editor, item.Key);
        if (item.Hint.Length > 0) { editor.ToolTip = item.Hint; AutomationProperties.SetHelpText(editor, item.Hint); }
        Grid.SetColumn(editor, 1);
        grid.Children.Add(editor);
        _editors.Add(editor);

        if (def.IsEditable)
        {
            var reset = new Button { Content = Visuals.Icon("shell.restore", 14, "Volt.TextMuted"), Padding = new Thickness(0), Width = 30, Height = 30, MinHeight = 0, Margin = new Thickness(6, 0, 0, 0), ToolTip = Text.Get("set.reset"), VerticalAlignment = VerticalAlignment.Center };
            reset.Style = (Style)Resources["Modern.Flat"];
            AutomationProperties.SetName(reset, Text.Get("set.reset") + " : " + item.Label);
            reset.Click += (_, _) => Model.Reset(item.Key);
            Grid.SetColumn(reset, 2);
            grid.Children.Add(reset);
        }

        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Volt.ErrorText");
        Grid.SetRow(error, 1);
        Grid.SetColumnSpan(error, 2);
        grid.Children.Add(error);
        _syncs.Add(() => { error.Text = item.Error ?? ""; error.Visibility = item.Error == null ? Visibility.Collapsed : Visibility.Visible; });
        return grid;
    }

    // ---------- import / export ----------

    private void Export()
    {
        var file = _pickSave?.Invoke("lammecad-parametres.json") ?? new Microsoft.Win32.SaveFileDialog { Filter = "JSON|*.json", DefaultExt = ".json", FileName = "lammecad-parametres" }.Also(d => d.ShowDialog() == true ? d.FileName : null);
        if (file == null) return;
        try { File.WriteAllText(file, Model.Export()); Say(Text.Format("set.export.done", file), false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(ex.Message, true); }
    }

    private void Import()
    {
        var file = _pickOpen?.Invoke() ?? new Microsoft.Win32.OpenFileDialog { Filter = "JSON|*.json" }.Also(d => d.ShowDialog() == true ? d.FileName : null);
        if (file == null) return;
        string? text = null;
        try { if (new FileInfo(file).Length <= SettingsViewModel.MaxImportChars * 4L) text = File.ReadAllText(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(ex.Message, true); return; }
        var r = Model.Import(text);
        Rebuild();
        Say(r.Error ?? Text.Format("set.import.done", r.Applied, r.Ignored.Count + r.Invalid.Count) + (r.Shortcuts is { } sc ? " " + ShortcutEditorViewModel.ImportSummary(sc) : ""), r.Error != null);
    }
}
